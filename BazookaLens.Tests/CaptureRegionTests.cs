using BazookaLens.Capture;
using BazookaLens.Diagnostics;

namespace BazookaLens.Tests;

public sealed class CaptureRegionTests
{
    [Fact]
    public void FullCreatesViewportSizedRegion()
    {
        var region = CaptureRegion.Full(1920, 1080);

        Assert.Equal(0, region.X);
        Assert.Equal(0, region.Y);
        Assert.Equal(1920, region.Width);
        Assert.Equal(1080, region.Height);
    }

    [Fact]
    public void ToUvConvertsPixelsToNormalizedCoordinates()
    {
        var region = new CaptureRegion(100, 50, 400, 200);

        var (uv0, uv1) = region.ToUv(1000, 500);

        Assert.Equal(0.1f, uv0.X, 4);
        Assert.Equal(0.1f, uv0.Y, 4);
        Assert.Equal(0.5f, uv1.X, 4);
        Assert.Equal(0.5f, uv1.Y, 4);
    }

    [Fact]
    public void ScaleMultipliesCoordinatesAndDimensions()
    {
        var region = new CaptureRegion(10, 20, 300, 400);

        var scaled = region.Scale(1.5);

        Assert.Equal(new CaptureRegion(15, 30, 450, 600), scaled);
    }

    [Fact]
    public void ScaleRoundsToNearestPixel()
    {
        var region = new CaptureRegion(1, 3, 5, 7);

        var scaled = region.Scale(1.5);

        Assert.Equal(new CaptureRegion(2, 5, 7, 10), scaled);
    }

    [Theory]
    [InlineData(2560, 1440, 1.5)]
    [InlineData(2560, 1440, 2.5)]
    [InlineData(1920, 1080, 1.5)]
    [InlineData(1920, 1080, 2.5)]
    [InlineData(3840, 2160, 2.13)]
    public void ScaleRightAndBottomEdgeRegionsAlwaysStayInsideScaledTarget(
        int viewportWidth,
        int viewportHeight,
        double scale)
    {
        var target = ResizeProbeTarget.FromScale((uint)viewportWidth, (uint)viewportHeight, scale);
        var targetWidth = (int)target.Width;
        var targetHeight = (int)target.Height;

        for (var x = 1; x <= viewportWidth - 16; x++)
        {
            var rightEdgeRegion = new CaptureRegion(x, 0, viewportWidth - x, viewportHeight);
            var scaled = rightEdgeRegion.Scale(scale);

            Assert.True(scaled.X + scaled.Width <= targetWidth);
            Assert.True(scaled.Y + scaled.Height <= targetHeight);
            _ = scaled.ToUv(targetWidth, targetHeight);
        }

        for (var y = 1; y <= viewportHeight - 16; y++)
        {
            var bottomEdgeRegion = new CaptureRegion(0, y, viewportWidth, viewportHeight - y);
            var scaled = bottomEdgeRegion.Scale(scale);

            Assert.True(scaled.X + scaled.Width <= targetWidth);
            Assert.True(scaled.Y + scaled.Height <= targetHeight);
            _ = scaled.ToUv(targetWidth, targetHeight);
        }
    }

    [Fact]
    public void ScaleWithinGuardsExtremeDownscaleEdgeCase()
    {
        var region = new CaptureRegion(2559, 1439, 1, 1);
        var target = ResizeProbeTarget.FromScale(2560, 1440, 0.01);

        var scaled = region.ScaleWithin(0.01, (int)target.Width, (int)target.Height);

        Assert.Equal(new CaptureRegion(25, 13, 1, 1), scaled);
        _ = scaled.ToUv((int)target.Width, (int)target.Height);
    }

    [Theory]
    [InlineData(0, 100, 100)]
    [InlineData(-1, 100, 100)]
    [InlineData(1.5, 0, 100)]
    [InlineData(1.5, 100, 0)]
    [InlineData(1.5, -10, 100)]
    [InlineData(1.5, 100, -10)]
    public void ScaleWithinRejectsInvalidArguments(double scale, int targetWidth, int targetHeight)
    {
        var region = new CaptureRegion(0, 0, 10, 10);

        Assert.Throws<ArgumentOutOfRangeException>(() => region.ScaleWithin(scale, targetWidth, targetHeight));
    }

    [Theory]
    [InlineData(-1, 0, 10, 10)]
    [InlineData(0, -1, 10, 10)]
    [InlineData(0, 0, 0, 10)]
    [InlineData(0, 0, 10, 0)]
    [InlineData(900, 0, 200, 10)]
    [InlineData(0, 450, 10, 100)]
    public void ToUvRejectsRegionsOutsideViewport(int x, int y, int width, int height)
    {
        var region = new CaptureRegion(x, y, width, height);

        Assert.Throws<ArgumentOutOfRangeException>(() => region.ToUv(1000, 500));
    }

    [Theory]
    [InlineData(0, 1080)]
    [InlineData(1920, 0)]
    [InlineData(-1, 1080)]
    [InlineData(1920, -1)]
    public void FullRejectsInvalidViewportDimensions(int width, int height)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CaptureRegion.Full(width, height));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void ScaleRejectsInvalidScale(double scale)
    {
        var region = new CaptureRegion(0, 0, 10, 10);

        Assert.Throws<ArgumentOutOfRangeException>(() => region.Scale(scale));
    }
}
