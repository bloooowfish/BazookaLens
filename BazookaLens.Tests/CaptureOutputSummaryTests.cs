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

    [Theory]
    [InlineData(3840, 2160, 2.13, 2.13, 8179, 4601)]
    [InlineData(3440, 1440, 2.38, 2.38, 8187, 3427)]
    [InlineData(2560, 1440, 3.20, 3.20, 8192, 4608)]
    [InlineData(1920, 1080, 4.00, 4.00, 7680, 4320)]
    public void ComputeAllowsScalesUpToMaxSafeScaleWithoutBlockingError(
        int viewportWidth,
        int viewportHeight,
        double scale,
        double expectedMaxSafeScale,
        int expectedOutputWidth,
        int expectedOutputHeight)
    {
        var summary = CaptureOutputSummary.Compute(
            viewportWidth,
            viewportHeight,
            regionEnabled: false,
            configuredRegion: null,
            scale,
            CaptureImageFormat.Png);

        Assert.Equal(expectedMaxSafeScale, summary.MaxSafeScale, precision: 6);
        Assert.False(summary.ExceedsDeviceLimit);
        Assert.Null(summary.BlockingError);
        Assert.Equal(expectedOutputWidth, summary.OutputWidth);
        Assert.Equal(expectedOutputHeight, summary.OutputHeight);
    }

    [Fact]
    public void ComputeReportsBlockingErrorWhenFullModeExceedsDeviceLimit()
    {
        var summary = CaptureOutputSummary.Compute(
            viewportWidth: 3840,
            viewportHeight: 2160,
            regionEnabled: false,
            configuredRegion: null,
            scale: 2.5,
            format: CaptureImageFormat.Png);

        Assert.Equal(2.13, summary.MaxSafeScale, precision: 6);
        Assert.True(summary.ExceedsDeviceLimit);
        Assert.NotNull(summary.BlockingError);
        Assert.Contains("9600x5400", summary.BlockingError, StringComparison.Ordinal);
        Assert.Contains("8192", summary.BlockingError, StringComparison.Ordinal);
        Assert.Contains("2.13x", summary.BlockingError, StringComparison.Ordinal);
    }

    [Fact]
    public void ComputeReportsBlockingErrorInRegionModeWhenScaledViewportExceedsDeviceLimit()
    {
        var summary = CaptureOutputSummary.Compute(
            viewportWidth: 3840,
            viewportHeight: 2160,
            regionEnabled: true,
            configuredRegion: new CaptureRegion(100, 100, 500, 500),
            scale: 2.5,
            format: CaptureImageFormat.Png);

        Assert.Equal(1250, summary.OutputWidth);
        Assert.Equal(1250, summary.OutputHeight);
        Assert.Equal(2.13, summary.MaxSafeScale, precision: 6);
        Assert.True(summary.ExceedsDeviceLimit);
        Assert.NotNull(summary.BlockingError);
        Assert.Contains("9600x5400", summary.BlockingError, StringComparison.Ordinal);
        Assert.Contains("2.13x", summary.BlockingError, StringComparison.Ordinal);
    }

    [Fact]
    public void ComputeAllows1xCaptureWithoutDeviceResizeEvenOnUltraWideMultiMonitorViewport()
    {
        var nativeSummary = CaptureOutputSummary.Compute(
            viewportWidth: 11520,
            viewportHeight: 2160,
            regionEnabled: false,
            configuredRegion: null,
            scale: 1.0,
            format: CaptureImageFormat.Png);

        Assert.False(nativeSummary.ExceedsDeviceLimit);
        Assert.Null(nativeSummary.BlockingError);

        var scaledSummary = CaptureOutputSummary.Compute(
            viewportWidth: 11520,
            viewportHeight: 2160,
            regionEnabled: false,
            configuredRegion: null,
            scale: 1.5,
            format: CaptureImageFormat.Png);

        Assert.True(scaledSummary.ExceedsDeviceLimit);
        Assert.NotNull(scaledSummary.BlockingError);
    }

    [Fact]
    public void ComputeHandlesExtremeDownscaleEdgeRegionSafely()
    {
        var summary = CaptureOutputSummary.Compute(
            viewportWidth: 2560,
            viewportHeight: 1440,
            regionEnabled: true,
            configuredRegion: new CaptureRegion(2559, 1439, 1, 1),
            scale: 0.01,
            format: CaptureImageFormat.Png);

        Assert.Equal(1, summary.OutputWidth);
        Assert.Equal(1, summary.OutputHeight);
        Assert.False(summary.ExceedsDeviceLimit);
    }

    [Fact]
    public void ComputeSupportsJpegFormatWithoutBmpWarning()
    {
        var summary = CaptureOutputSummary.Compute(
            viewportWidth: 3840,
            viewportHeight: 2160,
            regionEnabled: false,
            configuredRegion: null,
            scale: 2.0,
            format: CaptureImageFormat.Jpeg);

        Assert.Equal(CaptureImageFormat.Jpeg, summary.ImageFormat);
        Assert.Equal(7680, summary.OutputWidth);
        Assert.Equal(4320, summary.OutputHeight);
        Assert.Null(summary.SizeWarning);

        var over8k = CaptureOutputSummary.Compute(
            viewportWidth: 3840,
            viewportHeight: 2160,
            regionEnabled: false,
            configuredRegion: null,
            scale: 2.5,
            format: CaptureImageFormat.Jpeg);

        Assert.NotNull(over8k.SizeWarning);
        Assert.Contains(">8K", over8k.SizeWarning, StringComparison.Ordinal);
    }

    [Fact]
    public void ComputeTargetLongEdgeModeSolvesScaleAndReportsCapNoticeWithoutBlockingDeviceLimit()
    {
        var uncapped = CaptureOutputSummary.Compute(
            viewportWidth: 1920,
            viewportHeight: 1080,
            regionEnabled: false,
            configuredRegion: null,
            sizeMode: CaptureSizeMode.TargetLongEdge,
            scale: 1.0,
            targetLongEdge: 3840,
            format: CaptureImageFormat.Png);

        Assert.Equal(CaptureSizeMode.TargetLongEdge, uncapped.SizeMode);
        Assert.Equal(3840, uncapped.TargetLongEdge);
        Assert.Equal(2.00, uncapped.Scale, precision: 6);
        Assert.Equal(3840, uncapped.OutputWidth);
        Assert.Equal(2160, uncapped.OutputHeight);
        Assert.False(uncapped.IsTargetCapped);
        Assert.Null(uncapped.TargetCapNotice);
        Assert.False(uncapped.ExceedsDeviceLimit);
        Assert.Null(uncapped.BlockingError);

        // Capped at 8192px device limit on 4K viewport with cropped region.
        var capped = CaptureOutputSummary.Compute(
            viewportWidth: 3840,
            viewportHeight: 2160,
            regionEnabled: true,
            configuredRegion: new CaptureRegion(960, 330, 1920, 1500),
            sizeMode: CaptureSizeMode.TargetLongEdge,
            scale: 1.0,
            targetLongEdge: 5120,
            format: CaptureImageFormat.Png);

        Assert.Equal(CaptureSizeMode.TargetLongEdge, capped.SizeMode);
        Assert.Equal(5120, capped.TargetLongEdge);
        Assert.Equal(2.13, capped.Scale, precision: 6);
        Assert.True(capped.IsTargetCapped);
        Assert.NotNull(capped.TargetCapNotice);
        Assert.Contains("8192px", capped.TargetCapNotice, StringComparison.Ordinal);
        Assert.False(capped.ExceedsDeviceLimit);
        Assert.Null(capped.BlockingError);
    }
}
