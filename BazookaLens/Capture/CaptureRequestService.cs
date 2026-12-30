using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using BazookaLens.Localization;
using BazookaLens.UI;

namespace BazookaLens.Capture;

internal sealed class CaptureRequestService
{
    private readonly object cancelGate = new();
    private readonly CaptureSettingsProvider settingsProvider;
    private readonly Func<CaptureOptions, CaptureImageFormat?, CancellationToken, CancellationToken, Task<CaptureResult>> captureAsync;
    private readonly OwnUiSuppressionController ownUiSuppressionController;
    private readonly CaptureUiState captureUiState;
    private readonly Action closeRegionEditorForCapture;
    private readonly Action closeLoupeForCapture;
    private readonly CaptureProgressState? progressState;
    private readonly Func<IDisposable> enterFeedbackVisibilityScope;
    private readonly Func<bool>? isSaveQueueFull;
    private readonly CountdownController? countdownController;
    private readonly Func<int>? countdownSecondsProvider;
    private readonly Func<(int Width, int Height)>? viewportSizeProvider;
    private readonly Func<string?>? zoneNameProvider;
    private readonly Func<string?>? presetNameProvider;
    private readonly Func<bool>? embedMetadataProvider;
    private readonly CaptureHistoryService? historyService;
    private CancellationTokenSource? activeUserCancelCts;

    public CaptureRequestService(
        CaptureSettingsProvider settingsProvider,
        CaptureCoordinator captureCoordinator,
        OwnUiSuppressionController ownUiSuppressionController,
        CaptureUiState captureUiState,
        Action? closeRegionEditorForCapture = null,
        CaptureProgressState? progressState = null,
        Func<IDisposable>? enterFeedbackVisibilityScope = null,
        Func<bool>? isSaveQueueFull = null,
        Action? closeLoupeForCapture = null,
        CountdownController? countdownController = null,
        Func<int>? countdownSecondsProvider = null,
        Func<(int Width, int Height)>? viewportSizeProvider = null,
        Func<string?>? zoneNameProvider = null,
        Func<string?>? presetNameProvider = null,
        Func<bool>? embedMetadataProvider = null,
        CaptureHistoryService? historyService = null)
        : this(
            settingsProvider,
            (options, formatOverride, userCancelToken, unloadToken) =>
                captureCoordinator.CaptureAsync(options, userCancelToken, unloadToken, formatOverride),
            ownUiSuppressionController,
            captureUiState,
            closeRegionEditorForCapture,
            progressState,
            enterFeedbackVisibilityScope,
            isSaveQueueFull,
            closeLoupeForCapture,
            countdownController,
            countdownSecondsProvider,
            viewportSizeProvider,
            zoneNameProvider,
            presetNameProvider,
            embedMetadataProvider,
            historyService)
    {
    }

    internal CaptureRequestService(
        CaptureSettingsProvider settingsProvider,
        Func<CaptureOptions, CancellationToken, Task<CaptureResult>> captureAsync,
        OwnUiSuppressionController ownUiSuppressionController,
        CaptureUiState captureUiState,
        Action? closeRegionEditorForCapture = null,
        CaptureProgressState? progressState = null,
        Func<IDisposable>? enterFeedbackVisibilityScope = null,
        Func<bool>? isSaveQueueFull = null,
        Action? closeLoupeForCapture = null,
        CountdownController? countdownController = null,
        Func<int>? countdownSecondsProvider = null,
        Func<(int Width, int Height)>? viewportSizeProvider = null,
        Func<string?>? zoneNameProvider = null,
        Func<string?>? presetNameProvider = null,
        Func<bool>? embedMetadataProvider = null,
        CaptureHistoryService? historyService = null)
        : this(
            settingsProvider,
            async (options, _, userCancelToken, unloadToken) =>
            {
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(userCancelToken, unloadToken);
                return await captureAsync(options, linkedCts.Token).ConfigureAwait(false);
            },
            ownUiSuppressionController,
            captureUiState,
            closeRegionEditorForCapture,
            progressState,
            enterFeedbackVisibilityScope,
            isSaveQueueFull,
            closeLoupeForCapture,
            countdownController,
            countdownSecondsProvider,
            viewportSizeProvider,
            zoneNameProvider,
            presetNameProvider,
            embedMetadataProvider,
            historyService)
    {
    }

    internal CaptureRequestService(
        CaptureSettingsProvider settingsProvider,
        Func<CaptureOptions, CancellationToken, CancellationToken, Task<CaptureResult>> captureAsync,
        OwnUiSuppressionController ownUiSuppressionController,
        CaptureUiState captureUiState,
        Action? closeRegionEditorForCapture = null,
        CaptureProgressState? progressState = null,
        Func<IDisposable>? enterFeedbackVisibilityScope = null,
        Func<bool>? isSaveQueueFull = null,
        Action? closeLoupeForCapture = null,
        CountdownController? countdownController = null,
        Func<int>? countdownSecondsProvider = null,
        Func<(int Width, int Height)>? viewportSizeProvider = null,
        Func<string?>? zoneNameProvider = null,
        Func<string?>? presetNameProvider = null,
        Func<bool>? embedMetadataProvider = null,
        CaptureHistoryService? historyService = null)
        : this(
            settingsProvider,
            (options, _, userCancelToken, unloadToken) => captureAsync(options, userCancelToken, unloadToken),
            ownUiSuppressionController,
            captureUiState,
            closeRegionEditorForCapture,
            progressState,
            enterFeedbackVisibilityScope,
            isSaveQueueFull,
            closeLoupeForCapture,
            countdownController,
            countdownSecondsProvider,
            viewportSizeProvider,
            zoneNameProvider,
            presetNameProvider,
            embedMetadataProvider,
            historyService)
    {
    }

    internal CaptureRequestService(
        CaptureSettingsProvider settingsProvider,
        Func<CaptureOptions, CaptureImageFormat?, CancellationToken, CancellationToken, Task<CaptureResult>> captureAsync,
        OwnUiSuppressionController ownUiSuppressionController,
        CaptureUiState captureUiState,
        Action? closeRegionEditorForCapture = null,
        CaptureProgressState? progressState = null,
        Func<IDisposable>? enterFeedbackVisibilityScope = null,
        Func<bool>? isSaveQueueFull = null,
        Action? closeLoupeForCapture = null,
        CountdownController? countdownController = null,
        Func<int>? countdownSecondsProvider = null,
        Func<(int Width, int Height)>? viewportSizeProvider = null,
        Func<string?>? zoneNameProvider = null,
        Func<string?>? presetNameProvider = null,
        Func<bool>? embedMetadataProvider = null,
        CaptureHistoryService? historyService = null)
    {
        this.settingsProvider = settingsProvider;
        this.captureAsync = captureAsync;
        this.ownUiSuppressionController = ownUiSuppressionController;
        this.captureUiState = captureUiState;
        this.closeRegionEditorForCapture = closeRegionEditorForCapture ?? (() => { });
        this.closeLoupeForCapture = closeLoupeForCapture ?? (() => { });
        this.progressState = progressState;
        this.enterFeedbackVisibilityScope = enterFeedbackVisibilityScope ?? (() => NoOpDisposable.Instance);
        this.isSaveQueueFull = isSaveQueueFull;
        this.countdownController = countdownController;
        this.countdownSecondsProvider = countdownSecondsProvider;
        this.viewportSizeProvider = viewportSizeProvider;
        this.zoneNameProvider = zoneNameProvider;
        this.presetNameProvider = presetNameProvider;
        this.embedMetadataProvider = embedMetadataProvider;
        this.historyService = historyService;
    }

    public bool TryCancelCurrentCapture()
    {
        CancellationTokenSource? cts;
        lock (this.cancelGate)
            cts = this.activeUserCancelCts;

        var countdownWasActive = this.countdownController?.IsActive == true;
        if (countdownWasActive)
            this.countdownController!.Cancel();

        if (cts is null)
            return countdownWasActive;

        try
        {
            if (cts.IsCancellationRequested)
                return countdownWasActive;

            cts.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return countdownWasActive;
        }
    }

    public Task<CaptureResult> CaptureFromConfiguredSettingsAsync(
        double? scaleOverride,
        bool requireInteractiveAvailability,
        CancellationToken cancellationToken)
    {
        return this.CaptureInternalAsync(scaleOverride, profileOverride: null, requireInteractiveAvailability, cancellationToken);
    }

    public Task<CaptureResult> CaptureFromProfileAsync(
        string profileName,
        double? scaleOverride,
        bool requireInteractiveAvailability,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileName);

        var profile = this.settingsProvider.FindProfileByName(profileName);
        if (profile is null)
            throw new InvalidOperationException(Loc.Tf("capture.err.profile_not_found", profileName.TrimStart('@')));

        return this.CaptureInternalAsync(scaleOverride, profile, requireInteractiveAvailability, cancellationToken);
    }

    private async Task<CaptureResult> CaptureInternalAsync(
        double? scaleOverride,
        CaptureProfile? profileOverride,
        bool requireInteractiveAvailability,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (this.isSaveQueueFull?.Invoke() == true)
            throw new InvalidOperationException(Loc.T("main.tooltip.queue_full"));

        if (requireInteractiveAvailability)
        {
            if (!this.captureUiState.CanTriggerInteractiveCapture)
                throw new InvalidOperationException(Loc.T("capture.err.editing_input"));
        }
        else if (!this.captureUiState.CanStartCapture)
        {
            throw new InvalidOperationException(Loc.T("capture.err.already_in_progress"));
        }

        using var captureScope = this.captureUiState.BeginCapture();
        using var userCancelCts = new CancellationTokenSource();
        lock (this.cancelGate)
            this.activeUserCancelCts = userCancelCts;

        try
        {
            var countdownSeconds = this.countdownSecondsProvider?.Invoke() ?? 0;
            if (countdownSeconds > 0 && this.countdownController is not null)
            {
                var completedCountdown = await this.countdownController
                    .RunAsync(countdownSeconds, userCancelCts.Token, cancellationToken)
                    .ConfigureAwait(false);
                if (!completedCountdown)
                {
                    var msg = Loc.T("toast.countdown_canceled");
                    this.captureUiState.RecordCanceled(msg);
                    this.progressState?.ShowToast(
                        CaptureToastKind.Info,
                        Loc.T("toast.capture_canceled"),
                        msg);
                    throw new CaptureUserCanceledException(null);
                }
            }

            // Close Loupe synchronously BEFORE capture to release full-res VRAM, then close region editor.
            this.closeLoupeForCapture();
            this.closeRegionEditorForCapture();

            var options = this.BuildCaptureOptions(scaleOverride, profileOverride, out var formatOverride);

            using (this.ownUiSuppressionController.Suppress())
            using (this.enterFeedbackVisibilityScope())
            {
                try
                {
                    var result = await this.captureAsync(options, formatOverride, userCancelCts.Token, cancellationToken).ConfigureAwait(false);
                    if (!result.QueuedForSave)
                    {
                        this.captureUiState.RecordSuccess(result);
                        Guid? historyEntryId = null;
                        if (this.historyService is not null && !string.IsNullOrWhiteSpace(result.OutputPath))
                        {
                            var fileSize = TryGetFileSize(result.OutputPath);
                            var format = formatOverride ?? this.settingsProvider.ResolveImageFormat(profileOverride);
                            var entry = this.historyService.RecordCapture(
                                result.OutputPath,
                                result.OutputWidth,
                                result.OutputHeight,
                                format,
                                fileSize,
                                rawFilePath: null,
                                presetName: options.PresetName,
                                capturedAtUtc: DateTimeOffset.UtcNow,
                                thumbnail: null);
                            historyEntryId = entry.Id;
                        }

                        this.progressState?.ShowToast(
                            result.Recovery.HasWarnings ? CaptureToastKind.Warning : CaptureToastKind.Success,
                            result.Recovery.HasWarnings ? Loc.T("toast.saved_warning") : BuildSuccessToastTitle(result),
                            result.Message,
                            historyEntryId: historyEntryId);
                    }

                    return result;
                }
                catch (OperationCanceledException ex) when (userCancelCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    var recovery = (ex as CaptureUserCanceledException)?.Recovery;
                    var detail = recovery?.Summary ?? Loc.T("toast.display_ui_restored");
                    this.captureUiState.RecordCanceled(Loc.Tf("toast.capture_canceled_detail", detail));
                    this.progressState?.ShowToast(
                        CaptureToastKind.Info,
                        Loc.T("toast.capture_canceled"),
                        detail);
                    throw ex as CaptureUserCanceledException ?? new CaptureUserCanceledException(recovery);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    this.captureUiState.RecordFailure(ex.Message);
                    this.progressState?.ShowToast(
                        CaptureToastKind.Error,
                        Loc.T("toast.capture_failed"),
                        ex.Message,
                        TimeSpan.FromSeconds(5));
                    throw;
                }
            }
        }
        finally
        {
            lock (this.cancelGate)
            {
                if (ReferenceEquals(this.activeUserCancelCts, userCancelCts))
                    this.activeUserCancelCts = null;
            }
        }
    }

    private CaptureOptions BuildCaptureOptions(
        double? scaleOverride,
        CaptureProfile? profileOverride,
        out CaptureImageFormat? formatOverride)
    {
        formatOverride = profileOverride?.ImageFormat;
        var zoneName = this.zoneNameProvider?.Invoke();
        var presetName = this.presetNameProvider?.Invoke();

        CaptureOptions options;
        int sourceWidth = 0;
        int sourceHeight = 0;
        if (this.viewportSizeProvider is not null)
        {
            var (vw, vh) = this.viewportSizeProvider();
            sourceWidth = Math.Max(1, vw);
            sourceHeight = Math.Max(1, vh);
            options = this.settingsProvider.CreateShootOptions(
                sourceWidth,
                sourceHeight,
                scaleOverride,
                profileOverride,
                zoneName,
                presetName);
        }
        else if (profileOverride is not null)
        {
            options = this.settingsProvider.CreateShootOptions(
                1920,
                1080,
                scaleOverride,
                profileOverride,
                zoneName,
                presetName);
        }
        else
        {
            options = this.settingsProvider.CreateShootOptions(scaleOverride) with
            {
                ZoneName = zoneName,
                PresetName = presetName,
            };
        }

        if (this.embedMetadataProvider?.Invoke() == true)
        {
            var outputWidth = options.Region is { } r
                ? (int)Math.Round(r.Width * options.Scale, MidpointRounding.AwayFromZero)
                : (int)Math.Round(sourceWidth * options.Scale, MidpointRounding.AwayFromZero);
            var outputHeight = options.Region is { } r2
                ? (int)Math.Round(r2.Height * options.Scale, MidpointRounding.AwayFromZero)
                : (int)Math.Round(sourceHeight * options.Scale, MidpointRounding.AwayFromZero);

            options = options with
            {
                Metadata = new CaptureMetadataPayload(
                    Scale: options.Scale,
                    SourceWidth: sourceWidth,
                    SourceHeight: sourceHeight,
                    OutputWidth: outputWidth,
                    OutputHeight: outputHeight,
                    PresetName: presetName,
                    ZoneName: zoneName,
                    CaptureSource: "Pending",
                    CapturedAtUtc: DateTimeOffset.UtcNow),
            };
        }

        return options;
    }

    private static long TryGetFileSize(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0L;
        }
        catch
        {
            return 0L;
        }
    }

    private static string BuildSuccessToastTitle(CaptureResult result)
        => result.OutputWidth > 0 && result.OutputHeight > 0
            ? Loc.Tf("toast.saved_size", result.OutputWidth, result.OutputHeight)
            : Loc.T("toast.saved_generic");

    private sealed class NoOpDisposable : IDisposable
    {
        public static readonly NoOpDisposable Instance = new();

        public void Dispose()
        {
        }
    }
}
