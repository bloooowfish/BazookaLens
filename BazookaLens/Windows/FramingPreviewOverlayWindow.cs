using System;
using System.Globalization;
using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.UI;
using BazookaLens.UI.Theme;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace BazookaLens.Windows;

internal static class DualStrokeGuideRenderer
{
    private const float ShadowThicknessLogical = 3f;
    private const float CoreThicknessLogical = 1.25f;
    private const int CircleSegments = 96;

    public static void DrawGuides(
        ImDrawListPtr drawList,
        Vector2 rectMin,
        Vector2 rectMax,
        Configuration configuration,
        float uiScale)
    {
        var width = rectMax.X - rectMin.X;
        var height = rectMax.Y - rectMin.Y;
        if (width <= 0f || height <= 0f)
            return;

        var layout = GuideLayout.Create(
            configuration.GuideMode,
            configuration.GridColumns,
            configuration.GridRows,
            configuration.GoldenSpiralOrientation);
        if (layout.IsEmpty)
            return;

        var opacity = Math.Clamp(configuration.GuideOpacity, 0f, 1f);
        if (opacity <= 0.001f)
            return;

        var shadowColor = ImGui.GetColorU32(BazookaLensTheme.ScaleAlpha(BazookaLensTheme.GuideShadow, opacity));
        var coreColor = ImGui.GetColorU32(BazookaLensTheme.ColorFromRgba(configuration.GuideColorRgba, opacity));
        var shadowThickness = MathF.Max(1f, BazookaLensTheme.Scaled(ShadowThicknessLogical, uiScale));
        var coreThickness = MathF.Max(1f, BazookaLensTheme.Scaled(CoreThicknessLogical, uiScale));

        drawList.PushClipRect(rectMin, rectMax, true);
        DrawPass(drawList, rectMin, rectMax, width, height, layout, shadowColor, shadowThickness);
        DrawPass(drawList, rectMin, rectMax, width, height, layout, coreColor, coreThickness);
        drawList.PopClipRect();
    }

    private static void DrawPass(
        ImDrawListPtr drawList,
        Vector2 rectMin,
        Vector2 rectMax,
        float width,
        float height,
        GuideLayout layout,
        uint color,
        float thickness)
    {
        foreach (var line in layout.Lines)
        {
            if (line.Orientation == GuideLineOrientation.Vertical)
            {
                var x = rectMin.X + (width * line.NormalizedPosition);
                drawList.AddLine(new Vector2(x, rectMin.Y), new Vector2(x, rectMax.Y), color, thickness);
            }
            else
            {
                var y = rectMin.Y + (height * line.NormalizedPosition);
                drawList.AddLine(new Vector2(rectMin.X, y), new Vector2(rectMax.X, y), color, thickness);
            }
        }

        foreach (var segment in layout.Segments)
        {
            var start = new Vector2(
                rectMin.X + (width * segment.Start.X),
                rectMin.Y + (height * segment.Start.Y));
            var end = new Vector2(
                rectMin.X + (width * segment.End.X),
                rectMin.Y + (height * segment.End.Y));
            drawList.AddLine(start, end, color, thickness);
        }

        foreach (var polyline in layout.Polylines)
        {
            var count = polyline.Points.Count;
            if (count < 2)
                continue;

            var screenPoints = new Vector2[count];
            for (var i = 0; i < count; i++)
            {
                var p = polyline.Points[i];
                screenPoints[i] = new Vector2(
                    rectMin.X + (width * p.X),
                    rectMin.Y + (height * p.Y));
            }

            drawList.AddPolyline(ref screenPoints[0], count, color, ImDrawFlags.None, thickness);
        }

        foreach (var circle in layout.Circles)
        {
            var center = new Vector2(
                rectMin.X + (width * circle.Center.X),
                rectMin.Y + (height * circle.Center.Y));
            var radius = MathF.Min(width, height) * circle.NormalizedRadius;
            if (radius > 0.5f)
                drawList.AddCircle(center, radius, color, CircleSegments, thickness);
        }
    }
}

internal readonly record struct PreviewBadgeStateSnapshot(
    bool RegionEnabled,
    CaptureRegion? Region,
    double Scale,
    GuideMode GuideMode,
    int GridRows,
    int GridColumns,
    int GoldenSpiralOrientation);

internal sealed class FramingPreviewOverlayWindow : Window, IDisposable
{
    public const double BadgeIdleHoldSeconds = 2.0;
    public const double BadgeFadeDurationSeconds = 0.6;
    public const float RegionBadgeIdleAlpha = 0.22f;
    public const float FullFrameBadgeIdleAlpha = 0.0f;

    private static readonly Vector2 BasePillPadding = new(10f, 6f);
    private static readonly Vector2 BaseCornerOffset = new(14f, 14f);

    private readonly Configuration configuration;
    private readonly OwnUiSuppressionController ownUiSuppressionController;
    private readonly RegionOverlayWindow regionOverlayWindow;

    private PreviewBadgeStateSnapshot? lastSnapshot;
    private DateTimeOffset lastChangeUtc = DateTimeOffset.UtcNow;

    public FramingPreviewOverlayWindow(
        Configuration configuration,
        OwnUiSuppressionController ownUiSuppressionController,
        RegionOverlayWindow regionOverlayWindow)
        : base(
            "Bazooka Lens Framing Preview###BazookaLensFramingPreview",
            ImGuiWindowFlags.NoDecoration |
            ImGuiWindowFlags.NoInputs |
            ImGuiWindowFlags.NoNav |
            ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoBringToFrontOnFocus |
            ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoResize |
            ImGuiWindowFlags.NoScrollbar |
            ImGuiWindowFlags.NoScrollWithMouse |
            ImGuiWindowFlags.NoBackground,
            forceMainWindow: true)
    {
        this.configuration = configuration;
        this.ownUiSuppressionController = ownUiSuppressionController;
        this.regionOverlayWindow = regionOverlayWindow;
        this.ShowCloseButton = false;
        this.RespectCloseHotkey = false;
        this.AllowClickthrough = true;
        this.IsClickthrough = true;
        this.DisableFadeInFadeOut = true;
        this.DisableWindowSounds = true;
    }

    public bool IsSuppressed => this.ownUiSuppressionController.IsSuppressed;

    public void Dispose()
    {
    }

    public override void OnOpen()
    {
        this.lastSnapshot = null;
        this.lastChangeUtc = DateTimeOffset.UtcNow;
    }

    public override bool DrawConditions()
    {
        return !this.ownUiSuppressionController.IsSuppressed && !this.regionOverlayWindow.IsOpen;
    }

    public override void PreDraw()
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(viewport.Size, ImGuiCond.Always);
    }

    public override void Draw()
    {
        var viewport = ImGui.GetMainViewport();
        var viewportPos = viewport.Pos;
        var viewportSize = viewport.Size;
        var viewportWidth = Math.Max(1, (int)viewportSize.X);
        var viewportHeight = Math.Max(1, (int)viewportSize.Y);
        var drawList = ImGui.GetWindowDrawList();
        var uiScale = BazookaLensTheme.UiScale;
        var now = DateTimeOffset.UtcNow;

        var currentSnapshot = this.CaptureBadgeSnapshot();
        if (this.lastSnapshot is null || this.lastSnapshot.Value != currentSnapshot)
        {
            this.lastSnapshot = currentSnapshot;
            this.lastChangeUtc = now;
        }

        var elapsedSeconds = Math.Max(0.0, (now - this.lastChangeUtc).TotalSeconds);
        var reducedMotion = PluginServices.PluginInterface?.UiBuilder.ShouldUseReducedMotion ?? false;
        var pillPadding = BazookaLensTheme.Scaled(BasePillPadding, uiScale);
        var pillRounding = BazookaLensTheme.Scaled(BazookaLensTheme.PillRounding, uiScale);
        var labelMargin = BazookaLensTheme.Scaled(8f, uiScale);

        if (this.configuration.RegionEnabled && this.configuration.Region is { } rawRegion)
        {
            var clamped = RegionSelectionDefaults.ClampRegion(rawRegion, viewportWidth, viewportHeight);
            var rectMin = viewportPos + new Vector2(clamped.X, clamped.Y);
            var rectMax = rectMin + new Vector2(clamped.Width, clamped.Height);
            var viewportMax = viewportPos + viewportSize;

            var veilOpacity = Math.Clamp(this.configuration.PreviewVeilOpacity, 0f, 1f);
            if (veilOpacity > 0.001f)
            {
                var veil = ImGui.GetColorU32(new Vector4(0f, 0f, 0f, veilOpacity));
                drawList.AddRectFilled(viewportPos, new Vector2(viewportMax.X, rectMin.Y), veil);
                drawList.AddRectFilled(new Vector2(viewportPos.X, rectMax.Y), viewportMax, veil);
                drawList.AddRectFilled(new Vector2(viewportPos.X, rectMin.Y), new Vector2(rectMin.X, rectMax.Y), veil);
                drawList.AddRectFilled(new Vector2(rectMax.X, rectMin.Y), new Vector2(viewportMax.X, rectMax.Y), veil);
            }

            var border = ImGui.GetColorU32(BazookaLensTheme.FrameBorderPreview);
            var borderThickness = MathF.Max(1.5f, BazookaLensTheme.Scaled(2f, uiScale));
            drawList.AddRect(rectMin, rectMax, border, 0f, ImDrawFlags.None, borderThickness);

            DualStrokeGuideRenderer.DrawGuides(drawList, rectMin, rectMax, this.configuration, uiScale);

            var badgeAlpha = ComputeBadgeAlpha(elapsedSeconds, isFullFrameMode: false, reducedMotion);
            if (badgeAlpha > 0.005f)
            {
                var scale = CaptureScalePolicy.Normalize(this.configuration.Scale);
                var scaled = scale > 0 ? clamped.Scale(scale) : clamped;
                var scaleText = scale.ToString("0.00", CultureInfo.InvariantCulture);
                var badgeText = $"Preview \u00B7 {clamped.Width}\u00D7{clamped.Height} \u2192 {scaled.Width}\u00D7{scaled.Height} @ {scaleText}x";
                var badgeSize = ImGui.CalcTextSize(badgeText) + (pillPadding * 2f);
                var regionRect = UiScreenRect.FromMinMax(rectMin, rectMax);
                var viewportRect = UiScreenRect.FromPositionAndSize(viewportPos, viewportSize);
                var badgePos = RegionOverlayInput.ComputeLabelPosition(regionRect, viewportRect, badgeSize, labelMargin);

                DrawDarkPill(drawList, badgePos, badgeSize, pillPadding, pillRounding, badgeText, badgeAlpha);
            }

            return;
        }

        DualStrokeGuideRenderer.DrawGuides(drawList, viewportPos, viewportPos + viewportSize, this.configuration, uiScale);

        var fullFrameBadgeAlpha = ComputeBadgeAlpha(elapsedSeconds, isFullFrameMode: true, reducedMotion);
        if (fullFrameBadgeAlpha > 0.005f)
        {
            var pillText = this.configuration.GuideMode == GuideMode.None
                ? "Framing Preview \u00B7 Full Frame (Guides: None)"
                : "Framing Preview \u00B7 Full Frame";
            var pillSize = ImGui.CalcTextSize(pillText) + (pillPadding * 2f);
            var cornerPos = viewportPos + BazookaLensTheme.Scaled(BaseCornerOffset, uiScale);
            DrawDarkPill(drawList, cornerPos, pillSize, pillPadding, pillRounding, pillText, fullFrameBadgeAlpha);
        }
    }

    internal static float ComputeBadgeAlpha(double elapsedSeconds, bool isFullFrameMode, bool reducedMotion = false)
    {
        if (elapsedSeconds <= BadgeIdleHoldSeconds)
            return 1f;

        var targetAlpha = isFullFrameMode ? FullFrameBadgeIdleAlpha : RegionBadgeIdleAlpha;
        if (reducedMotion || BadgeFadeDurationSeconds <= 0.0)
            return targetAlpha;

        var progress = (float)Math.Clamp((elapsedSeconds - BadgeIdleHoldSeconds) / BadgeFadeDurationSeconds, 0.0, 1.0);
        return 1f + ((targetAlpha - 1f) * progress);
    }

    private PreviewBadgeStateSnapshot CaptureBadgeSnapshot()
    {
        return new PreviewBadgeStateSnapshot(
            this.configuration.RegionEnabled,
            this.configuration.Region,
            this.configuration.Scale,
            this.configuration.GuideMode,
            this.configuration.GridRows,
            this.configuration.GridColumns,
            this.configuration.GoldenSpiralOrientation);
    }

    private static void DrawDarkPill(
        ImDrawListPtr drawList,
        Vector2 position,
        Vector2 size,
        Vector2 padding,
        float rounding,
        string text,
        float alphaMultiplier)
    {
        var fill = ImGui.GetColorU32(BazookaLensTheme.ScaleAlpha(BazookaLensTheme.PillFill, alphaMultiplier));
        var border = ImGui.GetColorU32(BazookaLensTheme.ScaleAlpha(BazookaLensTheme.PillBorder, alphaMultiplier));
        var textColor = ImGui.GetColorU32(BazookaLensTheme.ScaleAlpha(BazookaLensTheme.PrimaryText, alphaMultiplier));

        drawList.AddRectFilled(position, position + size, fill, rounding);
        drawList.AddRect(position, position + size, border, rounding, ImDrawFlags.None, 1f);
        drawList.AddText(position + padding, textColor, text);
    }
}
