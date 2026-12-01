namespace BazookaLens.Capture;

internal sealed record CaptureRecovery(bool DisplayRestoreAttempted, IReadOnlyList<string> Warnings)
{
    public bool HasWarnings => this.Warnings.Count != 0;
    public string Summary => this.HasWarnings ? string.Join(" ", this.Warnings) :
        this.DisplayRestoreAttempted ? "Original resolution and UI restored." : "UI restored.";
}

internal sealed record CaptureResult(
    string OutputPath,
    CaptureRecovery Recovery,
    string CaptureSource = "",
    int OutputWidth = 0,
    int OutputHeight = 0)
{
    public string Message => $"Saved {Path.GetFileName(this.OutputPath)}. {this.Recovery.Summary}";
}

// Texture acquisition and recovery must finish before encoding begins. The owned
// texture stays alive through recovery and is released even when saving fails.
internal static class CaptureWorkflow
{
    public static async Task<TResult> RunAsync<TFrame, TResult>(
        Func<Task<TFrame>> acquire, Func<Task<CaptureRecovery>> restore,
        Func<TFrame, CaptureRecovery, Task<TResult>> save) where TFrame : class, IDisposable
    {
        TFrame? frame = null;
        try
        {
            CaptureRecovery recovery;
            try { frame = await acquire().ConfigureAwait(false); }
            finally { recovery = await restore().ConfigureAwait(false); }
            return await save(frame, recovery).ConfigureAwait(false);
        }
        finally { frame?.Dispose(); }
    }
}
