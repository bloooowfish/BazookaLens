using System;
using System.Numerics;

namespace BazookaLens.UI;

internal enum MiniBarDockEdge
{
    Top,
    Bottom,
    Floating,
}

internal readonly record struct MiniBarVisibility(
    bool ShowScale,
    bool ShowAspect,
    bool ShowGuide,
    bool ShowReShadeDot);

internal static class MiniBarResponsiveLayout
{
    public const float LogicalEdgeMargin = 14f;
    public const float LogicalDockSnapThreshold = 36f;

    public const float LogicalScaleThreshold = 340f;
    public const float LogicalAspectThreshold = 460f;
    public const float LogicalGuideThreshold = 575f;
    public const float LogicalReShadeDotThreshold = 660f;

    /// <summary>
    /// Progressively hides secondary controls when narrow in reverse priority order:
    /// ReShade dot -> Guide -> Aspect -> Scale.
    /// Always preserves Shoot, output resolution, and Expand/Close.
    /// </summary>
    public static MiniBarVisibility ComputeVisibility(float availableWidth, float uiScale)
    {
        var scale = MathF.Max(0.5f, uiScale);
        var showScale = availableWidth >= LogicalScaleThreshold * scale;
        var showAspect = availableWidth >= LogicalAspectThreshold * scale;
        var showGuide = availableWidth >= LogicalGuideThreshold * scale;
        var showReShadeDot = availableWidth >= LogicalReShadeDotThreshold * scale;
        return new MiniBarVisibility(showScale, showAspect, showGuide, showReShadeDot);
    }

    public static Vector2 ComputePosition(
        Vector2 viewportPos,
        Vector2 viewportSize,
        Vector2 barSize,
        MiniBarDockEdge dockEdge,
        float offsetX,
        Vector2? floatingPosition,
        float uiScale)
    {
        var scale = MathF.Max(0.5f, uiScale);
        var margin = LogicalEdgeMargin * scale;

        if (dockEdge == MiniBarDockEdge.Floating && floatingPosition is { } floating)
            return ClampPositionToViewport(floating, barSize, viewportPos, viewportSize, margin);

        var centeredX = viewportPos.X + ((viewportSize.X - barSize.X) * 0.5f) + offsetX;
        var y = dockEdge == MiniBarDockEdge.Bottom
            ? viewportPos.Y + viewportSize.Y - barSize.Y - margin
            : viewportPos.Y + margin;

        return ClampPositionToViewport(new Vector2(centeredX, y), barSize, viewportPos, viewportSize, margin);
    }

    public static Vector2 ClampPositionToViewport(
        Vector2 position,
        Vector2 barSize,
        Vector2 viewportPos,
        Vector2 viewportSize,
        float margin)
    {
        var safeMargin = MathF.Max(0f, margin);
        var minX = viewportPos.X + safeMargin;
        var minY = viewportPos.Y + safeMargin;
        var maxX = MathF.Max(minX, viewportPos.X + viewportSize.X - barSize.X - safeMargin);
        var maxY = MathF.Max(minY, viewportPos.Y + viewportSize.Y - barSize.Y - safeMargin);
        return new Vector2(
            Math.Clamp(position.X, minX, maxX),
            Math.Clamp(position.Y, minY, maxY));
    }

    public static MiniBarDockEdge ResolveDockAfterDrag(
        Vector2 draggedPos,
        Vector2 barSize,
        Vector2 viewportPos,
        Vector2 viewportSize,
        float uiScale,
        out float newOffsetX)
    {
        var scale = MathF.Max(0.5f, uiScale);
        var snapDistance = LogicalDockSnapThreshold * scale;
        var topDistance = MathF.Abs(draggedPos.Y - (viewportPos.Y + (LogicalEdgeMargin * scale)));
        var bottomEdgeY = viewportPos.Y + viewportSize.Y - barSize.Y - (LogicalEdgeMargin * scale);
        var bottomDistance = MathF.Abs(draggedPos.Y - bottomEdgeY);

        var centeredX = viewportPos.X + ((viewportSize.X - barSize.X) * 0.5f);
        if (topDistance <= snapDistance && topDistance <= bottomDistance)
        {
            newOffsetX = draggedPos.X - centeredX;
            return MiniBarDockEdge.Top;
        }

        if (bottomDistance <= snapDistance)
        {
            newOffsetX = draggedPos.X - centeredX;
            return MiniBarDockEdge.Bottom;
        }

        newOffsetX = 0f;
        return MiniBarDockEdge.Floating;
    }
}
