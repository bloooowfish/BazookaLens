using BazookaLens.Capture;

namespace BazookaLens.Tests;

public sealed class CaptureOutputSummaryTests
{
    [Fact]
    public void ComputeFullFrameScalingCalculatesDimensionsBytesAndAspectRatio()
    {
        var summary = CaptureOutputSummary.Compute(
            viewportWidth: 1920,
            viewportHeight: 1080,
            regionEnabled: false,
            configuredRegion: null,
            scale: 2.0,
            format: CaptureImageFormat.Png);

        Assert.Equal(1920, summary.ViewportWidth);
        Assert.Equal(1080, summary.ViewportHeight);
        Assert.False(summary.RegionEnabled);
        Assert.Equal(new CaptureRegion(0, 0, 1920, 1080), summary.EffectiveSourceRegion);
        Assert.False(summary.IsRegionOutOfBounds);
        Assert.Equal(2.0, summary.Scale);
        Assert.Equal(3840, summary.OutputWidth);
        Assert.Equal(2160, summary.OutputHeight);
        Assert.Equal(3840L * 2160L * 4L, summary.EstimatedBmpBytes);
        Assert.Equal("16:9", summary.AspectRatioText);
        Assert.Null(summary.SizeWarning);
    }

    [Fact]
    public void ComputeRegionScalingUsesRegionDimensions()
    {
        var region = new CaptureRegion(100, 60, 960, 960);

        var summary = CaptureOutputSummary.Compute(
            viewportWidth: 1920,
            viewportHeight: 1080,
            regionEnabled: true,
            configuredRegion: region,
            scale: 2.0,
            format: CaptureImageFormat.Png);

        Assert.True(summary.RegionEnabled);
        Assert.Equal(region, summary.EffectiveSourceRegion);
        Assert.False(summary.IsRegionOutOfBounds);
        Assert.Equal(1920, summary.OutputWidth);
        Assert.Equal(1920, summary.OutputHeight);
        Assert.Equal("1:1", summary.AspectRatioText);
        Assert.Null(summary.SizeWarning);
    }

    [Fact]
    public void ComputeDetectsOutOfBoundsRegionAndClampsEffectiveSourceRegion()
    {
        var outOfBoundsRegion = new CaptureRegion(1500, 800, 800, 600);

        var summary = CaptureOutputSummary.Compute(
            viewportWidth: 1920,
            viewportHeight: 1080,
            regionEnabled: true,
            configuredRegion: outOfBoundsRegion,
            scale: 1.5,
            format: CaptureImageFormat.Png);

        Assert.True(summary.IsRegionOutOfBounds);
        Assert.Equal(new CaptureRegion(1120, 480, 800, 600), summary.EffectiveSourceRegion);
        Assert.Equal(1200, summary.OutputWidth);
        Assert.Equal(900, summary.OutputHeight);
        Assert.Equal("4:3", summary.AspectRatioText);
    }

    [Fact]
    public void ComputeEmitsLargeBmpWarningForBmpAbove100Mb()
    {
        var summary = CaptureOutputSummary.Compute(
            viewportWidth: 3840,
            viewportHeight: 2160,
            regionEnabled: false,
            configuredRegion: null,
            scale: 2.0,
            format: CaptureImageFormat.Bmp);

        Assert.Equal(7680, summary.OutputWidth);
        Assert.Equal(4320, summary.OutputHeight);
        Assert.NotNull(summary.SizeWarning);
        Assert.Contains("BMP", summary.SizeWarning, StringComparison.Ordinal);
    }

    [Fact]
    public void ComputeEmitsOver8KWarningForVeryHighResolutionPng()
    {
        var summary = CaptureOutputSummary.Compute(
            viewportWidth: 3840,
            viewportHeight: 2160,
            regionEnabled: false,
            configuredRegion: null,
            scale: 2.5,
            format: CaptureImageFormat.Png);

        Assert.Equal(9600, summary.OutputWidth);
        Assert.Equal(5400, summary.OutputHeight);
        Assert.NotNull(summary.SizeWarning);
        Assert.Contains(">8K", summary.SizeWarning, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1920, 1080, "16:9")]
    [InlineData(1080, 1920, "9:16")]
    [InlineData(1600, 1200, "4:3")]
    [InlineData(1200, 1600, "3:4")]
    [InlineData(1500, 1000, "3:2")]
    [InlineData(1000, 1500, "2:3")]
    [InlineData(1000, 1000, "1:1")]
    [InlineData(1080, 1350, "4:5")]
    [InlineData(1350, 1080, "5:4")]
    [InlineData(2520, 1080, "21:9")]
    [InlineData(1080, 2520, "9:21")]
    [InlineData(1920, 1200, "16:10")]
    [InlineData(1200, 1920, "10:16")]
    [InlineData(1000, 500, "2:1")]
    [InlineData(500, 1000, "1:2")]
    [InlineData(700, 500, "7:5")]
    [InlineData(1370, 500, "2.74:1")]
    public void ComputeFormatsAspectRatioCorrectly(int width, int height, string expectedRatio)
    {
        var summary = CaptureOutputSummary.Compute(
            viewportWidth: width,
            viewportHeight: height,
            regionEnabled: false,
            configuredRegion: null,
            scale: 1.0,
            format: CaptureImageFormat.Png);

        Assert.Equal(expectedRatio, summary.AspectRatioText);
    }

    [Fact]
    public void ComputeHandlesInvalidViewportAndScaleSafely()
    {
        var summary = CaptureOutputSummary.Compute(
            viewportWidth: 0,
            viewportHeight: -100,
            regionEnabled: true,
            configuredRegion: new CaptureRegion(-10, -10, 0, -5),
            scale: double.NaN,
            format: CaptureImageFormat.Png);

        Assert.Equal(1, summary.ViewportWidth);
        Assert.Equal(1, summary.ViewportHeight);
        Assert.True(summary.IsRegionOutOfBounds);
        Assert.True(summary.OutputWidth >= 1);
        Assert.True(summary.OutputHeight >= 1);
        Assert.True(summary.Scale > 0);
    }
}
