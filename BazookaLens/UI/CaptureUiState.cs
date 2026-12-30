namespace BazookaLens.UI;

internal sealed class CaptureUiState
{
    public Capture.CaptureResult? LastResult { get; set; }

    public string? LastError { get; private set; }

    public string? LastInfoMessage { get; private set; }

    public bool IsCapturing { get; private set; }

    public bool IsShortcutRecording { get; set; }

    public bool HasInvalidScaleDraft { get; set; }

    public bool IsTextInputActive { get; set; }

    public bool CanStartCapture => !this.IsCapturing;

    public bool CanTriggerButtonCapture => this.CanStartCapture
        && !this.IsShortcutRecording
        && !this.HasInvalidScaleDraft;

    public bool CanTriggerInteractiveCapture => this.CanStartCapture
        && !this.IsShortcutRecording
        && !this.HasInvalidScaleDraft
        && !this.IsTextInputActive;

    public IDisposable BeginCapture()
    {
        if (this.IsCapturing)
            throw new InvalidOperationException("A capture is already in progress.");

        this.IsCapturing = true;
        this.LastResult = null;
        this.LastError = null;
        this.LastInfoMessage = null;
        return new CaptureScope(this);
    }

    public void RecordSuccess(Capture.CaptureResult result)
    {
        this.LastResult = result;
        this.LastError = null;
        this.LastInfoMessage = null;
    }

    public void RecordFailure(string errorMessage)
    {
        this.LastResult = null;
        this.LastError = errorMessage;
        this.LastInfoMessage = null;
    }

    public void RecordCanceled(string message)
    {
        this.LastError = null;
        this.LastInfoMessage = message;
    }

    private sealed class CaptureScope : IDisposable
    {
        private readonly CaptureUiState owner;
        private bool disposed;

        public CaptureScope(CaptureUiState owner)
        {
            this.owner = owner;
        }

        public void Dispose()
        {
            if (this.disposed)
                return;

            this.owner.IsCapturing = false;
            this.disposed = true;
        }
    }
}
