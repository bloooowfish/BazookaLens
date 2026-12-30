using BazookaLens.Diagnostics;

namespace BazookaLens.Tests;

public sealed class ReShadeRecoveryRequestTests
{
    [Fact]
    public void RequiresNewOutputAtOriginalDimensionsEvenWithoutPresetEvents()
    {
        var request = new ReShadeRecoveryRequest(new(1920, 1080), 0);
        request.Observe(1, 3840, 2160, TimeSpan.Zero);
        Assert.False(request.Completion.Task.IsCompleted);
        request.Observe(1, 1920, 1080, TimeSpan.FromSeconds(1));
        request.Observe(1, 1920, 1080, TimeSpan.FromSeconds(1.1));
        Assert.False(request.Completion.Task.IsCompleted);
        request.Observe(1, 1920, 1080, TimeSpan.FromSeconds(1.3));
        Assert.True(request.Completion.Task.IsCompletedSuccessfully);
    }

    [Fact]
    public void ReloadResetsRecoveryConfirmation()
    {
        var request = new ReShadeRecoveryRequest(new(1920, 1080), 0);
        request.Observe(1, 1920, 1080, TimeSpan.Zero);
        request.Observe(1, 1920, 1080, TimeSpan.FromMilliseconds(100));
        request.Invalidate(1);
        request.Observe(1, 1920, 1080, TimeSpan.FromSeconds(1));
        Assert.False(request.Completion.Task.IsCompleted);
    }

    [Fact]
    public void UnrelatedRuntimeDoesNotSatisfyRecovery()
    {
        var request = new ReShadeRecoveryRequest(new(1920, 1080), 0);
        request.Observe(1, 1920, 1080, TimeSpan.Zero);
        request.Observe(2, 1920, 1080, TimeSpan.FromSeconds(1));
        request.Observe(2, 1920, 1080, TimeSpan.FromSeconds(2));
        Assert.False(request.Completion.Task.IsCompleted);
    }

    [Fact]
    public void ComputeTimeoutUsesDefaultWhenDurationMissingOrSmallAndClampsAtMax()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), ReShadeRecoveryRequest.DefaultTimeout);
        Assert.Equal(TimeSpan.FromSeconds(90), ReShadeRecoveryRequest.MaxTimeout);
        Assert.Equal(TimeSpan.FromSeconds(30), ReShadeRecoveryRequest.ComputeTimeout(null));
        Assert.Equal(TimeSpan.FromSeconds(30), ReShadeRecoveryRequest.ComputeTimeout(TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromSeconds(30), ReShadeRecoveryRequest.ComputeTimeout(TimeSpan.FromSeconds(-5)));
        Assert.Equal(TimeSpan.FromSeconds(30), ReShadeRecoveryRequest.ComputeTimeout(TimeSpan.FromSeconds(5)));
        Assert.Equal(TimeSpan.FromSeconds(44), ReShadeRecoveryRequest.ComputeTimeout(TimeSpan.FromSeconds(22)));
        Assert.Equal(TimeSpan.FromSeconds(90), ReShadeRecoveryRequest.ComputeTimeout(TimeSpan.FromSeconds(60)));
        Assert.Equal(TimeSpan.FromSeconds(90), ReShadeRecoveryRequest.ComputeTimeout(TimeSpan.MaxValue));
    }

    [Fact]
    public async Task WaitAsyncHonorsCustomTimeoutAndClearsPending()
    {
        var request = new ReShadeRecoveryRequest(new(1920, 1080), 0);
        var cleared = false;

        var recovered = await request.WaitAsync(() => cleared = true, TimeSpan.FromMilliseconds(25));

        Assert.False(recovered);
        Assert.True(cleared);
    }

    [Fact]
    public async Task CompleteEffectsDisabledResolvesRecoveryImmediately()
    {
        var request = new ReShadeRecoveryRequest(new(1920, 1080), 0);
        var cleared = false;

        request.CompleteEffectsDisabled();
        var recovered = await request.WaitAsync(() => cleared = true, TimeSpan.FromSeconds(5));

        Assert.True(recovered);
        Assert.True(cleared);
    }
}
