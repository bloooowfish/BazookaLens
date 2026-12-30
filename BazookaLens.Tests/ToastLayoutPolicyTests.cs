using System.Numerics;
using BazookaLens.UI;

namespace BazookaLens.Tests;

public sealed class ToastLayoutPolicyTests
{
    [Fact]
    public void ComputesAllFourToastPositionsWithinViewport()
    {
        var vpPos = new Vector2(100f, 50f);
        var vpSize = new Vector2(1920f, 1080f);

        var topCenter = ComputeSample(vpPos, vpSize, ToastPosition.TopCenter, scale: 1f, includeThumbnail: false);
        var topRight = ComputeSample(vpPos, vpSize, ToastPosition.TopRight, scale: 1f, includeThumbnail: false);
        var bottomRight = ComputeSample(vpPos, vpSize, ToastPosition.BottomRight, scale: 1f, includeThumbnail: false);
        var bottomCenter = ComputeSample(vpPos, vpSize, ToastPosition.BottomCenter, scale: 1f, includeThumbnail: false);

        // TopCenter is horizontally centered and near top edge.
        Assert.Equal(vpPos.X + ((vpSize.X - topCenter.PillSize.X) * 0.5f), topCenter.PillMin.X, precision: 2);
        Assert.Equal(vpPos.Y + ToastLayoutPolicy.LogicalEdgeMargin, topCenter.PillMin.Y, precision: 2);

        // TopRight is aligned to right margin and top edge.
        Assert.Equal(vpPos.X + vpSize.X - ToastLayoutPolicy.LogicalEdgeMargin, topRight.PillMax.X, precision: 2);
        Assert.Equal(topCenter.PillMin.Y, topRight.PillMin.Y, precision: 2);

        // BottomRight is aligned to right and bottom margins.
        Assert.Equal(topRight.PillMax.X, bottomRight.PillMax.X, precision: 2);
        Assert.Equal(vpPos.Y + vpSize.Y - ToastLayoutPolicy.LogicalEdgeMargin, bottomRight.PillMax.Y, precision: 2);

        // BottomCenter is centered horizontally and aligned to bottom margin.
        Assert.Equal(topCenter.PillMin.X, bottomCenter.PillMin.X, precision: 2);
        Assert.Equal(bottomRight.PillMax.Y, bottomCenter.PillMax.Y, precision: 2);
    }

    [Fact]
    public void GlobalScaleScalesGeometryAndThumbnailSlotCleanly()
    {
        var vpPos = Vector2.Zero;
        var vpSize = new Vector2(2560f, 1440f);

        var noThumb1x = ComputeSample(vpPos, vpSize, ToastPosition.TopRight, scale: 1f, includeThumbnail: false);
        var withThumb1x = ComputeSample(vpPos, vpSize, ToastPosition.TopRight, scale: 1f, includeThumbnail: true);
        var withThumb15x = ComputeSample(vpPos, vpSize, ToastPosition.TopRight, scale: 1.5f, includeThumbnail: true);

        Assert.Null(noThumb1x.ThumbnailMin);
        Assert.Null(noThumb1x.ThumbnailSize);

        Assert.NotNull(withThumb1x.ThumbnailMin);
        Assert.NotNull(withThumb1x.ThumbnailSize);
        Assert.Equal(new Vector2(64f, 36f), withThumb1x.ThumbnailSize!.Value);
        Assert.True(withThumb1x.TextStart.X > withThumb1x.ThumbnailMin!.Value.X + withThumb1x.ThumbnailSize.Value.X);
        Assert.True(withThumb1x.PillSize.X > noThumb1x.PillSize.X);

        Assert.Equal(new Vector2(96f, 54f), withThumb15x.ThumbnailSize!.Value);
        Assert.Equal(noThumb1x.Rounding * 1.5f, withThumb15x.Rounding, precision: 3);
    }

    [Fact]
    public void ClampsToTinyViewportBounds()
    {
        var layout = ComputeSample(new Vector2(20f, 30f), new Vector2(180f, 60f), ToastPosition.BottomRight, scale: 1f, includeThumbnail: false);

        Assert.True(layout.PillMin.X >= 20f);
        Assert.True(layout.PillMin.Y >= 30f);
    }

    private static ToastLayoutGeometry ComputeSample(
        Vector2 vpPos,
        Vector2 vpSize,
        ToastPosition position,
        float scale,
        bool includeThumbnail)
    {
        var maxContent = ToastLayoutPolicy.ComputeMaxContentWidth(vpSize.X, scale, includeThumbnail);
        var contentWidth = ToastLayoutPolicy.ComputeContentWidth(240f * scale, maxContent, scale);
        return ToastLayoutPolicy.ComputeLayout(
            vpPos,
            vpSize,
            position,
            scale,
            contentWidth,
            titleHeight: 16f * scale,
            detailHeight: 14f * scale,
            hasTitle: true,
            hasDetail: true,
            fontSize: 14f * scale,
            includeThumbnail: includeThumbnail);
    }
}
