using System.Numerics;
using BazookaLens.UI;
using BazookaLens.Windows;

namespace BazookaLens.Tests;

public sealed class GuideLayoutTests
{
    [Fact]
    public void GuideModePreservesLegacyValuesAndAppendsExtendedModes()
    {
        Assert.Equal(0, (int)GuideMode.None);
        Assert.Equal(1, (int)GuideMode.RuleOfThirds);
        Assert.Equal(2, (int)GuideMode.CenterCross);
        Assert.Equal(3, (int)GuideMode.Grid);
        Assert.Equal(4, (int)GuideMode.Golden);
        Assert.Equal(5, (int)GuideMode.Diagonals);
        Assert.Equal(6, (int)GuideMode.GoldenSpiral);
        Assert.Equal(7, (int)GuideMode.CircleSafeArea);
    }

    [Fact]
    public void NoneCreatesNoGuideGeometry()
    {
        var layout = GuideLayout.Create(GuideMode.None);

        Assert.True(layout.IsEmpty);
        Assert.Empty(layout.Lines);
        Assert.Empty(layout.Segments);
        Assert.Empty(layout.Polylines);
        Assert.Empty(layout.Circles);
    }

    [Fact]
    public void RuleOfThirdsCreatesThirdSplitLines()
    {
        var layout = GuideLayout.Create(GuideMode.RuleOfThirds);

        Assert.False(layout.IsEmpty);
        Assert.Equal(
            new[]
            {
                new GuideLine(GuideLineOrientation.Vertical, 1f / 3f),
                new GuideLine(GuideLineOrientation.Vertical, 2f / 3f),
                new GuideLine(GuideLineOrientation.Horizontal, 1f / 3f),
                new GuideLine(GuideLineOrientation.Horizontal, 2f / 3f),
            },
            layout.Lines);
        Assert.Empty(layout.Segments);
        Assert.Empty(layout.Polylines);
        Assert.Empty(layout.Circles);
    }

    [Fact]
    public void CenterCrossCreatesHalfwayLines()
    {
        var layout = GuideLayout.Create(GuideMode.CenterCross);

        Assert.Equal(
            new[]
            {
                new GuideLine(GuideLineOrientation.Vertical, 0.5f),
                new GuideLine(GuideLineOrientation.Horizontal, 0.5f),
            },
            layout.Lines);
        Assert.Empty(layout.Segments);
        Assert.Empty(layout.Polylines);
        Assert.Empty(layout.Circles);
    }

    [Fact]
    public void GridCreatesOnlyInternalSplitLines()
    {
        var layout = GuideLayout.Create(GuideMode.Grid, columns: 4, rows: 3);

        Assert.Equal(
            new[]
            {
                new GuideLine(GuideLineOrientation.Vertical, 0.25f),
                new GuideLine(GuideLineOrientation.Vertical, 0.5f),
                new GuideLine(GuideLineOrientation.Vertical, 0.75f),
                new GuideLine(GuideLineOrientation.Horizontal, 1f / 3f),
                new GuideLine(GuideLineOrientation.Horizontal, 2f / 3f),
            },
            layout.Lines);
    }

    [Fact]
    public void GridClampsRowsAndColumnsToSupportedRange()
    {
        var tooSmall = GuideLayout.Create(GuideMode.Grid, columns: -1, rows: 0);
        var tooLarge = GuideLayout.Create(GuideMode.Grid, columns: 100, rows: 100);

        Assert.Empty(tooSmall.Lines);
        Assert.Equal(46, tooLarge.Lines.Count);
        Assert.Equal(new GuideLine(GuideLineOrientation.Vertical, 1f / 24f), tooLarge.Lines[0]);
        Assert.Equal(new GuideLine(GuideLineOrientation.Horizontal, 23f / 24f), tooLarge.Lines[^1]);
    }

    [Fact]
    public void GoldenCreatesGoldenRatioSplitLines()
    {
        var layout = GuideLayout.Create(GuideMode.Golden);

        Assert.Equal(
            new[]
            {
                new GuideLine(GuideLineOrientation.Vertical, 0.382f),
                new GuideLine(GuideLineOrientation.Vertical, 0.618f),
                new GuideLine(GuideLineOrientation.Horizontal, 0.382f),
                new GuideLine(GuideLineOrientation.Horizontal, 0.618f),
            },
            layout.Lines);
    }

    [Fact]
    public void DiagonalsCreatesMainAndReciprocalDynamicSymmetrySegments()
    {
        var layout = GuideLayout.Create(GuideMode.Diagonals);

        Assert.False(layout.IsEmpty);
        Assert.Empty(layout.Lines);
        Assert.Empty(layout.Polylines);
        Assert.Empty(layout.Circles);
        Assert.Equal(6, layout.Segments.Count);

        Assert.Contains(new GuideSegment(new Vector2(0f, 0f), new Vector2(1f, 1f)), layout.Segments);
        Assert.Contains(new GuideSegment(new Vector2(1f, 0f), new Vector2(0f, 1f)), layout.Segments);

        // Four baroque/sinister reciprocal diagonals anchored at the 4 corners.
        Assert.All(layout.Segments, segment =>
        {
            Assert.InRange(segment.Start.X, 0f, 1f);
            Assert.InRange(segment.Start.Y, 0f, 1f);
            Assert.InRange(segment.End.X, 0f, 1f);
            Assert.InRange(segment.End.Y, 0f, 1f);
            Assert.NotEqual(segment.Start, segment.End);
        });
    }

    [Fact]
    public void GoldenSpiralCreatesSmoothPolylineAndSubdivisionLinesWithinUnitBounds()
    {
        var layout = GuideLayout.Create(GuideMode.GoldenSpiral, spiralOrientation: 0);

        Assert.False(layout.IsEmpty);
        Assert.Empty(layout.Lines);
        Assert.Empty(layout.Circles);
        Assert.Single(layout.Polylines);
        Assert.True(layout.Segments.Count >= 4);

        var points = layout.Polylines[0].Points;
        Assert.True(points.Count >= 64);
        Assert.Equal(0f, points[0].X, precision: 5);
        Assert.Equal(1f, points[0].Y, precision: 5);

        for (var i = 0; i < points.Count; i++)
        {
            Assert.InRange(points[i].X, 0f, 1f);
            Assert.InRange(points[i].Y, 0f, 1f);
            if (i > 0)
            {
                var stepDistance = Vector2.Distance(points[i - 1], points[i]);
                Assert.True(stepDistance > 0f && stepDistance < 0.15f, $"Unexpected spiral step distance {stepDistance} at index {i}.");
            }
        }
    }

    [Fact]
    public void GoldenSpiralSupportsFourDistinctOrientationsAndNormalizesModuloFour()
    {
        var o0 = GuideLayout.Create(GuideMode.GoldenSpiral, spiralOrientation: 0).Polylines[0].Points;
        var o1 = GuideLayout.Create(GuideMode.GoldenSpiral, spiralOrientation: 1).Polylines[0].Points;
        var o2 = GuideLayout.Create(GuideMode.GoldenSpiral, spiralOrientation: 2).Polylines[0].Points;
        var o3 = GuideLayout.Create(GuideMode.GoldenSpiral, spiralOrientation: 3).Polylines[0].Points;

        Assert.Equal(0f, o0[0].X, precision: 5);
        Assert.Equal(1f, o0[0].Y, precision: 5);
        Assert.Equal(1f, o1[0].X, precision: 5);
        Assert.Equal(1f, o1[0].Y, precision: 5);
        Assert.Equal(0f, o2[0].X, precision: 5);
        Assert.Equal(0f, o2[0].Y, precision: 5);
        Assert.Equal(1f, o3[0].X, precision: 5);
        Assert.Equal(0f, o3[0].Y, precision: 5);

        // Horizontal and vertical flip symmetry across the full curve.
        Assert.Equal(1f - o0[^1].X, o1[^1].X, precision: 5);
        Assert.Equal(o0[^1].Y, o1[^1].Y, precision: 5);
        Assert.Equal(o0[^1].X, o2[^1].X, precision: 5);
        Assert.Equal(1f - o0[^1].Y, o2[^1].Y, precision: 5);
        Assert.Equal(1f - o0[^1].X, o3[^1].X, precision: 5);
        Assert.Equal(1f - o0[^1].Y, o3[^1].Y, precision: 5);

        // Out-of-range orientation wraps cleanly modulo 4.
        Assert.Equal(o3[0], GuideLayout.Create(GuideMode.GoldenSpiral, spiralOrientation: -1).Polylines[0].Points[0]);
        Assert.Equal(o0[0], GuideLayout.Create(GuideMode.GoldenSpiral, spiralOrientation: 4).Polylines[0].Points[0]);
        Assert.Equal(o1[0], GuideLayout.Create(GuideMode.GoldenSpiral, spiralOrientation: 5).Polylines[0].Points[0]);
    }

    [Fact]
    public void CircleSafeAreaCreatesCenteredInscribedCircle()
    {
        var layout = GuideLayout.Create(GuideMode.CircleSafeArea);

        Assert.False(layout.IsEmpty);
        Assert.Empty(layout.Lines);
        Assert.Empty(layout.Segments);
        Assert.Empty(layout.Polylines);
        var circle = Assert.Single(layout.Circles);
        Assert.Equal(new Vector2(0.5f, 0.5f), circle.Center);
        Assert.Equal(0.5f, circle.NormalizedRadius);
    }

    [Theory]
    [InlineData((int)GuideLineOrientation.Vertical, 0f)]
    [InlineData((int)GuideLineOrientation.Vertical, 1f)]
    [InlineData((int)GuideLineOrientation.Horizontal, -0.1f)]
    [InlineData((int)GuideLineOrientation.Horizontal, 1.1f)]
    [InlineData((int)GuideLineOrientation.Horizontal, float.NaN)]
    public void GuideLineRejectsInvalidNormalizedPosition(int orientation, float normalizedPosition)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new GuideLine((GuideLineOrientation)orientation, normalizedPosition));
    }

    [Fact]
    public void ExtendedGuidePrimitivesValidateBounds()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new GuideSegment(new Vector2(-0.1f, 0f), new Vector2(1f, 1f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GuideSegment(new Vector2(0f, 0f), new Vector2(float.NaN, 1f)));
        Assert.Throws<ArgumentException>(() => new GuidePolyline([new Vector2(0.5f, 0.5f)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GuidePolyline([new Vector2(0f, 0f), new Vector2(1.2f, 0.5f)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GuideCircle(new Vector2(0.5f, 0.5f), 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GuideCircle(new Vector2(0.5f, 0.5f), 1.5f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GuideCircle(new Vector2(1.1f, 0.5f), 0.5f));
    }

    [Fact]
    public void FramingPreviewBadgeFadesSmoothlyAfterTwoSecondsIdle()
    {
        Assert.Equal(1f, FramingPreviewOverlayWindow.ComputeBadgeAlpha(0.0, isFullFrameMode: false));
        Assert.Equal(1f, FramingPreviewOverlayWindow.ComputeBadgeAlpha(2.0, isFullFrameMode: false));
        Assert.Equal(1f, FramingPreviewOverlayWindow.ComputeBadgeAlpha(2.0, isFullFrameMode: true));

        var midRegion = FramingPreviewOverlayWindow.ComputeBadgeAlpha(2.3, isFullFrameMode: false);
        Assert.InRange(midRegion, 0.23f, 0.99f);

        var midFullFrame = FramingPreviewOverlayWindow.ComputeBadgeAlpha(2.3, isFullFrameMode: true);
        Assert.InRange(midFullFrame, 0.01f, 0.99f);

        Assert.Equal(
            FramingPreviewOverlayWindow.RegionBadgeIdleAlpha,
            FramingPreviewOverlayWindow.ComputeBadgeAlpha(3.0, isFullFrameMode: false),
            precision: 4);
        Assert.Equal(
            FramingPreviewOverlayWindow.FullFrameBadgeIdleAlpha,
            FramingPreviewOverlayWindow.ComputeBadgeAlpha(3.0, isFullFrameMode: true),
            precision: 4);

        // Reduced motion skips the ramp and jumps straight to target idle alpha after hold window.
        Assert.Equal(
            FramingPreviewOverlayWindow.RegionBadgeIdleAlpha,
            FramingPreviewOverlayWindow.ComputeBadgeAlpha(2.01, isFullFrameMode: false, reducedMotion: true),
            precision: 4);
        Assert.Equal(
            FramingPreviewOverlayWindow.FullFrameBadgeIdleAlpha,
            FramingPreviewOverlayWindow.ComputeBadgeAlpha(2.01, isFullFrameMode: true, reducedMotion: true),
            precision: 4);
    }
}
