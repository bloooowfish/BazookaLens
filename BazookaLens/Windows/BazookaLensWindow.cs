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
using Dalamud.Interface.Windowing;

namespace BazookaLens.Windows;

internal sealed class BazookaLensWindow : Window, IDisposable
{
    private static readonly Vector2 InitialWindowSize = new(410f, 470f);
    private static readonly Vector2 MinWindowSize = new(360f, 410f);
    private static readonly Vector2 MaxWindowSize = new(680f, 960f);
    private static readonly Vector2 LogicalShootButtonSize = new(132f, 32f);

    private static readonly string[] TimerLabels = ["Off", "3s", "5s", "10s"];

    private static readonly ReShadeUiStatus DefaultReShadeUiStatus = new(
        ReShadeUiMode.ViewportOnly,
        "Capture: Viewport",
        "ReShade not detected. Capturing direct viewport.");

    private readonly Configuration configuration;
    private readonly Func<Task> shootAsync;
    private readonly CaptureUiState captureUiState;
    private readonly CapturePathService pathService;
    private readonly CaptureDraftState draftState;
    private readonly TextInputFocusTracker focusTracker;
    private readonly CaptureOutputActions outputActions;
    private readonly RegionOverlayWindow regionOverlayWindow;
    private readonly ShortcutCaptureOverlayWindow shortcutOverlayWindow;
    private readonly FramingPreviewOverlayWindow? framingPreviewOverlayWindow;
    private readonly Func<ReShadeUiStatus> reShadeStatusProvider;
    private readonly Func<bool>? cancelCapture;
    private readonly Func<int>? pendingSaveCountProvider;
    private readonly Func<bool>? isSaveQueueFullProvider;
    private readonly Func<string?>? currentSavingFileProvider;
    private readonly Action? toggleSettingsUi;
    private readonly Action? switchToMiniBar;
    private readonly CountdownController? countdownController;
    private readonly Func<int>? historyCountProvider;
    private readonly Action? toggleHistoryWindow;
    private readonly Func<Guid?, (ImTextureID Handle, Vector2 Size)?>? thumbnailProvider;
    private readonly Action<Guid>? openLoupeForEntry;
    private readonly Func<string?>? activeZoneNameProvider;
    private readonly Func<string?>? activePresetNameProvider;

    public BazookaLensWindow(
        Configuration configuration,
        Func<Task> shootAsync,
        CaptureUiState captureUiState,
        CapturePathService pathService,
        RegionOverlayWindow regionOverlayWindow,
        ShortcutCaptureOverlayWindow shortcutOverlayWindow,
        FramingPreviewOverlayWindow? framingPreviewOverlayWindow = null,
        Func<ReShadeUiStatus>? reShadeStatusProvider = null,
        Func<bool>? cancelCapture = null,
        Func<int>? pendingSaveCountProvider = null,
        Func<bool>? isSaveQueueFullProvider = null,
        Func<string?>? currentSavingFileProvider = null,
        CaptureDraftState? draftState = null,
        TextInputFocusTracker? focusTracker = null,
        CaptureOutputActions? outputActions = null,
        Action? toggleSettingsUi = null,
        Action? switchToMiniBar = null,
        CountdownController? countdownController = null,
        Func<int>? historyCountProvider = null,
        Action? toggleHistoryWindow = null,
        Func<Guid?, (ImTextureID Handle, Vector2 Size)?>? thumbnailProvider = null,
        Action<Guid>? openLoupeForEntry = null,
        Func<string?>? activeZoneNameProvider = null,
        Func<string?>? activePresetNameProvider = null)
        : base("Bazooka Lens###BazookaLensMain", ImGuiWindowFlags.None, forceMainWindow: true)
    {
        this.configuration = configuration;
        this.shootAsync = shootAsync;
        this.captureUiState = captureUiState;
        this.pathService = pathService;
        this.regionOverlayWindow = regionOverlayWindow;
        this.shortcutOverlayWindow = shortcutOverlayWindow;
        this.framingPreviewOverlayWindow = framingPreviewOverlayWindow;
        this.reShadeStatusProvider = reShadeStatusProvider ?? (static () => DefaultReShadeUiStatus);
        this.cancelCapture = cancelCapture;
        this.pendingSaveCountProvider = pendingSaveCountProvider;
        this.isSaveQueueFullProvider = isSaveQueueFullProvider;
        this.currentSavingFileProvider = currentSavingFileProvider;
        this.draftState = draftState ?? new CaptureDraftState(configuration, pathService);
        this.focusTracker = focusTracker ?? new TextInputFocusTracker(captureUiState);
        this.outputActions = outputActions ?? new CaptureOutputActions(pathService);
        this.toggleSettingsUi = toggleSettingsUi;
        this.switchToMiniBar = switchToMiniBar;
        this.countdownController = countdownController;
        this.historyCountProvider = historyCountProvider;
        this.toggleHistoryWindow = toggleHistoryWindow;
        this.thumbnailProvider = thumbnailProvider;
        this.openLoupeForEntry = openLoupeForEntry;
        this.activeZoneNameProvider = activeZoneNameProvider;
        this.activePresetNameProvider = activePresetNameProvider;

        // Logical unscaled dimensions: WindowHost.ApplyConditionals multiplies by GlobalScale automatically.
        this.Size = InitialWindowSize;
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = MinWindowSize,
            MaximumSize = MaxWindowSize,
        };

        this.TitleBarButtons.Add(new TitleBarButton
        {
            Icon = FontAwesomeIcon.CompressAlt,
            IconOffset = new Vector2(1.5f, 1f),
            Priority = 20,
            Click = _ => this.switchToMiniBar?.Invoke(),
            ShowTooltip = static () => ImGui.SetTooltip("Switch to GPose Mini Viewfinder Bar"),
        });

        this.TitleBarButtons.Add(new TitleBarButton
        {
            Icon = FontAwesomeIcon.Cog,
            IconOffset = new Vector2(1.5f, 1f),
            Priority = 10,
            Click = _ => this.toggleSettingsUi?.Invoke(),
            ShowTooltip = static () => ImGui.SetTooltip("Open Bazooka Lens Settings"),
        });
    }

    public void Dispose()
    {
        this.focusTracker.ClearSource(TextInputFocusTracker.MainWindowSource);
    }

    public override void OnClose()
    {
        this.focusTracker.ClearSource(TextInputFocusTracker.MainWindowSource);
        this.draftState.ResetMainWindowDraftsOnClose(this.configuration, this.captureUiState);
    }

    public override bool DrawConditions()
    {
        return !this.regionOverlayWindow.IsSuppressed && !this.shortcutOverlayWindow.IsSuppressed;
    }

    public override void Draw()
    {
        var textInputActive = false;
        var uiScale = BazookaLensTheme.UiScale;
        var (viewportWidth, viewportHeight) = GetViewportSize();
        var summary = CaptureOutputSummary.Compute(
            viewportWidth,
            viewportHeight,
            this.configuration.RegionEnabled,
            this.configuration.Region,
            this.configuration.SizeMode,
            this.configuration.Scale,
            this.configuration.TargetLongEdge,
            this.configuration.ImageFormat);

        // Zone 1: Fixed Header (zero vertical layout shift).
        this.DrawFixedHeader(viewportWidth, viewportHeight, summary, uiScale);
        ImGui.Separator();

        // Zone 2: Scrollable Capture Body.
        var footerHeight = BazookaLensTheme.Scaled(BazookaLensTheme.FooterHeight, uiScale);
        var footerTotalHeight = footerHeight + ImGui.GetStyle().ItemSpacing.Y + BazookaLensTheme.Scaled(4f, uiScale);
        if (ImGui.BeginChild("##MainBody", new Vector2(0f, -footerTotalHeight), false))
        {
            this.DrawProfileRow(viewportWidth, viewportHeight, uiScale, ref textInputActive);
            ImGui.Separator();

            ScaleSectionRenderer.Draw(
                this.configuration,
                this.captureUiState,
                this.draftState,
                viewportWidth,
                viewportHeight,
                summary.MaxSafeScale,
                uiScale,
                ref textInputActive,
                summary);

            ImGui.Separator();

            RegionAndGuidesSectionRenderer.DrawFrameAndGuides(
                this.configuration,
                this.draftState,
                this.regionOverlayWindow,
                this.framingPreviewOverlayWindow,
                summary,
                viewportWidth,
                viewportHeight,
                uiScale,
                ref textInputActive);

            ImGui.Separator();

            this.DrawWaitAndTimerSection(uiScale);
        }

        ImGui.EndChild();

        // Zone 3: Fixed-Height LAST Footer (constant height in all states).
        ImGui.Separator();
        LastCaptureFooterRenderer.Draw(
            this.configuration,
            this.captureUiState,
            this.outputActions,
            this.pendingSaveCountProvider,
            this.currentSavingFileProvider,
            footerHeight,
            uiScale,
            this.historyCountProvider,
            this.toggleHistoryWindow,
            this.thumbnailProvider,
            this.openLoupeForEntry);

        this.focusTracker.ReportSourceActive(TextInputFocusTracker.MainWindowSource, textInputActive);
    }

    internal static bool TryParseScaleDraft(string text, double maxSafeScale, out double scale, out string? error)
    {
        return CaptureDraftState.TryParseScaleDraft(text, maxSafeScale, out scale, out error);
    }

    internal static CaptureRegion ResolveRegionForActivation(
        CaptureRegion? existingRegion,
        bool regionCurrentlyEnabled,
        int viewportWidth,
        int viewportHeight)
    {
        return CaptureDraftState.ResolveRegionForActivation(existingRegion, regionCurrentlyEnabled, viewportWidth, viewportHeight);
    }

    private void DrawFixedHeader(int viewportWidth, int viewportHeight, CaptureOutputSummary summary, float uiScale)
    {
        var shortcut = this.configuration.Shortcut;
        var shootVisibleText = shortcut is null ? "Shoot" : $"Shoot ({shortcut})";
        var shootLabel = $"{shootVisibleText}###BazookaLensShoot";
        var scaledShootBase = BazookaLensTheme.Scaled(LogicalShootButtonSize, uiScale);
        var shootWidth = MathF.Max(
            scaledShootBase.X,
            ImGui.CalcTextSize(shootVisibleText).X + (ImGui.GetStyle().FramePadding.X * 2f) + BazookaLensTheme.Scaled(16f, uiScale));
        var shootSize = new Vector2(shootWidth, scaledShootBase.Y);

        var canShoot = this.captureUiState.CanTriggerButtonCapture && !summary.ExceedsDeviceLimit;
        var isSaveQueueFull = this.isSaveQueueFullProvider?.Invoke() == true;
        var isCountdownActive = this.countdownController?.IsActive == true;
        var contentRight = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;

        if (isCountdownActive)
        {
            var remainingCeil = this.countdownController!.RemainingSecondsCeil;
            ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.DangerPrimary);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.DangerHovered);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.DangerActive);
            if (ImGui.Button($"Cancel ({remainingCeil}s)###BazookaLensCancel", shootSize))
            {
                this.countdownController.Cancel();
                _ = this.cancelCapture?.Invoke();
            }

            ImGui.PopStyleColor(3);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Cancel self-timer countdown before capture starts.");
        }
        else if (this.captureUiState.IsCapturing && this.cancelCapture is not null)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.DangerPrimary);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.DangerHovered);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.DangerActive);
            if (ImGui.Button("Cancel###BazookaLensCancel", shootSize))
                _ = this.cancelCapture();
            ImGui.PopStyleColor(3);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Cancel the current capture and restore display and UI.");
        }
        else
        {
            var shootEnabled = canShoot && !isSaveQueueFull;
            if (!shootEnabled)
                ImGui.BeginDisabled();

            ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.AccentPrimary);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.AccentHovered);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.AccentActive);
            var clicked = ImGui.Button(shootLabel, shootSize);
            ImGui.PopStyleColor(3);

            if (!shootEnabled)
                ImGui.EndDisabled();

            if (clicked)
            {
                this.draftState.CommitPendingDraftsBeforeShoot(
                    this.configuration,
                    this.pathService,
                    this.captureUiState,
                    viewportWidth,
                    viewportHeight,
                    summary.MaxSafeScale);
                this.focusTracker.ClearAll();
                _ = this.shootAsync();
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                if (!shootEnabled)
                {
                    if (summary.BlockingError is { } shootBlockingError)
                        ImGui.SetTooltip(shootBlockingError);
                    else if (isSaveQueueFull)
                        ImGui.SetTooltip("Save queue is full. Wait for pending saves to finish.");
                    else if (this.captureUiState.HasInvalidScaleDraft)
                        ImGui.SetTooltip("Fix the custom scale input before shooting.");
                }
                else if (this.configuration.CountdownSeconds > 0)
                {
                    ImGui.SetTooltip($"Starts a {this.configuration.CountdownSeconds}s self-timer before capturing.");
                }
            }
        }

        var reShadeStatus = this.reShadeStatusProvider();
        DrawReShadeStatusBadge(reShadeStatus, contentRight, uiScale);

        // Single-line output summary + inline warning/blocking badge (no wrapping -> zero height jitter).
        var formatLabel = summary.ImageFormat switch
        {
            CaptureImageFormat.Jpeg => "JPEG",
            CaptureImageFormat.Bmp => "BMP",
            _ => "PNG",
        };
        var modeLabel = summary.RegionEnabled ? "Region" : "Full";
        var outputText = summary.ImageFormat == CaptureImageFormat.Bmp
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"Output: {summary.OutputWidth}\u00D7{summary.OutputHeight} \u00B7 {formatLabel} \u00B7 {modeLabel} \u00B7 {summary.AspectRatioText} (~{summary.EstimatedBmpBytes / (1024.0 * 1024.0):0.#} MB)")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"Output: {summary.OutputWidth}\u00D7{summary.OutputHeight} \u00B7 {formatLabel} \u00B7 {modeLabel} \u00B7 {summary.AspectRatioText}");

        ImGui.TextColored(BazookaLensTheme.MutedText, outputText);
        if (ImGui.IsItemHovered())
        {
            var ext = summary.ImageFormat switch
            {
                CaptureImageFormat.Jpeg => ".jpg",
                CaptureImageFormat.Bmp => ".bmp",
                _ => ".png",
            };
            var previewContext = new CapturePathContext(
                Region: summary.RegionEnabled ? summary.EffectiveSourceRegion : null,
                OutputWidth: summary.OutputWidth,
                OutputHeight: summary.OutputHeight,
                Scale: summary.Scale,
                ZoneName: this.activeZoneNameProvider?.Invoke(),
                PresetName: this.activePresetNameProvider?.Invoke(),
                Timestamp: DateTimeOffset.Now);
            var nextNamePreview = CapturePathTemplate.RenderPreview(
                this.configuration.FileNameTemplate,
                this.configuration.UseDateSubfolder,
                ext,
                previewContext);
            ImGui.SetTooltip($"Next file: {nextNamePreview}");
        }

        if (summary.BlockingError is { } blockingError)
        {
            ImGui.SameLine();
            DrawInlineAlertBadge("! Limit##OutputBlockingBadge", BazookaLensTheme.ErrorText, blockingError, uiScale);
        }
        else if (summary.TargetCapNotice is { } targetCapNotice)
        {
            ImGui.SameLine();
            DrawInlineAlertBadge("! Capped##OutputCapBadge", BazookaLensTheme.WarningText, targetCapNotice, uiScale);
        }
        else if (summary.SizeWarning is { } sizeWarning)
        {
            ImGui.SameLine();
            DrawInlineAlertBadge("! Warn##OutputWarningBadge", BazookaLensTheme.WarningText, sizeWarning, uiScale);
        }
    }

    private void DrawProfileRow(int viewportWidth, int viewportHeight, float uiScale, ref bool textInputActive)
    {
        var activeProfile = CaptureProfile.FindById(this.configuration.Profiles, this.configuration.ActiveProfileId);
        var previewLabel = activeProfile is null
            ? "None (Manual)"
            : FormatProfileComboLabel(activeProfile);

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(BazookaLensTheme.SectionTitleText, "PROFILE");
        ImGui.SameLine();

        var comboWidth = MathF.Max(
            BazookaLensTheme.Scaled(120f, uiScale),
            ImGui.GetContentRegionAvail().X - BazookaLensTheme.Scaled(122f, uiScale));
        ImGui.SetNextItemWidth(comboWidth);
        if (ImGui.BeginCombo("##MainProfileCombo", previewLabel))
        {
            var isManual = activeProfile is null;
            if (ImGui.Selectable("None (Manual)##Profile_None", isManual))
            {
                this.configuration.ActiveProfileId = null;
                this.configuration.Save();
            }

            if (isManual)
                ImGui.SetItemDefaultFocus();

            foreach (var profile in this.configuration.Profiles)
            {
                var isSelected = activeProfile is not null && string.Equals(activeProfile.Id, profile.Id, StringComparison.Ordinal);
                if (ImGui.Selectable($"{FormatProfileComboLabel(profile)}##Profile_{profile.Id}", isSelected))
                {
                    profile.ApplyToConfiguration(this.configuration, viewportWidth, viewportHeight);
                    this.configuration.Save();
                    this.draftState.SyncAllFromConfiguration(this.configuration, this.captureUiState);
                    this.outputActions.SetFeedback($"Applied profile '{profile.Name}'.", isError: false);
                }

                if (isSelected)
                    ImGui.SetItemDefaultFocus();
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Switch shot profile (or use /blens shoot @<name> / /blens profile <name>).");

        ImGui.SameLine();
        ImGui.BeginDisabled(activeProfile is null);
        if (ImGui.Button("Save##ProfileSave") && activeProfile is not null)
        {
            activeProfile.UpdateFromConfiguration(this.configuration, viewportWidth, viewportHeight);
            this.configuration.Save();
            this.outputActions.SetFeedback($"Saved current settings to '{activeProfile.Name}'.", isError: false);
        }

        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(activeProfile is null ? "Select a profile first to overwrite it." : $"Save current settings into '{activeProfile.Name}'.");

        ImGui.SameLine();
        if (ImGui.Button("+##ProfileNew"))
        {
            this.draftState.NewProfileNameDraft = CaptureProfile.GenerateUniqueName(this.configuration.Profiles, "Profile");
            ImGui.OpenPopup("##NewProfilePopup");
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Create a new shot profile from current settings.");

        ImGui.SameLine();
        ImGui.BeginDisabled(activeProfile is null);
        if (ImGui.Button("Del##ProfileDelete") && activeProfile is not null)
            ImGui.OpenPopup("##DeleteProfilePopup");
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(activeProfile is null ? "Select a profile to delete." : $"Delete '{activeProfile.Name}'.");

        if (ImGui.BeginPopup("##NewProfilePopup"))
        {
            ImGui.TextUnformatted("New Shot Profile");
            ImGui.SetNextItemWidth(BazookaLensTheme.Scaled(200f, uiScale));
            var nameDraft = this.draftState.NewProfileNameDraft;
            var enterPressed = ImGui.InputText(
                "##NewProfileNameInput",
                ref nameDraft,
                CaptureProfile.MaxNameLength,
                ImGuiInputTextFlags.EnterReturnsTrue);
            this.draftState.NewProfileNameDraft = nameDraft;
            textInputActive |= ImGui.IsItemActive();

            var createClicked = ImGui.Button("Create##NewProfileConfirm") || enterPressed;
            ImGui.SameLine();
            if (ImGui.Button("Cancel##NewProfileCancel"))
                ImGui.CloseCurrentPopup();

            if (createClicked)
            {
                var uniqueName = CaptureProfile.GenerateUniqueName(
                    this.configuration.Profiles,
                    this.draftState.NewProfileNameDraft);
                var created = CaptureProfile.CreateFromConfiguration(
                    this.configuration,
                    uniqueName,
                    viewportWidth,
                    viewportHeight);
                this.configuration.Profiles.Add(created);
                this.configuration.ActiveProfileId = created.Id;
                this.configuration.Save();
                this.outputActions.SetFeedback($"Created profile '{created.Name}'.", isError: false);
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
        }

        if (activeProfile is not null && ImGui.BeginPopup("##DeleteProfilePopup"))
        {
            ImGui.TextUnformatted($"Delete profile '{activeProfile.Name}'?");
            if (ImGui.Button("Delete##DeleteProfileConfirm"))
            {
                var deletedName = activeProfile.Name;
                this.configuration.Profiles.RemoveAll(p => string.Equals(p.Id, activeProfile.Id, StringComparison.Ordinal));
                this.configuration.ActiveProfileId = null;
                this.configuration.Save();
                this.outputActions.SetFeedback($"Deleted profile '{deletedName}'.", isError: false);
                ImGui.CloseCurrentPopup();
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel##DeleteProfileCancel"))
                ImGui.CloseCurrentPopup();

            ImGui.EndPopup();
        }
    }

    private void DrawWaitAndTimerSection(float uiScale)
    {
        ScaleSectionRenderer.DrawSectionHeader("WAIT & TIMER");

        var waitIndex = Array.IndexOf(RegionAndGuidesSectionRenderer.WaitPolicies, this.configuration.WaitPolicy);
        if (waitIndex < 0)
            waitIndex = 1;

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Wait");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(BazookaLensTheme.Scaled(92f, uiScale));
        if (ImGui.Combo("##MainWaitPolicy", ref waitIndex, RegionAndGuidesSectionRenderer.WaitPolicyLabels, RegionAndGuidesSectionRenderer.WaitPolicyLabels.Length))
        {
            this.configuration.WaitPolicy = RegionAndGuidesSectionRenderer.WaitPolicies[waitIndex];
            this.configuration.Save();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                "Fast: minimal frames for stateless/quick captures. Auto (default): balanced per-shader wait. Long: extra settle frames for heavy temporal or DOF presets.");
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Timer");
        ImGui.SameLine();

        var snappedTimer = CountdownController.SnapSeconds(this.configuration.CountdownSeconds);
        var timerIndex = Array.IndexOf(CountdownController.Presets, snappedTimer);
        if (timerIndex < 0)
            timerIndex = 0;

        ImGui.SetNextItemWidth(BazookaLensTheme.Scaled(76f, uiScale));
        if (ImGui.Combo("##MainCountdownTimer", ref timerIndex, TimerLabels, TimerLabels.Length))
        {
            this.configuration.CountdownSeconds = CountdownController.Presets[timerIndex];
            this.configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Self-timer delay (Off / 3s / 5s / 10s) before capture starts. Cancel anytime with zero display resize.");
    }

    internal static string FormatProfileComboLabel(CaptureProfile profile)
    {
        var sizeTag = profile.SizeMode == CaptureSizeMode.TargetLongEdge
            ? string.Create(CultureInfo.InvariantCulture, $"{profile.TargetLongEdge}px")
            : string.Create(CultureInfo.InvariantCulture, $"{profile.Scale:0.##}x");
        return $"{profile.Name} ({sizeTag})";
    }

    private static void DrawReShadeStatusBadge(ReShadeUiStatus status, float contentRight, float uiScale)
    {
        var style = ImGui.GetStyle();
        var pillWidth = ImGui.CalcTextSize(status.ShortLabel).X + (style.FramePadding.X * 2f);
        if (ImGui.GetItemRectMax().X + style.ItemSpacing.X + pillWidth <= contentRight)
        {
            ImGui.SameLine();
            var rightAlignedX = contentRight - pillWidth;
            if (rightAlignedX > ImGui.GetCursorScreenPos().X)
                ImGui.SetCursorScreenPos(new Vector2(rightAlignedX, ImGui.GetCursorScreenPos().Y));
        }

        var (bgColor, textColor) = status.Mode switch
        {
            ReShadeUiMode.PostEffectsDofActive => (new Vector4(0.14f, 0.36f, 0.24f, 0.92f), BazookaLensTheme.SuccessText),
            ReShadeUiMode.PostEffectsNoDof => (new Vector4(0.12f, 0.34f, 0.36f, 0.92f), BazookaLensTheme.InfoText),
            ReShadeUiMode.PostEffectsDisabled => (new Vector4(0.36f, 0.26f, 0.14f, 0.92f), BazookaLensTheme.WarningText),
            ReShadeUiMode.PostEffectsFallback => (new Vector4(0.40f, 0.29f, 0.10f, 0.92f), BazookaLensTheme.WarningText),
            ReShadeUiMode.DetectedIdle => (new Vector4(0.12f, 0.28f, 0.42f, 0.92f), BazookaLensTheme.SectionTitleText),
            _ => (new Vector4(0.22f, 0.24f, 0.28f, 0.85f), BazookaLensTheme.MutedText),
        };

        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, BazookaLensTheme.Scaled(BazookaLensTheme.HudPillRounding, uiScale));
        ImGui.PushStyleColor(ImGuiCol.Button, bgColor);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, bgColor);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, bgColor);
        ImGui.PushStyleColor(ImGuiCol.Text, textColor);
        ImGui.SmallButton($"{status.ShortLabel}##ReShadeStatusPill");
        ImGui.PopStyleColor(4);
        ImGui.PopStyleVar();

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(status.DetailTooltip);
    }

    private static void DrawInlineAlertBadge(string label, Vector4 color, string tooltip, float uiScale)
    {
        var bg = color with { W = 0.20f };
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, BazookaLensTheme.Scaled(BazookaLensTheme.ButtonRounding, uiScale));
        ImGui.PushStyleColor(ImGuiCol.Button, bg);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, bg);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, bg);
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.SmallButton(label);
        ImGui.PopStyleColor(4);
        ImGui.PopStyleVar();

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(tooltip);
    }

    private static (int Width, int Height) GetViewportSize()
    {
        var viewport = ImGui.GetMainViewport();
        return (
            Math.Max(1, (int)viewport.Size.X),
            Math.Max(1, (int)viewport.Size.Y));
    }
}
