using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

using BazookaLens.Diagnostics;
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
        Func<bool>? autoCopyFileProvider = null)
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
    }

    public Task<CaptureResult> CaptureAsync(CaptureOptions options, CancellationToken cancellationToken = default)
    {
        return this.CaptureAsync(options, CancellationToken.None, cancellationToken);
    }

    public async Task<CaptureResult> CaptureAsync(
        CaptureOptions options,
        CancellationToken userCancelToken,
        CancellationToken unloadToken)
    {
        if (this.saveQueue is { IsFull: true })
            throw new InvalidOperationException("Save queue is full. Wait for pending saves to finish.");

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
            // Freeze format and destination, and validate the destination before resizing.
            var preparedSave = this.viewportCaptureService.PrepareSave(captureOptions);
            this.TryAutoStartReShadeEventBridge(operationId, options);
            if (scaled)
            {
                try
                {
                    return await this.resizeProbeService.RunExclusiveAsync(
                        () => this.CaptureAndRestoreAsync(operationId, options, captureOptions, preparedSave, true, userCancelToken, unloadToken),
                        gateCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException ex) when (ex is not CaptureUserCanceledException && userCancelToken.IsCancellationRequested && !unloadToken.IsCancellationRequested)
                {
                    throw new CaptureUserCanceledException();
                }
            }

            return await this.CaptureAndRestoreAsync(operationId, options, captureOptions, preparedSave, false, userCancelToken, unloadToken).ConfigureAwait(false);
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
        PreparedCaptureSave preparedSave,
        bool scaled,
        CancellationToken userCancelToken,
        CancellationToken unloadToken)
    {
        ResizeProbeTarget? source = null;
        ResizeProbeTarget? resolvedTarget = null;
        var resized = false;
        var uiHideAttempted = false;
        var usedPostEffects = false;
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
                            {
                                captureOptions = boundedCaptureOptions;
                                preparedSave = this.viewportCaptureService.PrepareSave(captureOptions);
                            }
                        }
                    }

                    ValidateCaptureRegionAgainstTarget(captureOptions, target);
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
                            this.progressState?.SetStage(CaptureProgressStage.ResizingTarget, $"Resizing to {target.Width}x{target.Height}...");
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
                            if (willTryPostEffects)
                            {
                                this.progressState?.SetPresetName(this.reShadeEventBridge.LastPresetPath);
                                this.progressState?.SetStage(CaptureProgressStage.WaitingForReShadeReload, "Waiting for ReShade...");
                            }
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
                            this.progressState?.SetStage(CaptureProgressStage.WaitingForReShadeReload, "Waiting for ReShade...");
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
                                        this.progressState.SetStage(CaptureProgressStage.CapturingCleanFrame, "Capturing clean frame...");
                                },
                                onPresetPathChanged: p => this.progressState?.SetPresetName(p),
                                waitPolicy: originalOptions.WaitPolicy);
                            try
                            {
                                usedPostEffects = true;
                                var texture = await this.reShadeEventBridge.WaitForPostEffectsCaptureAsync(request,
                                    ReShadePostEffectsCapturePolicy.CaptureTimeout, acquireToken).ConfigureAwait(false);
                                captureSource = ReShadeFinishEffectsSource;
                                shutterFired = true;
                                this.NotifyShutterCaptured();
                                return new OwnedTextureFrame(texture);
                            }
                            catch (ReShadeEffectsDisabledException)
                            {
                                usedPostEffects = false;
                                PluginServices.Log.Information("Capture operation {OperationId} uses viewport because ReShade effects are disabled globally.", operationId);
                            }
                            finally { this.reShadeEventBridge.CancelPostEffectsCapture(request); }
                        }
                        if (originalOptions.ExtraWaitFrames > 0)
                            await PluginServices.Framework.DelayTicks(originalOptions.ExtraWaitFrames, acquireToken).ConfigureAwait(false);
                        if (this.isProgressHudEnabled?.Invoke() == true)
                        {
                            this.progressState?.SetHideHudForCleanCapture(true);
                            this.progressState?.SetStage(CaptureProgressStage.CapturingCleanFrame, "Capturing clean frame...");
                            await PluginServices.Framework.DelayTicks(Math.Max(2, CaptureUiHideTimingPolicy.GameUiHidePresentationDelayTicks), acquireToken).ConfigureAwait(false);
                        }
                        var viewportTexture = await this.viewportCaptureService.CaptureTextureAsync(captureOptions, acquireToken).ConfigureAwait(false);
                        shutterFired = true;
                        this.NotifyShutterCaptured();
                        return new OwnedTextureFrame(viewportTexture);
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
                            this.progressState?.SetStage(CaptureProgressStage.RestoringResolution, $"Restoring {source.Width}x{source.Height}...");
                            await PluginServices.Framework.RunOnFrameworkThread(() => ResizeProbeService.ApplyDeviceTarget(source)).ConfigureAwait(false);
                            var restored = await ResizeProbeService.WaitForPresentationTargetAsync(source, CancellationToken.None).ConfigureAwait(false);
                            var waitForReShadeRecovery = usedPostEffects ||
                                ReShadePostEffectsCapturePolicy.ShouldTryPostEffectsCaptureWithoutResize(originalOptions.Timing, this.reShadeEventBridge.IsActive);
                            if (!restored.Reached)
                                warnings.Add("Original resolution could not be restored. Use /blens restore-display.");
                            else if (ShouldWaitForReShadeRestoreStabilization(waitForReShadeRecovery, this.reShadeEventBridge.IsActive, unloadToken))
                            {
                                try
                                {
                                    this.progressState?.SetStage(CaptureProgressStage.WaitingForReShadeRecovery, "Restoring ReShade...");
                                    var recoveryTimeout = ReShadeRecoveryRequest.ComputeTimeout(upscaleReloadDuration);
                                    if (!await this.reShadeEventBridge.WaitForRestoredOutputAsync(
                                            new ReShadePostEffectsCaptureTarget(source.Width, source.Height),
                                            window,
                                            recoveryTimeout,
                                            p => this.progressState?.SetPresetName(p)).ConfigureAwait(false))
                                        warnings.Add("Original resolution restored, but ReShade recovery could not be confirmed.");
                                }
                                catch (Exception ex)
                                {
                                    PluginServices.Log.Warning(ex, "Capture operation {OperationId} ReShade recovery check failed.", operationId);
                                    warnings.Add("Original resolution restored, but ReShade recovery could not be confirmed.");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            PluginServices.Log.Warning(ex, "Capture operation {OperationId} display restore failed.", operationId);
                            warnings.Add("Original resolution recovery failed. Use /blens restore-display.");
                        }
                    }
                    if (uiHideAttempted)
                    {
                        try { await this.RestoreUiOnFrameworkThreadAsync().ConfigureAwait(false); }
                        catch (Exception ex)
                        {
                            PluginServices.Log.Warning(ex, "Capture operation {OperationId} UI restore failed.", operationId);
                            warnings.Add("Game UI recovery failed. Use /blens restore-ui.");
                        }
                    }
                    var recovery = new CaptureRecovery(resized, warnings.ToArray());
                    completedRecovery = recovery;
                    PluginServices.Log.Information("Capture operation {OperationId} recovery: {Recovery}", operationId, recovery.Summary);
                    if (recovery.HasWarnings)
                        PluginServices.ChatGui.PrintError($"Bazooka Lens recovery: {recovery.Summary}");
                    return recovery;
                },
                async (frame, recovery) =>
                {
                    // Once shutterFired is true, user cancellation is ignored; only plugin unload cancels saving.
                    this.progressState?.SetStage(CaptureProgressStage.SavingImage, "Reading frame...");
                    var rawFrame = await this.viewportCaptureService.ReadbackRawFrameAsync(frame.RequireTexture(), unloadToken).ConfigureAwait(false);
                    // Release the D3D11 texture immediately once CPU readback completes (idempotent with CaptureWorkflow finally).
                    frame.Dispose();

                    var outputWidth = captureOptions.Region?.Width ?? (resolvedTarget is not null ? (int)resolvedTarget.Width : rawFrame.Width);
                    var outputHeight = captureOptions.Region?.Height ?? (resolvedTarget is not null ? (int)resolvedTarget.Height : rawFrame.Height);
                    var jpegQuality = Math.Clamp(
                        this.jpegQualityProvider?.Invoke() ?? Configuration.DefaultJpegQuality,
                        Configuration.MinJpegQuality,
                        Configuration.MaxJpegQuality);
                    var autoCopyFile = this.autoCopyFileProvider?.Invoke() ?? false;

                    if (this.saveQueue is not null)
                    {
                        var job = new CaptureSaveJob(
                            rawFrame,
                            preparedSave,
                            recovery,
                            captureSource,
                            outputWidth,
                            outputHeight,
                            jpegQuality,
                            autoCopyFile);
                        if (this.saveQueue.TryEnqueue(job, out _))
                        {
                            PluginServices.Log.Information(
                                "Capture operation {OperationId} queued raw frame for background save: OutputPath={OutputPath}, Pending={PendingCount}",
                                operationId,
                                preparedSave.OutputPath,
                                this.saveQueue.PendingCount);
                            return new CaptureResult(preparedSave.OutputPath, recovery, captureSource, outputWidth, outputHeight, QueuedForSave: true);
                        }

                        PluginServices.Log.Warning(
                            "Capture operation {OperationId} background save queue could not accept job; falling back to synchronous save.",
                            operationId);
                    }

                    this.progressState?.SetStage(CaptureProgressStage.SavingImage, "Saving image...");
                    var output = await this.viewportCaptureService.SaveRawFrameAsync(rawFrame, preparedSave, jpegQuality, unloadToken).ConfigureAwait(false);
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
        CancellationToken unloadToken)
    {
        return ShouldWaitForReShadeRestoreStabilization(
            usedPostEffectsCapture,
            reShadeBridgeActive,
            unloadToken,
            PluginServices.Framework.IsFrameworkUnloading);
    }

    internal static bool ShouldWaitForReShadeRestoreStabilization(
        bool usedPostEffectsCapture,
        bool reShadeBridgeActive,
        CancellationToken unloadToken,
        bool isFrameworkUnloading)
    {
        return usedPostEffectsCapture &&
            reShadeBridgeActive &&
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

    private sealed class OwnedTextureFrame(Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap texture) : IDisposable
    {
        private Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap? texture = texture;

        public Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap RequireTexture()
            => this.texture ?? throw new ObjectDisposedException(nameof(OwnedTextureFrame));

        public void Dispose()
        {
            Interlocked.Exchange(ref this.texture, null)?.Dispose();
        }
    }
}
