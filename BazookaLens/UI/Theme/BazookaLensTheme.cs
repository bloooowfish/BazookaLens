using System;
using System.Numerics;
using Dalamud.Interface.Utility;

namespace BazookaLens.UI.Theme;

internal static class BazookaLensTheme
{
    public const float PillRounding = 6f;
    public const float HudPillRounding = 8f;
    public const float ButtonRounding = 4f;
    public const float FooterHeight = 76f;

    // Signature cyan-blue accent: reserved exclusively for Shoot CTA, active toggles, progress fill, and crop border.
    public static readonly Vector4 AccentPrimary = new(0.14f, 0.54f, 0.76f, 1f);
    public static readonly Vector4 AccentHovered = new(0.19f, 0.63f, 0.87f, 1f);
    public static readonly Vector4 AccentActive = new(0.10f, 0.45f, 0.66f, 1f);

    // Danger colors for Cancel actions.
    public static readonly Vector4 DangerPrimary = new(0.68f, 0.24f, 0.22f, 1f);
    public static readonly Vector4 DangerHovered = new(0.78f, 0.30f, 0.28f, 1f);
    public static readonly Vector4 DangerActive = new(0.58f, 0.18f, 0.16f, 1f);

    // Semantic text colors.
    public static readonly Vector4 SuccessText = new(0.32f, 0.88f, 0.56f, 1f);
    public static readonly Vector4 WarningText = new(0.98f, 0.74f, 0.26f, 1f);
    public static readonly Vector4 ErrorText = new(0.98f, 0.35f, 0.35f, 1f);
    public static readonly Vector4 InfoText = new(0.46f, 0.82f, 0.98f, 1f);
    public static readonly Vector4 PrimaryText = new(0.96f, 0.98f, 1.0f, 1f);
    public static readonly Vector4 MutedText = new(0.68f, 0.74f, 0.82f, 0.95f);
    public static readonly Vector4 SectionTitleText = new(0.56f, 0.78f, 0.92f, 1f);

    // Overlay surfaces and pills.
    public static readonly Vector4 PillFill = new(12f / 255f, 14f / 255f, 18f / 255f, 0.88f);
    public static readonly Vector4 PillBorder = new(1f, 1f, 1f, 0.18f);
    public static readonly Vector4 BackdropVeil = new(0f, 0f, 0f, 0.62f);

    // Floating toolbar controls.
    public static readonly Vector4 ToolbarButtonFill = new(0.16f, 0.19f, 0.25f, 0.95f);
    public static readonly Vector4 ToolbarButtonHovered = new(0.24f, 0.30f, 0.38f, 1f);
    public static readonly Vector4 ToolbarButtonActive = new(0.10f, 0.52f, 0.72f, 1f);
    public static readonly Vector4 ToolbarActivePresetFill = new(0.11f, 0.42f, 0.58f, 0.96f);

    // Crop frame, handles, snap guide, and dual-stroke guide shadow.
    public static readonly Vector4 FrameBorder = new(0.1f, 0.8f, 1f, 1f);
    public static readonly Vector4 FrameBorderPreview = new(0.1f, 0.8f, 1f, 0.85f);
    public static readonly Vector4 AnchorCue = new(0.1f, 0.8f, 1f, 0.12f);
    public static readonly Vector4 AnchorCueHovered = new(0.1f, 0.8f, 1f, 0.28f);
    public static readonly Vector4 AnchorCueBorder = new(0.1f, 0.8f, 1f, 0.48f);
    public static readonly Vector4 EdgeTick = new(0.1f, 0.8f, 1f, 0.82f);
    public static readonly Vector4 EdgeTickActive = new(0.85f, 0.98f, 1f, 1f);
    public static readonly Vector4 SnapGuideLine = new(1f, 0.45f, 0.92f, 0.90f);
    public static readonly Vector4 GuideShadow = new(0f, 0f, 0f, 0.62f);

    // Progress HUD, cards, and panels.
    public static readonly Vector4 ProgressBorder = new(0.18f, 0.80f, 1.0f, 0.72f);
    public static readonly Vector4 ProgressTrack = new(1f, 1f, 1f, 0.14f);
    public static readonly Vector4 ProgressFill = new(0.18f, 0.80f, 1.0f, 0.92f);
    public static readonly Vector4 PanelFill = new(0.08f, 0.09f, 0.11f, 0.96f);
    public static readonly Vector4 SurfaceCardFill = new(0.10f, 0.12f, 0.15f, 0.90f);
    public static readonly Vector4 SurfaceCardBorder = new(1f, 1f, 1f, 0.12f);

    // ONLY access during ImGui Draw; NEVER call from constructors or unit tests.
    public static float UiScale => MathF.Max(0.5f, ImGuiHelpers.GlobalScale);

    public static float Scaled(float logical, float scale) => logical * MathF.Max(0.5f, scale);

    public static Vector2 Scaled(Vector2 logical, float scale) => logical * MathF.Max(0.5f, scale);

    public static Vector4 ColorFromRgba(uint rgba, float alphaMultiplier = 1f)
    {
        var r = ((rgba >> 24) & 0xFFu) / 255f;
        var g = ((rgba >> 16) & 0xFFu) / 255f;
        var b = ((rgba >> 8) & 0xFFu) / 255f;
        var a = (rgba & 0xFFu) / 255f;
        var alpha = Math.Clamp(a * Math.Clamp(alphaMultiplier, 0f, 1f), 0f, 1f);
        return new Vector4(r, g, b, alpha);
    }

    public static uint RgbaFromColor(Vector4 color)
    {
        var r = (uint)Math.Clamp((int)MathF.Round(color.X * 255f), 0, 255);
        var g = (uint)Math.Clamp((int)MathF.Round(color.Y * 255f), 0, 255);
        var b = (uint)Math.Clamp((int)MathF.Round(color.Z * 255f), 0, 255);
        var a = (uint)Math.Clamp((int)MathF.Round(color.W * 255f), 0, 255);
        return (r << 24) | (g << 16) | (b << 8) | a;
    }

    public static Vector4 ScaleAlpha(Vector4 color, float alphaMultiplier)
    {
        return color with { W = Math.Clamp(color.W * Math.Clamp(alphaMultiplier, 0f, 1f), 0f, 1f) };
    }
}
