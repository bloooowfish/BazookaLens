using System;
using System.Numerics;
using BazookaLens.UI.Theme;

namespace BazookaLens.UI;

internal enum ToastPosition
{
    TopCenter,
    TopRight,
    BottomRight,
    BottomCenter,
}

internal readonly record struct ToastLayoutGeometry(
    Vector2 PillMin,
    Vector2 PillSize,
    Vector2 AccentMin,
    Vector2 AccentMax,
    Vector2? ThumbnailMin,
    Vector2? ThumbnailSize,
    Vector2 TextStart,
    float TextWrapWidth,
    float Rounding,
    float BorderThickness)
{
    public Vector2 PillMax => this.PillMin + this.PillSize;
}

internal static class ToastLayoutPolicy
{
    public const float LogicalEdgeMargin = 18f;
    public const float LogicalMinPillWidth = 220f;
    public const float LogicalMaxPillWidth = 540f;
    public const float LogicalMinContentWidth = 220f;
    public const float LogicalPaddingX = 14f;
    public const float LogicalPaddingY = 10f;
    public const float LogicalAccentWidth = 4f;
    public const float LogicalAccentGap = 10f;
    public const float LogicalAccentInsetY = 8f;
    public const float LogicalThumbnailWidth = 64f;
    public const float LogicalThumbnailHeight = 36f;
    public const float LogicalThumbnailGap = 10f;
    public const float LogicalTextGap = 3f;
    public const float LogicalBottomSafetyMargin = 2f;

    public static float ComputeMaxContentWidth(float viewportWidth, float geometryScale, bool includeThumbnail)
    {
        var scale = MathF.Max(0.5f, geometryScale);
        var maxPillWidth = Math.Clamp(
            viewportWidth - (48f * scale),
            LogicalMinPillWidth * scale,
            LogicalMaxPillWidth * scale);
        var leftInset = (LogicalPaddingX + LogicalAccentWidth + LogicalAccentGap) * scale;
        var thumbnailSlot = includeThumbnail ? (LogicalThumbnailWidth + LogicalThumbnailGap) * scale : 0f;
        return MathF.Max(120f * scale, maxPillWidth - leftInset - thumbnailSlot - (LogicalPaddingX * scale));
    }

    public static float ComputeContentWidth(float desiredTextWidth, float maxContentWidth, float geometryScale)
    {
        var scale = MathF.Max(0.5f, geometryScale);
        var minContentWidth = MathF.Min(LogicalMinContentWidth * scale, maxContentWidth);
        return Math.Clamp(desiredTextWidth + (4f * scale), minContentWidth, maxContentWidth);
    }

    public static ToastLayoutGeometry ComputeLayout(
        Vector2 viewportPos,
        Vector2 viewportSize,
        ToastPosition position,
        float geometryScale,
        float contentWidth,
        float titleHeight,
        float detailHeight,
        bool hasTitle,
        bool hasDetail,
        float fontSize,
        bool includeThumbnail)
    {
        var scale = MathF.Max(0.5f, geometryScale);
        var padX = LogicalPaddingX * scale;
        var padY = LogicalPaddingY * scale;
        var margin = LogicalEdgeMargin * scale;
        var accentWidth = LogicalAccentWidth * scale;
        var accentGap = LogicalAccentGap * scale;
        var accentInsetY = LogicalAccentInsetY * scale;
        var textGap = LogicalTextGap * scale;
        var bottomSafety = LogicalBottomSafetyMargin * scale;

        var leftInset = padX + accentWidth + accentGap;
        var thumbWidth = includeThumbnail ? LogicalThumbnailWidth * scale : 0f;
        var thumbHeight = includeThumbnail ? LogicalThumbnailHeight * scale : 0f;
        var thumbGap = includeThumbnail ? LogicalThumbnailGap * scale : 0f;

        var pillWidth = leftInset + (includeThumbnail ? thumbWidth + thumbGap : 0f) + contentWidth + padX;
        var textHeight = (hasTitle ? titleHeight : 0f)
            + (hasDetail ? detailHeight : 0f)
            + (hasTitle && hasDetail ? textGap : 0f);
        var innerHeight = MathF.Max(MathF.Max(fontSize, textHeight), thumbHeight);
        var pillHeight = (padY * 2f) + innerHeight + bottomSafety;

        var rawX = position switch
        {
            ToastPosition.TopRight or ToastPosition.BottomRight => viewportPos.X + viewportSize.X - pillWidth - margin,
            _ => viewportPos.X + ((viewportSize.X - pillWidth) * 0.5f),
        };

        var rawY = position switch
        {
            ToastPosition.BottomRight or ToastPosition.BottomCenter => viewportPos.Y + viewportSize.Y - pillHeight - margin,
            _ => viewportPos.Y + margin,
        };

        var maxX = viewportPos.X + MathF.Max(0f, viewportSize.X - pillWidth);
        var maxY = viewportPos.Y + MathF.Max(0f, viewportSize.Y - pillHeight);
        var pillMin = new Vector2(
            Math.Clamp(rawX, viewportPos.X, maxX),
            Math.Clamp(rawY, viewportPos.Y, maxY));
        var pillSize = new Vector2(pillWidth, pillHeight);

        var accentMin = new Vector2(pillMin.X + padX, pillMin.Y + accentInsetY);
        var accentMax = new Vector2(accentMin.X + accentWidth, MathF.Max(accentMin.Y, pillMin.Y + pillHeight - accentInsetY));

        Vector2? thumbnailMin = null;
        Vector2? thumbnailSize = null;
        var textX = pillMin.X + leftInset;
        if (includeThumbnail)
        {
            var thumbY = pillMin.Y + padY + MathF.Max(0f, (innerHeight - thumbHeight) * 0.5f);
            thumbnailMin = new Vector2(textX, thumbY);
            thumbnailSize = new Vector2(thumbWidth, thumbHeight);
            textX += thumbWidth + thumbGap;
        }

        var textY = pillMin.Y + padY + MathF.Max(0f, (innerHeight - textHeight) * 0.5f);
        var textStart = new Vector2(textX, textY);

        return new ToastLayoutGeometry(
            pillMin,
            pillSize,
            accentMin,
            accentMax,
            thumbnailMin,
            thumbnailSize,
            textStart,
            contentWidth,
            BazookaLensTheme.HudPillRounding * scale,
            MathF.Max(1f, scale));
    }
}
