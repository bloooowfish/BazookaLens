using System;
using System.Collections.Generic;
using System.Numerics;

namespace BazookaLens.UI;

internal readonly record struct UiScreenRect(float X, float Y, float Width, float Height)
{
    public float Right => this.X + this.Width;

    public float Bottom => this.Y + this.Height;

    public static UiScreenRect FromPositionAndSize(Vector2 position, Vector2 size)
    {
        return new UiScreenRect(position.X, position.Y, size.X, size.Y);
    }

    public static UiScreenRect FromMinMax(Vector2 min, Vector2 max)
    {
        return new UiScreenRect(min.X, min.Y, max.X - min.X, max.Y - min.Y);
    }

    public bool Contains(Vector2 point)
    {
        return point.X >= this.X &&
            point.X <= this.Right &&
            point.Y >= this.Y &&
            point.Y <= this.Bottom;
    }
}

internal enum ToolbarPlacementSide
{
    Right,
    Left,
    Bottom,
    Top,
    InsideBottom,
}

internal readonly record struct ToolbarPlacement(
    UiScreenRect Rect,
    ToolbarPlacementSide Side,
    bool IsInsideFrame);

internal static class RegionOverlayInput
{
    public const float DefaultAnchorSize = 24f;
    public const float DefaultAnchorInset = 0f;
    public const float DefaultEdgeThickness = 8f;
    public const float DefaultCenterHandleSize = 36f;
    public const float DefaultToolbarMargin = 12f;

    public static RegionDragHandle? ResolveHandle(
        Vector2 mouse,
        UiScreenRect region,
        float anchorSize = DefaultAnchorSize,
        float anchorInset = DefaultAnchorInset,
        float edgeThickness = DefaultEdgeThickness,
        float centerHandleSize = DefaultCenterHandleSize)
    {
        foreach (var (zone, handle) in CreateAnchorZones(region, anchorSize, anchorInset))
        {
            if (zone.Contains(mouse))
                return handle;
        }

        foreach (var (zone, handle) in CreateEdgeZones(region, anchorSize, edgeThickness))
        {
            if (zone.Contains(mouse))
                return handle;
        }

        var centerZone = CreateCenterMoveZone(region, centerHandleSize, anchorSize, edgeThickness);
        if (centerZone.Contains(mouse))
            return RegionDragHandle.Move;

        return null;
    }

    public static bool ShouldCaptureMouse(
        bool hasActiveHandle,
        bool isPopupOpen,
        bool isToolbarVisible,
        UiScreenRect toolbarRect,
        RegionDragHandle? hoveredHandle,
        Vector2 mousePos)
    {
        return hasActiveHandle ||
            isPopupOpen ||
            (isToolbarVisible && toolbarRect.Contains(mousePos)) ||
            hoveredHandle is not null;
    }

    public static UiScreenRect CreateCenterMoveZone(
        UiScreenRect region,
        float handleSize = DefaultCenterHandleSize,
        float anchorSize = DefaultAnchorSize,
        float edgeThickness = DefaultEdgeThickness)
    {
        var requested = MathF.Max(1f, handleSize);
        var minExtent = MathF.Max(1f, MathF.Min(region.Width, region.Height));
        var corner = MathF.Min(MathF.Max(0f, anchorSize), minExtent);
        var edge = MathF.Min(MathF.Max(0f, edgeThickness), minExtent * 0.5f);

        // Keep center move handle clear of edge strips and corners whenever space permits.
        var edgeClearance = MathF.Min(region.Width, region.Height) - (2f * edge);
        var cornerClearance = MathF.Max(region.Width - (2f * corner), region.Height - (2f * corner));
        var nonCollidingLimit = MathF.Min(edgeClearance, cornerClearance);

        var size = nonCollidingLimit >= 1f
            ? MathF.Min(requested, nonCollidingLimit)
            : MathF.Max(1f, MathF.Min(requested, minExtent * 0.5f));

        var centerX = region.X + (region.Width * 0.5f);
        var centerY = region.Y + (region.Height * 0.5f);
        return new UiScreenRect(centerX - (size * 0.5f), centerY - (size * 0.5f), size, size);
    }

    public static (UiScreenRect Zone, RegionDragHandle Handle)[] CreateEdgeZones(
        UiScreenRect region,
        float anchorSize = DefaultAnchorSize,
        float edgeThickness = DefaultEdgeThickness)
    {
        var maxSize = MathF.Max(1f, MathF.Min(region.Width, region.Height));
        var cornerSize = MathF.Min(MathF.Max(1f, anchorSize), maxSize);
        var thickness = MathF.Min(MathF.Max(1f, edgeThickness), maxSize);
        var horizontalWidth = region.Width - (2f * cornerSize);
        var verticalHeight = region.Height - (2f * cornerSize);

        var zones = new List<(UiScreenRect Zone, RegionDragHandle Handle)>(4);
        if (horizontalWidth > 0f)
        {
            var x = region.X + cornerSize;
            zones.Add((new UiScreenRect(x, region.Y, horizontalWidth, thickness), RegionDragHandle.Top));
            zones.Add((new UiScreenRect(x, region.Bottom - thickness, horizontalWidth, thickness), RegionDragHandle.Bottom));
        }

        if (verticalHeight > 0f)
        {
            var y = region.Y + cornerSize;
            zones.Add((new UiScreenRect(region.X, y, thickness, verticalHeight), RegionDragHandle.Left));
            zones.Add((new UiScreenRect(region.Right - thickness, y, thickness, verticalHeight), RegionDragHandle.Right));
        }

        return zones.ToArray();
    }

    public static ToolbarPlacement ComputeToolbarPlacement(
        UiScreenRect regionRect,
        UiScreenRect viewportRect,
        Vector2 toolbarSize,
        float margin = DefaultToolbarMargin)
    {
        var safeMargin = MathF.Max(0f, margin);
        var width = MathF.Max(1f, toolbarSize.X);
        var height = MathF.Max(1f, toolbarSize.Y);

        var rightSpace = viewportRect.Right - regionRect.Right;
        var leftSpace = regionRect.X - viewportRect.X;
        var bottomSpace = viewportRect.Bottom - regionRect.Bottom;
        var topSpace = regionRect.Y - viewportRect.Y;

        var rightFits = rightSpace >= width + safeMargin;
        var leftFits = leftSpace >= width + safeMargin;
        var bottomFits = bottomSpace >= height + safeMargin;
        var topFits = topSpace >= height + safeMargin;

        var isPortrait = regionRect.Height > regionRect.Width;

        // For vertical portraits, prefer Right/Left when either fits so the subject's head above the frame stays clear.
        ToolbarPlacementSide? chosenSide = null;
        if (isPortrait && (rightFits || leftFits))
        {
            if (rightFits && (!leftFits || rightSpace >= leftSpace))
                chosenSide = ToolbarPlacementSide.Right;
            else
                chosenSide = ToolbarPlacementSide.Left;
        }
        else
        {
            var bestSpace = -1f;
            TrySelectCandidate(ToolbarPlacementSide.Right, rightFits, rightSpace, ref chosenSide, ref bestSpace);
            TrySelectCandidate(ToolbarPlacementSide.Left, leftFits, leftSpace, ref chosenSide, ref bestSpace);
            TrySelectCandidate(ToolbarPlacementSide.Bottom, bottomFits, bottomSpace, ref chosenSide, ref bestSpace);
            TrySelectCandidate(ToolbarPlacementSide.Top, topFits, topSpace, ref chosenSide, ref bestSpace);
        }

        if (chosenSide is { } outsideSide)
        {
            var clampedMinX = viewportRect.X + safeMargin;
            var clampedMaxX = viewportRect.Right - safeMargin - width;
            if (clampedMaxX < clampedMinX)
            {
                clampedMinX = viewportRect.X;
                clampedMaxX = MathF.Max(viewportRect.X, viewportRect.Right - width);
            }

            var clampedMinY = viewportRect.Y + safeMargin;
            var clampedMaxY = viewportRect.Bottom - safeMargin - height;
            if (clampedMaxY < clampedMinY)
            {
                clampedMinY = viewportRect.Y;
                clampedMaxY = MathF.Max(viewportRect.Y, viewportRect.Bottom - height);
            }

            UiScreenRect outsideRect = outsideSide switch
            {
                ToolbarPlacementSide.Right => new UiScreenRect(
                    regionRect.Right + safeMargin,
                    Math.Clamp(regionRect.Y, clampedMinY, clampedMaxY),
                    width,
                    height),
                ToolbarPlacementSide.Left => new UiScreenRect(
                    regionRect.X - safeMargin - width,
                    Math.Clamp(regionRect.Y, clampedMinY, clampedMaxY),
                    width,
                    height),
                ToolbarPlacementSide.Bottom => new UiScreenRect(
                    Math.Clamp(regionRect.X + ((regionRect.Width - width) * 0.5f), clampedMinX, clampedMaxX),
                    regionRect.Bottom + safeMargin,
                    width,
                    height),
                ToolbarPlacementSide.Top => new UiScreenRect(
                    Math.Clamp(regionRect.X + ((regionRect.Width - width) * 0.5f), clampedMinX, clampedMaxX),
                    regionRect.Y - safeMargin - height,
                    width,
                    height),
                _ => throw new InvalidOperationException("Unexpected outside placement side."),
            };

            return new ToolbarPlacement(outsideRect, outsideSide, IsInsideFrame: false);
        }

        var insideMinX = viewportRect.X + safeMargin;
        var insideMaxX = viewportRect.Right - safeMargin - width;
        if (insideMaxX < insideMinX)
        {
            insideMinX = viewportRect.X;
            insideMaxX = MathF.Max(viewportRect.X, viewportRect.Right - width);
        }

        var insideMinY = viewportRect.Y + safeMargin;
        var insideMaxY = viewportRect.Bottom - safeMargin - height;
        if (insideMaxY < insideMinY)
        {
            insideMinY = viewportRect.Y;
            insideMaxY = MathF.Max(viewportRect.Y, viewportRect.Bottom - height);
        }

        var insideX = Math.Clamp(regionRect.X + ((regionRect.Width - width) * 0.5f), insideMinX, insideMaxX);
        var insideY = Math.Clamp(regionRect.Bottom - height - safeMargin, insideMinY, insideMaxY);

        return new ToolbarPlacement(
            new UiScreenRect(insideX, insideY, width, height),
            ToolbarPlacementSide.InsideBottom,
            IsInsideFrame: true);
    }

    public static Vector2 ComputeLabelPosition(
        UiScreenRect region,
        UiScreenRect viewport,
        Vector2 labelSize,
        float margin = 8f)
    {
        var safeMargin = MathF.Max(0f, margin);
        var minX = viewport.X + safeMargin;
        var maxX = viewport.Right - safeMargin - labelSize.X;
        if (maxX < minX)
        {
            minX = viewport.X;
            maxX = MathF.Max(viewport.X, viewport.Right - labelSize.X);
        }

        var outsideX = Math.Clamp(region.X, minX, maxX);
        var aboveY = region.Y - labelSize.Y - safeMargin;
        if (aboveY >= viewport.Y + safeMargin)
            return new Vector2(outsideX, aboveY);

        var belowY = region.Bottom + safeMargin;
        if (belowY + labelSize.Y <= viewport.Bottom - safeMargin)
            return new Vector2(outsideX, belowY);

        var minY = viewport.Y + safeMargin;
        var maxY = viewport.Bottom - safeMargin - labelSize.Y;
        if (maxY < minY)
        {
            minY = viewport.Y;
            maxY = MathF.Max(viewport.Y, viewport.Bottom - labelSize.Y);
        }

        var insideX = Math.Clamp(region.X + safeMargin, minX, maxX);
        var insideY = Math.Clamp(region.Y + DefaultAnchorSize + safeMargin, minY, maxY);
        return new Vector2(insideX, insideY);
    }

    public static (UiScreenRect Zone, RegionDragHandle Handle)[] CreateAnchorZones(
        UiScreenRect region,
        float anchorSize = DefaultAnchorSize,
        float anchorInset = DefaultAnchorInset)
    {
        var maxSize = MathF.Max(1f, MathF.Min(region.Width, region.Height));
        var size = MathF.Min(MathF.Max(1f, anchorSize), maxSize);
        var requestedInset = MathF.Max(0f, anchorInset);
        var insetX = MathF.Min(requestedInset, MathF.Max(0f, (region.Width - size) / 2f));
        var insetY = MathF.Min(requestedInset, MathF.Max(0f, (region.Height - size) / 2f));
        var left = region.X + insetX;
        var right = region.X + region.Width - insetX - size;
        var top = region.Y + insetY;
        var bottom = region.Y + region.Height - insetY - size;

        return
        [
            (new UiScreenRect(left, top, size, size), RegionDragHandle.TopLeft),
            (new UiScreenRect(right, top, size, size), RegionDragHandle.TopRight),
            (new UiScreenRect(left, bottom, size, size), RegionDragHandle.BottomLeft),
            (new UiScreenRect(right, bottom, size, size), RegionDragHandle.BottomRight),
        ];
    }

    public static UiScreenRect[] CreateAnchorBracketSegments(
        UiScreenRect zone,
        RegionDragHandle handle,
        float thickness)
    {
        var line = MathF.Min(MathF.Max(1f, thickness), MathF.Min(zone.Width, zone.Height));
        var left = new UiScreenRect(zone.X, zone.Y, line, zone.Height);
        var right = new UiScreenRect(zone.Right - line, zone.Y, line, zone.Height);
        var top = new UiScreenRect(zone.X, zone.Y, zone.Width, line);
        var bottom = new UiScreenRect(zone.X, zone.Bottom - line, zone.Width, line);

        return handle switch
        {
            RegionDragHandle.TopLeft => [top, left],
            RegionDragHandle.TopRight => [top, right],
            RegionDragHandle.BottomLeft => [bottom, left],
            RegionDragHandle.BottomRight => [bottom, right],
            _ => [],
        };
    }

    private static void TrySelectCandidate(
        ToolbarPlacementSide side,
        bool fits,
        float availableSpace,
        ref ToolbarPlacementSide? bestSide,
        ref float bestSpace)
    {
        if (!fits)
            return;

        if (bestSide is null || availableSpace > bestSpace)
        {
            bestSide = side;
            bestSpace = availableSpace;
        }
    }
}
