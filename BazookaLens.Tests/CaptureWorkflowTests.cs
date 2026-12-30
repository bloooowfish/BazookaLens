using BazookaLens.Capture;

namespace BazookaLens.Tests;

public sealed class CaptureWorkflowTests
{
    [Fact]
    public async Task RestoresBeforeSavingAndKeepsTextureAliveUntilSaveFinishes()
    {
        var events = new List<string>();
        var frame = new Frame(() => events.Add("dispose"));
        var result = await CaptureWorkflow.RunAsync(
            () => { events.Add("copy"); return Task.FromResult(frame); },
            () => { events.Add("restore"); return Task.FromResult(new CaptureRecovery(true, [])); },
            (texture, recovery) =>
            {
                Assert.False(texture.Disposed);
                events.Add("save");
                return Task.FromResult(new CaptureResult("shot.png", recovery));
            });
        Assert.Equal(new[] { "copy", "restore", "save", "dispose" }, events);
        Assert.False(result.Recovery.HasWarnings);
    }

    [Fact]
    public async Task AcquisitionFailureStillRestoresAndNeverSaves()
    {
        var restored = false;
        var failure = new TimeoutException("focus not ready");
        var thrown = await Assert.ThrowsAsync<TimeoutException>(() => CaptureWorkflow.RunAsync<Frame, string>(
            () => throw failure,
            () => { restored = true; return Task.FromResult(new CaptureRecovery(true, [])); },
            (_, _) => throw new Exception("Should not encode")));
        Assert.Same(failure, thrown);
        Assert.True(restored);
    }

    [Fact]
    public async Task RestoreWarningDoesNotLoseSuccessfullyCapturedImage()
    {
        var result = await CaptureWorkflow.RunAsync(
            () => Task.FromResult(new Frame()),
            () => Task.FromResult(new CaptureRecovery(true, ["Original resolution recovery failed."])),
            (_, recovery) => Task.FromResult(new CaptureResult("shot.png", recovery)));
        Assert.True(result.Recovery.HasWarnings);
        Assert.Contains("Saved shot.png", result.Message);
        Assert.Contains("recovery failed", result.Message);
    }

    [Fact]
    public async Task EncodingFailureStillReleasesTheAcquiredTexture()
    {
        var frame = new Frame();
        await Assert.ThrowsAsync<IOException>(() => CaptureWorkflow.RunAsync<Frame, string>(
            () => Task.FromResult(frame),
            () => Task.FromResult(new CaptureRecovery(true, [])),
            (_, _) => throw new IOException("disk full")));
        Assert.True(frame.Disposed);
    }

    [Fact]
    public async Task UserCancellationDuringAcquireStillRunsRestoreAndSkipsSave()
    {
        var restored = false;
        var saved = false;
        using var userCancelCts = new CancellationTokenSource();
        await userCancelCts.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => CaptureWorkflow.RunAsync<Frame, string>(
            () =>
            {
                userCancelCts.Token.ThrowIfCancellationRequested();
                return Task.FromResult(new Frame());
            },
            () =>
            {
                restored = true;
                return Task.FromResult(new CaptureRecovery(true, []));
            },
            (_, _) =>
            {
                saved = true;
                return Task.FromResult("unused");
            }));

        Assert.True(restored);
        Assert.False(saved);
    }

    [Fact]
    public void ReShadeRestoreStabilizationOnlyStopsOnUnloadNotOnUserCancellation()
    {
        using var userCancelCts = new CancellationTokenSource();
        userCancelCts.Cancel();
        using var unloadCts = new CancellationTokenSource();

        // User canceled, but unload has NOT been requested: ReShade restore stabilization MUST run.
        Assert.True(CaptureCoordinator.ShouldWaitForReShadeRestoreStabilization(
            usedPostEffectsCapture: true,
            reShadeBridgeActive: true,
            unloadToken: unloadCts.Token,
            isFrameworkUnloading: false));

        // Unload requested: skip waiting for ReShade recovery.
        unloadCts.Cancel();
        Assert.False(CaptureCoordinator.ShouldWaitForReShadeRestoreStabilization(
            usedPostEffectsCapture: true,
            reShadeBridgeActive: true,
            unloadToken: unloadCts.Token,
            isFrameworkUnloading: false));

        // Framework unloading: skip waiting for ReShade recovery.
        Assert.False(CaptureCoordinator.ShouldWaitForReShadeRestoreStabilization(
            usedPostEffectsCapture: true,
            reShadeBridgeActive: true,
            unloadToken: CancellationToken.None,
            isFrameworkUnloading: true));

        // ReShade effects toggled off globally: skip waiting for finish_effects recovery.
        Assert.False(CaptureCoordinator.ShouldWaitForReShadeRestoreStabilization(
            usedPostEffectsCapture: true,
            reShadeBridgeActive: true,
            unloadToken: CancellationToken.None,
            isFrameworkUnloading: false,
            reShadeEffectsDisabled: true));
    }

    [Fact]
    public void CaptureResultMessageReflectsQueuedVsSavedState()
    {
        var recovery = new CaptureRecovery(false, []);
        var saved = new CaptureResult(@"C:\shots\one.png", recovery, QueuedForSave: false);
        var queued = new CaptureResult(@"C:\shots\two.png", recovery, QueuedForSave: true);

        Assert.StartsWith("Saved one.png.", saved.Message, StringComparison.Ordinal);
        Assert.StartsWith("Saving two.png...", queued.Message, StringComparison.Ordinal);
    }

    private sealed class Frame(Action? onDispose = null) : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() { this.Disposed = true; onDispose?.Invoke(); }
    }
}
