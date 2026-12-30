using BazookaLens.Capture;
using BazookaLens.Diagnostics;

namespace BazookaLens.Tests;

public sealed class CaptureScalePolicyTests
{
    [Theory]
    [InlineData(1.0, 1.0)]
    [InlineData(1.234, 1.23)]
    [InlineData(1.235, 1.24)]
    [InlineData(2.999, 3.0)]
    public void NormalizeRoundsToTwoDecimals(double input, double expected)
    {
        Assert.Equal(expected, CaptureScalePolicy.Normalize(input));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(4.01)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void ValidateRejectsInvalidScale(double scale)
    {
        Assert.False(CaptureScalePolicy.IsValid(scale, out _));
    }

    [Theory]
    [InlineData(0.01)]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(4)]
    public void ValidateAcceptsValidScale(double scale)
    {
        Assert.True(CaptureScalePolicy.IsValid(scale, out _));
    }

    [Theory]
    [InlineData(3840, 2160, 2.13, 8179u, 4601u)]
    [InlineData(3440, 1440, 2.38, 8187u, 3427u)]
    [InlineData(2560, 1440, 3.20, 8192u, 4608u)]
    [InlineData(1920, 1080, 4.00, 7680u, 4320u)]
    [InlineData(5120, 1440, 1.60, 8192u, 2304u)]
    [InlineData(1080, 3840, 2.13, 2300u, 8179u)]
    [InlineData(8192, 4320, 1.00, 8192u, 4320u)]
    public void ComputeMaxSafeScaleRespects8192DeviceLimit(
        int viewportWidth,
        int viewportHeight,
        double expectedMaxScale,
        uint expectedTargetWidth,
        uint expectedTargetHeight)
    {
        var maxScale = CaptureScalePolicy.ComputeMaxSafeScale(viewportWidth, viewportHeight);

        Assert.Equal(expectedMaxScale, maxScale, precision: 6);

        var safeTarget = ResizeProbeTarget.FromScale((uint)viewportWidth, (uint)viewportHeight, maxScale);
        Assert.Equal(expectedTargetWidth, safeTarget.Width);
        Assert.Equal(expectedTargetHeight, safeTarget.Height);
        Assert.True(safeTarget.Width <= ResizeProbeService.MaxDeviceRouteDimension);
        Assert.True(safeTarget.Height <= ResizeProbeService.MaxDeviceRouteDimension);

        if (maxScale < CaptureScalePolicy.MaxScale)
        {
            var nextStep = CaptureScalePolicy.Normalize(maxScale + 0.01);
            var overTarget = ResizeProbeTarget.FromScale((uint)viewportWidth, (uint)viewportHeight, nextStep);
            Assert.True(
                overTarget.Width > ResizeProbeService.MaxDeviceRouteDimension
                || overTarget.Height > ResizeProbeService.MaxDeviceRouteDimension);
        }
    }

    [Fact]
    public void ComputeMaxSafeScaleClampsExtremeViewportsAndPreservesExactHundredths()
    {
        Assert.Equal(CaptureScalePolicy.MaxScale, CaptureScalePolicy.ComputeMaxSafeScale(0, -100));
        Assert.Equal(CaptureScalePolicy.MinScale, CaptureScalePolicy.ComputeMaxSafeScale(1_000_000, 1_000_000));
        Assert.Equal(0.29, CaptureScalePolicy.ComputeMaxSafeScale(1000, 500, maxDimension: 290), precision: 6);
    }

    [Fact]
    public void ValidateMutableRouteTargetRejectsOver8192WithUserFriendlyGuidance()
    {
        ResizeProbeService.ValidateMutableRouteTarget(new ResizeProbeTarget(8192, 4608));
        ResizeProbeService.ValidateMutableRouteTarget(
            new ResizeProbeTarget(3840, 2160),
            new ResizeProbeTarget(8179, 4601));

        var genericEx = Assert.Throws<InvalidOperationException>(() =>
            ResizeProbeService.ValidateMutableRouteTarget(new ResizeProbeTarget(9600, 5400)));
        Assert.Contains("8192", genericEx.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("dry-run", genericEx.Message, StringComparison.OrdinalIgnoreCase);

        var sourceAwareEx = Assert.Throws<InvalidOperationException>(() =>
            ResizeProbeService.ValidateMutableRouteTarget(
                new ResizeProbeTarget(3840, 2160),
                new ResizeProbeTarget(9600, 5400)));
        Assert.Contains("8192", sourceAwareEx.Message, StringComparison.Ordinal);
        Assert.Contains("2.13x", sourceAwareEx.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("dry-run", sourceAwareEx.Message, StringComparison.OrdinalIgnoreCase);
    }
}
