using System;
using System.Globalization;
using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.UI;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace BazookaLens.Windows;

internal sealed class RegionOverlayWindow : Window, IDisposable
{
    private const float AnchorSize = RegionOverlayInput.DefaultAnchorSize;
    private const float AnchorInset = RegionOverlayInput.DefaultAnchorInset;
    private const float AnchorBracketThickness = 3f;
    private const float AnchorCueBorderThickness = 1f;
    private const float EdgeTickLength = 28f;
    private const float EdgeTickThickness = 3f;
    private const float PillRounding = 6f;
    private const float ToolbarTopOffset = 12f;
    private const float ToolbarSectionGap = 8f;
    private const string HintText = "Click active ratio to flip W\u2194H \u00B7 Shift = Lock Ratio \u00B7 Right-click = Done";

    private static readonly Vector2 HudPillPadding = new(10f, 6f);
    private static readonly Vector2 ToolbarPillPadding = new(10f, 7f);
    private static readonly Vector2 ToolbarFramePadding = new(8f, 4f);
    private static readonly Vector2 ToolbarItemSpacing = new(6f, 5f);

    private static readonly Vector4 PillFillColor = new(12f / 255f, 14f / 255f, 18f / 255f, 0.84f);
    private static readonly Vector4 PillBorderColor = new(1f, 1f, 1f, 0.18f);
    private static readonly Vector4 PillTextColor = new(0.96f, 0.97f, 0.99f, 1f);
    private static readonly Vector4 HintTextColor = new(0.72f, 0.78f, 0.86f, 0.92f);
    private static readonly Vector4 ToolbarButtonColor = new(0.16f, 0.19f, 0.25f, 0.95f);
    private static readonly Vector4 ToolbarButtonHoveredColor = new(0.24f, 0.30f, 0.38f, 1f);
    private static readonly Vector4 ToolbarButtonActiveColor = new(0.10f, 0.52f, 0.72f, 1f);
    private static readonly Vector4 ToolbarActivePresetColor = new(0.11f, 0.42f, 0.58f, 0.96f);

    private readonly Configuration configuration;
    private readonly OwnUiSuppressionController ownUiSuppressionController;
    private RegionDragHandle? activeHandle;
    private RegionSelectionState? dragStartState;
    private Vector2 dragStartMousePos;
    private bool wasRightMousePressed;

    public RegionOverlayWindow(Configuration configuration, OwnUiSuppressionController ownUiSuppressionController)
        : base(
            "Bazooka Lens Region Overlay###BazookaLensRegionOverlay",
            ImGuiWindowFlags.NoDecoration |
            ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoResize |
            ImGuiWindowFlags.NoScrollbar |
            ImGuiWindowFlags.NoScrollWithMouse |
            ImGuiWindowFlags.NoBackground |
            ImGuiWindowFlags.NoBringToFrontOnFocus,
            forceMainWindow: true)
    {
        this.configuration = configuration;
        this.ownUiSuppressionController = ownUiSuppressionController;
        this.ShowCloseButton = false;
        this.RespectCloseHotkey = false;
        this.AllowClickthrough = false;
        this.IsClickthrough = false;
        this.DisableFadeInFadeOut = true;
        this.DisableWindowSounds = true;
    }

    public bool IsSuppressed => this.ownUiSuppressionController.IsSuppressed;

    public void Dispose()
    {
    }

    public void OpenEditor()
    {
        this.wasRightMousePressed = false;
        this.activeHandle = null;
        this.dragStartState = null;
        this.IsOpen = true;
        PluginServices.Log.Debug(
            "Region overlay opened: Region={Region}",
            this.configuration.Region?.ToString() ?? "<none>");
    }

    public void CloseEditor()
    {
        this.CloseEditor("Requested");
    }

    public void CloseEditorForCapture()
    {
        if (!this.IsOpen)
            return;

        this.CloseEditor("CaptureStarted");
    }

    private void CloseEditor(string reason)
    {
        this.configuration.Save();
        var wasOpen = this.IsOpen;
        this.IsOpen = false;
        this.activeHandle = null;
        this.dragStartState = null;
        this.wasRightMousePressed = false;
        PluginServices.Log.Debug(
            "Region overlay closed: Reason={Reason}, WasOpen={WasOpen}, Region={Region}",
            reason,
            wasOpen,
            this.configuration.Region?.ToString() ?? "<none>");
    }

    public override bool DrawConditions()
    {
        return !this.ownUiSuppressionController.IsSuppressed;
    }

    public override void PreDraw()
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(viewport.Size, ImGuiCond.Always);
    }

    public override void Draw()
    {
        if (this.TryCloseBeforeDrawing())
            return;

        var viewport = ImGui.GetMainViewport();
        var viewportPos = viewport.Pos;
        var viewportSize = viewport.Size;
        var viewportWidth = Math.Max(RegionSelectionState.MinRegionSizePixels, (int)viewportSize.X);
        var viewportHeight = Math.Max(RegionSelectionState.MinRegionSizePixels, (int)viewportSize.Y);

        if (this.configuration.Region is not { } region)
            return;

        var rectMin = viewportPos + new Vector2(region.X, region.Y);
        var rectMax = rectMin + new Vector2(region.Width, region.Height);
        var regionRect = UiScreenRect.FromMinMax(rectMin, rectMax);
        var mousePos = ImGui.GetMousePos();
        var drawList = ImGui.GetWindowDrawList();

        ImGui.SetCursorScreenPos(viewportPos);
        ImGui.InvisibleButton("##BazookaLensRegionOverlayInputSurface", viewportSize);
        ImGui.SetItemAllowOverlap();

        var toolbarLayout = ComputeToolbarLayout(viewportPos, viewportSize);
        var hoveredHandle = this.activeHandle is null && !toolbarLayout.PillRect.Contains(mousePos)
            ? RegionOverlayInput.ResolveHandle(mousePos, regionRect, AnchorSize, AnchorInset)
            : null;

        this.DrawOverlay(
            drawList,
            viewportPos,
            viewportSize,
            rectMin,
            rectMax,
            regionRect,
            region,
            hoveredHandle,
            toolbarLayout.PillRect);

        var closedByToolbar = this.DrawToolbar(
            drawList,
            viewportWidth,
            viewportHeight,
            region,
            toolbarLayout,
            out var anyToolbarItemHovered);

        if (closedByToolbar)
            return;

        if (this.activeHandle is null && anyToolbarItemHovered)
            hoveredHandle = null;

        SetCursorForHandle(this.activeHandle ?? hoveredHandle);
        this.UpdateInput(
            viewportWidth,
            viewportHeight,
            hoveredHandle,
            toolbarBlocked: toolbarLayout.PillRect.Contains(mousePos) || anyToolbarItemHovered);
    }

    private void DrawOverlay(
        ImDrawListPtr drawList,
        Vector2 viewportPos,
        Vector2 viewportSize,
        Vector2 rectMin,
        Vector2 rectMax,
        UiScreenRect regionRect,
        CaptureRegion region,
        RegionDragHandle? hoveredHandle,
        UiScreenRect toolbarRect)
    {
        var viewportMax = viewportPos + viewportSize;
        var dim = ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.58f));
        var border = ImGui.GetColorU32(new Vector4(0.1f, 0.8f, 1f, 1f));
        var anchorCue = ImGui.GetColorU32(new Vector4(0.1f, 0.8f, 1f, 0.12f));
        var anchorCueHovered = ImGui.GetColorU32(new Vector4(0.1f, 0.8f, 1f, 0.28f));
        var anchorCueBorder = ImGui.GetColorU32(new Vector4(0.1f, 0.8f, 1f, 0.48f));
        var edgeTickColor = ImGui.GetColorU32(new Vector4(0.1f, 0.8f, 1f, 0.82f));
        var edgeTickActiveColor = ImGui.GetColorU32(new Vector4(0.85f, 0.98f, 1f, 1f));
        var guide = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.42f));
        var highlightedHandle = this.activeHandle ?? hoveredHandle;

        drawList.AddRectFilled(viewportPos, new Vector2(viewportMax.X, rectMin.Y), dim);
        drawList.AddRectFilled(new Vector2(viewportPos.X, rectMax.Y), viewportMax, dim);
        drawList.AddRectFilled(new Vector2(viewportPos.X, rectMin.Y), new Vector2(rectMin.X, rectMax.Y), dim);
        drawList.AddRectFilled(new Vector2(rectMax.X, rectMin.Y), new Vector2(viewportMax.X, rectMax.Y), dim);
        drawList.AddRect(rectMin, rectMax, border, 0f, ImDrawFlags.None, 2f);

        this.DrawGuides(drawList, rectMin, rectMax, guide);

        foreach (var (zone, handle) in RegionOverlayInput.CreateEdgeZones(regionRect, AnchorSize, RegionOverlayInput.DefaultEdgeThickness))
        {
            var isHighlighted = highlightedHandle == handle;
            if (isHighlighted)
                DrawFilledRect(drawList, zone, anchorCueHovered);

            DrawEdgeTick(drawList, regionRect, handle, isHighlighted ? edgeTickActiveColor : edgeTickColor);
        }

        foreach (var (zone, handle) in CornerHitZones(rectMin, rectMax))
        {
            DrawAnchorCue(drawList, zone, highlightedHandle == handle ? anchorCueHovered : anchorCue, anchorCueBorder);
            DrawAnchorBracket(drawList, zone, handle, border, AnchorBracketThickness);
        }

        this.DrawDimensionHudPill(drawList, viewportPos, viewportSize, regionRect, region, toolbarRect);
    }

    private void DrawDimensionHudPill(
        ImDrawListPtr drawList,
        Vector2 viewportPos,
        Vector2 viewportSize,
        UiScreenRect regionRect,
        CaptureRegion region,
        UiScreenRect toolbarRect)
    {
        var scale = CaptureScalePolicy.Normalize(this.configuration.Scale);
        var scaled = scale > 0 ? region.Scale(scale) : region;
        var aspectLabel = RegionAspectPreset.FormatAspectRatio(region.Width, region.Height);
        var scaleText = scale.ToString("0.00", CultureInfo.InvariantCulture);
        var hudText = $"{region.Width}\u00D7{region.Height} ({aspectLabel}) \u2192 {scaled.Width}\u00D7{scaled.Height} @ {scaleText}x";

        var textSize = ImGui.CalcTextSize(hudText);
        var pillSize = textSize + (HudPillPadding * 2f);
        var viewportRect = UiScreenRect.FromPositionAndSize(viewportPos, viewportSize);
        var labelPos = RegionOverlayInput.ComputeLabelPosition(regionRect, viewportRect, pillSize);
        var labelRect = UiScreenRect.FromPositionAndSize(labelPos, pillSize);

        if (RectsOverlap(labelRect, toolbarRect))
        {
            var belowToolbarTop = toolbarRect.Bottom;
            var usableHeight = MathF.Max(1f, viewportRect.Bottom - belowToolbarTop);
            var usableViewport = new UiScreenRect(viewportRect.X, belowToolbarTop, viewportRect.Width, usableHeight);
            labelPos = RegionOverlayInput.ComputeLabelPosition(regionRect, usableViewport, pillSize);
        }

        DrawDarkPill(drawList, labelPos, pillSize, HudPillPadding, hudText, PillTextColor);
    }

    private bool DrawToolbar(
        ImDrawListPtr drawList,
        int viewportWidth,
        int viewportHeight,
        CaptureRegion currentRegion,
        ToolbarLayout layout,
        out bool anyItemHovered)
    {
        anyItemHovered = false;
        var closed = false;

        var pillMin = new Vector2(layout.PillRect.X, layout.PillRect.Y);
        var pillMax = new Vector2(layout.PillRect.Right, layout.PillRect.Bottom);
        drawList.AddRectFilled(pillMin, pillMax, ImGui.GetColorU32(PillFillColor), PillRounding);
        drawList.AddRect(pillMin, pillMax, ImGui.GetColorU32(PillBorderColor), PillRounding, ImDrawFlags.None, 1f);

        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, ToolbarFramePadding);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4f);
        ImGui.PushStyleColor(ImGuiCol.Button, ToolbarButtonColor);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ToolbarButtonHoveredColor);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ToolbarButtonActiveColor);
        ImGui.PushStyleColor(ImGuiCol.Text, PillTextColor);

        var cursorX = layout.Row1StartX;
        var rowY = layout.Row1StartY;

        if (DrawToolbarButton("Done##RegionOverlayDone", ref cursorX, rowY, layout.DoneWidth, ref anyItemHovered))
        {
            this.CloseEditor("ToolbarDone");
            closed = true;
        }

        cursorX += ToolbarItemSpacing.X;
        if (!closed && DrawToolbarButton("Center##RegionOverlayCenter", ref cursorX, rowY, layout.CenterWidth, ref anyItemHovered))
        {
            var centered = new RegionSelectionState(currentRegion.X, currentRegion.Y, currentRegion.Width, currentRegion.Height)
                .CenterInViewport(viewportWidth, viewportHeight);
            this.ApplyRegionChange(new CaptureRegion(centered.X, centered.Y, centered.Width, centered.Height));
        }

        cursorX += ToolbarItemSpacing.X;
        if (!closed && DrawToolbarButton("Reset 75%##RegionOverlayReset", ref cursorX, rowY, layout.ResetWidth, ref anyItemHovered))
        {
            this.ApplyRegionChange(RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight));
        }

        cursorX += ToolbarItemSpacing.X + ToolbarSectionGap;
        var separatorX = cursorX - (ToolbarSectionGap * 0.5f) - (ToolbarItemSpacing.X * 0.5f);
        drawList.AddLine(
            new Vector2(separatorX, rowY + 3f),
            new Vector2(separatorX, rowY + layout.ButtonHeight - 3f),
            ImGui.GetColorU32(PillBorderColor),
            1f);

        var ratioPresets = RegionAspectPreset.RatioPresets;
        for (var i = 0; i < ratioPresets.Count; i++)
        {
            var preset = ratioPresets[i];
            var state = preset.GetDisplayState(currentRegion);
            var width = layout.AspectWidths[i];

            if (state.IsActive)
                ImGui.PushStyleColor(ImGuiCol.Button, ToolbarActivePresetColor);

            if (!closed && DrawToolbarButton(
                $"{state.DisplayLabel}##RegionOverlayAspect_{preset.Label}",
                ref cursorX,
                rowY,
                width,
                ref anyItemHovered,
                preset.BuildTooltip(state)))
            {
                this.ApplyRegionChange(RegionAspectPreset.ApplyOrFlip(this.configuration.Region, preset, viewportWidth, viewportHeight));
            }

            if (state.IsActive)
                ImGui.PopStyleColor();

            cursorX += ToolbarItemSpacing.X;
        }

        ImGui.PopStyleColor(4);
        ImGui.PopStyleVar(2);

        drawList.AddText(new Vector2(layout.HintStartX, layout.HintStartY), ImGui.GetColorU32(HintTextColor), HintText);
        return closed;
    }

    private static bool DrawToolbarButton(
        string imguiLabel,
        ref float cursorX,
        float rowY,
        float width,
        ref bool anyItemHovered,
        string? tooltip = null)
    {
        ImGui.SetCursorScreenPos(new Vector2(cursorX, rowY));
        var clicked = ImGui.Button(imguiLabel, new Vector2(width, 0f));
        var hovered = ImGui.IsItemHovered();
        anyItemHovered |= hovered || ImGui.IsItemActive();
        if (tooltip is not null && hovered)
            ImGui.SetTooltip(tooltip);
        cursorX += width;
        return clicked;
    }

    private void ApplyRegionChange(CaptureRegion region)
    {
        this.configuration.Region = region;
        this.configuration.RegionEnabled = true;
        this.configuration.Save();
    }

    private void DrawGuides(ImDrawListPtr drawList, Vector2 rectMin, Vector2 rectMax, uint color)
    {
        drawList.PushClipRect(rectMin, rectMax, true);
        foreach (var line in GuideLayout.Create(this.configuration.GuideMode, this.configuration.GridColumns, this.configuration.GridRows).Lines)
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

    private void UpdateInput(int viewportWidth, int viewportHeight, RegionDragHandle? hoveredHandle, bool toolbarBlocked)
    {
        if (this.activeHandle is null && !toolbarBlocked && hoveredHandle is not null && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            var current = this.configuration.Region!.Value;
            this.activeHandle = hoveredHandle.Value;
            this.dragStartState = new RegionSelectionState(current.X, current.Y, current.Width, current.Height);
            this.dragStartMousePos = ImGui.GetMousePos();
        }

        if (this.activeHandle is not null && this.dragStartState is { } startState && ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            var mouse = ImGui.GetMousePos();
            var totalDelta = mouse - this.dragStartMousePos;
            var dx = (int)MathF.Round(totalDelta.X);
            var dy = (int)MathF.Round(totalDelta.Y);

            double? lockedAspectRatio = ImGui.GetIO().KeyShift &&
                IsCornerHandle(this.activeHandle.Value) &&
                startState.Height > 0
                    ? startState.Width / (double)startState.Height
                    : null;

            var next = startState.ApplyDrag(
                this.activeHandle.Value,
                dx,
                dy,
                viewportWidth,
                viewportHeight,
                lockedAspectRatio);
            this.configuration.Region = new CaptureRegion(next.X, next.Y, next.Width, next.Height);
            this.configuration.RegionEnabled = true;
        }

        if (this.activeHandle is not null && ImGui.IsMouseReleased(ImGuiMouseButton.Left))
        {
            this.configuration.Save();
            this.activeHandle = null;
            this.dragStartState = null;
        }
    }

    private bool TryCloseBeforeDrawing()
    {
        var decision = RegionOverlayInput.DecideCloseBeforeDraw(
            ImGui.IsMouseDown(ImGuiMouseButton.Right),
            this.wasRightMousePressed);
        this.wasRightMousePressed = decision.NextWasRightPressed;
        if (!decision.ShouldCloseBeforeDraw)
            return false;

        this.CloseEditor("RightClick");
        return !decision.ShouldDrawOverlay;
    }

    private static bool IsCornerHandle(RegionDragHandle handle)
    {
        return handle is RegionDragHandle.TopLeft
            or RegionDragHandle.TopRight
            or RegionDragHandle.BottomLeft
            or RegionDragHandle.BottomRight;
    }

    private static void SetCursorForHandle(RegionDragHandle? handle)
    {
        if (handle is null)
            return;

        var cursor = handle.Value switch
        {
            RegionDragHandle.TopLeft or RegionDragHandle.BottomRight => ImGuiMouseCursor.ResizeNwse,
            RegionDragHandle.TopRight or RegionDragHandle.BottomLeft => ImGuiMouseCursor.ResizeNesw,
            RegionDragHandle.Top or RegionDragHandle.Bottom => ImGuiMouseCursor.ResizeNs,
            RegionDragHandle.Left or RegionDragHandle.Right => ImGuiMouseCursor.ResizeEw,
            RegionDragHandle.Move => ImGuiMouseCursor.ResizeAll,
            _ => ImGuiMouseCursor.Arrow,
        };

        ImGui.SetMouseCursor(cursor);
    }

    private static (UiScreenRect Zone, RegionDragHandle Handle)[] CornerHitZones(Vector2 rectMin, Vector2 rectMax)
    {
        return RegionOverlayInput.CreateAnchorZones(UiScreenRect.FromMinMax(rectMin, rectMax), AnchorSize, AnchorInset);
    }

    private static void DrawEdgeTick(ImDrawListPtr drawList, UiScreenRect regionRect, RegionDragHandle handle, uint color)
    {
        var halfThickness = EdgeTickThickness * 0.5f;
        switch (handle)
        {
            case RegionDragHandle.Top:
            case RegionDragHandle.Bottom:
            {
                var length = MathF.Min(EdgeTickLength, MathF.Max(6f, regionRect.Width - (AnchorSize * 2f) - 8f));
                var midX = regionRect.X + (regionRect.Width * 0.5f);
                var y = handle == RegionDragHandle.Top ? regionRect.Y : regionRect.Bottom;
                drawList.AddRectFilled(
                    new Vector2(midX - (length * 0.5f), y - halfThickness),
                    new Vector2(midX + (length * 0.5f), y + halfThickness),
                    color,
                    1.5f);
                break;
            }
            case RegionDragHandle.Left:
            case RegionDragHandle.Right:
            {
                var length = MathF.Min(EdgeTickLength, MathF.Max(6f, regionRect.Height - (AnchorSize * 2f) - 8f));
                var midY = regionRect.Y + (regionRect.Height * 0.5f);
                var x = handle == RegionDragHandle.Left ? regionRect.X : regionRect.Right;
                drawList.AddRectFilled(
                    new Vector2(x - halfThickness, midY - (length * 0.5f)),
                    new Vector2(x + halfThickness, midY + (length * 0.5f)),
                    color,
                    1.5f);
                break;
            }
        }
    }

    private static void DrawAnchorBracket(
        ImDrawListPtr drawList,
        UiScreenRect zone,
        RegionDragHandle handle,
        uint color,
        float thickness)
    {
        foreach (var segment in RegionOverlayInput.CreateAnchorBracketSegments(zone, handle, thickness))
            DrawFilledRect(drawList, segment, color);
    }

    private static void DrawAnchorCue(ImDrawListPtr drawList, UiScreenRect zone, uint fill, uint border)
    {
        var min = new Vector2(zone.X, zone.Y);
        var max = new Vector2(zone.Right, zone.Bottom);
        drawList.AddRectFilled(min, max, fill, 1f);

        foreach (var segment in CreateInsideRectSegments(zone, AnchorCueBorderThickness))
            DrawFilledRect(drawList, segment, border);
    }

    private static UiScreenRect[] CreateInsideRectSegments(UiScreenRect zone, float thickness)
    {
        var line = MathF.Min(MathF.Max(1f, thickness), MathF.Min(zone.Width, zone.Height));

        return
        [
            new UiScreenRect(zone.X, zone.Y, zone.Width, line),
            new UiScreenRect(zone.X, zone.Bottom - line, zone.Width, line),
            new UiScreenRect(zone.X, zone.Y, line, zone.Height),
            new UiScreenRect(zone.Right - line, zone.Y, line, zone.Height),
        ];
    }

    private static void DrawFilledRect(ImDrawListPtr drawList, UiScreenRect rect, uint color)
    {
        drawList.AddRectFilled(
            new Vector2(rect.X, rect.Y),
            new Vector2(rect.Right, rect.Bottom),
            color);
    }

    private static void DrawDarkPill(
        ImDrawListPtr drawList,
        Vector2 position,
        Vector2 size,
        Vector2 padding,
        string text,
        Vector4 textColor)
    {
        drawList.AddRectFilled(position, position + size, ImGui.GetColorU32(PillFillColor), PillRounding);
        drawList.AddRect(position, position + size, ImGui.GetColorU32(PillBorderColor), PillRounding, ImDrawFlags.None, 1f);
        drawList.AddText(position + padding, ImGui.GetColorU32(textColor), text);
    }

    private static bool RectsOverlap(UiScreenRect a, UiScreenRect b)
    {
        return a.X < b.Right && a.Right > b.X && a.Y < b.Bottom && a.Bottom > b.Y;
    }

    private static ToolbarLayout ComputeToolbarLayout(Vector2 viewportPos, Vector2 viewportSize)
    {
        var doneWidth = MeasureButtonWidth("Done");
        var centerWidth = MeasureButtonWidth("Center");
        var resetWidth = MeasureButtonWidth("Reset 75%");
        var ratioPresets = RegionAspectPreset.RatioPresets;
        var aspectWidths = new float[ratioPresets.Count];
        var aspectRowWidth = 0f;
        for (var i = 0; i < ratioPresets.Count; i++)
        {
            var preset = ratioPresets[i];
            var flippedWidth = preset.FlippedLabel is not null ? MeasureButtonWidth(preset.FlippedLabel) : 0f;
            aspectWidths[i] = MathF.Max(MeasureButtonWidth(preset.Label), flippedWidth);
            aspectRowWidth += aspectWidths[i];
            if (i > 0)
                aspectRowWidth += ToolbarItemSpacing.X;
        }

        var row1Width = doneWidth + ToolbarItemSpacing.X +
            centerWidth + ToolbarItemSpacing.X +
            resetWidth + ToolbarItemSpacing.X +
            ToolbarSectionGap +
            aspectRowWidth;

        var hintSize = ImGui.CalcTextSize(HintText);
        var contentWidth = MathF.Max(row1Width, hintSize.X);
        var buttonHeight = ImGui.CalcTextSize("Done").Y + (ToolbarFramePadding.Y * 2f);
        var pillWidth = contentWidth + (ToolbarPillPadding.X * 2f);
        var pillHeight = buttonHeight + ToolbarItemSpacing.Y + hintSize.Y + (ToolbarPillPadding.Y * 2f);

        var pillX = viewportPos.X + MathF.Max(8f, (viewportSize.X - pillWidth) * 0.5f);
        var pillY = viewportPos.Y + ToolbarTopOffset;
        var pillRect = new UiScreenRect(pillX, pillY, pillWidth, pillHeight);

        var row1StartX = pillX + ToolbarPillPadding.X + ((contentWidth - row1Width) * 0.5f);
        var row1StartY = pillY + ToolbarPillPadding.Y;
        var hintStartX = pillX + ToolbarPillPadding.X + ((contentWidth - hintSize.X) * 0.5f);
        var hintStartY = row1StartY + buttonHeight + ToolbarItemSpacing.Y;

        return new ToolbarLayout(
            pillRect,
            row1StartX,
            row1StartY,
            buttonHeight,
            doneWidth,
            centerWidth,
            resetWidth,
            aspectWidths,
            hintStartX,
            hintStartY);
    }

    private static float MeasureButtonWidth(string label)
    {
        return ImGui.CalcTextSize(label).X + (ToolbarFramePadding.X * 2f);
    }

    private readonly record struct ToolbarLayout(
        UiScreenRect PillRect,
        float Row1StartX,
        float Row1StartY,
        float ButtonHeight,
        float DoneWidth,
        float CenterWidth,
        float ResetWidth,
        float[] AspectWidths,
        float HintStartX,
        float HintStartY);
}
