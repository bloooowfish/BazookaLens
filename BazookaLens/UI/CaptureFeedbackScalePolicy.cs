using System;
using System.Numerics;
using BazookaLens.Capture;

namespace BazookaLens.UI;

internal static class CaptureFeedbackScalePolicy
{
    public const float MinViewportScale = 1f;
    public const float MaxViewportScale = 4f;
    public const float MinGlobalScale = 0.5f;

    public static float ComputeViewportScale(Vector2 viewportSize, CaptureProgressSnapshot snapshot)
    {
        if (!snapshot.IsActive ||
            snapshot.OriginalWidth <= 0 ||
            snapshot.OriginalHeight <= 0 ||
            viewportSize.X <= 0f ||
            viewportSize.Y <= 0f)
        {
            return MinViewportScale;
        }

        var scaleX = viewportSize.X / snapshot.OriginalWidth;
        var scaleY = viewportSize.Y / snapshot.OriginalHeight;
        return Math.Clamp(MathF.Min(scaleX, scaleY), MinViewportScale, MaxViewportScale);
    }

    /// <summary>
    /// Value passed to <c>ImGui.SetWindowFontScale</c>.
    /// NEVER multiplied by GlobalScale because ImGui already applies FontGlobalScale to fonts.
    /// </summary>
    public static float ComputeFontWindowScale(float viewportScale)
    {
        if (float.IsNaN(viewportScale) || float.IsInfinity(viewportScale))
            return MinViewportScale;

        return Math.Clamp(viewportScale, MinViewportScale, MaxViewportScale);
    }

    public static float ComputeFontWindowScale(Vector2 viewportSize, CaptureProgressSnapshot snapshot)
    {
        return ComputeFontWindowScale(ComputeViewportScale(viewportSize, snapshot));
    }

    /// <summary>
    /// Multiplier for raw DrawList geometry (padding, rounding, bar height, margins, thumbnails).
    /// Applies both viewport upscaling and GlobalScale without affecting font scaling.
    /// </summary>
    public static float ComputeGeometryScale(float viewportScale, float globalScale)
    {
        var safeViewportScale = ComputeFontWindowScale(viewportScale);
        var safeGlobalScale = float.IsNaN(globalScale) || float.IsInfinity(globalScale)
            ? 1f
            : MathF.Max(MinGlobalScale, globalScale);
        return safeViewportScale * safeGlobalScale;
    }

    public static float ComputeGeometryScale(Vector2 viewportSize, CaptureProgressSnapshot snapshot, float globalScale)
    {
        return ComputeGeometryScale(ComputeViewportScale(viewportSize, snapshot), globalScale);
    }
}
