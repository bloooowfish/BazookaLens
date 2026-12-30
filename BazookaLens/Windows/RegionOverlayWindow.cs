using System;
using System.Globalization;
using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.UI;
using BazookaLens.UI.Theme;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace BazookaLens.Windows;

internal sealed class RegionOverlayWindow : Window, IDisposable
{
    private const ImGuiWindowFlags BaseWindowFlags =
        ImGuiWindowFlags.NoDecoration |
        ImGuiWindowFlags.NoSavedSettings |
        ImGuiWindowFlags.NoMove |
        ImGuiWindowFlags.NoResize |
        ImGuiWindowFlags.NoScrollbar |
        ImGuiWindowFlags.NoScrollWithMouse |
        ImGuiWindowFlags.NoBackground |
        ImGuiWindowFlags.NoBringToFrontOnFocus;

    private const ImGuiWindowFlags ClickThroughFlags =
        ImGuiWindowFlags.NoInputs |
        ImGuiWindowFlags.NoMouseInputs;

    private const float AnchorBracketThicknessLogical = 3f;
    private const float AnchorCueBorderThicknessLogical = 1f;
    private const float EdgeTickLengthLogical = 28f;
    private const float EdgeTickThicknessLogical = 3f;
    private const int CenterGripCircleSegments = 32;
    private const int NudgeStepPixels = 1;
    private const int FastNudgeStepPixels = 10;

    private static readonly Vector2 HudPillPaddingLogical = new(10f, 6f);

    private readonly Configuration configuration;
    private readonly OwnUiSuppressionController ownUiSuppressionController;
    private readonly Func<bool>? isExternalTextInputActive;
    private readonly Func<Vector2, bool>? isPointerBlockedByUi;
    private readonly RegionUndoStack undoStack = new();

    private CaptureRegion? initialRegionSnapshot;
    private bool initialRegionEnabled;
    private RegionDragHandle? activeHandle;
    private RegionSelectionState? dragStartState;
    private Vector2 dragStartMousePos;
    private int? activeSnapGuideX;
    private int? activeSnapGuideY;
    private OverlayFrameContext? currentFrame;

    public RegionOverlayWindow(
        Configuration configuration,
        OwnUiSuppressionController ownUiSuppressionController,
        Func<bool>? isExternalTextInputActive = null,
        Func<Vector2, bool>? isPointerBlockedByUi = null)
        : base(
            "Bazooka Lens Region Overlay###BazookaLensRegionOverlay",
            BaseWindowFlags,
            forceMainWindow: true)
    {
        this.configuration = configuration;
        this.ownUiSuppressionController = ownUiSuppressionController;
        this.isExternalTextInputActive = isExternalTextInputActive;
        this.isPointerBlockedByUi = isPointerBlockedByUi;
        this.ShowCloseButton = false;
        this.RespectCloseHotkey = false;
        this.AllowClickthrough = false;
        this.IsClickthrough = false;
        this.DisableFadeInFadeOut = true;
        this.DisableWindowSounds = true;
    }

    public event Action? EditorOpened;

    public event Action? EditorClosed;

    public bool IsSuppressed => this.ownUiSuppressionController.IsSuppressed;

    public bool IsDraggingHandle => this.activeHandle is not null;

    public bool CanUndo => this.undoStack.CanUndo;

    public void Dispose()
    {
    }

    public void OpenEditor()
    {
        this.initialRegionSnapshot = this.configuration.Region;
        this.initialRegionEnabled = this.configuration.RegionEnabled;
        this.undoStack.Clear();
        this.ResetTransientState();
        this.IsOpen = true;
        PluginServices.Log?.Debug(
            "Region overlay opened: Region={Region}",
            this.configuration.Region?.ToString() ?? "<none>");
        this.EditorOpened?.Invoke();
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

    public void CancelEditor()
    {
        var wasOpen = this.IsOpen;
        this.configuration.Region = this.initialRegionSnapshot;
        this.configuration.RegionEnabled = this.initialRegionEnabled;
        this.IsOpen = false;
        this.undoStack.Clear();
        this.ResetTransientState();
        PluginServices.Log?.Debug(
            "Region overlay canceled: WasOpen={WasOpen}, RestoredRegion={Region}, RestoredEnabled={Enabled}",
            wasOpen,
            this.configuration.Region?.ToString() ?? "<none>",
            this.configuration.RegionEnabled);
        if (wasOpen)
            this.EditorClosed?.Invoke();
    }

    private void CloseEditor(string reason)
    {
        this.configuration.Save();
        var wasOpen = this.IsOpen;
        this.IsOpen = false;
        this.undoStack.Clear();
        this.ResetTransientState();
        PluginServices.Log?.Debug(
            "Region overlay closed: Reason={Reason}, WasOpen={WasOpen}, Region={Region}",
            reason,
            wasOpen,
            this.configuration.Region?.ToString() ?? "<none>");
        if (wasOpen)
            this.EditorClosed?.Invoke();
    }

    private void ResetTransientState()
    {
        this.activeHandle = null;
        this.dragStartState = null;
        this.activeSnapGuideX = null;
        this.activeSnapGuideY = null;
        this.currentFrame = null;
        this.Flags = BaseWindowFlags;
    }

    public override bool DrawConditions()
    {
        return !this.ownUiSuppressionController.IsSuppressed;
    }

    public override void PreDraw()
    {
        var viewport = ImGui.GetMainViewport();
        var viewportPos = viewport.Pos;
        var viewportSize = viewport.Size;
        ImGui.SetNextWindowPos(viewportPos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(viewportSize, ImGuiCond.Always);

        if (this.configuration.Region is not { } rawRegion)
        {
            this.currentFrame = null;
            this.Flags = BaseWindowFlags | ClickThroughFlags;
            return;
        }

        var uiScale = BazookaLensTheme.UiScale;
        var viewportWidth = Math.Max(RegionSelectionState.MinRegionSizePixels, (int)viewportSize.X);
        var viewportHeight = Math.Max(RegionSelectionState.MinRegionSizePixels, (int)viewportSize.Y);
        var clamped = RegionSelectionDefaults.ClampRegion(rawRegion, viewportWidth, viewportHeight);

        var rectMin = viewportPos + new Vector2(clamped.X, clamped.Y);
        var rectMax = rectMin + new Vector2(clamped.Width, clamped.Height);
        var regionRect = UiScreenRect.FromMinMax(rectMin, rectMax);
        var viewportRect = UiScreenRect.FromPositionAndSize(viewportPos, viewportSize);

        var anchorSize = BazookaLensTheme.Scaled(RegionOverlayInput.DefaultAnchorSize, uiScale);
        var anchorInset = BazookaLensTheme.Scaled(RegionOverlayInput.DefaultAnchorInset, uiScale);
        var edgeThickness = BazookaLensTheme.Scaled(RegionOverlayInput.DefaultEdgeThickness, uiScale);
        var centerHandleSize = BazookaLensTheme.Scaled(RegionOverlayInput.DefaultCenterHandleSize, uiScale);

        var mousePos = ImGui.GetMousePos();
        var pointerBlocked = this.activeHandle is null && (this.isPointerBlockedByUi?.Invoke(mousePos) == true);

        var hoveredHandle = this.activeHandle is null && !pointerBlocked
            ? RegionOverlayInput.ResolveHandle(mousePos, regionRect, anchorSize, anchorInset, edgeThickness, centerHandleSize)
            : null;

        var shouldCaptureMouse = RegionOverlayInput.ShouldCaptureMouse(
            hasActiveHandle: this.activeHandle is not null,
            hoveredHandle: hoveredHandle,
            isPointerBlockedByUi: pointerBlocked);

        this.Flags = shouldCaptureMouse
            ? BaseWindowFlags
            : BaseWindowFlags | ClickThroughFlags;

        this.currentFrame = new OverlayFrameContext(
            viewportPos,
            viewportSize,
            viewportWidth,
            viewportHeight,
            uiScale,
            clamped,
            rectMin,
            rectMax,
            regionRect,
            viewportRect,
            anchorSize,
            anchorInset,
            edgeThickness,
            centerHandleSize,
            pointerBlocked,
            hoveredHandle,
            shouldCaptureMouse);
    }

    public override void Draw()
    {
        if (this.currentFrame is not { } frame)
            return;

        if (this.configuration.Region is not { } currentRegion)
            return;

        var drawList = ImGui.GetWindowDrawList();
        var hoveredHandle = frame.HoveredHandle;

        // Only submit an invisible capture surface when actively dragging or hovering a handle (never fullscreen when idle).
        if (this.activeHandle is not null)
        {
            ImGui.SetCursorScreenPos(frame.ViewportPos);
            ImGui.InvisibleButton("##BazookaLensRegionOverlayDragLock", frame.ViewportSize);
        }
        else if (hoveredHandle is { } hovered && !frame.IsPointerBlockedByUi)
        {
            var handleZone = GetHandleZone(
                frame.RegionRect,
                hovered,
                frame.AnchorSize,
                frame.AnchorInset,
                frame.EdgeThickness,
                frame.CenterHandleSize);
            ImGui.SetCursorScreenPos(new Vector2(handleZone.X, handleZone.Y));
            ImGui.InvisibleButton(
                "##BazookaLensRegionOverlayHandleHit",
                new Vector2(MathF.Max(1f, handleZone.Width), MathF.Max(1f, handleZone.Height)));
        }

        this.DrawOverlay(drawList, frame, currentRegion, hoveredHandle);

        SetCursorForHandle(this.activeHandle ?? hoveredHandle);
        this.UpdateMouseDrag(
            frame.ViewportWidth,
            frame.ViewportHeight,
            frame.ClampedRegion,
            hoveredHandle,
            pointerBlocked: frame.IsPointerBlockedByUi);
        this.HandleKeyboardShortcuts(frame.ViewportWidth, frame.ViewportHeight);
    }

    private void DrawOverlay(
        ImDrawListPtr drawList,
        OverlayFrameContext frame,
        CaptureRegion region,
        RegionDragHandle? hoveredHandle)
    {
        var viewportPos = frame.ViewportPos;
        var viewportMax = viewportPos + frame.ViewportSize;
        var rectMin = frame.RectMin;
        var rectMax = frame.RectMax;
        var regionRect = frame.RegionRect;
        var uiScale = frame.UiScale;

        var veilOpacity = Math.Clamp(this.configuration.OverlayVeilOpacity, 0f, 1f);
        if (veilOpacity > 0.001f)
        {
            var dim = ImGui.GetColorU32(new Vector4(0f, 0f, 0f, veilOpacity));
            drawList.AddRectFilled(viewportPos, new Vector2(viewportMax.X, rectMin.Y), dim);
            drawList.AddRectFilled(new Vector2(viewportPos.X, rectMax.Y), viewportMax, dim);
            drawList.AddRectFilled(new Vector2(viewportPos.X, rectMin.Y), new Vector2(rectMin.X, rectMax.Y), dim);
            drawList.AddRectFilled(new Vector2(rectMax.X, rectMin.Y), new Vector2(viewportMax.X, rectMax.Y), dim);
        }

        var border = ImGui.GetColorU32(BazookaLensTheme.FrameBorder);
        var anchorCue = ImGui.GetColorU32(BazookaLensTheme.AnchorCue);
        var anchorCueHovered = ImGui.GetColorU32(BazookaLensTheme.AnchorCueHovered);
        var anchorCueBorder = ImGui.GetColorU32(BazookaLensTheme.AnchorCueBorder);
        var edgeTickColor = ImGui.GetColorU32(BazookaLensTheme.EdgeTick);
        var edgeTickActiveColor = ImGui.GetColorU32(BazookaLensTheme.EdgeTickActive);
        var highlightedHandle = this.activeHandle ?? hoveredHandle;

        var borderThickness = MathF.Max(1.5f, BazookaLensTheme.Scaled(2f, uiScale));
        drawList.AddRect(rectMin, rectMax, border, 0f, ImDrawFlags.None, borderThickness);

        DualStrokeGuideRenderer.DrawGuides(drawList, rectMin, rectMax, this.configuration, uiScale);

        if (this.activeHandle is not null)
            this.DrawSnapGuides(drawList, viewportPos, viewportMax, uiScale);

        var edgeTickLength = BazookaLensTheme.Scaled(EdgeTickLengthLogical, uiScale);
        var edgeTickThickness = BazookaLensTheme.Scaled(EdgeTickThicknessLogical, uiScale);
        foreach (var (zone, handle) in RegionOverlayInput.CreateEdgeZones(regionRect, frame.AnchorSize, frame.EdgeThickness))
        {
            var isHighlighted = highlightedHandle == handle;
            if (isHighlighted)
                DrawFilledRect(drawList, zone, anchorCueHovered);

            DrawEdgeTick(drawList, regionRect, handle, frame.AnchorSize, edgeTickLength, edgeTickThickness, isHighlighted ? edgeTickActiveColor : edgeTickColor);
        }

        var bracketThickness = BazookaLensTheme.Scaled(AnchorBracketThicknessLogical, uiScale);
        var cueBorderThickness = MathF.Max(1f, BazookaLensTheme.Scaled(AnchorCueBorderThicknessLogical, uiScale));
        foreach (var (zone, handle) in RegionOverlayInput.CreateAnchorZones(regionRect, frame.AnchorSize, frame.AnchorInset))
        {
            DrawAnchorCue(drawList, zone, highlightedHandle == handle ? anchorCueHovered : anchorCue, anchorCueBorder, cueBorderThickness);
            DrawAnchorBracket(drawList, zone, handle, border, bracketThickness);
        }

        DrawCenterMoveHandle(
            drawList,
            regionRect,
            frame.AnchorSize,
            frame.EdgeThickness,
            frame.CenterHandleSize,
            uiScale,
            isHighlighted: highlightedHandle == RegionDragHandle.Move);

        // Show compact live dimension HUD pill while dragging (the stationary edit bar hides during drag).
        if (this.activeHandle is not null)
            this.DrawDragDimensionPill(drawList, frame, region);
    }

    private void DrawSnapGuides(ImDrawListPtr drawList, Vector2 viewportPos, Vector2 viewportMax, float uiScale)
    {
        if (this.activeSnapGuideX is null && this.activeSnapGuideY is null)
            return;

        var shadowColor = ImGui.GetColorU32(BazookaLensTheme.GuideShadow);
        var snapColor = ImGui.GetColorU32(BazookaLensTheme.SnapGuideLine);
        var shadowThickness = MathF.Max(1f, BazookaLensTheme.Scaled(3f, uiScale));
        var lineThickness = MathF.Max(1f, BazookaLensTheme.Scaled(1.5f, uiScale));

        if (this.activeSnapGuideX is { } snapX)
        {
            var x = viewportPos.X + snapX;
            var p0 = new Vector2(x, viewportPos.Y);
            var p1 = new Vector2(x, viewportMax.Y);
            drawList.AddLine(p0, p1, shadowColor, shadowThickness);
            drawList.AddLine(p0, p1, snapColor, lineThickness);
        }

        if (this.activeSnapGuideY is { } snapY)
        {
            var y = viewportPos.Y + snapY;
            var p0 = new Vector2(viewportPos.X, y);
            var p1 = new Vector2(viewportMax.X, y);
            drawList.AddLine(p0, p1, shadowColor, shadowThickness);
            drawList.AddLine(p0, p1, snapColor, lineThickness);
        }
    }

    private void DrawDragDimensionPill(ImDrawListPtr drawList, OverlayFrameContext frame, CaptureRegion region)
    {
        var scale = CaptureScalePolicy.Normalize(this.configuration.Scale);
        var scaled = scale > 0 ? region.Scale(scale) : region;
        var aspectLabel = RegionAspectPreset.FormatAspectRatio(region.Width, region.Height);
        var scaleText = scale.ToString("0.00", CultureInfo.InvariantCulture);
        var hudText = $"{region.Width}\u00D7{region.Height} ({aspectLabel}) \u2192 {scaled.Width}\u00D7{scaled.Height} @ {scaleText}x";

        var padding = BazookaLensTheme.Scaled(HudPillPaddingLogical, frame.UiScale);
        var rounding = BazookaLensTheme.Scaled(BazookaLensTheme.PillRounding, frame.UiScale);
        var margin = BazookaLensTheme.Scaled(8f, frame.UiScale);
        var textSize = ImGui.CalcTextSize(hudText);
        var pillSize = textSize + (padding * 2f);
        var labelPos = RegionOverlayInput.ComputeLabelPosition(frame.RegionRect, frame.ViewportRect, pillSize, margin);

        drawList.AddRectFilled(labelPos, labelPos + pillSize, ImGui.GetColorU32(BazookaLensTheme.PillFill), rounding);
        drawList.AddRect(labelPos, labelPos + pillSize, ImGui.GetColorU32(BazookaLensTheme.PillBorder), rounding, ImDrawFlags.None, 1f);
        drawList.AddText(labelPos + padding, ImGui.GetColorU32(BazookaLensTheme.PrimaryText), hudText);
    }

    internal void ApplyRegionChangeWithUndo(CaptureRegion nextRegion)
    {
        if (this.configuration.Region is { } previous && previous != nextRegion)
            this.undoStack.Push(previous);

        this.configuration.Region = nextRegion;
        this.configuration.RegionEnabled = true;
    }

    internal bool TryUndo()
    {
        if (!this.undoStack.TryPop(out var previous))
            return false;

        this.configuration.Region = previous;
        this.configuration.RegionEnabled = true;
        return true;
    }

    internal void ApplyAspectOption(RegionAspectDropdownOption option, int viewportWidth, int viewportHeight)
    {
        if (option.Ratio is null)
        {
            this.configuration.AspectLock = false;
            return;
        }

        if (this.configuration.Region is not { } currentRegion)
            currentRegion = RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight);

        var next = RegionAspectPreset.ApplyPreset(currentRegion, option.Ratio, viewportWidth, viewportHeight);
        this.ApplyRegionChangeWithUndo(next);
        this.configuration.AspectLock = true;
    }

    internal void FlipOrientation(int viewportWidth, int viewportHeight)
    {
        if (this.configuration.Region is not { } currentRegion)
            currentRegion = RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight);

        var flipped = RegionAspectPreset.FlipOrientation(currentRegion, viewportWidth, viewportHeight);
        this.ApplyRegionChangeWithUndo(flipped);
    }

    internal void CenterInViewport(int viewportWidth, int viewportHeight)
    {
        if (this.configuration.Region is not { } currentRegion)
            currentRegion = RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight);

        var centered = new RegionSelectionState(currentRegion.X, currentRegion.Y, currentRegion.Width, currentRegion.Height)
            .CenterInViewport(viewportWidth, viewportHeight);
        this.ApplyRegionChangeWithUndo(new CaptureRegion(centered.X, centered.Y, centered.Width, centered.Height));
    }

    internal void ResetToDefault(int viewportWidth, int viewportHeight)
    {
        var reset = RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight);
        this.ApplyRegionChangeWithUndo(reset);
    }

    private void UpdateMouseDrag(
        int viewportWidth,
        int viewportHeight,
        CaptureRegion clampedRegion,
        RegionDragHandle? hoveredHandle,
        bool pointerBlocked)
    {
        if (this.activeHandle is null && !pointerBlocked && hoveredHandle is not null && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            this.activeHandle = hoveredHandle.Value;
            this.dragStartState = new RegionSelectionState(clampedRegion.X, clampedRegion.Y, clampedRegion.Width, clampedRegion.Height);
            this.dragStartMousePos = ImGui.GetMousePos();
            this.activeSnapGuideX = null;
            this.activeSnapGuideY = null;
        }

        if (this.activeHandle is { } handle && this.dragStartState is { } startState)
        {
            if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                var io = ImGui.GetIO();
                var mouse = ImGui.GetMousePos();
                var totalDelta = mouse - this.dragStartMousePos;
                var dx = (int)MathF.Round(totalDelta.X);
                var dy = (int)MathF.Round(totalDelta.Y);

                var effectiveAspectLock = this.configuration.AspectLock ^ io.KeyShift;
                double? lockedAspectRatio = effectiveAspectLock &&
                    handle != RegionDragHandle.Move &&
                    startState.Height > 0
                        ? startState.Width / (double)startState.Height
                        : null;

                var candidate = startState.ApplyDrag(
                    handle,
                    dx,
                    dy,
                    viewportWidth,
                    viewportHeight,
                    lockedAspectRatio);

                RegionSelectionState next;
                if (this.configuration.RegionSnapEnabled && !io.KeyAlt)
                {
                    var snapped = RegionSnapper.ApplySnap(
                        candidate,
                        handle,
                        viewportWidth,
                        viewportHeight,
                        RegionSnapper.DefaultSnapThresholdPx,
                        lockedAspectRatio);
                    next = snapped.State;
                    this.activeSnapGuideX = snapped.SnapGuideX;
                    this.activeSnapGuideY = snapped.SnapGuideY;
                }
                else
                {
                    next = candidate;
                    this.activeSnapGuideX = null;
                    this.activeSnapGuideY = null;
                }

                this.configuration.Region = new CaptureRegion(next.X, next.Y, next.Width, next.Height);
                this.configuration.RegionEnabled = true;
            }
            else
            {
                var startRegion = new CaptureRegion(startState.X, startState.Y, startState.Width, startState.Height);
                if (this.configuration.Region is { } endRegion && endRegion != startRegion)
                    this.undoStack.Push(startRegion);

                this.activeHandle = null;
                this.dragStartState = null;
                this.activeSnapGuideX = null;
                this.activeSnapGuideY = null;
            }
        }
    }

    private void HandleKeyboardShortcuts(int viewportWidth, int viewportHeight)
    {
        if (this.activeHandle is not null)
            return;

        if (this.isExternalTextInputActive?.Invoke() == true)
            return;

        var io = ImGui.GetIO();
        if (io.WantTextInput)
            return;

        if (io.KeyCtrl && !io.KeyAlt && !io.KeyShift && ImGui.IsKeyPressed(ImGuiKey.Z, false))
        {
            this.TryUndo();
            return;
        }

        if (io.KeyCtrl || io.KeyAlt || this.configuration.Region is not { } current)
            return;

        var step = io.KeyShift ? FastNudgeStepPixels : NudgeStepPixels;
        var dx = 0;
        var dy = 0;
        if (ImGui.IsKeyPressed(ImGuiKey.LeftArrow, true))
            dx -= step;
        if (ImGui.IsKeyPressed(ImGuiKey.RightArrow, true))
            dx += step;
        if (ImGui.IsKeyPressed(ImGuiKey.UpArrow, true))
            dy -= step;
        if (ImGui.IsKeyPressed(ImGuiKey.DownArrow, true))
            dy += step;

        if (dx == 0 && dy == 0)
            return;

        var nudged = new RegionSelectionState(current.X, current.Y, current.Width, current.Height)
            .Nudge(dx, dy, viewportWidth, viewportHeight);
        var next = new CaptureRegion(nudged.X, nudged.Y, nudged.Width, nudged.Height);
        if (next != current)
            this.ApplyRegionChangeWithUndo(next);
    }

    private static UiScreenRect GetHandleZone(
        UiScreenRect regionRect,
        RegionDragHandle handle,
        float anchorSize,
        float anchorInset,
        float edgeThickness,
        float centerHandleSize)
    {
        if (handle == RegionDragHandle.Move)
            return RegionOverlayInput.CreateCenterMoveZone(regionRect, centerHandleSize, anchorSize, edgeThickness);

        foreach (var (zone, candidate) in RegionOverlayInput.CreateAnchorZones(regionRect, anchorSize, anchorInset))
        {
            if (candidate == handle)
                return zone;
        }

        foreach (var (zone, candidate) in RegionOverlayInput.CreateEdgeZones(regionRect, anchorSize, edgeThickness))
        {
            if (candidate == handle)
                return zone;
        }

        return regionRect;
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

    private static void DrawCenterMoveHandle(
        ImDrawListPtr drawList,
        UiScreenRect regionRect,
        float anchorSize,
        float edgeThickness,
        float centerHandleSize,
        float uiScale,
        bool isHighlighted)
    {
        if (regionRect.Width <= anchorSize * 2f && regionRect.Height <= anchorSize * 2f)
            return;

        var zone = RegionOverlayInput.CreateCenterMoveZone(regionRect, centerHandleSize, anchorSize, edgeThickness);
        var radius = MathF.Min(zone.Width, zone.Height) * 0.5f;
        if (radius < 4f)
            return;

        var center = new Vector2(zone.X + (zone.Width * 0.5f), zone.Y + (zone.Height * 0.5f));
        var fillColor = ImGui.GetColorU32(isHighlighted
            ? BazookaLensTheme.ScaleAlpha(BazookaLensTheme.PillFill, 0.96f)
            : BazookaLensTheme.ScaleAlpha(BazookaLensTheme.PillFill, 0.78f));
        var ringColor = ImGui.GetColorU32(isHighlighted ? BazookaLensTheme.FrameBorder : BazookaLensTheme.AnchorCueBorder);
        var ringThickness = MathF.Max(1f, BazookaLensTheme.Scaled(isHighlighted ? 2f : 1.25f, uiScale));
        var crossColor = ImGui.GetColorU32(isHighlighted
            ? BazookaLensTheme.EdgeTickActive
            : BazookaLensTheme.ScaleAlpha(BazookaLensTheme.PrimaryText, 0.88f));
        var crossThickness = MathF.Max(1.25f, BazookaLensTheme.Scaled(1.75f, uiScale));

        drawList.AddCircleFilled(center, radius, fillColor, CenterGripCircleSegments);
        if (isHighlighted)
            drawList.AddCircleFilled(center, radius, ImGui.GetColorU32(BazookaLensTheme.AnchorCueHovered), CenterGripCircleSegments);
        drawList.AddCircle(center, radius, ringColor, CenterGripCircleSegments, ringThickness);

        var arm = radius * 0.44f;
        drawList.AddLine(new Vector2(center.X - arm, center.Y), new Vector2(center.X + arm, center.Y), crossColor, crossThickness);
        drawList.AddLine(new Vector2(center.X, center.Y - arm), new Vector2(center.X, center.Y + arm), crossColor, crossThickness);
    }

    private static void DrawEdgeTick(
        ImDrawListPtr drawList,
        UiScreenRect regionRect,
        RegionDragHandle handle,
        float anchorSize,
        float maxLength,
        float thickness,
        uint color)
    {
        var halfThickness = thickness * 0.5f;
        var rounding = halfThickness;
        switch (handle)
        {
            case RegionDragHandle.Top:
            case RegionDragHandle.Bottom:
            {
                var length = MathF.Min(maxLength, MathF.Max(6f, regionRect.Width - (anchorSize * 2f) - 8f));
                var midX = regionRect.X + (regionRect.Width * 0.5f);
                var y = handle == RegionDragHandle.Top ? regionRect.Y : regionRect.Bottom;
                drawList.AddRectFilled(
                    new Vector2(midX - (length * 0.5f), y - halfThickness),
                    new Vector2(midX + (length * 0.5f), y + halfThickness),
                    color,
                    rounding);
                break;
            }
            case RegionDragHandle.Left:
            case RegionDragHandle.Right:
            {
                var length = MathF.Min(maxLength, MathF.Max(6f, regionRect.Height - (anchorSize * 2f) - 8f));
                var midY = regionRect.Y + (regionRect.Height * 0.5f);
                var x = handle == RegionDragHandle.Left ? regionRect.X : regionRect.Right;
                drawList.AddRectFilled(
                    new Vector2(x - halfThickness, midY - (length * 0.5f)),
                    new Vector2(x + halfThickness, midY + (length * 0.5f)),
                    color,
                    rounding);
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

    private static void DrawAnchorCue(
        ImDrawListPtr drawList,
        UiScreenRect zone,
        uint fill,
        uint border,
        float borderThickness)
    {
        var min = new Vector2(zone.X, zone.Y);
        var max = new Vector2(zone.Right, zone.Bottom);
        drawList.AddRectFilled(min, max, fill, 1f);

        foreach (var segment in CreateInsideRectSegments(zone, borderThickness))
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

    private readonly record struct OverlayFrameContext(
        Vector2 ViewportPos,
        Vector2 ViewportSize,
        int ViewportWidth,
        int ViewportHeight,
        float UiScale,
        CaptureRegion ClampedRegion,
        Vector2 RectMin,
        Vector2 RectMax,
        UiScreenRect RegionRect,
        UiScreenRect ViewportRect,
        float AnchorSize,
        float AnchorInset,
        float EdgeThickness,
        float CenterHandleSize,
        bool IsPointerBlockedByUi,
        RegionDragHandle? HoveredHandle,
        bool ShouldCaptureMouse);
}
