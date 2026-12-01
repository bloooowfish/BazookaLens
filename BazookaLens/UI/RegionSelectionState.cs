using System;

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
            RegionDragHandle.Top => this.ResizeTop(deltaY, viewportWidth, viewportHeight, minWidth, minHeight),
            RegionDragHandle.Bottom => this.ResizeBottom(deltaY, viewportWidth, viewportHeight, minWidth, minHeight),
            RegionDragHandle.Left => this.ResizeLeft(deltaX, viewportWidth, viewportHeight, minWidth, minHeight),
            RegionDragHandle.Right => this.ResizeRight(deltaX, viewportWidth, viewportHeight, minWidth, minHeight),
            _ => throw new ArgumentOutOfRangeException(nameof(handle), handle, "Unknown region drag handle."),
        };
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

    private static void ValidateViewport(int viewportWidth, int viewportHeight)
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
