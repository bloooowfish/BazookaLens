using BazookaLens.UI;

namespace BazookaLens.Capture;

internal sealed class CaptureRequestService
{
    private readonly CaptureSettingsProvider settingsProvider;
    private readonly Func<CaptureOptions, CancellationToken, Task<CaptureResult>> captureAsync;
    private readonly OwnUiSuppressionController ownUiSuppressionController;
    private readonly CaptureUiState captureUiState;
    private readonly Action closeRegionEditorForCapture;
    private readonly CaptureProgressState? progressState;
    private readonly Func<IDisposable> enterFeedbackVisibilityScope;

    public CaptureRequestService(
        CaptureSettingsProvider settingsProvider,
        CaptureCoordinator captureCoordinator,
        OwnUiSuppressionController ownUiSuppressionController,
        CaptureUiState captureUiState,
        Action? closeRegionEditorForCapture = null,
        CaptureProgressState? progressState = null,
        Func<IDisposable>? enterFeedbackVisibilityScope = null)
        : this(
            settingsProvider,
            captureCoordinator.CaptureAsync,
            ownUiSuppressionController,
            captureUiState,
            closeRegionEditorForCapture,
            progressState,
            enterFeedbackVisibilityScope)
    {
    }

    internal CaptureRequestService(
        CaptureSettingsProvider settingsProvider,
        Func<CaptureOptions, CancellationToken, Task<CaptureResult>> captureAsync,
        OwnUiSuppressionController ownUiSuppressionController,
        CaptureUiState captureUiState,
        Action? closeRegionEditorForCapture = null,
        CaptureProgressState? progressState = null,
        Func<IDisposable>? enterFeedbackVisibilityScope = null)
    {
        this.settingsProvider = settingsProvider;
        this.captureAsync = captureAsync;
        this.ownUiSuppressionController = ownUiSuppressionController;
        this.captureUiState = captureUiState;
        this.closeRegionEditorForCapture = closeRegionEditorForCapture ?? (() => { });
        this.progressState = progressState;
        this.enterFeedbackVisibilityScope = enterFeedbackVisibilityScope ?? (() => NoOpDisposable.Instance);
    }

    public async Task<CaptureResult> CaptureFromConfiguredSettingsAsync(
        double? scaleOverride,
        bool requireInteractiveAvailability,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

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

        using (this.ownUiSuppressionController.Suppress())
        using (this.enterFeedbackVisibilityScope())
        {
            try
            {
                var result = await this.captureAsync(options, cancellationToken).ConfigureAwait(false);
                this.captureUiState.RecordSuccess(result);
                this.progressState?.ShowToast(
                    result.Recovery.HasWarnings ? CaptureToastKind.Warning : CaptureToastKind.Success,
                    result.Recovery.HasWarnings ? "Saved with recovery warning" : BuildSuccessToastTitle(result),
                    result.Message);
                return result;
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
