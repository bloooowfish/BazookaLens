using BazookaLens.UI;

namespace BazookaLens.Tests;

public sealed class CountdownControllerTests
{
    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(2, 3)]
    [InlineData(3, 3)]
    [InlineData(4, 3)]
    [InlineData(5, 5)]
    [InlineData(7, 5)]
    [InlineData(8, 10)]
    [InlineData(10, 10)]
    [InlineData(60, 10)]
    public void SnapSecondsSnapsToAllowedPresets(int input, int expected)
    {
        Assert.Equal(expected, CountdownController.SnapSeconds(input));
    }

    [Fact]
    public async Task RunAsyncWithZeroOrNegativeSecondsReturnsTrueImmediatelyWithoutActivating()
    {
        var controller = new CountdownController();

        Assert.True(await controller.RunAsync(0, CancellationToken.None, CancellationToken.None));
        Assert.True(await controller.RunAsync(-3, CancellationToken.None, CancellationToken.None));
        Assert.False(controller.IsActive);
        Assert.Equal(0, controller.TotalSeconds);
        Assert.Equal(0.0, controller.RemainingSeconds);
        Assert.Equal(0f, controller.ProgressFraction);
    }

    [Fact]
    public async Task RunAsyncCompletesCountdownTracksProgressAndResetsState()
    {
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var ticks = new List<int>();
        var observedActive = false;
        var observedMidProgress = 0f;

        CountdownController? controller = null;
        controller = new CountdownController(
            clock: () => now,
            delayAsync: (delay, token) =>
            {
                token.ThrowIfCancellationRequested();
                observedActive |= controller!.IsActive;
                now = now.AddSeconds(0.5);
                if (Math.Abs((now - new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero)).TotalSeconds - 1.5) < 0.01)
                    observedMidProgress = controller.ProgressFraction;
                return Task.CompletedTask;
            },
            onSecondTick: sec => ticks.Add(sec));

        var completed = await controller.RunAsync(3, CancellationToken.None, CancellationToken.None);

        Assert.True(completed);
        Assert.True(observedActive);
        Assert.Equal(0.5f, observedMidProgress, precision: 2);
        Assert.Equal([3, 2, 1], ticks);
        Assert.False(controller.IsActive);
        Assert.Equal(0, controller.TotalSeconds);
        Assert.Equal(0.0, controller.RemainingSeconds);
        Assert.Equal(0f, controller.ProgressFraction);
    }

    [Fact]
    public async Task CancelStopsActiveCountdownAndReturnsFalseWithoutThrowing()
    {
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var enteredDelay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var controller = new CountdownController(
            clock: () => now,
            delayAsync: async (_, token) =>
            {
                enteredDelay.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            });

        var runTask = controller.RunAsync(5, CancellationToken.None, CancellationToken.None);
        await enteredDelay.Task;

        Assert.True(controller.IsActive);
        Assert.Equal(5, controller.TotalSeconds);
        Assert.Equal(5, controller.RemainingSecondsCeil);

        controller.Cancel();

        var completed = await runTask;
        Assert.False(completed);
        Assert.False(controller.IsActive);
    }

    [Fact]
    public async Task UserCancelTokenReturnsFalseAndUnloadTokenThrowsOperationCanceled()
    {
        using var userCts = new CancellationTokenSource();
        using var unloadCts = new CancellationTokenSource();
        var enteredDelay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var controller = new CountdownController(
            delayAsync: async (_, token) =>
            {
                enteredDelay.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            });

        var userTask = controller.RunAsync(5, userCts.Token, unloadCts.Token);
        await enteredDelay.Task;
        await userCts.CancelAsync();
        Assert.False(await userTask);
        Assert.False(controller.IsActive);

        // Pre-canceled user token returns false cleanly.
        Assert.False(await controller.RunAsync(3, userCts.Token, CancellationToken.None));

        // Unload token throws OperationCanceledException during countdown.
        var enteredUnloadDelay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var unloadController = new CountdownController(
            delayAsync: async (_, token) =>
            {
                enteredUnloadDelay.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            });

        var unloadTask = unloadController.RunAsync(5, CancellationToken.None, unloadCts.Token);
        await enteredUnloadDelay.Task;
        await unloadCts.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => unloadTask);
        Assert.False(unloadController.IsActive);

        // Pre-canceled unload token throws even when seconds == 0.
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            unloadController.RunAsync(0, CancellationToken.None, unloadCts.Token));
    }

    [Fact]
    public async Task ConcurrentRunAsyncThrowsWhileCountdownIsActive()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var controller = new CountdownController(
            delayAsync: async (_, token) =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            });

        var first = controller.RunAsync(5, CancellationToken.None, CancellationToken.None);
        await entered.Task;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            controller.RunAsync(3, CancellationToken.None, CancellationToken.None));

        controller.Cancel();
        Assert.False(await first);
    }
}
