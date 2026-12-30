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

internal static class RegionOverlayInput
{
    public const float DefaultAnchorSize = 24f;
    public const float DefaultAnchorInset = 0f;
    public const float DefaultEdgeThickness = 8f;
    public const float DefaultCenterHandleSize = 36f;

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
        RegionDragHandle? hoveredHandle,
        bool isPointerBlockedByUi)
    {
        return hasActiveHandle ||
            (!isPointerBlockedByUi && hoveredHandle is not null);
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
}
