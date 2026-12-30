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
    private readonly CountdownController? countdownController;
    private readonly Action? onCancelCountdown;
    private readonly Func<Guid?, (ImTextureID Handle, Vector2 Size)?>? thumbnailProvider;
    private readonly Action<Guid>? openLoupeForEntry;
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
        Action? onManualClose = null,
        CountdownController? countdownController = null,
        Action? onCancelCountdown = null,
        Func<Guid?, (ImTextureID Handle, Vector2 Size)?>? thumbnailProvider = null,
        Action<Guid>? openLoupeForEntry = null)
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
        this.countdownController = countdownController;
        this.onCancelCountdown = onCancelCountdown;
        this.thumbnailProvider = thumbnailProvider;
        this.openLoupeForEntry = openLoupeForEntry;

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
        // Clean capture always hides the mini bar via OwnUiSuppressionController.
        if (this.ownUiSuppressionController.IsSuppressed)
            return false;

        // During self-timer countdown (before resize/clean capture starts), keep the bar visible for clickable Cancel.
        if (this.countdownController?.IsActive == true)
            return true;

        // During upscaled capture, hide the mini bar and delegate progress reporting to CaptureFeedbackOverlayWindow.
        return !this.captureUiState.IsCapturing;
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

        var isCountdownActive = this.countdownController?.IsActive == true;
        var displayMode = this.state.Update(
            this.captureUiState.LastResult,
            this.captureUiState.IsCapturing,
            isCountdownActive,
            DateTimeOffset.UtcNow);

        var summary = CaptureOutputSummary.Compute(
            viewportWidth,
            viewportHeight,
            this.configuration.RegionEnabled,
            this.configuration.Region,
            this.configuration.SizeMode,
            this.configuration.Scale,
            this.configuration.TargetLongEdge,
            this.configuration.ImageFormat);

        var availableWidth = MathF.Max(160f, viewport.Size.X - BazookaLensTheme.Scaled(32f, uiScale));
        var visibility = MiniBarResponsiveLayout.ComputeVisibility(availableWidth, uiScale);

        this.DrawDragGrip(viewport.Pos, viewport.Size, uiScale);

        if (displayMode == MiniBarDisplayMode.Countdown && this.countdownController is not null)
        {
            this.DrawCountdownControls(summary, uiScale);
        }
        else
        {
            ImGui.SameLine();
            this.DrawShootButton(summary);

            if (displayMode == MiniBarDisplayMode.Completed && this.state.CompletedResult is { } completed)
            {
                this.DrawCompletedControls(completed, uiScale);
            }
            else
            {
                this.DrawIdleControls(summary, visibility, viewportWidth, viewportHeight, uiScale);
            }
        }

        ImGui.SameLine();
        this.DrawWindowActions();

        this.lastBarSize = ImGui.GetWindowSize();
    }

    private void DrawCountdownControls(CaptureOutputSummary summary, float uiScale)
    {
        var countdown = this.countdownController!;
        var remainingCeil = countdown.RemainingSecondsCeil;

        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.DangerPrimary);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.DangerHovered);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.DangerActive);
        if (ImGui.Button("Cancel##MiniCountdownCancel"))
        {
            if (this.onCancelCountdown is not null)
                this.onCancelCountdown();
            else
                countdown.Cancel();
        }

        ImGui.PopStyleColor(3);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Cancel self-timer before capture starts.");

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(
            BazookaLensTheme.InfoText,
            string.Create(
                CultureInfo.InvariantCulture,
                $"Starting in {remainingCeil}s... | {summary.OutputWidth}\u00D7{summary.OutputHeight}"));

        // Draw subtle bottom progress strip along the countdown bar.
        var winPos = ImGui.GetWindowPos();
        var winSize = ImGui.GetWindowSize();
        var barHeight = BazookaLensTheme.Scaled(2.5f, uiScale);
        var margin = BazookaLensTheme.Scaled(8f, uiScale);
        var barMin = new Vector2(winPos.X + margin, winPos.Y + winSize.Y - barHeight - BazookaLensTheme.Scaled(1.5f, uiScale));
        var barMax = new Vector2(MathF.Max(barMin.X + 4f, winPos.X + winSize.X - margin), barMin.Y + barHeight);
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(barMin, barMax, ImGui.GetColorU32(BazookaLensTheme.ProgressTrack), barHeight * 0.5f);
        var fillEndX = barMin.X + ((barMax.X - barMin.X) * Math.Clamp(countdown.ProgressFraction, 0f, 1f));
        if (fillEndX > barMin.X)
        {
            drawList.AddRectFilled(
                barMin,
                new Vector2(fillEndX, barMax.Y),
                ImGui.GetColorU32(BazookaLensTheme.ProgressFill),
                barHeight * 0.5f);
        }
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
            else if (this.configuration.CountdownSeconds > 0)
                ImGui.SetTooltip($"Capture screenshot ({this.configuration.CountdownSeconds}s self-timer)");
            else if (this.configuration.Shortcut is { } shortcut)
                ImGui.SetTooltip($"Capture screenshot ({shortcut})");
            else
                ImGui.SetTooltip("Capture screenshot");
        }
    }

    private void DrawCompletedControls(CaptureResult completed, float uiScale)
    {
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        var savedLabel = completed.OutputWidth > 0 && completed.OutputHeight > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Saved {completed.OutputWidth}\u00D7{completed.OutputHeight}")
            : "Saved";
        ImGui.TextColored(
            completed.Recovery.HasWarnings ? BazookaLensTheme.WarningText : BazookaLensTheme.SuccessText,
            savedLabel);

        if (this.thumbnailProvider?.Invoke(null) is { } thumb && thumb.Size.X > 0f && thumb.Size.Y > 0f)
        {
            ImGui.SameLine();
            var thumbHeight = ImGui.GetFrameHeight();
            var aspect = thumb.Size.X / thumb.Size.Y;
            var thumbWidth = Math.Clamp(thumbHeight * aspect, thumbHeight * 0.6f, thumbHeight * 2.2f);
            var pos = ImGui.GetCursorScreenPos();
            var max = pos + new Vector2(thumbWidth, thumbHeight);
            var drawList = ImGui.GetWindowDrawList();
            drawList.AddImage(thumb.Handle, pos, max, Vector2.Zero, Vector2.One);
            drawList.AddRect(pos, max, ImGui.GetColorU32(BazookaLensTheme.PillBorder), BazookaLensTheme.Scaled(2f, uiScale));
            if (ImGui.InvisibleButton("##MiniCompletedThumb", new Vector2(thumbWidth, thumbHeight)))
                this.openLoupeForEntry?.Invoke(Guid.Empty);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Inspect 100% Focus Loupe");
        }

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
            : summary.IsTargetCapped || summary.SizeWarning is not null
                ? BazookaLensTheme.WarningText
                : BazookaLensTheme.PrimaryText;
        ImGui.TextColored(
            resColor,
            string.Create(CultureInfo.InvariantCulture, $"{summary.OutputWidth}\u00D7{summary.OutputHeight}"));
        if (ImGui.IsItemHovered())
        {
            var tip = summary.BlockingError
                ?? summary.TargetCapNotice
                ?? summary.SizeWarning
                ?? $"{summary.OutputWidth}x{summary.OutputHeight} ({summary.AspectRatioText})";
            ImGui.SetTooltip(tip);
        }

        if (visibility.ShowScale)
        {
            if (this.configuration.Profiles.Count > 0 && visibility.ShowAspect)
            {
                ImGui.SameLine();
                this.DrawProfileCombo(viewportWidth, viewportHeight, uiScale);
            }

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

    private void DrawProfileCombo(int viewportWidth, int viewportHeight, float uiScale)
    {
        var activeProfile = CaptureProfile.FindById(this.configuration.Profiles, this.configuration.ActiveProfileId);
        var preview = activeProfile?.Name ?? "Profile";
        ImGui.SetNextItemWidth(BazookaLensTheme.Scaled(88f, uiScale));
        if (ImGui.BeginCombo("##MiniProfileCombo", preview))
        {
            var isManual = activeProfile is null;
            if (ImGui.Selectable("Manual##MiniProfile_None", isManual))
            {
                this.configuration.ActiveProfileId = null;
                this.configuration.Save();
            }

            foreach (var profile in this.configuration.Profiles)
            {
                var selected = activeProfile is not null && string.Equals(activeProfile.Id, profile.Id, StringComparison.Ordinal);
                if (ImGui.Selectable($"{profile.Name}##MiniProfile_{profile.Id}", selected))
                {
                    profile.ApplyToConfiguration(this.configuration, viewportWidth, viewportHeight);
                    this.configuration.Save();
                    this.draftState.SyncAllFromConfiguration(this.configuration, this.captureUiState);
                }
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(activeProfile is null ? "Switch shot profile" : $"Active profile: {activeProfile.Name}");
    }

    private void DrawScaleCombo(double maxSafeScale, float uiScale)
    {
        var currentLabel = this.configuration.SizeMode == CaptureSizeMode.TargetLongEdge
            ? string.Create(CultureInfo.InvariantCulture, $"{this.configuration.TargetLongEdge}px")
            : string.Create(CultureInfo.InvariantCulture, $"{this.configuration.Scale:0.##}x");
        ImGui.SetNextItemWidth(BazookaLensTheme.Scaled(70f, uiScale));
        if (ImGui.BeginCombo("##MiniScaleCombo", currentLabel))
        {
            foreach (var (label, scale) in ScaleSectionRenderer.ScalePresets)
            {
                var disabled = Math.Abs(scale - 1.0) > double.Epsilon && CaptureScalePolicy.ExceedsSafeScale(scale, maxSafeScale);
                var selected = this.configuration.SizeMode == CaptureSizeMode.Scale && Math.Abs(this.configuration.Scale - scale) < 0.001;
                if (disabled)
                    ImGui.BeginDisabled();

                if (ImGui.Selectable($"{label}##MiniScale_{label}", selected))
                {
                    this.configuration.SizeMode = CaptureSizeMode.Scale;
                    this.configuration.Scale = scale;
                    this.configuration.Save();
                    this.draftState.SyncScaleFromConfiguration(scale, this.captureUiState);
                }

                if (disabled)
                    ImGui.EndDisabled();
            }

            ImGui.Separator();
            foreach (var (label, edge) in TargetResolutionSolver.Presets)
            {
                var selected = this.configuration.SizeMode == CaptureSizeMode.TargetLongEdge && this.configuration.TargetLongEdge == edge;
                if (ImGui.Selectable($"Target {label}px##MiniTarget_{edge}", selected))
                {
                    this.configuration.SizeMode = CaptureSizeMode.TargetLongEdge;
                    this.configuration.TargetLongEdge = edge;
                    this.configuration.Save();
                    this.draftState.SyncTargetLongEdgeFromConfiguration(edge);
                    this.captureUiState.HasInvalidScaleDraft = false;
                }
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Capture scale or target long edge (Max safe: {CaptureDraftState.FormatScale(maxSafeScale)}x)");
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
