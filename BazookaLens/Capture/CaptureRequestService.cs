using BazookaLens.UI;

namespace BazookaLens.Capture;

internal sealed class CaptureRequestService
{
    private readonly object cancelGate = new();
    private readonly CaptureSettingsProvider settingsProvider;
    private readonly Func<CaptureOptions, CancellationToken, CancellationToken, Task<CaptureResult>> captureAsync;
    private readonly OwnUiSuppressionController ownUiSuppressionController;
    private readonly CaptureUiState captureUiState;
    private readonly Action closeRegionEditorForCapture;
    private readonly CaptureProgressState? progressState;
    private readonly Func<IDisposable> enterFeedbackVisibilityScope;
    private readonly Func<bool>? isSaveQueueFull;
    private CancellationTokenSource? activeUserCancelCts;

    public CaptureRequestService(
        CaptureSettingsProvider settingsProvider,
        CaptureCoordinator captureCoordinator,
        OwnUiSuppressionController ownUiSuppressionController,
        CaptureUiState captureUiState,
        Action? closeRegionEditorForCapture = null,
        CaptureProgressState? progressState = null,
        Func<IDisposable>? enterFeedbackVisibilityScope = null,
        Func<bool>? isSaveQueueFull = null)
        : this(
            settingsProvider,
            (options, userCancelToken, unloadToken) => captureCoordinator.CaptureAsync(options, userCancelToken, unloadToken),
            ownUiSuppressionController,
            captureUiState,
            closeRegionEditorForCapture,
            progressState,
            enterFeedbackVisibilityScope,
            isSaveQueueFull)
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
        Func<bool>? isSaveQueueFull = null)
        : this(
            settingsProvider,
            async (options, userCancelToken, unloadToken) =>
            {
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(userCancelToken, unloadToken);
                return await captureAsync(options, linkedCts.Token).ConfigureAwait(false);
            },
            ownUiSuppressionController,
            captureUiState,
            closeRegionEditorForCapture,
            progressState,
            enterFeedbackVisibilityScope,
            isSaveQueueFull)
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
        Func<bool>? isSaveQueueFull = null)
    {
        this.settingsProvider = settingsProvider;
        this.captureAsync = captureAsync;
        this.ownUiSuppressionController = ownUiSuppressionController;
        this.captureUiState = captureUiState;
        this.closeRegionEditorForCapture = closeRegionEditorForCapture ?? (() => { });
        this.progressState = progressState;
        this.enterFeedbackVisibilityScope = enterFeedbackVisibilityScope ?? (() => NoOpDisposable.Instance);
        this.isSaveQueueFull = isSaveQueueFull;
    }

    public bool TryCancelCurrentCapture()
    {
        CancellationTokenSource? cts;
        lock (this.cancelGate)
            cts = this.activeUserCancelCts;

        if (cts is null)
            return false;

        try
        {
            if (cts.IsCancellationRequested)
                return false;

            cts.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    public async Task<CaptureResult> CaptureFromConfiguredSettingsAsync(
        double? scaleOverride,
        bool requireInteractiveAvailability,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (this.isSaveQueueFull?.Invoke() == true)
            throw new InvalidOperationException("Save queue is full. Wait for pending saves to finish.");

        if (requireInteractiveAvailability)
        {
            if (!this.captureUiState.CanTriggerInteractiveCapture)
                throw new InvalidOperationException("Capture is not available while Bazooka Lens is editing input.");
        }
        else if (!this.captureUiState.CanStartCapture)
        {
            throw new InvalidOperationException("A capture is already in progress.");
        }

        using var captureScope = this.captureUiState.BeginCapture();
        this.closeRegionEditorForCapture();
        var options = this.settingsProvider.CreateShootOptions(scaleOverride);

        using var userCancelCts = new CancellationTokenSource();
        lock (this.cancelGate)
            this.activeUserCancelCts = userCancelCts;

        try
        {
            using (this.ownUiSuppressionController.Suppress())
            using (this.enterFeedbackVisibilityScope())
            {
                try
                {
                    var result = await this.captureAsync(options, userCancelCts.Token, cancellationToken).ConfigureAwait(false);
                    if (!result.QueuedForSave)
                    {
                        this.captureUiState.RecordSuccess(result);
                        this.progressState?.ShowToast(
                            result.Recovery.HasWarnings ? CaptureToastKind.Warning : CaptureToastKind.Success,
                            result.Recovery.HasWarnings ? "Saved with recovery warning" : BuildSuccessToastTitle(result),
                            result.Message);
                    }

                    return result;
                }
                catch (OperationCanceledException ex) when (userCancelCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    var recovery = (ex as CaptureUserCanceledException)?.Recovery;
                    var detail = recovery?.Summary ?? "Display and UI restored.";
                    this.captureUiState.RecordCanceled($"Capture canceled. {detail}");
                    this.progressState?.ShowToast(
                        CaptureToastKind.Info,
                        "Capture canceled",
                        detail);
                    throw ex as CaptureUserCanceledException ?? new CaptureUserCanceledException(recovery);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    this.captureUiState.RecordFailure(ex.Message);
                    this.progressState?.ShowToast(
                        CaptureToastKind.Error,
                        "Capture failed",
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

    private static string BuildSuccessToastTitle(CaptureResult result)
        => result.OutputWidth > 0 && result.OutputHeight > 0
            ? $"Saved {result.OutputWidth}x{result.OutputHeight}"
            : "Screenshot saved";

    private sealed class NoOpDisposable : IDisposable
    {
        public static readonly NoOpDisposable Instance = new();

        public void Dispose()
        {
        }
    }
}
