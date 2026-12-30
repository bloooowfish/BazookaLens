namespace BazookaLens.Diagnostics;

internal sealed class ReShadeRecoveryRequest(ReShadePostEffectsCaptureTarget target, nint window)
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MaxTimeout = TimeSpan.FromSeconds(90);

    private readonly object gate = new();
    private TimeSpan? firstFrame;
    private nint runtime;
    private int frames;
    public ReShadePostEffectsCaptureTarget Target { get; } = target;
    public nint Window { get; } = window;
    public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public static TimeSpan ComputeTimeout(TimeSpan? upscaleReloadDuration)
    {
        if (upscaleReloadDuration is not { } d || d <= TimeSpan.Zero)
            return DefaultTimeout;
        if (d.Ticks >= MaxTimeout.Ticks / 2)
            return MaxTimeout;
        return TimeSpan.FromTicks(Math.Clamp(d.Ticks * 2, DefaultTimeout.Ticks, MaxTimeout.Ticks));
    }

    public async Task<bool> WaitAsync(Action clearPending, TimeSpan? timeout = null)
    {
        try { return await this.Completion.Task.WaitAsync(timeout ?? DefaultTimeout).ConfigureAwait(false); }
        catch (TimeoutException) { return false; }
        catch (OperationCanceledException) { return false; }
        finally { clearPending(); }
    }

    public void Invalidate(nint observedRuntime)
    {
        lock (this.gate)
        {
            if (this.runtime != 0 && this.runtime != observedRuntime)
                return;
            this.firstFrame = null;
            this.frames = 0;
            this.runtime = 0;
        }
    }

    public void Observe(nint observedRuntime, uint width, uint height, TimeSpan now)
    {
        lock (this.gate)
        {
            if (this.runtime != 0 && this.runtime != observedRuntime)
                return;
            if (!this.Target.Matches(width, height))
            {
                this.Invalidate(observedRuntime);
                return;
            }
            this.runtime = observedRuntime;
            this.firstFrame ??= now;
            if (++this.frames >= 3 && now - this.firstFrame.Value >= TimeSpan.FromMilliseconds(250))
                this.Completion.TrySetResult(true);
        }
    }

    public void CompleteEffectsDisabled()
    {
        this.Completion.TrySetResult(true);
    }
}

internal sealed class ReShadeUnavailableException(bool runtimeDetected) : InvalidOperationException(
    "ReShade addon exports are unavailable. Run /blens reshade-status for diagnostics.")
{
    public bool RuntimeDetected { get; } = runtimeDetected;
}

internal sealed class ReShadeEffectsDisabledException : InvalidOperationException;
