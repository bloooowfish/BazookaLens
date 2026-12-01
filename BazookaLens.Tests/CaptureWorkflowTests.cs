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

    private sealed class Frame(Action? onDispose = null) : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() { this.Disposed = true; onDispose?.Invoke(); }
    }
}
