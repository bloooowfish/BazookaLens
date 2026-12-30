using BazookaLens.Capture;

namespace BazookaLens.Tests;

public sealed class CaptureSizeModeTests
{
    [Theory]
    [InlineData(1920, 1080, 3840, 2.00, 3840, false)]
    [InlineData(1920, 1080, 5120, 2.67, 5126, false)]
    [InlineData(1920, 1080, 7680, 4.00, 7680, false)]
    [InlineData(2560, 1440, 3840, 1.50, 3840, false)]
    [InlineData(2560, 1440, 5120, 2.00, 5120, false)]
    [InlineData(2560, 1440, 1280, 0.50, 1280, false)]
    [InlineData(3840, 2160, 7680, 2.00, 7680, false)]
    public void SolveFullModeComputesExactTwoDecimalScaleWithinSafeBounds(
        int viewportWidth,
        int viewportHeight,
        int targetLongEdge,
        double expectedScale,
        int expectedAchievedLongEdge,
        bool expectedCapped)
    {
        var result = TargetResolutionSolver.Solve(
            viewportWidth,
            viewportHeight,
            regionEnabled: false,
            configuredRegion: null,
            targetLongEdge);

        Assert.Equal(targetLongEdge, result.TargetLongEdge);
        Assert.Equal(Math.Max(viewportWidth, viewportHeight), result.SourceLongEdge);
        Assert.Equal(expectedScale, result.EffectiveScale, precision: 6);
        Assert.Equal(expectedAchievedLongEdge, result.AchievedLongEdge);
        Assert.Equal(expectedCapped, result.IsCapped);
        Assert.Null(result.CapNotice);
    }

    [Fact]
    public void SolveRegionModeUsesActiveRegionLongEdgeForPortraitAndLandscapeRegions()
    {
        // Portrait 4:5 region: 800x1000 inside 1920x1080 -> source long edge is 1000.
        var portrait = new CaptureRegion(560, 40, 800, 1000);
        var portraitResult = TargetResolutionSolver.Solve(
            viewportWidth: 1920,
            viewportHeight: 1080,
            regionEnabled: true,
            configuredRegion: portrait,
            targetLongEdge: 3840);

        Assert.Equal(1000, portraitResult.SourceLongEdge);
        Assert.Equal(3.84, portraitResult.RequestedScale, precision: 6);
        Assert.Equal(3.84, portraitResult.EffectiveScale, precision: 6);
        Assert.False(portraitResult.IsCapped);
        Assert.Null(portraitResult.CapNotice);
        Assert.Equal(3840, portraitResult.AchievedLongEdge);

        // Landscape region: 1200x600 inside 1920x1080 -> source long edge is 1200.
        var landscape = new CaptureRegion(360, 240, 1200, 600);
        var landscapeResult = TargetResolutionSolver.Solve(
            viewportWidth: 1920,
            viewportHeight: 1080,
            regionEnabled: true,
            configuredRegion: landscape,
            targetLongEdge: 3600);

        Assert.Equal(1200, landscapeResult.SourceLongEdge);
        Assert.Equal(3.00, landscapeResult.EffectiveScale, precision: 6);
        Assert.False(landscapeResult.IsCapped);
        Assert.Equal(3600, landscapeResult.AchievedLongEdge);
    }

    [Fact]
    public void SolveCapsAtGlobalMaxScaleWhenSmallRegionTargetsVeryLargeLongEdge()
    {
        var smallRegion = new CaptureRegion(460, 240, 1000, 600);
        var result = TargetResolutionSolver.Solve(
            viewportWidth: 1920,
            viewportHeight: 1080,
            regionEnabled: true,
            configuredRegion: smallRegion,
            targetLongEdge: 7680);

        Assert.Equal(7.68, result.RequestedScale, precision: 6);
        Assert.Equal(4.00, result.MaxSafeScale, precision: 6);
        Assert.Equal(4.00, result.EffectiveScale, precision: 6);
        Assert.True(result.IsCapped);
        Assert.Equal(4000, result.AchievedLongEdge);
        Assert.NotNull(result.CapNotice);
        Assert.Contains("7680px", result.CapNotice, StringComparison.Ordinal);
        Assert.Contains("4.00x", result.CapNotice, StringComparison.Ordinal);
    }

    [Fact]
    public void SolveCapsAtDevice8192LimitOn4KViewportWithClearNotice()
    {
        var region = new CaptureRegion(960, 330, 1920, 1500);
        var result = TargetResolutionSolver.Solve(
            viewportWidth: 3840,
            viewportHeight: 2160,
            regionEnabled: true,
            configuredRegion: region,
            targetLongEdge: 5120);

        Assert.Equal(1920, result.SourceLongEdge);
        Assert.Equal(2.67, result.RequestedScale, precision: 6);
        Assert.Equal(2.13, result.MaxSafeScale, precision: 6);
        Assert.Equal(2.13, result.EffectiveScale, precision: 6);
        Assert.True(result.IsCapped);
        Assert.NotNull(result.CapNotice);
        Assert.Contains("8192px", result.CapNotice, StringComparison.Ordinal);
        Assert.Contains("2.13x", result.CapNotice, StringComparison.Ordinal);
        Assert.Contains("3840x2160", result.CapNotice, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-500, 256)]
    [InlineData(0, 256)]
    [InlineData(255, 256)]
    [InlineData(256, 256)]
    [InlineData(3840, 3840)]
    [InlineData(8192, 8192)]
    [InlineData(16384, 8192)]
    public void ClampTargetLongEdgeBoundsTo256Through8192(int input, int expected)
    {
        Assert.Equal(expected, TargetResolutionSolver.ClampTargetLongEdge(input));
    }

    [Fact]
    public void SolveHandlesDegenerateViewportAndOutOfBoundsRegionSafely()
    {
        var result = TargetResolutionSolver.Solve(
            viewportWidth: 0,
            viewportHeight: -10,
            regionEnabled: true,
            configuredRegion: new CaptureRegion(-100, -100, 0, -5),
            targetLongEdge: 50000);

        Assert.Equal(8192, result.TargetLongEdge);
        Assert.True(result.EffectiveScale >= CaptureScalePolicy.MinScale);
        Assert.True(result.EffectiveScale <= CaptureScalePolicy.MaxScale);
        Assert.True(result.AchievedLongEdge >= 1);
    }
}
