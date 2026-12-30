using System;
using System.Globalization;
using System.Numerics;
using System.Threading.Tasks;
using BazookaLens.Capture;
using BazookaLens.Diagnostics;
using BazookaLens.UI;
using BazookaLens.UI.Actions;
using BazookaLens.UI.State;
using BazookaLens.UI.Theme;
using BazookaLens.Windows.Sections;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Windowing;

namespace BazookaLens.Windows;

internal sealed class MiniViewfinderWindow : Window, IDisposable
{
    private static readonly ReShadeUiStatus DefaultReShadeUiStatus = new(
        ReShadeUiMode.ViewportOnly,
        "Capture: Viewport",
        "ReShade not detected. Capturing direct viewport.");

    private readonly Configuration configuration;
    private readonly OwnUiSuppressionController ownUiSuppressionController;
    private readonly CaptureUiState captureUiState;
    private readonly CaptureDraftState draftState;
    private readonly CaptureOutputActions outputActions;
    private readonly Func<Task> shootAsync;
    private readonly Func<ReShadeUiStatus> reShadeStatusProvider;
    private readonly Func<bool>? isSaveQueueFullProvider;
    private readonly Action? onExpandToMain;
    private readonly Action? onManualClose;
    private readonly MiniViewfinderState state = new();

    private Vector2 lastBarSize = new(460f, 38f);
    private bool pushedStyles;

    public MiniViewfinderWindow(
        Configuration configuration,
        OwnUiSuppressionController ownUiSuppressionController,
        CaptureUiState captureUiState,
        CaptureDraftState draftState,
        CaptureOutputActions outputActions,
        Func<Task> shootAsync,
        Func<ReShadeUiStatus>? reShadeStatusProvider = null,
        Func<bool>? isSaveQueueFullProvider = null,
        Action? onExpandToMain = null,
        Action? onManualClose = null)
        : base(
            "Bazooka Lens Mini###BazookaLensMiniViewfinder",
            ImGuiWindowFlags.NoTitleBar |
            ImGuiWindowFlags.NoResize |
            ImGuiWindowFlags.NoScrollbar |
            ImGuiWindowFlags.NoScrollWithMouse |
            ImGuiWindowFlags.NoCollapse |
            ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.AlwaysAutoResize,
            forceMainWindow: true)
    {
        this.configuration = configuration;
        this.ownUiSuppressionController = ownUiSuppressionController;
        this.captureUiState = captureUiState;
        this.draftState = draftState;
        this.outputActions = outputActions;
        this.shootAsync = shootAsync;
        this.reShadeStatusProvider = reShadeStatusProvider ?? (static () => DefaultReShadeUiStatus);
        this.isSaveQueueFullProvider = isSaveQueueFullProvider;
        this.onExpandToMain = onExpandToMain;
        this.onManualClose = onManualClose;

        this.ShowCloseButton = false;
        this.RespectCloseHotkey = false;
        this.AllowPinning = false;
        this.AllowClickthrough = false;
        this.DisableFadeInFadeOut = true;
        this.DisableWindowSounds = true;
        this.BgAlpha = BazookaLensTheme.PillFill.W;
    }

    public void Dispose()
    {
    }

    public override void OnOpen()
    {
        this.state.SeedLastResult(this.captureUiState.LastResult);
    }

    public override void OnClose()
    {
        this.state.DismissCompleted();
        this.onManualClose?.Invoke();
    }

    public override bool DrawConditions()
    {
        // During upscaled capture, OwnUiSuppressionController hides the mini bar and delegates
        // progress reporting to the resolution-scaled click-through CaptureFeedbackOverlayWindow.
        return !this.ownUiSuppressionController.IsSuppressed && !this.captureUiState.IsCapturing;
    }

    public override void PreDraw()
    {
        var uiScale = BazookaLensTheme.UiScale;
        var viewport = ImGui.GetMainViewport();
        var position = MiniBarResponsiveLayout.ComputePosition(
            viewport.Pos,
            viewport.Size,
            this.lastBarSize,
            this.configuration.MiniBarDockEdge,
            this.configuration.MiniBarOffsetX,
            this.state.FloatingPosition,
            uiScale);

        ImGui.SetNextWindowPos(position, ImGuiCond.Always);

        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, BazookaLensTheme.Scaled(BazookaLensTheme.HudPillRounding, uiScale));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, BazookaLensTheme.Scaled(new Vector2(8f, 6f), uiScale));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, MathF.Max(1f, uiScale));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, BazookaLensTheme.PillFill);
        ImGui.PushStyleColor(ImGuiCol.Border, BazookaLensTheme.PillBorder);
        this.pushedStyles = true;
    }

    public override void PostDraw()
    {
        if (!this.pushedStyles)
            return;

        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(3);
        this.pushedStyles = false;
    }

    public override void Draw()
    {
        var uiScale = BazookaLensTheme.UiScale;
        var viewport = ImGui.GetMainViewport();
        var viewportWidth = Math.Max(1, (int)viewport.Size.X);
        var viewportHeight = Math.Max(1, (int)viewport.Size.Y);

        var displayMode = this.state.Update(
            this.captureUiState.LastResult,
            this.captureUiState.IsCapturing,
            DateTimeOffset.UtcNow);

        var summary = CaptureOutputSummary.Compute(
            viewportWidth,
            viewportHeight,
            this.configuration.RegionEnabled,
            this.configuration.Region,
            this.configuration.Scale,
            this.configuration.ImageFormat);

        var availableWidth = MathF.Max(160f, viewport.Size.X - BazookaLensTheme.Scaled(32f, uiScale));
        var visibility = MiniBarResponsiveLayout.ComputeVisibility(availableWidth, uiScale);

        this.DrawDragGrip(viewport.Pos, viewport.Size, uiScale);

        ImGui.SameLine();
        this.DrawShootButton(summary);

        if (displayMode == MiniBarDisplayMode.Completed && this.state.CompletedResult is { } completed)
        {
            this.DrawCompletedControls(completed);
        }
        else
        {
            this.DrawIdleControls(summary, visibility, viewportWidth, viewportHeight, uiScale);
        }

        ImGui.SameLine();
        this.DrawWindowActions();

        this.lastBarSize = ImGui.GetWindowSize();
    }

    private void DrawDragGrip(Vector2 viewportPos, Vector2 viewportSize, float uiScale)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.ToolbarButtonHovered);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.ToolbarButtonActive);
        ImGuiComponents.IconButton("MiniBarGrip", FontAwesomeIcon.GripVertical);
        ImGui.PopStyleColor(3);

        if (ImGui.IsItemHovered() && !this.state.IsDraggingGrip)
            ImGui.SetTooltip("Drag to reposition (snaps near top or bottom edge)");

        if (ImGui.IsItemActive() && !this.state.IsDraggingGrip && ImGui.IsMouseDown(ImGuiMouseButton.Left))
            this.state.BeginGripDrag(ImGui.GetMousePos(), ImGui.GetWindowPos());

        if (!this.state.IsDraggingGrip)
            return;

        if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            this.state.UpdateGripDrag(ImGui.GetMousePos(), this.lastBarSize, viewportPos, viewportSize, uiScale);
            this.configuration.MiniBarDockEdge = MiniBarDockEdge.Floating;
        }
        else
        {
            var dock = this.state.EndGripDrag(this.lastBarSize, viewportPos, viewportSize, uiScale, out var newOffsetX);
            this.configuration.MiniBarDockEdge = dock;
            this.configuration.MiniBarOffsetX = newOffsetX;
            this.configuration.Save();
        }
    }

    private void DrawShootButton(CaptureOutputSummary summary)
    {
        var isSaveQueueFull = this.isSaveQueueFullProvider?.Invoke() == true;
        var shootEnabled = this.captureUiState.CanTriggerButtonCapture && !summary.ExceedsDeviceLimit && !isSaveQueueFull;
        if (!shootEnabled)
            ImGui.BeginDisabled();

        ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.AccentPrimary);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.AccentHovered);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.AccentActive);
        var clicked = ImGui.Button("Shoot##MiniShoot");
        ImGui.PopStyleColor(3);

        if (!shootEnabled)
            ImGui.EndDisabled();

        if (clicked)
        {
            this.state.DismissCompleted();
            _ = this.shootAsync();
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            if (summary.BlockingError is { } err)
                ImGui.SetTooltip(err);
            else if (isSaveQueueFull)
                ImGui.SetTooltip("Save queue is full. Wait for pending saves to finish.");
            else if (this.configuration.Shortcut is { } shortcut)
                ImGui.SetTooltip($"Capture screenshot ({shortcut})");
            else
                ImGui.SetTooltip("Capture screenshot");
        }
    }

    private void DrawCompletedControls(CaptureResult completed)
    {
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        var savedLabel = completed.OutputWidth > 0 && completed.OutputHeight > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Saved {completed.OutputWidth}\u00D7{completed.OutputHeight}")
            : "Saved";
        ImGui.TextColored(
            completed.Recovery.HasWarnings ? BazookaLensTheme.WarningText : BazookaLensTheme.SuccessText,
            savedLabel);

        ImGui.SameLine();
        if (ImGui.SmallButton("Copy##MiniCopy"))
            this.outputActions.CopyFile(completed.OutputPath);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Copy saved file to clipboard (CF_HDROP)");

        ImGui.SameLine();
        var shareBusy = this.outputActions.IsExportingShareJpg || !this.outputActions.CanExportShareJpg;
        if (shareBusy)
            ImGui.BeginDisabled();
        if (ImGui.SmallButton(this.outputActions.IsExportingShareJpg ? "Sharing...##MiniShare" : "Share JPG##MiniShare"))
            this.outputActions.StartShareJpgExport(completed.OutputPath);
        if (shareBusy)
            ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip($"Export resized {this.configuration.ShareJpgMaxEdge}px JPEG and copy image to clipboard");
    }

    private void DrawIdleControls(
        CaptureOutputSummary summary,
        MiniBarVisibility visibility,
        int viewportWidth,
        int viewportHeight,
        float uiScale)
    {
        // Output resolution is always preserved.
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        var resColor = summary.ExceedsDeviceLimit
            ? BazookaLensTheme.ErrorText
            : summary.SizeWarning is not null
                ? BazookaLensTheme.WarningText
                : BazookaLensTheme.PrimaryText;
        ImGui.TextColored(
            resColor,
            string.Create(CultureInfo.InvariantCulture, $"{summary.OutputWidth}\u00D7{summary.OutputHeight}"));
        if (ImGui.IsItemHovered())
        {
            var tip = summary.BlockingError
                ?? summary.SizeWarning
                ?? $"{summary.OutputWidth}x{summary.OutputHeight} ({summary.AspectRatioText})";
            ImGui.SetTooltip(tip);
        }

        if (visibility.ShowScale)
        {
            ImGui.SameLine();
            this.DrawScaleCombo(summary.MaxSafeScale, uiScale);
        }

        if (visibility.ShowAspect)
        {
            ImGui.SameLine();
            RegionAndGuidesSectionRenderer.DrawAspectCombo(
                "##MiniAspectCombo",
                this.configuration,
                this.draftState,
                viewportWidth,
                viewportHeight,
                BazookaLensTheme.Scaled(72f, uiScale),
                compactPreviewLabel: true);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Crop aspect ratio");

            if (this.configuration.RegionEnabled)
            {
                ImGui.SameLine();
                if (this.configuration.AspectLock)
                {
                    ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.AccentPrimary);
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.AccentHovered);
                    ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.AccentActive);
                }

                var lockClicked = ImGuiComponents.IconButton(
                    "MiniAspectLock",
                    this.configuration.AspectLock ? FontAwesomeIcon.Lock : FontAwesomeIcon.Unlock);

                if (this.configuration.AspectLock)
                    ImGui.PopStyleColor(3);

                if (lockClicked)
                {
                    this.configuration.AspectLock = !this.configuration.AspectLock;
                    this.configuration.Save();
                }

                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(this.configuration.AspectLock ? "Aspect lock ON" : "Aspect lock OFF");
            }
        }

        if (visibility.ShowGuide)
        {
            ImGui.SameLine();
            RegionAndGuidesSectionRenderer.DrawGuideModeCombo(
                "##MiniGuideCombo",
                this.configuration,
                BazookaLensTheme.Scaled(106f, uiScale));
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Composition guide overlay");
        }

        if (visibility.ShowReShadeDot)
        {
            ImGui.SameLine();
            this.DrawReShadeIndicator(uiScale);
        }
    }

    private void DrawScaleCombo(double maxSafeScale, float uiScale)
    {
        var currentLabel = string.Create(CultureInfo.InvariantCulture, $"{this.configuration.Scale:0.##}x");
        ImGui.SetNextItemWidth(BazookaLensTheme.Scaled(64f, uiScale));
        if (ImGui.BeginCombo("##MiniScaleCombo", currentLabel))
        {
            foreach (var (label, scale) in ScaleSectionRenderer.ScalePresets)
            {
                var disabled = Math.Abs(scale - 1.0) > double.Epsilon && CaptureScalePolicy.ExceedsSafeScale(scale, maxSafeScale);
                var selected = Math.Abs(this.configuration.Scale - scale) < 0.001;
                if (disabled)
                    ImGui.BeginDisabled();

                if (ImGui.Selectable($"{label}##MiniScale_{label}", selected))
                {
                    this.configuration.Scale = scale;
                    this.configuration.Save();
                    this.draftState.SyncScaleFromConfiguration(scale, this.captureUiState);
                }

                if (disabled)
                    ImGui.EndDisabled();
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Capture scale (Max safe: {CaptureDraftState.FormatScale(maxSafeScale)}x)");
    }

    private void DrawReShadeIndicator(float uiScale)
    {
        var status = this.reShadeStatusProvider();
        var dotColor = status.Mode switch
        {
            ReShadeUiMode.PostEffectsDofActive => BazookaLensTheme.SuccessText,
            ReShadeUiMode.PostEffectsNoDof => BazookaLensTheme.InfoText,
            ReShadeUiMode.PostEffectsDisabled => BazookaLensTheme.WarningText,
            ReShadeUiMode.PostEffectsFallback => BazookaLensTheme.WarningText,
            ReShadeUiMode.DetectedIdle => BazookaLensTheme.SectionTitleText,
            _ => BazookaLensTheme.MutedText,
        };

        var radius = BazookaLensTheme.Scaled(4f, uiScale);
        var frameHeight = ImGui.GetFrameHeight();
        var start = ImGui.GetCursorScreenPos();
        var center = new Vector2(start.X + radius + BazookaLensTheme.Scaled(2f, uiScale), start.Y + (frameHeight * 0.5f));
        ImGui.GetWindowDrawList().AddCircleFilled(center, radius, ImGui.GetColorU32(dotColor));
        ImGui.Dummy(new Vector2((radius * 2f) + BazookaLensTheme.Scaled(4f, uiScale), frameHeight));
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"{status.ShortLabel}\n{status.DetailTooltip}");
    }

    private void DrawWindowActions()
    {
        if (ImGuiComponents.IconButton("MiniExpandToMain", FontAwesomeIcon.ExpandAlt))
            this.onExpandToMain?.Invoke();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Expand to full Bazooka Lens window");

        ImGui.SameLine();
        if (ImGuiComponents.IconButton("MiniCloseBar", FontAwesomeIcon.Times))
            this.IsOpen = false;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Close Mini Viewfinder Bar");
    }
}
