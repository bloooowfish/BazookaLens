using System;
using System.Threading;
using System.Threading.Tasks;

namespace BazookaLens.UI;

internal sealed class CountdownController
{
    public static readonly int[] Presets = [0, 3, 5, 10];

    private const double PollStepMs = 40.0;

    private readonly object gate = new();
    private readonly Func<DateTimeOffset> clock;
    private readonly Func<TimeSpan, CancellationToken, Task> delayAsync;
    private readonly Action<int>? onSecondTick;

    private bool isActive;
    private int totalSeconds;
    private DateTimeOffset endUtc;
    private CancellationTokenSource? activeCancelCts;

    public CountdownController(
        Func<DateTimeOffset>? clock = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        Action<int>? onSecondTick = null)
    {
        this.clock = clock ?? (static () => DateTimeOffset.UtcNow);
        this.delayAsync = delayAsync ?? (static (delay, token) => Task.Delay(delay, token));
        this.onSecondTick = onSecondTick;
    }

    public bool IsActive
    {
        get
        {
            lock (this.gate)
                return this.isActive;
        }
    }

    public int TotalSeconds
    {
        get
        {
            lock (this.gate)
                return this.totalSeconds;
        }
    }

    public double RemainingSeconds
    {
        get
        {
            lock (this.gate)
            {
                if (!this.isActive || this.totalSeconds <= 0)
                    return 0.0;

                return Math.Clamp((this.endUtc - this.clock()).TotalSeconds, 0.0, this.totalSeconds);
            }
        }
    }

    public float ProgressFraction
    {
        get
        {
            lock (this.gate)
            {
                if (!this.isActive || this.totalSeconds <= 0)
                    return 0f;

                var remaining = Math.Clamp((this.endUtc - this.clock()).TotalSeconds, 0.0, this.totalSeconds);
                return Math.Clamp(1f - (float)(remaining / this.totalSeconds), 0f, 1f);
            }
        }
    }

    public int RemainingSecondsCeil
    {
        get
        {
            var remaining = this.RemainingSeconds;
            return remaining > 0.0 ? Math.Max(1, (int)Math.Ceiling(remaining)) : 0;
        }
    }

    public static int SnapSeconds(int seconds)
    {
        if (seconds <= 0)
            return 0;

        var best = Presets[0];
        var bestDistance = Math.Abs(seconds - best);
        for (var i = 1; i < Presets.Length; i++)
        {
            var candidate = Presets[i];
            var distance = Math.Abs(seconds - candidate);
            if (distance < bestDistance)
            {
                best = candidate;
                bestDistance = distance;
            }
        }

        return best;
    }

    public async Task<bool> RunAsync(int seconds, CancellationToken userCancelToken, CancellationToken unloadToken)
    {
        unloadToken.ThrowIfCancellationRequested();

        if (userCancelToken.IsCancellationRequested)
            return false;

        if (seconds <= 0)
            return true;

        using var manualCancelCts = new CancellationTokenSource();
        DateTimeOffset targetEndUtc;

        lock (this.gate)
        {
            if (this.isActive)
                throw new InvalidOperationException("A self-timer countdown is already active.");

            var nowUtc = this.clock();
            targetEndUtc = nowUtc + TimeSpan.FromSeconds(seconds);
            this.isActive = true;
            this.totalSeconds = seconds;
            this.endUtc = targetEndUtc;
            this.activeCancelCts = manualCancelCts;
        }

        try
        {
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                userCancelToken,
                unloadToken,
                manualCancelCts.Token);

            var lastNotifiedSecond = seconds;
            this.onSecondTick?.Invoke(lastNotifiedSecond);

            while (true)
            {
                unloadToken.ThrowIfCancellationRequested();

                if (userCancelToken.IsCancellationRequested || manualCancelCts.IsCancellationRequested)
                    return false;

                var remainingSeconds = (targetEndUtc - this.clock()).TotalSeconds;
                if (remainingSeconds <= 0.0)
                    return true;

                var currentCeil = Math.Max(1, (int)Math.Ceiling(remainingSeconds));
                if (currentCeil < lastNotifiedSecond)
                {
                    lastNotifiedSecond = currentCeil;
                    this.onSecondTick?.Invoke(currentCeil);
                }

                var stepMs = Math.Min(PollStepMs, Math.Max(1.0, remainingSeconds * 1000.0));
                try
                {
                    await this.delayAsync(TimeSpan.FromMilliseconds(stepMs), linkedCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    if (unloadToken.IsCancellationRequested)
                        throw new OperationCanceledException(unloadToken);

                    return false;
                }
            }
        }
        finally
        {
            lock (this.gate)
            {
                this.isActive = false;
                this.totalSeconds = 0;
                this.endUtc = default;
                if (ReferenceEquals(this.activeCancelCts, manualCancelCts))
                    this.activeCancelCts = null;
            }
        }
    }

    public void Cancel()
    {
        CancellationTokenSource? cts;
        lock (this.gate)
            cts = this.activeCancelCts;

        if (cts is null)
            return;

        try
        {
            if (!cts.IsCancellationRequested)
                cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
