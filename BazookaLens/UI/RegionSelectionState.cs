using System;
using System.Collections.Generic;
using BazookaLens.Capture;

namespace BazookaLens.UI;

internal readonly record struct RegionSelectionState(int X, int Y, int Width, int Height)
{
    public const int MinSize = 16;
    public const int MinRegionSizePixels = MinSize;

    public RegionSelectionState ApplyDrag(
        RegionDragHandle handle,
        int deltaX,
        int deltaY,
        int viewportWidth,
        int viewportHeight)
    {
        return this.ApplyDrag(handle, deltaX, deltaY, viewportWidth, viewportHeight, lockedAspectRatio: null);
    }

    public RegionSelectionState ApplyDrag(
        RegionDragHandle handle,
        int deltaX,
        int deltaY,
        int viewportWidth,
        int viewportHeight,
        double? lockedAspectRatio)
    {
        ValidateViewport(viewportWidth, viewportHeight);

        var minWidth = Math.Min(MinSize, viewportWidth);
        var minHeight = Math.Min(MinSize, viewportHeight);
        var aspectRatio = lockedAspectRatio is double ratio && ratio > 0 && double.IsFinite(ratio)
            ? ratio
            : (double?)null;

        return handle switch
        {
            RegionDragHandle.Move => this.Move(deltaX, deltaY, viewportWidth, viewportHeight, minWidth, minHeight),
            RegionDragHandle.TopLeft => aspectRatio is { } r
                ? this.ResizeCornerLocked(handle, deltaX, deltaY, viewportWidth, viewportHeight, minWidth, minHeight, r)
                : this.ResizeTopLeft(deltaX, deltaY, viewportWidth, viewportHeight, minWidth, minHeight),
            RegionDragHandle.TopRight => aspectRatio is { } r
                ? this.ResizeCornerLocked(handle, deltaX, deltaY, viewportWidth, viewportHeight, minWidth, minHeight, r)
                : this.ResizeTopRight(deltaX, deltaY, viewportWidth, viewportHeight, minWidth, minHeight),
            RegionDragHandle.BottomLeft => aspectRatio is { } r
                ? this.ResizeCornerLocked(handle, deltaX, deltaY, viewportWidth, viewportHeight, minWidth, minHeight, r)
                : this.ResizeBottomLeft(deltaX, deltaY, viewportWidth, viewportHeight, minWidth, minHeight),
            RegionDragHandle.BottomRight => aspectRatio is { } r
                ? this.ResizeCornerLocked(handle, deltaX, deltaY, viewportWidth, viewportHeight, minWidth, minHeight, r)
                : this.ResizeBottomRight(deltaX, deltaY, viewportWidth, viewportHeight, minWidth, minHeight),
            RegionDragHandle.Top => aspectRatio is { } r
                ? this.ResizeEdgeLocked(handle, deltaX, deltaY, viewportWidth, viewportHeight, minWidth, minHeight, r)
                : this.ResizeTop(deltaY, viewportWidth, viewportHeight, minWidth, minHeight),
            RegionDragHandle.Bottom => aspectRatio is { } r
                ? this.ResizeEdgeLocked(handle, deltaX, deltaY, viewportWidth, viewportHeight, minWidth, minHeight, r)
                : this.ResizeBottom(deltaY, viewportWidth, viewportHeight, minWidth, minHeight),
            RegionDragHandle.Left => aspectRatio is { } r
                ? this.ResizeEdgeLocked(handle, deltaX, deltaY, viewportWidth, viewportHeight, minWidth, minHeight, r)
                : this.ResizeLeft(deltaX, viewportWidth, viewportHeight, minWidth, minHeight),
            RegionDragHandle.Right => aspectRatio is { } r
                ? this.ResizeEdgeLocked(handle, deltaX, deltaY, viewportWidth, viewportHeight, minWidth, minHeight, r)
                : this.ResizeRight(deltaX, viewportWidth, viewportHeight, minWidth, minHeight),
            _ => throw new ArgumentOutOfRangeException(nameof(handle), handle, "Unknown region drag handle."),
        };
    }

    public RegionSelectionState Nudge(int dx, int dy, int viewportWidth, int viewportHeight)
    {
        return this.ApplyDrag(RegionDragHandle.Move, dx, dy, viewportWidth, viewportHeight);
    }

    public RegionSelectionState CenterInViewport(int viewportWidth, int viewportHeight)
    {
        ValidateViewport(viewportWidth, viewportHeight);

        var minWidth = Math.Min(MinSize, viewportWidth);
        var minHeight = Math.Min(MinSize, viewportHeight);
        var width = Clamp(Math.Max(this.Width, minWidth), minWidth, viewportWidth);
        var height = Clamp(Math.Max(this.Height, minHeight), minHeight, viewportHeight);
        var x = (viewportWidth - width) / 2;
        var y = (viewportHeight - height) / 2;

        return new RegionSelectionState(x, y, width, height);
    }

    private RegionSelectionState Move(int deltaX, int deltaY, int viewportWidth, int viewportHeight, int minWidth, int minHeight)
    {
        var width = Clamp(Math.Max(this.Width, minWidth), minWidth, viewportWidth);
        var height = Clamp(Math.Max(this.Height, minHeight), minHeight, viewportHeight);
        var x = Clamp(this.X + deltaX, 0, viewportWidth - width);
        var y = Clamp(this.Y + deltaY, 0, viewportHeight - height);

        return new RegionSelectionState(x, y, width, height);
    }

    private RegionSelectionState ResizeTopLeft(int deltaX, int deltaY, int viewportWidth, int viewportHeight, int minWidth, int minHeight)
    {
        var right = Clamp(this.X + this.Width, minWidth, viewportWidth);
        var bottom = Clamp(this.Y + this.Height, minHeight, viewportHeight);
        var x = Clamp(this.X + deltaX, 0, right - minWidth);
        var y = Clamp(this.Y + deltaY, 0, bottom - minHeight);

        return new RegionSelectionState(x, y, right - x, bottom - y);
    }

    private RegionSelectionState ResizeTopRight(int deltaX, int deltaY, int viewportWidth, int viewportHeight, int minWidth, int minHeight)
    {
        var x = Clamp(this.X, 0, viewportWidth - minWidth);
        var bottom = Clamp(this.Y + this.Height, minHeight, viewportHeight);
        var right = Clamp(this.X + this.Width + deltaX, x + minWidth, viewportWidth);
        var y = Clamp(this.Y + deltaY, 0, bottom - minHeight);

        return new RegionSelectionState(x, y, right - x, bottom - y);
    }

    private RegionSelectionState ResizeBottomLeft(int deltaX, int deltaY, int viewportWidth, int viewportHeight, int minWidth, int minHeight)
    {
        var right = Clamp(this.X + this.Width, minWidth, viewportWidth);
        var y = Clamp(this.Y, 0, viewportHeight - minHeight);
        var x = Clamp(this.X + deltaX, 0, right - minWidth);
        var bottom = Clamp(this.Y + this.Height + deltaY, y + minHeight, viewportHeight);

        return new RegionSelectionState(x, y, right - x, bottom - y);
    }

    private RegionSelectionState ResizeBottomRight(int deltaX, int deltaY, int viewportWidth, int viewportHeight, int minWidth, int minHeight)
    {
        var x = Clamp(this.X, 0, viewportWidth - minWidth);
        var y = Clamp(this.Y, 0, viewportHeight - minHeight);
        var right = Clamp(this.X + this.Width + deltaX, x + minWidth, viewportWidth);
        var bottom = Clamp(this.Y + this.Height + deltaY, y + minHeight, viewportHeight);

        return new RegionSelectionState(x, y, right - x, bottom - y);
    }

    private RegionSelectionState ResizeTop(int deltaY, int viewportWidth, int viewportHeight, int minWidth, int minHeight)
    {
        var x = Clamp(this.X, 0, viewportWidth - minWidth);
        var right = Clamp(this.X + Math.Max(this.Width, minWidth), x + minWidth, viewportWidth);
        var bottom = Clamp(this.Y + this.Height, minHeight, viewportHeight);
        var y = Clamp(this.Y + deltaY, 0, bottom - minHeight);

        return new RegionSelectionState(x, y, right - x, bottom - y);
    }

    private RegionSelectionState ResizeBottom(int deltaY, int viewportWidth, int viewportHeight, int minWidth, int minHeight)
    {
        var x = Clamp(this.X, 0, viewportWidth - minWidth);
        var right = Clamp(this.X + Math.Max(this.Width, minWidth), x + minWidth, viewportWidth);
        var y = Clamp(this.Y, 0, viewportHeight - minHeight);
        var bottom = Clamp(this.Y + this.Height + deltaY, y + minHeight, viewportHeight);

        return new RegionSelectionState(x, y, right - x, bottom - y);
    }

    private RegionSelectionState ResizeLeft(int deltaX, int viewportWidth, int viewportHeight, int minWidth, int minHeight)
    {
        var y = Clamp(this.Y, 0, viewportHeight - minHeight);
        var bottom = Clamp(this.Y + Math.Max(this.Height, minHeight), y + minHeight, viewportHeight);
        var right = Clamp(this.X + this.Width, minWidth, viewportWidth);
        var x = Clamp(this.X + deltaX, 0, right - minWidth);

        return new RegionSelectionState(x, y, right - x, bottom - y);
    }

    private RegionSelectionState ResizeRight(int deltaX, int viewportWidth, int viewportHeight, int minWidth, int minHeight)
    {
        var y = Clamp(this.Y, 0, viewportHeight - minHeight);
        var bottom = Clamp(this.Y + Math.Max(this.Height, minHeight), y + minHeight, viewportHeight);
        var x = Clamp(this.X, 0, viewportWidth - minWidth);
        var right = Clamp(this.X + this.Width + deltaX, x + minWidth, viewportWidth);

        return new RegionSelectionState(x, y, right - x, bottom - y);
    }

    private RegionSelectionState ResizeEdgeLocked(
        RegionDragHandle handle,
        int deltaX,
        int deltaY,
        int viewportWidth,
        int viewportHeight,
        int minWidth,
        int minHeight,
        double ratio)
    {
        if (handle is RegionDragHandle.Top or RegionDragHandle.Bottom)
        {
            var startX = Clamp(this.X, 0, viewportWidth - minWidth);
            var startRight = Clamp(this.X + Math.Max(this.Width, minWidth), startX + minWidth, viewportWidth);
            var centerX = startX + ((startRight - startX) / 2.0);

            int anchorY;
            int maxHFromY;
            double rawH;

            if (handle == RegionDragHandle.Top)
            {
                anchorY = Clamp(this.Y + Math.Max(this.Height, minHeight), minHeight, viewportHeight);
                maxHFromY = anchorY;
                rawH = anchorY - (this.Y + deltaY);
            }
            else
            {
                anchorY = Clamp(this.Y, 0, viewportHeight - minHeight);
                maxHFromY = viewportHeight - anchorY;
                rawH = (this.Y + this.Height + deltaY) - anchorY;
            }

            var effectiveMinHeight = Math.Max(minHeight, minWidth / ratio);
            var effectiveMaxHeight = Math.Min(maxHFromY, viewportWidth / ratio);
            var constrainedHeight = effectiveMinHeight <= effectiveMaxHeight
                ? Math.Clamp(rawH, effectiveMinHeight, effectiveMaxHeight)
                : Math.Clamp(rawH, Math.Min(effectiveMaxHeight, minHeight), effectiveMaxHeight);

            var height = Clamp((int)Math.Round(constrainedHeight, MidpointRounding.AwayFromZero), minHeight, maxHFromY);
            var width = Clamp((int)Math.Round(constrainedHeight * ratio, MidpointRounding.AwayFromZero), minWidth, viewportWidth);
            var x = Clamp((int)Math.Round(centerX - (width / 2.0), MidpointRounding.AwayFromZero), 0, viewportWidth - width);
            var y = handle == RegionDragHandle.Top ? anchorY - height : anchorY;

            return new RegionSelectionState(x, y, width, height);
        }

        if (handle is RegionDragHandle.Left or RegionDragHandle.Right)
        {
            var startY = Clamp(this.Y, 0, viewportHeight - minHeight);
            var startBottom = Clamp(this.Y + Math.Max(this.Height, minHeight), startY + minHeight, viewportHeight);
            var centerY = startY + ((startBottom - startY) / 2.0);

            int anchorX;
            int maxWFromX;
            double rawW;

            if (handle == RegionDragHandle.Left)
            {
                anchorX = Clamp(this.X + Math.Max(this.Width, minWidth), minWidth, viewportWidth);
                maxWFromX = anchorX;
                rawW = anchorX - (this.X + deltaX);
            }
            else
            {
                anchorX = Clamp(this.X, 0, viewportWidth - minWidth);
                maxWFromX = viewportWidth - anchorX;
                rawW = (this.X + this.Width + deltaX) - anchorX;
            }

            var effectiveMinWidth = Math.Max(minWidth, minHeight * ratio);
            var effectiveMaxWidth = Math.Min(maxWFromX, viewportHeight * ratio);
            var constrainedWidth = effectiveMinWidth <= effectiveMaxWidth
                ? Math.Clamp(rawW, effectiveMinWidth, effectiveMaxWidth)
                : Math.Clamp(rawW, Math.Min(effectiveMaxWidth, minWidth), effectiveMaxWidth);

            var width = Clamp((int)Math.Round(constrainedWidth, MidpointRounding.AwayFromZero), minWidth, maxWFromX);
            var height = Clamp((int)Math.Round(constrainedWidth / ratio, MidpointRounding.AwayFromZero), minHeight, viewportHeight);
            var x = handle == RegionDragHandle.Left ? anchorX - width : anchorX;
            var y = Clamp((int)Math.Round(centerY - (height / 2.0), MidpointRounding.AwayFromZero), 0, viewportHeight - height);

            return new RegionSelectionState(x, y, width, height);
        }

        throw new ArgumentOutOfRangeException(nameof(handle), handle, "Edge drag handle expected.");
    }

    private RegionSelectionState ResizeCornerLocked(
        RegionDragHandle handle,
        int deltaX,
        int deltaY,
        int viewportWidth,
        int viewportHeight,
        int minWidth,
        int minHeight,
        double ratio)
    {
        int anchorX;
        int anchorY;
        int maxW;
        int maxH;
        double rawW;
        double rawH;

        switch (handle)
        {
            case RegionDragHandle.TopLeft:
                anchorX = Clamp(this.X + this.Width, minWidth, viewportWidth);
                anchorY = Clamp(this.Y + this.Height, minHeight, viewportHeight);
                maxW = anchorX;
                maxH = anchorY;
                rawW = anchorX - (this.X + deltaX);
                rawH = anchorY - (this.Y + deltaY);
                break;

            case RegionDragHandle.TopRight:
                anchorX = Clamp(this.X, 0, viewportWidth - minWidth);
                anchorY = Clamp(this.Y + this.Height, minHeight, viewportHeight);
                maxW = viewportWidth - anchorX;
                maxH = anchorY;
                rawW = (this.X + this.Width + deltaX) - anchorX;
                rawH = anchorY - (this.Y + deltaY);
                break;

            case RegionDragHandle.BottomLeft:
                anchorX = Clamp(this.X + this.Width, minWidth, viewportWidth);
                anchorY = Clamp(this.Y, 0, viewportHeight - minHeight);
                maxW = anchorX;
                maxH = viewportHeight - anchorY;
                rawW = anchorX - (this.X + deltaX);
                rawH = (this.Y + this.Height + deltaY) - anchorY;
                break;

            case RegionDragHandle.BottomRight:
                anchorX = Clamp(this.X, 0, viewportWidth - minWidth);
                anchorY = Clamp(this.Y, 0, viewportHeight - minHeight);
                maxW = viewportWidth - anchorX;
                maxH = viewportHeight - anchorY;
                rawW = (this.X + this.Width + deltaX) - anchorX;
                rawH = (this.Y + this.Height + deltaY) - anchorY;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(handle), handle, "Corner drag handle expected.");
        }

        // Project onto w = ratio * h so both axes respond smoothly and clamp uniformly at bounds.
        var projectedHeight = ((rawW * ratio) + rawH) / ((ratio * ratio) + 1.0);
        var effectiveMinHeight = Math.Max(minHeight, minWidth / ratio);
        var effectiveMaxHeight = Math.Min(maxH, maxW / ratio);

        var constrainedHeight = effectiveMinHeight <= effectiveMaxHeight
            ? Math.Clamp(projectedHeight, effectiveMinHeight, effectiveMaxHeight)
            : Math.Clamp(projectedHeight, Math.Min(effectiveMaxHeight, minHeight), effectiveMaxHeight);

        var width = Clamp((int)Math.Round(constrainedHeight * ratio, MidpointRounding.AwayFromZero), minWidth, maxW);
        var height = Clamp((int)Math.Round(constrainedHeight, MidpointRounding.AwayFromZero), minHeight, maxH);

        return handle switch
        {
            RegionDragHandle.TopLeft => new RegionSelectionState(anchorX - width, anchorY - height, width, height),
            RegionDragHandle.TopRight => new RegionSelectionState(anchorX, anchorY - height, width, height),
            RegionDragHandle.BottomLeft => new RegionSelectionState(anchorX - width, anchorY, width, height),
            RegionDragHandle.BottomRight => new RegionSelectionState(anchorX, anchorY, width, height),
            _ => throw new ArgumentOutOfRangeException(nameof(handle), handle, "Corner drag handle expected."),
        };
    }

    internal static void ValidateViewport(int viewportWidth, int viewportHeight)
    {
        if (viewportWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(viewportWidth), "Viewport width must be positive.");

        if (viewportHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(viewportHeight), "Viewport height must be positive.");
    }

    private static int Clamp(int value, int min, int max)
    {
        return Math.Min(Math.Max(value, min), max);
    }
}

internal readonly record struct RegionSnapResult(
    RegionSelectionState State,
    int? SnapGuideX,
    int? SnapGuideY);

internal static class RegionSnapper
{
    public const int DefaultSnapThresholdPx = 8;

    public static RegionSnapResult ApplySnap(
        RegionSelectionState candidate,
        RegionDragHandle handle,
        int viewportWidth,
        int viewportHeight,
        int snapThresholdPx = DefaultSnapThresholdPx,
        double? lockedAspectRatio = null)
    {
        RegionSelectionState.ValidateViewport(viewportWidth, viewportHeight);

        if (snapThresholdPx <= 0)
            return new RegionSnapResult(candidate, null, null);

        var minWidth = Math.Min(RegionSelectionState.MinSize, viewportWidth);
        var minHeight = Math.Min(RegionSelectionState.MinSize, viewportHeight);
        var ratio = lockedAspectRatio is double r && r > 0 && double.IsFinite(r)
            ? r
            : (double?)null;

        if (handle == RegionDragHandle.Move)
            return SnapMove(candidate, viewportWidth, viewportHeight, snapThresholdPx);

        if (ratio is { } lockedRatio)
        {
            return handle switch
            {
                RegionDragHandle.Top or RegionDragHandle.Bottom or RegionDragHandle.Left or RegionDragHandle.Right =>
                    SnapLockedEdge(candidate, handle, viewportWidth, viewportHeight, minWidth, minHeight, snapThresholdPx, lockedRatio),
                RegionDragHandle.TopLeft or RegionDragHandle.TopRight or RegionDragHandle.BottomLeft or RegionDragHandle.BottomRight =>
                    SnapLockedCorner(candidate, handle, viewportWidth, viewportHeight, minWidth, minHeight, snapThresholdPx, lockedRatio),
                _ => new RegionSnapResult(candidate, null, null),
            };
        }

        return SnapUnlockedResize(candidate, handle, viewportWidth, viewportHeight, minWidth, minHeight, snapThresholdPx);
    }

    private static RegionSnapResult SnapMove(
        RegionSelectionState candidate,
        int viewportWidth,
        int viewportHeight,
        int threshold)
    {
        var width = Math.Clamp(candidate.Width, 1, viewportWidth);
        var height = Math.Clamp(candidate.Height, 1, viewportHeight);
        var x = Math.Clamp(candidate.X, 0, viewportWidth - width);
        var y = Math.Clamp(candidate.Y, 0, viewportHeight - height);

        int? snapX = null;
        var bestDistX = threshold + 1;

        var leftDist = Math.Abs(x);
        if (leftDist <= threshold && leftDist < bestDistX)
        {
            bestDistX = leftDist;
            x = 0;
            snapX = 0;
        }

        var rightDist = Math.Abs((candidate.X + width) - viewportWidth);
        if (rightDist <= threshold && rightDist < bestDistX)
        {
            bestDistX = rightDist;
            x = viewportWidth - width;
            snapX = viewportWidth;
        }

        var centeredX = (viewportWidth - width) / 2;
        var centerDistX = Math.Abs(candidate.X - centeredX);
        if (centerDistX <= threshold && centerDistX < bestDistX)
        {
            x = centeredX;
            snapX = viewportWidth / 2;
        }

        int? snapY = null;
        var bestDistY = threshold + 1;

        var topDist = Math.Abs(y);
        if (topDist <= threshold && topDist < bestDistY)
        {
            bestDistY = topDist;
            y = 0;
            snapY = 0;
        }

        var bottomDist = Math.Abs((candidate.Y + height) - viewportHeight);
        if (bottomDist <= threshold && bottomDist < bestDistY)
        {
            bestDistY = bottomDist;
            y = viewportHeight - height;
            snapY = viewportHeight;
        }

        var centeredY = (viewportHeight - height) / 2;
        var centerDistY = Math.Abs(candidate.Y - centeredY);
        if (centerDistY <= threshold && centerDistY < bestDistY)
        {
            y = centeredY;
            snapY = viewportHeight / 2;
        }

        return new RegionSnapResult(new RegionSelectionState(x, y, width, height), snapX, snapY);
    }

    private static RegionSnapResult SnapUnlockedResize(
        RegionSelectionState candidate,
        RegionDragHandle handle,
        int viewportWidth,
        int viewportHeight,
        int minWidth,
        int minHeight,
        int threshold)
    {
        var left = candidate.X;
        var top = candidate.Y;
        var right = candidate.X + candidate.Width;
        var bottom = candidate.Y + candidate.Height;
        int? snapX = null;
        int? snapY = null;

        if (handle is RegionDragHandle.Left or RegionDragHandle.TopLeft or RegionDragHandle.BottomLeft)
        {
            if (TryFindEdgeSnapTarget(left, 0, viewportWidth / 2, threshold, t => right - t >= minWidth, out var target, out _))
            {
                left = target;
                snapX = target;
            }
        }
        else if (handle is RegionDragHandle.Right or RegionDragHandle.TopRight or RegionDragHandle.BottomRight)
        {
            if (TryFindEdgeSnapTarget(right, viewportWidth / 2, viewportWidth, threshold, t => t - left >= minWidth, out var target, out _))
            {
                right = target;
                snapX = target;
            }
        }

        if (handle is RegionDragHandle.Top or RegionDragHandle.TopLeft or RegionDragHandle.TopRight)
        {
            if (TryFindEdgeSnapTarget(top, 0, viewportHeight / 2, threshold, t => bottom - t >= minHeight, out var target, out _))
            {
                top = target;
                snapY = target;
            }
        }
        else if (handle is RegionDragHandle.Bottom or RegionDragHandle.BottomLeft or RegionDragHandle.BottomRight)
        {
            if (TryFindEdgeSnapTarget(bottom, viewportHeight / 2, viewportHeight, threshold, t => t - top >= minHeight, out var target, out _))
            {
                bottom = target;
                snapY = target;
            }
        }

        return new RegionSnapResult(new RegionSelectionState(left, top, right - left, bottom - top), snapX, snapY);
    }

    private static RegionSnapResult SnapLockedEdge(
        RegionSelectionState candidate,
        RegionDragHandle handle,
        int viewportWidth,
        int viewportHeight,
        int minWidth,
        int minHeight,
        int threshold,
        double ratio)
    {
        switch (handle)
        {
            case RegionDragHandle.Top:
            {
                var bottom = candidate.Y + candidate.Height;
                if (TryFindEdgeSnapTarget(candidate.Y, 0, viewportHeight / 2, threshold, t => bottom - t >= minHeight, out var targetY, out _))
                {
                    var snapped = candidate.ApplyDrag(RegionDragHandle.Top, 0, targetY - candidate.Y, viewportWidth, viewportHeight, ratio);
                    if (snapped.Y == targetY)
                        return new RegionSnapResult(snapped, null, targetY);
                }

                return new RegionSnapResult(candidate, null, null);
            }
            case RegionDragHandle.Bottom:
            {
                var bottom = candidate.Y + candidate.Height;
                if (TryFindEdgeSnapTarget(bottom, viewportHeight / 2, viewportHeight, threshold, t => t - candidate.Y >= minHeight, out var targetY, out _))
                {
                    var snapped = candidate.ApplyDrag(RegionDragHandle.Bottom, 0, targetY - bottom, viewportWidth, viewportHeight, ratio);
                    if (snapped.Y + snapped.Height == targetY)
                        return new RegionSnapResult(snapped, null, targetY);
                }

                return new RegionSnapResult(candidate, null, null);
            }
            case RegionDragHandle.Left:
            {
                var right = candidate.X + candidate.Width;
                if (TryFindEdgeSnapTarget(candidate.X, 0, viewportWidth / 2, threshold, t => right - t >= minWidth, out var targetX, out _))
                {
                    var snapped = candidate.ApplyDrag(RegionDragHandle.Left, targetX - candidate.X, 0, viewportWidth, viewportHeight, ratio);
                    if (snapped.X == targetX)
                        return new RegionSnapResult(snapped, targetX, null);
                }

                return new RegionSnapResult(candidate, null, null);
            }
            case RegionDragHandle.Right:
            {
                var right = candidate.X + candidate.Width;
                if (TryFindEdgeSnapTarget(right, viewportWidth / 2, viewportWidth, threshold, t => t - candidate.X >= minWidth, out var targetX, out _))
                {
                    var snapped = candidate.ApplyDrag(RegionDragHandle.Right, targetX - right, 0, viewportWidth, viewportHeight, ratio);
                    if (snapped.X + snapped.Width == targetX)
                        return new RegionSnapResult(snapped, targetX, null);
                }

                return new RegionSnapResult(candidate, null, null);
            }
            default:
                return new RegionSnapResult(candidate, null, null);
        }
    }

    private static RegionSnapResult SnapLockedCorner(
        RegionSelectionState candidate,
        RegionDragHandle handle,
        int viewportWidth,
        int viewportHeight,
        int minWidth,
        int minHeight,
        int threshold,
        double ratio)
    {
        var anchorLeft = handle is RegionDragHandle.TopRight or RegionDragHandle.BottomRight;
        var anchorTop = handle is RegionDragHandle.BottomLeft or RegionDragHandle.BottomRight;
        var anchorX = anchorLeft ? candidate.X : candidate.X + candidate.Width;
        var anchorY = anchorTop ? candidate.Y : candidate.Y + candidate.Height;
        var maxW = anchorLeft ? viewportWidth - anchorX : anchorX;
        var maxH = anchorTop ? viewportHeight - anchorY : anchorY;

        var movingX = anchorLeft ? candidate.X + candidate.Width : candidate.X;
        var movingY = anchorTop ? candidate.Y + candidate.Height : candidate.Y;

        var hasX = anchorLeft
            ? TryFindEdgeSnapTarget(movingX, viewportWidth / 2, viewportWidth, threshold, t => t - anchorX >= minWidth && t - anchorX <= maxW, out var targetX, out var distX)
            : TryFindEdgeSnapTarget(movingX, 0, viewportWidth / 2, threshold, t => anchorX - t >= minWidth && anchorX - t <= maxW, out targetX, out distX);

        var hasY = anchorTop
            ? TryFindEdgeSnapTarget(movingY, viewportHeight / 2, viewportHeight, threshold, t => t - anchorY >= minHeight && t - anchorY <= maxH, out var targetY, out var distY)
            : TryFindEdgeSnapTarget(movingY, 0, viewportHeight / 2, threshold, t => anchorY - t >= minHeight && anchorY - t <= maxH, out targetY, out distY);

        if (!hasX && !hasY)
            return new RegionSnapResult(candidate, null, null);

        var preferXFirst = hasX && (!hasY || distX <= distY);
        if (preferXFirst)
        {
            if (TryBuildLockedCornerFromX(anchorX, anchorY, anchorLeft, anchorTop, targetX, maxW, maxH, minWidth, minHeight, ratio, viewportHeight, out var snapped))
                return snapped;
            if (hasY && TryBuildLockedCornerFromY(anchorX, anchorY, anchorLeft, anchorTop, targetY, maxW, maxH, minWidth, minHeight, ratio, viewportWidth, out snapped))
                return snapped;
        }
        else
        {
            if (TryBuildLockedCornerFromY(anchorX, anchorY, anchorLeft, anchorTop, targetY, maxW, maxH, minWidth, minHeight, ratio, viewportWidth, out var snapped))
                return snapped;
            if (hasX && TryBuildLockedCornerFromX(anchorX, anchorY, anchorLeft, anchorTop, targetX, maxW, maxH, minWidth, minHeight, ratio, viewportHeight, out snapped))
                return snapped;
        }

        return new RegionSnapResult(candidate, null, null);
    }

    private static bool TryBuildLockedCornerFromX(
        int anchorX,
        int anchorY,
        bool anchorLeft,
        bool anchorTop,
        int targetX,
        int maxW,
        int maxH,
        int minWidth,
        int minHeight,
        double ratio,
        int viewportHeight,
        out RegionSnapResult result)
    {
        var width = anchorLeft ? targetX - anchorX : anchorX - targetX;
        var height = (int)Math.Round(width / ratio, MidpointRounding.AwayFromZero);
        if (width < minWidth || width > maxW || height < minHeight || height > maxH)
        {
            result = default;
            return false;
        }

        var x = anchorLeft ? anchorX : anchorX - width;
        var y = anchorTop ? anchorY : anchorY - height;
        var movingY = anchorTop ? y + height : y;
        var snapY = IsExactSnapLine(movingY, viewportHeight) ? movingY : (int?)null;

        result = new RegionSnapResult(new RegionSelectionState(x, y, width, height), targetX, snapY);
        return true;
    }

    private static bool TryBuildLockedCornerFromY(
        int anchorX,
        int anchorY,
        bool anchorLeft,
        bool anchorTop,
        int targetY,
        int maxW,
        int maxH,
        int minWidth,
        int minHeight,
        double ratio,
        int viewportWidth,
        out RegionSnapResult result)
    {
        var height = anchorTop ? targetY - anchorY : anchorY - targetY;
        var width = (int)Math.Round(height * ratio, MidpointRounding.AwayFromZero);
        if (width < minWidth || width > maxW || height < minHeight || height > maxH)
        {
            result = default;
            return false;
        }

        var x = anchorLeft ? anchorX : anchorX - width;
        var y = anchorTop ? anchorY : anchorY - height;
        var movingX = anchorLeft ? x + width : x;
        var snapX = IsExactSnapLine(movingX, viewportWidth) ? movingX : (int?)null;

        result = new RegionSnapResult(new RegionSelectionState(x, y, width, height), snapX, targetY);
        return true;
    }

    private static bool TryFindEdgeSnapTarget(
        int value,
        int targetA,
        int targetB,
        int threshold,
        Func<int, bool> isValid,
        out int bestTarget,
        out int bestDist)
    {
        bestTarget = 0;
        bestDist = threshold + 1;

        var distA = Math.Abs(value - targetA);
        if (distA <= threshold && distA < bestDist && isValid(targetA))
        {
            bestDist = distA;
            bestTarget = targetA;
        }

        var distB = Math.Abs(value - targetB);
        if (distB <= threshold && distB < bestDist && isValid(targetB))
        {
            bestDist = distB;
            bestTarget = targetB;
        }

        return bestDist <= threshold;
    }

    private static bool IsExactSnapLine(int value, int viewportExtent)
    {
        return value == 0 || value == viewportExtent || value == viewportExtent / 2;
    }
}

internal sealed class RegionUndoStack
{
    public const int DefaultCapacity = 32;

    private readonly int maxEntries;
    private readonly List<CaptureRegion> entries;

    public RegionUndoStack(int maxEntries = DefaultCapacity)
    {
        if (maxEntries <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxEntries), "Undo stack capacity must be positive.");

        this.maxEntries = maxEntries;
        this.entries = new List<CaptureRegion>(Math.Min(maxEntries, DefaultCapacity));
    }

    public int Count => this.entries.Count;

    public bool CanUndo => this.entries.Count > 0;

    public void Push(CaptureRegion state)
    {
        if (this.entries.Count >= this.maxEntries)
            this.entries.RemoveAt(0);

        this.entries.Add(state);
    }

    public bool TryPop(out CaptureRegion state)
    {
        if (this.entries.Count == 0)
        {
            state = default;
            return false;
        }

        var lastIndex = this.entries.Count - 1;
        state = this.entries[lastIndex];
        this.entries.RemoveAt(lastIndex);
        return true;
    }

    public void Clear()
    {
        this.entries.Clear();
    }
}
