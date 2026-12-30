using System;
using System.Globalization;
using System.Numerics;
using System.Threading.Tasks;
using BazookaLens.Capture;
using BazookaLens.Diagnostics;
using BazookaLens.Localization;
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
    private static readonly Vector2 InitialWindowSize = new(380f, 465f);
    private static readonly Vector2 MinWindowSize = new(355f, 420f);
    private static readonly Vector2 MaxWindowSize = new(640f, 900f);
    private const float LogicalHeaderButtonHeight = 32f;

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

    private bool pushedWindowChrome;
    private bool showExactRegionInputs;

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
            ShowTooltip = static () => ImGui.SetTooltip(Loc.T("main.tooltip.mini_bar")),
        });

        this.TitleBarButtons.Add(new TitleBarButton
        {
            Icon = FontAwesomeIcon.Cog,
            IconOffset = new Vector2(1.5f, 1f),
            Priority = 10,
            Click = _ => this.toggleSettingsUi?.Invoke(),
            ShowTooltip = static () => ImGui.SetTooltip(Loc.T("main.tooltip.settings")),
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

    public override void PreDraw()
    {
        BazookaLensTheme.PushWindowChrome(BazookaLensTheme.UiScale);
        this.pushedWindowChrome = true;
    }

    public override void PostDraw()
    {
        if (!this.pushedWindowChrome)
            return;

        BazookaLensTheme.PopWindowChrome();
        this.pushedWindowChrome = false;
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

        // Zone 1: Ultra-dense 1-row Fixed Header (zero vertical layout shift).
        this.DrawFixedHeader(viewportWidth, viewportHeight, summary, uiScale);
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Zone 2: Scrollable Capture Body (0 scroll at default 380x465).
        var footerHeight = BazookaLensTheme.Scaled(BazookaLensTheme.FooterHeight, uiScale);
        var footerTotalHeight = footerHeight + ImGui.GetStyle().ItemSpacing.Y + BazookaLensTheme.Scaled(2f, uiScale);
        if (ImGui.BeginChild("##MainBody", new Vector2(0f, -footerTotalHeight), false))
        {
            this.DrawProfileRow(viewportWidth, viewportHeight, uiScale, ref textInputActive);
            ImGui.Spacing();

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

            ImGui.Spacing();

            RegionAndGuidesSectionRenderer.DrawFrameAndGuides(
                this.configuration,
                this.draftState,
                this.regionOverlayWindow,
                this.framingPreviewOverlayWindow,
                summary,
                viewportWidth,
                viewportHeight,
                uiScale,
                ref this.showExactRegionInputs,
                ref textInputActive);
        }

        ImGui.EndChild();

        // Zone 3: Slim 60px Fixed-Height LAST Footer Card.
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
        var style = ImGui.GetStyle();
        var rowHeight = BazookaLensTheme.Scaled(LogicalHeaderButtonHeight, uiScale);
        var rowStart = ImGui.GetCursorScreenPos();
        var availWidth = ImGui.GetContentRegionAvail().X;
        var rowRight = rowStart.X + availWidth;

        var canShoot = this.captureUiState.CanTriggerButtonCapture && !summary.ExceedsDeviceLimit;
        var isSaveQueueFull = this.isSaveQueueFullProvider?.Invoke() == true;
        var isCountdownActive = this.countdownController?.IsActive == true;

        if (isCountdownActive)
        {
            var remainingCeil = this.countdownController!.RemainingSecondsCeil;
            ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.DangerPrimary);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.DangerHovered);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.DangerActive);
            if (ImGui.Button($"{Loc.Tf("main.cancel_timer", remainingCeil)}###BazookaLensCancel", new Vector2(0f, rowHeight)))
            {
                this.countdownController.Cancel();
                _ = this.cancelCapture?.Invoke();
            }

            ImGui.PopStyleColor(3);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Loc.T("main.tooltip.cancel_timer"));
        }
        else if (this.captureUiState.IsCapturing && this.cancelCapture is not null)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.DangerPrimary);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.DangerHovered);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.DangerActive);
            if (ImGui.Button($"{Loc.T("main.cancel_capture")}###BazookaLensCancel", new Vector2(0f, rowHeight)))
                _ = this.cancelCapture();
            ImGui.PopStyleColor(3);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Loc.T("main.tooltip.cancel_capture"));
        }
        else
        {
            var shootEnabled = canShoot && !isSaveQueueFull;
            if (!shootEnabled)
                ImGui.BeginDisabled();

            var clicked = BazookaLensTheme.DrawIconTextButton(
                "BazookaLensShoot",
                FontAwesomeIcon.Camera,
                Loc.T("main.shoot"),
                uiScale,
                BazookaLensTheme.AccentPrimary,
                BazookaLensTheme.AccentHovered,
                BazookaLensTheme.AccentActive,
                new Vector2(0f, rowHeight),
                padXLogical: 12f,
                gapLogical: 6f);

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
                        ImGui.SetTooltip(Loc.T("main.tooltip.queue_full"));
                    else if (this.captureUiState.HasInvalidScaleDraft)
                        ImGui.SetTooltip(Loc.T("main.tooltip.invalid_scale"));
                }
                else
                {
                    var shortcutText = this.configuration.Shortcut is { } sc ? $" ({sc})" : string.Empty;
                    var timerText = this.configuration.CountdownSeconds > 0
                        ? Loc.Tf("main.tooltip.capture_timer_line", this.configuration.CountdownSeconds)
                        : string.Empty;
                    ImGui.SetTooltip(Loc.Tf("main.tooltip.capture", shortcutText, timerText));
                }
            }
        }

        var shootRectMax = ImGui.GetItemRectMax();

        // Right-anchored vertically centered compact ReShade status pill.
        var reShadeStatus = this.reShadeStatusProvider();
        var compactPillLabel = FormatCompactReShadeLabel(reShadeStatus.Mode);
        var pillWidth = DrawReShadeStatusBadge(reShadeStatus, compactPillLabel, rowStart.Y, rowHeight, rowRight, uiScale);

        // Middle stacked readout (Line 1: bold resolution + optional alert; Line 2: format · mode · aspect · hotkey).
        var middleX = shootRectMax.X + BazookaLensTheme.Scaled(10f, uiScale);
        var middleRight = rowRight - pillWidth - BazookaLensTheme.Scaled(8f, uiScale);
        var middleWidth = MathF.Max(40f, middleRight - middleX);
        var drawList = ImGui.GetWindowDrawList();
        var lineHeight = ImGui.GetTextLineHeight();
        var lineGap = BazookaLensTheme.Scaled(1f, uiScale);
        var blockHeight = (lineHeight * 2f) + lineGap;
        var blockY = rowStart.Y + MathF.Max(0f, (rowHeight - blockHeight) * 0.5f);

        var resText = string.Create(CultureInfo.InvariantCulture, $"{summary.OutputWidth}\u00D7{summary.OutputHeight}");
        var alertColor = summary.BlockingError is not null
            ? BazookaLensTheme.ErrorText
            : summary.TargetCapNotice is not null || summary.SizeWarning is not null
                ? BazookaLensTheme.WarningText
                : (Vector4?)null;
        var alertTooltip = summary.BlockingError ?? summary.TargetCapNotice ?? summary.SizeWarning;

        drawList.PushClipRect(new Vector2(middleX, rowStart.Y), new Vector2(middleX + middleWidth, rowStart.Y + rowHeight), true);
        drawList.AddText(new Vector2(middleX, blockY), ImGui.GetColorU32(BazookaLensTheme.PrimaryText), resText);

        if (alertColor is { } aCol)
        {
            var resWidth = ImGui.CalcTextSize(resText).X;
            var dotX = middleX + resWidth + BazookaLensTheme.Scaled(6f, uiScale);
            if (dotX + BazookaLensTheme.Scaled(6f, uiScale) <= middleX + middleWidth)
            {
                var dotRadius = BazookaLensTheme.Scaled(3.5f, uiScale);
                drawList.AddCircleFilled(
                    new Vector2(dotX, blockY + (lineHeight * 0.5f)),
                    dotRadius,
                    ImGui.GetColorU32(aCol));
            }
        }

        var formatLabel = summary.ImageFormat switch
        {
            CaptureImageFormat.Jpeg => "JPEG",
            CaptureImageFormat.Bmp => "BMP",
            _ => "PNG",
        };
        var modeLabel = summary.RegionEnabled ? Loc.T("main.mode.region") : Loc.T("main.mode.full");
        var shortcutSuffix = this.configuration.Shortcut is { } shortcut
            ? $" \u00B7 {shortcut}"
            : string.Empty;
        var metaLine = summary.ImageFormat == CaptureImageFormat.Bmp
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{formatLabel} \u00B7 {summary.AspectRatioText} \u00B7 ~{summary.EstimatedBmpBytes / (1024.0 * 1024.0):0.#}MB")
            : $"{formatLabel} \u00B7 {modeLabel} \u00B7 {summary.AspectRatioText}{shortcutSuffix}";
        drawList.AddText(
            new Vector2(middleX, blockY + lineHeight + lineGap),
            ImGui.GetColorU32(BazookaLensTheme.MutedText),
            metaLine);
        drawList.PopClipRect();

        ImGui.SetCursorScreenPos(new Vector2(middleX, rowStart.Y));
        ImGui.InvisibleButton("##HeaderReadoutHit", new Vector2(middleWidth, rowHeight));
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
            var tip = alertTooltip is not null
                ? $"{alertTooltip}\n\n{Loc.Tf("main.tooltip.next_file", nextNamePreview)}"
                : Loc.Tf("main.tooltip.output_detail", summary.OutputWidth, summary.OutputHeight, formatLabel, modeLabel, summary.AspectRatioText, nextNamePreview);
            ImGui.SetTooltip(tip);
        }

        // Advance cursor cleanly below the 32px header row.
        ImGui.SetCursorScreenPos(new Vector2(rowStart.X, rowStart.Y + rowHeight + style.ItemSpacing.Y * 0.25f));
        ImGui.Dummy(Vector2.Zero);
    }

    private void DrawProfileRow(int viewportWidth, int viewportHeight, float uiScale, ref bool textInputActive)
    {
        var activeProfile = CaptureProfile.FindById(this.configuration.Profiles, this.configuration.ActiveProfileId);
        var previewLabel = activeProfile is null
            ? Loc.T("main.profile.manual")
            : FormatProfileComboLabel(activeProfile);

        var style = ImGui.GetStyle();
        var btnHeight = ImGui.GetFrameHeight();
        var btnSize = new Vector2(btnHeight, btnHeight);
        var rightButtonsWidth = (btnSize.X * 3f) + (style.ItemSpacing.X * 3f);
        var comboWidth = MathF.Max(BazookaLensTheme.Scaled(100f, uiScale), ImGui.GetContentRegionAvail().X - rightButtonsWidth);

        ImGui.SetNextItemWidth(comboWidth);
        if (ImGui.BeginCombo("##MainProfileCombo", previewLabel))
        {
            var isManual = activeProfile is null;
            if (ImGui.Selectable($"{Loc.T("main.profile.none_manual")}##Profile_None", isManual))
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
                    this.outputActions.SetFeedback(Loc.Tf("main.profile.applied", profile.Name), isError: false);
                }

                if (isSelected)
                    ImGui.SetItemDefaultFocus();
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("main.profile.tooltip.combo"));

        ImGui.SameLine();
        ImGui.BeginDisabled(activeProfile is null);
        if (BazookaLensTheme.DrawIconButton("ProfileSave", FontAwesomeIcon.Save, btnSize) && activeProfile is not null)
        {
            activeProfile.UpdateFromConfiguration(this.configuration, viewportWidth, viewportHeight);
            this.configuration.Save();
            this.outputActions.SetFeedback(Loc.Tf("main.profile.saved", activeProfile.Name), isError: false);
        }

        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(activeProfile is null ? Loc.T("main.profile.tooltip.save_disabled") : Loc.Tf("main.profile.tooltip.save", activeProfile.Name));

        ImGui.SameLine();
        if (BazookaLensTheme.DrawIconButton("ProfileNew", FontAwesomeIcon.Plus, btnSize))
        {
            this.draftState.NewProfileNameDraft = CaptureProfile.GenerateUniqueName(this.configuration.Profiles, "Profile");
            ImGui.OpenPopup("##NewProfilePopup");
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("main.profile.tooltip.new"));

        ImGui.SameLine();
        ImGui.BeginDisabled(activeProfile is null);
        if (BazookaLensTheme.DrawIconButton("ProfileDelete", FontAwesomeIcon.Trash, btnSize) && activeProfile is not null)
            ImGui.OpenPopup("##DeleteProfilePopup");
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(activeProfile is null ? Loc.T("main.profile.tooltip.delete_disabled") : Loc.Tf("main.profile.tooltip.delete", activeProfile.Name));

        if (ImGui.BeginPopup("##NewProfilePopup"))
        {
            ImGui.TextUnformatted(Loc.T("main.profile.new_title"));
            ImGui.SetNextItemWidth(BazookaLensTheme.Scaled(200f, uiScale));
            var nameDraft = this.draftState.NewProfileNameDraft;
            var enterPressed = ImGui.InputText(
                "##NewProfileNameInput",
                ref nameDraft,
                CaptureProfile.MaxNameLength,
                ImGuiInputTextFlags.EnterReturnsTrue);
            this.draftState.NewProfileNameDraft = nameDraft;
            textInputActive |= ImGui.IsItemActive();

            var createClicked = ImGui.Button($"{Loc.T("common.create")}##NewProfileConfirm") || enterPressed;
            ImGui.SameLine();
            if (ImGui.Button($"{Loc.T("common.cancel")}##NewProfileCancel"))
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
                this.outputActions.SetFeedback(Loc.Tf("main.profile.created", created.Name), isError: false);
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
        }

        if (activeProfile is not null && ImGui.BeginPopup("##DeleteProfilePopup"))
        {
            ImGui.TextUnformatted(Loc.Tf("main.profile.delete_confirm", activeProfile.Name));
            ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.DangerPrimary);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.DangerHovered);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.DangerActive);
            var confirmed = ImGui.Button($"{Loc.T("common.delete")}##DeleteProfileConfirm");
            ImGui.PopStyleColor(3);
            if (confirmed)
            {
                var deletedName = activeProfile.Name;
                this.configuration.Profiles.RemoveAll(p => string.Equals(p.Id, activeProfile.Id, StringComparison.Ordinal));
                this.configuration.ActiveProfileId = null;
                this.configuration.Save();
                this.outputActions.SetFeedback(Loc.Tf("main.profile.deleted", deletedName), isError: false);
                ImGui.CloseCurrentPopup();
            }

            ImGui.SameLine();
            if (ImGui.Button($"{Loc.T("common.cancel")}##DeleteProfileCancel"))
                ImGui.CloseCurrentPopup();

            ImGui.EndPopup();
        }
    }

    internal static string FormatProfileComboLabel(CaptureProfile profile)
    {
        var sizeTag = profile.SizeMode == CaptureSizeMode.TargetLongEdge
            ? string.Create(CultureInfo.InvariantCulture, $"{profile.TargetLongEdge}px")
            : string.Create(CultureInfo.InvariantCulture, $"{profile.Scale:0.##}x");
        return $"{profile.Name} ({sizeTag})";
    }

    internal static string FormatCompactReShadeLabel(ReShadeUiMode mode)
    {
        return mode switch
        {
            ReShadeUiMode.PostEffectsDofActive => Loc.T("reshade.badge.adof"),
            ReShadeUiMode.PostEffectsNoDof => Loc.T("reshade.badge.no_dof"),
            ReShadeUiMode.PostEffectsDisabled => Loc.T("reshade.badge.fx_off"),
            ReShadeUiMode.PostEffectsFallback => Loc.T("reshade.badge.fallback"),
            ReShadeUiMode.DetectedIdle => Loc.T("reshade.badge.idle"),
            _ => Loc.T("reshade.badge.viewport"),
        };
    }

    private static float DrawReShadeStatusBadge(
        ReShadeUiStatus status,
        string label,
        float rowTopY,
        float rowHeight,
        float rowRight,
        float uiScale)
    {
        var (bgColor, textColor) = status.Mode switch
        {
            ReShadeUiMode.PostEffectsDofActive => (new Vector4(0.114f, 0.329f, 0.220f, 0.88f), BazookaLensTheme.SuccessText),
            ReShadeUiMode.PostEffectsNoDof => (new Vector4(0.10f, 0.30f, 0.34f, 0.88f), BazookaLensTheme.InfoText),
            ReShadeUiMode.PostEffectsDisabled => (new Vector4(0.36f, 0.26f, 0.10f, 0.88f), BazookaLensTheme.WarningText),
            ReShadeUiMode.PostEffectsFallback => (new Vector4(0.38f, 0.28f, 0.09f, 0.88f), BazookaLensTheme.WarningText),
            ReShadeUiMode.DetectedIdle => (new Vector4(0.12f, 0.26f, 0.34f, 0.88f), BazookaLensTheme.SectionTitleText),
            _ => (new Vector4(0.18f, 0.20f, 0.25f, 0.86f), BazookaLensTheme.MutedText),
        };

        var pad = BazookaLensTheme.Scaled(new Vector2(7f, 3f), uiScale);
        var textSize = ImGui.CalcTextSize(label);
        var pillSize = textSize + (pad * 2f);
        var pillMin = new Vector2(rowRight - pillSize.X, rowTopY + ((rowHeight - pillSize.Y) * 0.5f));
        var pillMax = pillMin + pillSize;
        var rounding = BazookaLensTheme.Scaled(BazookaLensTheme.ButtonRounding, uiScale);

        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(pillMin, pillMax, ImGui.GetColorU32(bgColor), rounding);
        drawList.AddRect(pillMin, pillMax, ImGui.GetColorU32(BazookaLensTheme.ScaleAlpha(textColor, 0.35f)), rounding, ImDrawFlags.None, 1f);
        drawList.AddText(pillMin + pad, ImGui.GetColorU32(textColor), label);

        ImGui.SetCursorScreenPos(pillMin);
        ImGui.InvisibleButton("##ReShadeStatusPill", pillSize);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"{status.ShortLabel}\n{status.DetailTooltip}");

        return pillSize.X;
    }

    private static (int Width, int Height) GetViewportSize()
    {
        var viewport = ImGui.GetMainViewport();
        return (
            Math.Max(1, (int)viewport.Size.X),
            Math.Max(1, (int)viewport.Size.Y));
    }
}
