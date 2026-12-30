using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

using BazookaLens.Diagnostics;
using BazookaLens.Localization;
using BazookaLens.UI;

namespace BazookaLens.Capture;

internal sealed class CaptureCoordinator
{
    internal const string ReShadeFinishEffectsSource = "ReShadeFinishEffects";

    private readonly SemaphoreSlim operationGate = new(1, 1);
    private readonly object uiTransactionLock = new();
    private readonly ViewportCaptureService viewportCaptureService;
    private readonly UiVisibilityController uiVisibilityController;
    private readonly ResizeProbeService resizeProbeService;
    private readonly ReShadeEventBridge reShadeEventBridge;
    private readonly CaptureProgressState? progressState;
    private readonly Action? onShutterCaptured;
    private readonly Func<bool>? isProgressHudEnabled;
    private readonly AsyncCaptureSaveQueue? saveQueue;
    private readonly Func<int>? jpegQualityProvider;
    private readonly Func<bool>? autoCopyFileProvider;
    private readonly Func<bool>? embedMetadataProvider;
    private long operationSequence;
    private bool unloadRequested;

    public CaptureCoordinator(
        ViewportCaptureService viewportCaptureService,
        UiVisibilityController uiVisibilityController,
        ResizeProbeService resizeProbeService,
        ReShadeEventBridge reShadeEventBridge,
        CaptureProgressState? progressState = null,
        Action? onShutterCaptured = null,
        Func<bool>? isProgressHudEnabled = null,
        AsyncCaptureSaveQueue? saveQueue = null,
        Func<int>? jpegQualityProvider = null,
        Func<bool>? autoCopyFileProvider = null,
        Func<bool>? embedMetadataProvider = null)
    {
        this.viewportCaptureService = viewportCaptureService;
        this.uiVisibilityController = uiVisibilityController;
        this.resizeProbeService = resizeProbeService;
        this.reShadeEventBridge = reShadeEventBridge;
        this.progressState = progressState;
        this.onShutterCaptured = onShutterCaptured;
        this.isProgressHudEnabled = isProgressHudEnabled;
        this.saveQueue = saveQueue;
        this.jpegQualityProvider = jpegQualityProvider;
        this.autoCopyFileProvider = autoCopyFileProvider;
        this.embedMetadataProvider = embedMetadataProvider;
    }

    public Task<CaptureResult> CaptureAsync(CaptureOptions options, CancellationToken cancellationToken = default)
    {
        return this.CaptureAsync(options, CancellationToken.None, cancellationToken, formatOverride: null);
    }

    public async Task<CaptureResult> CaptureAsync(
        CaptureOptions options,
        CancellationToken userCancelToken,
        CancellationToken unloadToken,
        CaptureImageFormat? formatOverride = null)
    {
        if (this.saveQueue is { IsFull: true })
            throw new InvalidOperationException(Loc.T("main.tooltip.queue_full"));

        var operationId = Interlocked.Increment(ref this.operationSequence);
        using var gateCts = CancellationTokenSource.CreateLinkedTokenSource(userCancelToken, unloadToken);
        try
        {
            await this.operationGate.WaitAsync(gateCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (userCancelToken.IsCancellationRequested && !unloadToken.IsCancellationRequested)
        {
            throw new CaptureUserCanceledException();
        }

        try
        {
            this.ThrowIfUnloadRequested(unloadToken);
            if (userCancelToken.IsCancellationRequested)
                throw new CaptureUserCanceledException();

            options = options with
            {
                Scale = CaptureScalePolicy.NormalizeOrThrow(options.Scale),
                ExtraWaitFrames = Math.Clamp(options.ExtraWaitFrames, 0, ReShadeCaptureReadiness.MaxExtraFrames),
                WaitPolicy = Enum.IsDefined(options.WaitPolicy) ? options.WaitPolicy : ReShadeWaitPolicy.Auto,
            };
            var scaled = RequiresScaledCapture(options);
            var captureOptions = scaled ? CreateScaledCaptureOptions(options) : options;
            this.TryAutoStartReShadeEventBridge(operationId, options);
            if (scaled)
            {
                try
                {
                    return await this.resizeProbeService.RunExclusiveAsync(
                        () => this.CaptureAndRestoreAsync(operationId, options, captureOptions, formatOverride, true, userCancelToken, unloadToken),
                        gateCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException ex) when (ex is not CaptureUserCanceledException && userCancelToken.IsCancellationRequested && !unloadToken.IsCancellationRequested)
                {
                    throw new CaptureUserCanceledException();
                }
            }

            return await this.CaptureAndRestoreAsync(operationId, options, captureOptions, formatOverride, false, userCancelToken, unloadToken).ConfigureAwait(false);
        }
        finally
        {
            this.operationGate.Release();
            PluginServices.Log.Information("Capture operation {OperationId} released operation gate.", operationId);
        }
    }

    private async Task<CaptureResult> CaptureAndRestoreAsync(
        long operationId,
        CaptureOptions originalOptions,
        CaptureOptions captureOptions,
        CaptureImageFormat? formatOverride,
        bool scaled,
        CancellationToken userCancelToken,
        CancellationToken unloadToken)
    {
        ResizeProbeTarget? source = null;
        ResizeProbeTarget? resolvedTarget = null;
        PreparedCaptureSave? preparedSave = null;
        var resized = false;
        var uiHideAttempted = false;
        var usedPostEffects = false;
        var reShadeEffectsDisabled = false;
        var shutterFired = false;
        CaptureRecovery? completedRecovery = null;
        nint window = 0;
        string captureSource = "Viewport";
        Stopwatch? upscaleStopwatch = null;
        TimeSpan? upscaleReloadDuration = null;

        using var acquireCts = CancellationTokenSource.CreateLinkedTokenSource(userCancelToken, unloadToken);
        var acquireToken = acquireCts.Token;

        try
        {
            return await CaptureWorkflow.RunAsync(
                async () =>
                {
                    var before = await PluginServices.Framework.RunOnFrameworkThread(ResizeProbeRenderState.Capture).ConfigureAwait(false);
                    source = before.RequireDeviceTarget();
                    window = before.DeviceHwnd;
                    var target = scaled ? ResizeProbeTarget.FromScale(source.Width, source.Height, originalOptions.Scale) : source;
                    resolvedTarget = target;
                    if (scaled)
                    {
                        ResizeProbeService.ValidateMutableRouteTarget(source, target);
                        if (originalOptions.Region is { } sourceRegion)
                        {
                            if (source.Width == 0 || source.Height == 0 || source.Width > int.MaxValue || source.Height > int.MaxValue)
                                throw new InvalidOperationException($"Capture source {source.Width}x{source.Height} exceeds supported viewport dimensions.");

                            _ = sourceRegion.ToUv((int)source.Width, (int)source.Height);
                            var boundedCaptureOptions = CreateScaledCaptureOptions(originalOptions, target);
                            if (boundedCaptureOptions.Region != captureOptions.Region)
                                captureOptions = boundedCaptureOptions;
                        }
                    }

                    ValidateCaptureRegionAgainstTarget(captureOptions, target);

                    // Freeze format and templated destination (validating directory before resizing or hiding UI).
                    var plannedOutputWidth = captureOptions.Region?.Width ?? (int)target.Width;
                    var plannedOutputHeight = captureOptions.Region?.Height ?? (int)target.Height;
                    var plannedPreset = originalOptions.PresetName ?? this.reShadeEventBridge.LastPresetPath;
                    preparedSave = this.viewportCaptureService.PrepareSave(
                        originalOptions with { Region = captureOptions.Region, PresetName = plannedPreset },
                        plannedOutputWidth,
                        plannedOutputHeight,
                        formatOverride);

                    acquireToken.ThrowIfCancellationRequested();
                    this.progressState?.BeginCapture((int)source.Width, (int)source.Height, (int)target.Width, (int)target.Height);
                    try
                    {
                        if (originalOptions.HideGameUi)
                        {
                            // Record ownership before the presentation delay, so cancellation
                            // during that delay cannot lose the UI restore transaction.
                            uiHideAttempted = true;
                            await this.BeginHideGameUiAsync(operationId, acquireToken).ConfigureAwait(false);
                        }
                        if (scaled)
                        {
                            this.progressState?.SetStage(CaptureProgressStage.ResizingTarget, Loc.Tf("hud.detail.resizing", target.Width, target.Height));
                            upscaleStopwatch = Stopwatch.StartNew();
                            await PluginServices.Framework.RunOnFrameworkThread(() =>
                            {
                                acquireToken.ThrowIfCancellationRequested();
                                ResizeProbeService.ApplyDeviceTarget(target);
                                resized = true;
                            }).ConfigureAwait(false);
                            var reached = await ResizeProbeService.WaitForPresentationTargetAsync(target, acquireToken).ConfigureAwait(false);
                            if (!reached.Reached)
                                throw new InvalidOperationException($"Capture resolution {target.Width}x{target.Height} was not reached. No image was saved.");
                            var willTryPostEffects = ReShadePostEffectsCapturePolicy.ShouldTryPostEffectsCaptureWithoutResize(
                                originalOptions.Timing,
                                this.reShadeEventBridge.IsActive);
                            this.progressState?.SetStage(CaptureProgressStage.ResizingTarget, Loc.Tf("hud.detail.settling", target.Width, target.Height));
                            var (settleTicks, stableTicks) = ScaledCaptureTimingPolicy.GetSettleTicks(willTryPostEffects);
                            var settled = await ResizeProbeService.WaitForPresentationTargetSettleAsync(
                                target,
                                settleTicks,
                                stableTicks,
                                acquireToken).ConfigureAwait(false);
                            if (!settled.Ready)
                                throw new InvalidOperationException($"Capture resolution did not settle: {settled.State.ToSummary()}. No image was saved.");
                        }
                        await this.viewportCaptureService.ValidateOptionsAsync(captureOptions, acquireToken).ConfigureAwait(false);
                        if (ReShadePostEffectsCapturePolicy.ShouldTryPostEffectsCaptureWithoutResize(originalOptions.Timing, this.reShadeEventBridge.IsActive))
                        {
                            this.progressState?.SetPresetName(this.reShadeEventBridge.LastPresetPath);
                            this.progressState?.SetStage(CaptureProgressStage.WaitingForReShadeReload, Loc.T("hud.detail.waiting_reshade"));
                            var cleanFrames = (this.isProgressHudEnabled?.Invoke() ?? false) ? 3 : 0;
                            var request = this.reShadeEventBridge.ArmNextPostEffectsCapture(
                                captureOptions.Region,
                                new ReShadePostEffectsCaptureTarget(target.Width, target.Height),
                                originalOptions.ExtraWaitFrames,
                                before.DeviceHwnd,
                                unchangedResolution: !scaled,
                                cleanCaptureFrames: cleanFrames,
                                onReadinessUpdated: snapshot =>
                                {
                                    if (upscaleStopwatch is not null && upscaleReloadDuration is null && !snapshot.Loading && snapshot.CurrentFrames >= 1)
                                    {
                                        upscaleStopwatch.Stop();
                                        upscaleReloadDuration = upscaleStopwatch.Elapsed;
                                        this.progressState?.RecordUpscaleReloadDuration(upscaleReloadDuration.Value);
                                    }

                                    if (this.progressState is not null)
                                    {
                                        var stage = snapshot.Loading
                                            ? CaptureProgressStage.WaitingForReShadeReload
                                            : snapshot.InExtraDelay
                                                ? CaptureProgressStage.WaitingForExtraFrames
                                                : snapshot.IsFallback
                                                    ? CaptureProgressStage.WaitingForFallbackFrames
                                                    : CaptureProgressStage.WaitingForDofFocus;
                                        this.progressState.UpdateReadiness(
                                            stage,
                                            snapshot.ActiveDofName,
                                            snapshot.CurrentFrames,
                                            snapshot.TargetFrames,
                                            snapshot.StableSamples,
                                            snapshot.RequiredStableSamples,
                                            snapshot.MeasuredFocus,
                                            snapshot.MeasuredFps,
                                            snapshot.Reason);
                                    }
                                },
                                onCleanCaptureGateChanged: hide =>
                                {
                                    if (this.progressState is null)
                                        return;
                                    this.progressState.SetHideHudForCleanCapture(hide);
                                    if (hide)
                                        this.progressState.SetStage(CaptureProgressStage.CapturingCleanFrame, Loc.T("hud.detail.capturing_clean"));
                                },
                                onPresetPathChanged: p => this.progressState?.SetPresetName(p),
                                waitPolicy: originalOptions.WaitPolicy,
                                capturePreEffectsRaw: originalOptions.SaveRawCopy);
                            var fellBackFromReShadeDisabled = false;
                            try
                            {
                                usedPostEffects = true;
                                using var capturedFrames = await this.reShadeEventBridge.WaitForPostEffectsCaptureAsync(
                                    request,
                                    ReShadePostEffectsCapturePolicy.CaptureTimeout,
                                    acquireToken).ConfigureAwait(false);
                                captureSource = ReShadeFinishEffectsSource;
                                shutterFired = true;
                                this.NotifyShutterCaptured();

                                // Read back both post-effects and optional pre-effects raw textures into CPU memory
                                // and immediately dispose both D3D11 texture wraps BEFORE display restore.
                                this.progressState?.SetStage(CaptureProgressStage.SavingImage, Loc.T("hud.detail.reading_frame"));
                                var primaryRaw = await this.viewportCaptureService
                                    .ReadbackRawFrameAsync(capturedFrames.PostEffectsTexture, unloadToken)
                                    .ConfigureAwait(false);
                                RawImageFrame? preEffectsRaw = null;
                                if (originalOptions.SaveRawCopy && capturedFrames.PreEffectsRawTexture is not null)
                                {
                                    preEffectsRaw = await this.viewportCaptureService
                                        .ReadbackRawFrameAsync(capturedFrames.PreEffectsRawTexture, unloadToken)
                                        .ConfigureAwait(false);
                                }

                                return new OwnedRawCaptureFrames(primaryRaw, preEffectsRaw);
                            }
                            catch (ReShadeEffectsDisabledException)
                            {
                                usedPostEffects = false;
                                reShadeEffectsDisabled = true;
                                fellBackFromReShadeDisabled = true;
                                PluginServices.Log.Information("Capture operation {OperationId} uses viewport because ReShade effects are disabled globally.", operationId);
                            }
                            finally { this.reShadeEventBridge.CancelPostEffectsCapture(request); }

                            if (fellBackFromReShadeDisabled
                                && scaled
                                && ScaledCaptureTimingPolicy.ReShadePresentationSettleTicks < ScaledCaptureTimingPolicy.PresentationSettleTicks)
                            {
                                this.progressState?.SetStage(CaptureProgressStage.ResizingTarget, Loc.Tf("hud.detail.settling", target.Width, target.Height));
                                var fallbackSettled = await ResizeProbeService.WaitForPresentationTargetSettleAsync(
                                    target,
                                    ScaledCaptureTimingPolicy.PresentationSettleTicks,
                                    ScaledCaptureTimingPolicy.PresentationStableTicks,
                                    acquireToken).ConfigureAwait(false);
                                if (!fallbackSettled.Ready)
                                    throw new InvalidOperationException($"Capture resolution did not settle: {fallbackSettled.State.ToSummary()}. No image was saved.");
                            }
                        }
                        if (originalOptions.ExtraWaitFrames > 0)
                            await PluginServices.Framework.DelayTicks(originalOptions.ExtraWaitFrames, acquireToken).ConfigureAwait(false);
                        if (this.isProgressHudEnabled?.Invoke() == true)
                        {
                            this.progressState?.SetHideHudForCleanCapture(true);
                            this.progressState?.SetStage(CaptureProgressStage.CapturingCleanFrame, Loc.T("hud.detail.capturing_clean"));
                            await PluginServices.Framework.DelayTicks(Math.Max(2, CaptureUiHideTimingPolicy.GameUiHidePresentationDelayTicks), acquireToken).ConfigureAwait(false);
                        }
                        using var viewportTexture = await this.viewportCaptureService.CaptureTextureAsync(captureOptions, acquireToken).ConfigureAwait(false);
                        shutterFired = true;
                        this.NotifyShutterCaptured();
                        this.progressState?.SetStage(CaptureProgressStage.SavingImage, Loc.T("hud.detail.reading_frame"));
                        var viewportRaw = await this.viewportCaptureService.ReadbackRawFrameAsync(viewportTexture, unloadToken).ConfigureAwait(false);
                        return new OwnedRawCaptureFrames(viewportRaw, null);
                    }
                    finally
                    {
                        this.progressState?.SetHideHudForCleanCapture(false);
                    }
                },
                async () =>
                {
                    var warnings = new System.Collections.Generic.List<string>();
                    if (resized && source is not null)
                    {
                        try
                        {
                            this.progressState?.SetStage(CaptureProgressStage.RestoringResolution, Loc.Tf("hud.detail.restoring_resolution", source.Width, source.Height));
                            await PluginServices.Framework.RunOnFrameworkThread(() => ResizeProbeService.ApplyDeviceTarget(source)).ConfigureAwait(false);
                            var restored = await ResizeProbeService.WaitForPresentationTargetAsync(source, CancellationToken.None).ConfigureAwait(false);
                            var waitForReShadeRecovery = !reShadeEffectsDisabled && (usedPostEffects ||
                                ReShadePostEffectsCapturePolicy.ShouldTryPostEffectsCaptureWithoutResize(originalOptions.Timing, this.reShadeEventBridge.IsActive));
                            if (!restored.Reached)
                                warnings.Add(Loc.T("capture.recovery.warn_display_not_restored"));
                            else if (ShouldWaitForReShadeRestoreStabilization(waitForReShadeRecovery, this.reShadeEventBridge.IsActive, unloadToken, reShadeEffectsDisabled))
                            {
                                try
                                {
                                    this.progressState?.SetStage(CaptureProgressStage.WaitingForReShadeRecovery, Loc.T("hud.detail.restoring_reshade"));
                                    var recoveryTimeout = ReShadeRecoveryRequest.ComputeTimeout(upscaleReloadDuration);
                                    if (!await this.reShadeEventBridge.WaitForRestoredOutputAsync(
                                            new ReShadePostEffectsCaptureTarget(source.Width, source.Height),
                                            window,
                                            recoveryTimeout,
                                            p => this.progressState?.SetPresetName(p)).ConfigureAwait(false))
                                        warnings.Add(Loc.T("capture.recovery.warn_reshade_unconfirmed"));
                                }
                                catch (Exception ex)
                                {
                                    PluginServices.Log.Warning(ex, "Capture operation {OperationId} ReShade recovery check failed.", operationId);
                                    warnings.Add(Loc.T("capture.recovery.warn_reshade_unconfirmed"));
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            PluginServices.Log.Warning(ex, "Capture operation {OperationId} display restore failed.", operationId);
                            warnings.Add(Loc.T("capture.recovery.warn_display_failed"));
                        }
                    }
                    if (uiHideAttempted)
                    {
                        try { await this.RestoreUiOnFrameworkThreadAsync().ConfigureAwait(false); }
                        catch (Exception ex)
                        {
                            PluginServices.Log.Warning(ex, "Capture operation {OperationId} UI restore failed.", operationId);
                            warnings.Add(Loc.T("capture.recovery.warn_ui_failed"));
                        }
                    }
                    var recovery = new CaptureRecovery(resized, warnings.ToArray());
                    completedRecovery = recovery;
                    PluginServices.Log.Information("Capture operation {OperationId} recovery: {Recovery}", operationId, recovery.Summary);
                    if (recovery.HasWarnings)
                        PluginServices.ChatGui.PrintError($"Bazooka Lens recovery: {recovery.Summary}");
                    return recovery;
                },
                async (frames, recovery) =>
                {
                    // Once shutterFired is true, user cancellation is ignored; only plugin unload cancels saving.
                    var rawFrame = frames.PrimaryFrame;
                    var preEffectsRawFrame = frames.RawPreEffectsFrame;
                    var saveTarget = preparedSave ?? this.viewportCaptureService.PrepareSave(captureOptions);

                    var outputWidth = captureOptions.Region?.Width ?? (resolvedTarget is not null ? (int)resolvedTarget.Width : rawFrame.Width);
                    var outputHeight = captureOptions.Region?.Height ?? (resolvedTarget is not null ? (int)resolvedTarget.Height : rawFrame.Height);
                    var sourceWidth = source is not null ? (int)source.Width : outputWidth;
                    var sourceHeight = source is not null ? (int)source.Height : outputHeight;
                    var resolvedPresetName = CaptureMetadataPayload.SanitizePresetFileName(
                        originalOptions.PresetName ?? this.reShadeEventBridge.LastPresetPath);
                    var capturedAtUtc = DateTimeOffset.UtcNow;

                    CaptureMetadataPayload? metadata = null;
                    if (originalOptions.Metadata is not null || this.embedMetadataProvider?.Invoke() == true)
                    {
                        metadata = new CaptureMetadataPayload(
                            Scale: originalOptions.Scale,
                            SourceWidth: sourceWidth,
                            SourceHeight: sourceHeight,
                            OutputWidth: outputWidth,
                            OutputHeight: outputHeight,
                            PresetName: resolvedPresetName ?? originalOptions.Metadata?.PresetName,
                            ZoneName: originalOptions.ZoneName ?? originalOptions.Metadata?.ZoneName,
                            CaptureSource: captureSource,
                            CapturedAtUtc: capturedAtUtc);
                    }

                    var rawOutputPath = preEffectsRawFrame is not null
                        ? CapturePathService.CreateRawCompanionPath(saveTarget.OutputPath)
                        : null;
                    var jpegQuality = Math.Clamp(
                        this.jpegQualityProvider?.Invoke() ?? Configuration.DefaultJpegQuality,
                        Configuration.MinJpegQuality,
                        Configuration.MaxJpegQuality);
                    var autoCopyFile = this.autoCopyFileProvider?.Invoke() ?? false;

                    if (this.saveQueue is not null)
                    {
                        var job = new CaptureSaveJob(
                            rawFrame,
                            saveTarget,
                            recovery,
                            captureSource,
                            outputWidth,
                            outputHeight,
                            jpegQuality,
                            autoCopyFile,
                            RawFrame: preEffectsRawFrame,
                            RawOutputPath: rawOutputPath,
                            Metadata: metadata,
                            PresetName: resolvedPresetName);
                        if (this.saveQueue.TryEnqueue(job, out _))
                        {
                            PluginServices.Log.Information(
                                "Capture operation {OperationId} queued raw frame for background save: OutputPath={OutputPath}, RawOutputPath={RawOutputPath}, Pending={PendingCount}",
                                operationId,
                                saveTarget.OutputPath,
                                rawOutputPath ?? "<none>",
                                this.saveQueue.PendingCount);
                            return new CaptureResult(saveTarget.OutputPath, recovery, captureSource, outputWidth, outputHeight, QueuedForSave: true);
                        }

                        PluginServices.Log.Warning(
                            "Capture operation {OperationId} background save queue could not accept job; falling back to synchronous save.",
                            operationId);
                    }

                    this.progressState?.SetStage(CaptureProgressStage.SavingImage, "Saving image...");
                    var output = await this.viewportCaptureService
                        .SaveRawFrameAsync(rawFrame, saveTarget, jpegQuality, unloadToken, metadata)
                        .ConfigureAwait(false);
                    if (preEffectsRawFrame is not null && !string.IsNullOrWhiteSpace(rawOutputPath))
                    {
                        var rawPrepared = new PreparedCaptureSave(rawOutputPath, saveTarget.Encoder);
                        var rawMetadata = metadata is not null
                            ? metadata with { CaptureSource = "ReShadeBeginEffectsRaw" }
                            : null;
                        await this.viewportCaptureService
                            .SaveRawFrameAsync(preEffectsRawFrame, rawPrepared, jpegQuality, unloadToken, rawMetadata)
                            .ConfigureAwait(false);
                    }

                    if (autoCopyFile && !ClipboardService.TryCopyFileToClipboard(output, out var clipError))
                        PluginServices.Log.Warning("Auto-copy file to clipboard failed: {Error}", clipError ?? "<unknown>");
                    return new CaptureResult(output, recovery, captureSource, outputWidth, outputHeight, QueuedForSave: false);
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!shutterFired && userCancelToken.IsCancellationRequested && !unloadToken.IsCancellationRequested)
        {
            PluginServices.Log.Information(
                "Capture operation {OperationId} canceled by user; recovery={Recovery}",
                operationId,
                completedRecovery?.Summary ?? "<none>");
            throw new CaptureUserCanceledException(completedRecovery);
        }
        finally
        {
            this.progressState?.EndCapture();
        }
    }

    private void NotifyShutterCaptured()
    {
        this.progressState?.SetHideHudForCleanCapture(false);
        this.progressState?.TriggerShutterFlash();
        try
        {
            this.onShutterCaptured?.Invoke();
        }
        catch (Exception ex)
        {
            PluginServices.Log.Warning(ex, "Shutter feedback callback failed.");
        }
    }

    private static bool RequiresScaledCapture(CaptureOptions options)
    {
        return Math.Abs(options.Scale - 1.0) > double.Epsilon;
    }

    private static CaptureOptions CreateScaledCaptureOptions(CaptureOptions options)
    {
        var scaledRegion = options.Region?.Scale(options.Scale);
        return options with
        {
            Region = scaledRegion,
            Scale = 1.0,
        };
    }

    private static CaptureOptions CreateScaledCaptureOptions(CaptureOptions options, ResizeProbeTarget target)
    {
        if (target.Width == 0 || target.Height == 0 || target.Width > int.MaxValue || target.Height > int.MaxValue)
            throw new InvalidOperationException($"Scaled capture target {target.Width}x{target.Height} exceeds supported viewport dimensions.");

        var scaledRegion = options.Region?.ScaleWithin(options.Scale, (int)target.Width, (int)target.Height);
        return options with
        {
            Region = scaledRegion,
            Scale = 1.0,
        };
    }

    private static void ValidateCaptureRegionAgainstTarget(CaptureOptions options, ResizeProbeTarget target)
    {
        if (target.Width > int.MaxValue || target.Height > int.MaxValue)
            throw new InvalidOperationException($"Scaled capture target {target.Width}x{target.Height} exceeds supported viewport dimensions.");

        _ = options.Region?.ToUv((int)target.Width, (int)target.Height);
    }

    private static bool ShouldWaitForReShadeRestoreStabilization(
        bool usedPostEffectsCapture,
        bool reShadeBridgeActive,
        CancellationToken unloadToken,
        bool reShadeEffectsDisabled = false)
    {
        return ShouldWaitForReShadeRestoreStabilization(
            usedPostEffectsCapture,
            reShadeBridgeActive,
            unloadToken,
            PluginServices.Framework.IsFrameworkUnloading,
            reShadeEffectsDisabled);
    }

    internal static bool ShouldWaitForReShadeRestoreStabilization(
        bool usedPostEffectsCapture,
        bool reShadeBridgeActive,
        CancellationToken unloadToken,
        bool isFrameworkUnloading,
        bool reShadeEffectsDisabled = false)
    {
        return usedPostEffectsCapture &&
            reShadeBridgeActive &&
            !reShadeEffectsDisabled &&
            !unloadToken.IsCancellationRequested &&
            !isFrameworkUnloading;
    }

    private void TryAutoStartReShadeEventBridge(long operationId, CaptureOptions options)
    {
        if (!ReShadeBridgeAutoStartPolicy.ShouldAutoStart(options.Timing, options.Scale, this.reShadeEventBridge.IsActive))
            return;

        try
        {
            PluginServices.Log.Information("Capture operation {OperationId} auto-starting ReShade event bridge for post-effects capture.", operationId);
            var status = this.reShadeEventBridge.Start();
            PluginServices.Log.Information("Capture operation {OperationId} ReShade event bridge auto-start result:\n{Status}", operationId, status);
        }
        catch (ReShadeUnavailableException ex) when (!ex.RuntimeDetected)
        {
            PluginServices.Log.Debug("Capture operation {OperationId} uses viewport because ReShade is not installed.", operationId);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("ReShade was detected, but its capture bridge could not start. No image was saved. See /blens reshade-status.", ex);
        }
    }

    public void RequestUnload()
    {
        lock (this.uiTransactionLock)
        {
            this.unloadRequested = true;
        }

        PluginServices.Log.Information("Capture coordinator marked unload requested; new UI hide transactions are blocked.");
    }

    public async Task RestoreUiAsync(CancellationToken cancellationToken = default)
    {
        PluginServices.Log.Information("Manual restore-ui waiting for operation gate.");
        await this.operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            PluginServices.Log.Information("Manual restore-ui acquired operation gate.");
            await this.RestoreUiOnFrameworkThreadAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this.operationGate.Release();
            PluginServices.Log.Information("Manual restore-ui released operation gate.");
        }
    }

    public void RestoreUiForUnloadOnFrameworkThread()
    {
        if (!PluginServices.Framework.IsInFrameworkUpdateThread)
            throw new InvalidOperationException("Unload UI restore must run on the framework update thread.");

        if (this.operationGate.Wait(0))
        {
            try
            {
                PluginServices.Log.Information("Unload restore acquired operation gate.");
                this.RestoreUi();
            }
            finally
            {
                this.operationGate.Release();
                PluginServices.Log.Information("Unload restore released operation gate.");
            }

            return;
        }

        PluginServices.Log.Warning("Capture or restore is active during unload; performing emergency UI restore on the framework thread.");
        this.RestoreUi();
    }

    private async Task<bool> BeginHideGameUiAsync(long operationId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var hidden = await PluginServices.Framework
            .RunOnFrameworkThread(
                () =>
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    lock (this.uiTransactionLock)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (this.unloadRequested)
                            throw new OperationCanceledException("Plugin unload requested before game UI hide.", cancellationToken);

                        var started = this.uiVisibilityController.TryBeginHideGameUi(out var error);
                        if (!started)
                            throw new InvalidOperationException(error ?? "Failed to hide game UI.");
                    }

                    PluginServices.Log.Information("Capture operation {OperationId} hid game UI.", operationId);
                    return true;
                })
            .ConfigureAwait(false);

        await PluginServices.Framework
            .DelayTicks(CaptureUiHideTimingPolicy.GameUiHidePresentationDelayTicks, cancellationToken)
            .ConfigureAwait(false);
        PluginServices.Log.Information(
            "Capture operation {OperationId} waited {Ticks} framework tick(s) for hidden game UI presentation.",
            operationId,
            CaptureUiHideTimingPolicy.GameUiHidePresentationDelayTicks);

        return hidden;
    }

    private async Task RestoreUiBestEffortAsync(long operationId)
    {
        try
        {
            await this.RestoreUiOnFrameworkThreadAsync().ConfigureAwait(false);
            PluginServices.Log.Information("Capture operation {OperationId} restored game UI.", operationId);
        }
        catch (Exception ex)
        {
            PluginServices.Log.Warning(ex, "Capture operation {OperationId} failed to restore game UI.", operationId);
        }
    }

    private Task RestoreUiOnFrameworkThreadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (PluginServices.Framework.IsInFrameworkUpdateThread)
        {
            this.RestoreUi();
            return Task.CompletedTask;
        }

        if (PluginServices.Framework.IsFrameworkUnloading)
            throw new InvalidOperationException("Cannot marshal UI restore while the framework is unloading from a non-framework thread.");

        return PluginServices.Framework.RunOnFrameworkThread(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                this.RestoreUi();
            });
    }

    private void RestoreUi()
    {
        lock (this.uiTransactionLock)
        {
            if (!this.uiVisibilityController.TryRestoreGameUi(out var error))
                throw new InvalidOperationException(error ?? "Failed to restore game UI.");
        }
    }

    private void ThrowIfUnloadRequested(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (this.uiTransactionLock)
        {
            if (this.unloadRequested)
                throw new OperationCanceledException("Plugin unload requested.", cancellationToken);
        }
    }

    private sealed class OwnedRawCaptureFrames(RawImageFrame primaryFrame, RawImageFrame? rawPreEffectsFrame) : IDisposable
    {
        public RawImageFrame PrimaryFrame { get; } = primaryFrame;

        public RawImageFrame? RawPreEffectsFrame { get; } = rawPreEffectsFrame;

        public void Dispose()
        {
        }
    }
}
