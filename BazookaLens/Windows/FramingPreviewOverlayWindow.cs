using System;
using System.Globalization;
using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.UI;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace BazookaLens.Windows;

internal sealed class FramingPreviewOverlayWindow : Window, IDisposable
{
    private const float PillRounding = 6f;
    private static readonly Vector2 PillPadding = new(10f, 6f);
    private static readonly Vector4 PillFillColor = new(12f / 255f, 14f / 255f, 18f / 255f, 0.84f);
    private static readonly Vector4 PillBorderColor = new(1f, 1f, 1f, 0.18f);
    private static readonly Vector4 PillTextColor = new(0.96f, 0.97f, 0.99f, 1f);

    private readonly Configuration configuration;
    private readonly OwnUiSuppressionController ownUiSuppressionController;
    private readonly RegionOverlayWindow regionOverlayWindow;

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
        var guideColor = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.42f));

        if (this.configuration.RegionEnabled && this.configuration.Region is { } rawRegion)
        {
            var clamped = RegionSelectionDefaults.ClampRegion(rawRegion, viewportWidth, viewportHeight);
            var rectMin = viewportPos + new Vector2(clamped.X, clamped.Y);
            var rectMax = rectMin + new Vector2(clamped.Width, clamped.Height);
            var viewportMax = viewportPos + viewportSize;

            var veil = ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.30f));
            var border = ImGui.GetColorU32(new Vector4(0.1f, 0.8f, 1f, 0.85f));

            drawList.AddRectFilled(viewportPos, new Vector2(viewportMax.X, rectMin.Y), veil);
            drawList.AddRectFilled(new Vector2(viewportPos.X, rectMax.Y), viewportMax, veil);
            drawList.AddRectFilled(new Vector2(viewportPos.X, rectMin.Y), new Vector2(rectMin.X, rectMax.Y), veil);
            drawList.AddRectFilled(new Vector2(rectMax.X, rectMin.Y), new Vector2(viewportMax.X, rectMax.Y), veil);
            drawList.AddRect(rectMin, rectMax, border, 0f, ImDrawFlags.None, 2f);

            this.DrawGuides(drawList, rectMin, rectMax, guideColor);

            var scale = CaptureScalePolicy.Normalize(this.configuration.Scale);
            var scaled = scale > 0 ? clamped.Scale(scale) : clamped;
            var scaleText = scale.ToString("0.00", CultureInfo.InvariantCulture);
            var badgeText = $"Preview \u00B7 {clamped.Width}\u00D7{clamped.Height} \u2192 {scaled.Width}\u00D7{scaled.Height} @ {scaleText}x";
            var badgeSize = ImGui.CalcTextSize(badgeText) + (PillPadding * 2f);
            var regionRect = UiScreenRect.FromMinMax(rectMin, rectMax);
            var viewportRect = UiScreenRect.FromPositionAndSize(viewportPos, viewportSize);
            var badgePos = clamped.Width >= badgeSize.X + 16f && clamped.Height >= badgeSize.Y + 16f
                ? rectMin + new Vector2(8f, 8f)
                : RegionOverlayInput.ComputeLabelPosition(regionRect, viewportRect, badgeSize);

            DrawDarkPill(drawList, badgePos, badgeSize, badgeText);
            return;
        }

        this.DrawGuides(drawList, viewportPos, viewportPos + viewportSize, guideColor);

        if (this.configuration.GuideMode == GuideMode.None)
        {
            const string pillText = "Framing Preview: Full Frame (Guides: None)";
            var pillSize = ImGui.CalcTextSize(pillText) + (PillPadding * 2f);
            DrawDarkPill(drawList, viewportPos + new Vector2(14f, 14f), pillSize, pillText);
        }
    }

    private void DrawGuides(ImDrawListPtr drawList, Vector2 rectMin, Vector2 rectMax, uint color)
    {
        var layout = GuideLayout.Create(
            this.configuration.GuideMode,
            this.configuration.GridColumns,
            this.configuration.GridRows);

        if (layout.Lines.Count == 0)
            return;

        drawList.PushClipRect(rectMin, rectMax, true);
        foreach (var line in layout.Lines)
        {
            if (line.Orientation == GuideLineOrientation.Vertical)
            {
                var x = rectMin.X + ((rectMax.X - rectMin.X) * line.NormalizedPosition);
                drawList.AddLine(new Vector2(x, rectMin.Y), new Vector2(x, rectMax.Y), color);
            }
            else
            {
                var y = rectMin.Y + ((rectMax.Y - rectMin.Y) * line.NormalizedPosition);
                drawList.AddLine(new Vector2(rectMin.X, y), new Vector2(rectMax.X, y), color);
            }
        }

        drawList.PopClipRect();
    }

    private static void DrawDarkPill(ImDrawListPtr drawList, Vector2 position, Vector2 size, string text)
    {
        drawList.AddRectFilled(position, position + size, ImGui.GetColorU32(PillFillColor), PillRounding);
        drawList.AddRect(position, position + size, ImGui.GetColorU32(PillBorderColor), PillRounding, ImDrawFlags.None, 1f);
        drawList.AddText(position + PillPadding, ImGui.GetColorU32(PillTextColor), text);
    }
}
