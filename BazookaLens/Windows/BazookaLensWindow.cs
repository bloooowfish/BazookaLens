using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.Diagnostics;
using BazookaLens.UI;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Windowing;

namespace BazookaLens.Windows;

internal sealed class BazookaLensWindow : Window, IDisposable
{
    private const int CustomScaleInputLength = 16;
    private const int SavePathInputLength = 512;
    private const float CustomScaleInputWidth = 96f;
    private const float NumberInputWidth = 80f;

    private static readonly Vector4 SectionTitleColor = new(0.42f, 0.78f, 1f, 1f);
    private static readonly Vector4 ErrorTextColor = new(1f, 0.35f, 0.35f, 1f);
    private static readonly Vector4 WarningTextColor = new(1f, 0.78f, 0.28f, 1f);
    private static readonly Vector4 SuccessTextColor = new(0.35f, 0.9f, 0.58f, 1f);
    private static readonly Vector4 RegionActiveTextColor = new(0.35f, 0.9f, 0.58f, 1f);
    private static readonly Vector4 RegionInactiveTextColor = new(0.72f, 0.72f, 0.72f, 1f);
    private static readonly Vector4 ActiveButtonColor = new(0.16f, 0.48f, 0.68f, 1f);
    private static readonly Vector4 ActiveButtonHoveredColor = new(0.20f, 0.56f, 0.78f, 1f);
    private static readonly Vector4 ActiveButtonActiveColor = new(0.12f, 0.42f, 0.62f, 1f);
    private static readonly Vector2 InitialWindowSize = new(395, 445);
    private static readonly Vector2 ShootButtonSize = new(120, 32);

    private static readonly string[] GuideModeLabels =
    [
        "None",
        "Rule of Thirds",
        "Center Cross",
        "Grid",
        "Golden",
    ];

    private static readonly CaptureImageFormat[] ImageFormats =
    [
        CaptureImageFormat.Png,
        CaptureImageFormat.Bmp,
    ];

    private static readonly (string Label, double Scale)[] ScalePresets =
    [
        ("1x", 1.0),
        ("1.5x", 1.5),
        ("2x", 2.0),
        ("2.5x", 2.5),
        ("3x", 3.0),
    ];

    private static readonly string[] ImageFormatLabels =
    [
        "PNG",
        "BMP",
    ];

    private static readonly ReShadeUiStatus DefaultReShadeUiStatus = new(
        ReShadeUiMode.ViewportOnly,
        "Capture: Viewport",
        "ReShade not detected. Capturing direct viewport.");

    private readonly Configuration configuration;
    private readonly Func<Task> shootAsync;
    private readonly CaptureUiState captureUiState;
    private readonly CapturePathService pathService;
    private readonly FileDialogManager folderDialogManager = new();
    private readonly RegionOverlayWindow regionOverlayWindow;
    private readonly ShortcutCaptureOverlayWindow shortcutOverlayWindow;
    private readonly FramingPreviewOverlayWindow? framingPreviewOverlayWindow;
    private readonly Func<ReShadeUiStatus> reShadeStatusProvider;
    private readonly Func<bool>? testShutterSound;

    private string customScaleText;
    private string savePathDraft;
    private string? scaleError;
    private string? savePathError;
    private bool isScaleDraftDirty;
    private bool isSavePathDraftDirty;

    private CaptureRegion? lastSyncedRegion;
    private int regionDraftX;
    private int regionDraftY;
    private int regionDraftW;
    private int regionDraftH;
    private bool isRegionDraftDirty;

    private int gridRowsDraft;
    private int gridColumnsDraft;
    private bool isGridDraftDirty;

    private int extraWaitFramesDraft;
    private bool isExtraWaitDraftDirty;

    public BazookaLensWindow(
        Configuration configuration,
        Func<Task> shootAsync,
        CaptureUiState captureUiState,
        CapturePathService pathService,
        RegionOverlayWindow regionOverlayWindow,
        ShortcutCaptureOverlayWindow shortcutOverlayWindow,
        FramingPreviewOverlayWindow? framingPreviewOverlayWindow = null,
        Func<ReShadeUiStatus>? reShadeStatusProvider = null,
        Func<bool>? testShutterSound = null)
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
        this.testShutterSound = testShutterSound;

        this.customScaleText = FormatScale(configuration.Scale);
        this.savePathDraft = configuration.SaveDirectory ?? pathService.GetScreenshotDirectory();
        this.gridRowsDraft = configuration.GridRows;
        this.gridColumnsDraft = configuration.GridColumns;
        this.extraWaitFramesDraft = configuration.ExtraWaitFrames;

        this.Size = InitialWindowSize;
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void Dispose()
    {
    }

    public override void OnClose()
    {
        this.captureUiState.IsTextInputActive = false;
        this.captureUiState.HasInvalidScaleDraft = false;
        this.customScaleText = FormatScale(this.configuration.Scale);
        this.scaleError = null;
        this.isScaleDraftDirty = false;

        if (this.savePathError is not null)
        {
            this.savePathDraft = this.configuration.SaveDirectory ?? this.pathService.GetScreenshotDirectory();
            this.savePathError = null;
            this.isSavePathDraftDirty = false;
        }

        this.isRegionDraftDirty = false;
        this.lastSyncedRegion = null;

        this.isGridDraftDirty = false;
        this.gridRowsDraft = this.configuration.GridRows;
        this.gridColumnsDraft = this.configuration.GridColumns;

        this.isExtraWaitDraftDirty = false;
        this.extraWaitFramesDraft = this.configuration.ExtraWaitFrames;
    }

    public override bool DrawConditions()
    {
        return !this.regionOverlayWindow.IsSuppressed && !this.shortcutOverlayWindow.IsSuppressed;
    }

    public override void Draw()
    {
        var textInputActive = false;
        var (viewportWidth, viewportHeight) = GetViewportSize();
        var summary = CaptureOutputSummary.Compute(
            viewportWidth,
            viewportHeight,
            this.configuration.RegionEnabled,
            this.configuration.Region,
            this.configuration.Scale,
            this.configuration.ImageFormat);

        this.DrawTopActionBar(viewportWidth, viewportHeight, summary);
        ImGui.Spacing();

        if (ImGui.BeginTabBar("BazookaLensTabs"))
        {
            if (ImGui.BeginTabItem("Capture"))
            {
                this.DrawScaleControls(viewportWidth, viewportHeight, summary.MaxSafeScale, ref textInputActive);
                ImGui.Separator();
                this.DrawRegionAndGuidesControls(viewportWidth, viewportHeight, summary, ref textInputActive);
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("Settings"))
            {
                this.DrawOutputControls(ref textInputActive);
                ImGui.Separator();
                this.DrawShortcutControls();
                ImGui.Separator();
                this.DrawFeedbackControls();
                ImGui.Separator();
                this.DrawAdvancedControls(ref textInputActive);
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();
        }

        this.folderDialogManager.Draw();
        this.captureUiState.IsTextInputActive = textInputActive;
    }

    private void DrawTopActionBar(int viewportWidth, int viewportHeight, CaptureOutputSummary summary)
    {
        var shortcut = this.configuration.Shortcut;
        var shootVisibleText = shortcut is null ? "Shoot" : $"Shoot ({shortcut})";
        var shootLabel = $"{shootVisibleText}###BazookaLensShoot";
        var shootWidth = MathF.Max(
            ShootButtonSize.X,
            ImGui.CalcTextSize(shootVisibleText).X + (ImGui.GetStyle().FramePadding.X * 2f) + 16f);

        var canShoot = this.captureUiState.CanTriggerButtonCapture && !summary.ExceedsDeviceLimit;
        if (!canShoot)
            ImGui.BeginDisabled();

        if (ImGui.Button(shootLabel, new Vector2(shootWidth, ShootButtonSize.Y)))
        {
            this.CommitPendingDraftsBeforeShoot(viewportWidth, viewportHeight, summary.MaxSafeScale);
            this.captureUiState.IsTextInputActive = false;
            _ = this.shootAsync();
        }

        if (!canShoot)
            ImGui.EndDisabled();

        if (!canShoot && summary.BlockingError is { } shootBlockingError && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(shootBlockingError);

        var contentRight = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(this.GetAvailabilityText(summary));

        var reShadeStatus = this.reShadeStatusProvider();
        this.DrawReShadeStatusPill(reShadeStatus, contentRight);

        var formatLabel = summary.ImageFormat == CaptureImageFormat.Bmp ? "BMP" : "PNG";
        var modeLabel = summary.RegionEnabled ? "Region" : "Full";
        var outputText = summary.ImageFormat == CaptureImageFormat.Bmp
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"Output: {summary.OutputWidth}x{summary.OutputHeight} ({formatLabel} \u00B7 {modeLabel} \u00B7 {summary.AspectRatioText} \u00B7 ~{summary.EstimatedBmpBytes / (1024.0 * 1024.0):0.#} MB)")
            : $"Output: {summary.OutputWidth}x{summary.OutputHeight} ({formatLabel} \u00B7 {modeLabel} \u00B7 {summary.AspectRatioText})";
        ImGui.TextWrapped(outputText);

        if (summary.BlockingError is { } blockingError)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, ErrorTextColor);
            ImGui.TextWrapped(blockingError);
            ImGui.PopStyleColor();
        }
        else if (summary.SizeWarning is { } sizeWarning)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, WarningTextColor);
            ImGui.TextWrapped(sizeWarning);
            ImGui.PopStyleColor();
        }

        this.DrawCaptureFeedbackBanner();
    }

    private void DrawReShadeStatusPill(ReShadeUiStatus status, float contentRight)
    {
        var style = ImGui.GetStyle();
        var pillWidth = ImGui.CalcTextSize(status.ShortLabel).X + (style.FramePadding.X * 2f);
        if (ImGui.GetItemRectMax().X + style.ItemSpacing.X + pillWidth <= contentRight)
            ImGui.SameLine();

        var (bgColor, textColor) = status.Mode switch
        {
            ReShadeUiMode.PostEffectsAutoDof => (new Vector4(0.14f, 0.36f, 0.24f, 0.92f), SuccessTextColor),
            ReShadeUiMode.PostEffectsFallback => (new Vector4(0.40f, 0.29f, 0.10f, 0.92f), WarningTextColor),
            ReShadeUiMode.DetectedIdle => (new Vector4(0.12f, 0.28f, 0.42f, 0.92f), SectionTitleColor),
            _ => (new Vector4(0.22f, 0.24f, 0.28f, 0.85f), RegionInactiveTextColor),
        };

        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 8f);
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

    private void DrawCaptureFeedbackBanner()
    {
        if (this.captureUiState.LastError is { } err)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, ErrorTextColor);
            ImGui.TextWrapped(err);
            ImGui.PopStyleColor();
            return;
        }

        if (this.captureUiState.LastResult is not { } result)
            return;

        var feedbackColor = result.Recovery.HasWarnings ? WarningTextColor : SuccessTextColor;
        var details = result.OutputWidth > 0 && result.OutputHeight > 0
            ? string.IsNullOrEmpty(result.CaptureSource)
                ? $" ({result.OutputWidth}x{result.OutputHeight})"
                : $" ({result.OutputWidth}x{result.OutputHeight}, {result.CaptureSource})"
            : string.Empty;

        ImGui.PushStyleColor(ImGuiCol.Text, feedbackColor);
        ImGui.TextWrapped($"{result.Message}{details}");
        ImGui.PopStyleColor();

        if (ImGui.SmallButton("Open File##LastResult"))
            this.OpenCapturedFile(result.OutputPath);

        ImGui.SameLine();
        if (ImGui.SmallButton("Open Folder##LastResult"))
            this.OpenCapturedFolder(result.OutputPath);

        ImGui.SameLine();
        if (ImGui.SmallButton("Copy Path##LastResult"))
            ImGui.SetClipboardText(result.OutputPath);

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Copy saved file path to clipboard");
    }

    private void CommitPendingDraftsBeforeShoot(int viewportWidth, int viewportHeight, double maxSafeScale)
    {
        if (this.isScaleDraftDirty || !string.Equals(this.customScaleText, FormatScale(this.configuration.Scale), StringComparison.Ordinal))
            this.ApplyScaleDraft(maxSafeScale);

        if (this.isSavePathDraftDirty)
            this.CommitSavePathDraft();

        if (this.configuration.RegionEnabled && this.isRegionDraftDirty)
            this.CommitRegionDraft(viewportWidth, viewportHeight);

        if (this.isGridDraftDirty)
            this.CommitGridDraft();

        if (this.isExtraWaitDraftDirty)
            this.CommitExtraWaitDraft();
    }

    private void DrawScaleControls(int viewportWidth, int viewportHeight, double maxSafeScale, ref bool textInputActive)
    {
        DrawSectionTitle("Scale");
        for (var i = 0; i < ScalePresets.Length; i++)
        {
            if (i > 0)
                ImGui.SameLine();

            this.DrawScalePreset(ScalePresets[i].Label, ScalePresets[i].Scale, viewportWidth, viewportHeight, maxSafeScale);
        }

        ImGui.TextUnformatted("Custom");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(CustomScaleInputWidth);
        var submitted = ImGui.InputText(
            "##CustomScale",
            ref this.customScaleText,
            CustomScaleInputLength,
            ImGuiInputTextFlags.EnterReturnsTrue);
        var edited = ImGui.IsItemEdited();
        var commitDraft = submitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();
        if (edited)
        {
            this.isScaleDraftDirty = true;
            this.ValidateScaleDraft(maxSafeScale);
        }
        else if (this.isScaleDraftDirty && this.scaleError is not null)
        {
            this.ValidateScaleDraft(maxSafeScale);
        }

        if (commitDraft)
            this.ApplyScaleDraft(maxSafeScale);

        ImGui.SameLine();
        ImGui.TextUnformatted($"x  (Max = {FormatScale(maxSafeScale)}x)");
        if (maxSafeScale < CaptureScalePolicy.MaxScale && ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                $"Limited by the {ResizeProbeService.MaxDeviceRouteDimension}px per-axis device cap on {viewportWidth}x{viewportHeight} (global max: {FormatScale(CaptureScalePolicy.MaxScale)}x).");
        }

        if (this.scaleError is not null)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, ErrorTextColor);
            ImGui.TextWrapped(this.scaleError);
            ImGui.PopStyleColor();
        }
    }

    private void DrawScalePreset(string label, double scale, int viewportWidth, int viewportHeight, double maxSafeScale)
    {
        var isDisabled = Math.Abs(scale - 1.0) > double.Epsilon && CaptureScalePolicy.ExceedsSafeScale(scale, maxSafeScale);
        var isActive = Math.Abs(this.configuration.Scale - scale) < 0.001;
        if (isDisabled)
            ImGui.BeginDisabled();

        if (isActive)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, ActiveButtonColor);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ActiveButtonHoveredColor);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, ActiveButtonActiveColor);
        }

        var clicked = ImGui.Button(label);

        if (isActive)
            ImGui.PopStyleColor(3);

        if (isDisabled)
            ImGui.EndDisabled();

        if (isDisabled && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(
                $"Exceeds {ResizeProbeService.MaxDeviceRouteDimension}px limit on {viewportWidth}x{viewportHeight}. Max: {FormatScale(maxSafeScale)}x");
        }

        if (clicked)
        {
            this.configuration.Scale = scale;
            this.configuration.Save();
            this.customScaleText = FormatScale(scale);
            this.scaleError = null;
            this.isScaleDraftDirty = false;
            this.captureUiState.HasInvalidScaleDraft = false;
        }
    }

    private void DrawRegionAndGuidesControls(
        int viewportWidth,
        int viewportHeight,
        CaptureOutputSummary summary,
        ref bool textInputActive)
    {
        DrawSectionTitle("Region & Guides");
        var regionEnabled = this.configuration.RegionEnabled;

        if (ImGui.Checkbox("Use Region", ref regionEnabled))
        {
            if (regionEnabled)
                this.EnableRegionFromToggle(viewportWidth, viewportHeight);
            else
                this.DisableRegion();
        }

        ImGui.SameLine();
        ImGui.TextColored(
            this.configuration.RegionEnabled ? RegionActiveTextColor : RegionInactiveTextColor,
            this.configuration.RegionEnabled ? "Region capture active" : "Full frame capture");

        if (ImGui.Button(this.regionOverlayWindow.IsOpen ? "Close Overlay" : "Edit Overlay"))
        {
            if (this.regionOverlayWindow.IsOpen)
            {
                this.regionOverlayWindow.CloseEditor();
            }
            else
            {
                this.EnableRegionForEditingFromViewport();
                this.SyncRegionDraftFromConfiguration(viewportWidth, viewportHeight);
                this.regionOverlayWindow.OpenEditor();
            }
        }

        ImGui.SameLine();
        var isPreviewOpen = this.framingPreviewOverlayWindow?.IsOpen == true;
        if (isPreviewOpen)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, ActiveButtonColor);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ActiveButtonHoveredColor);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, ActiveButtonActiveColor);
        }

        var previewClicked = ImGui.Button(isPreviewOpen ? "Hide Preview##FramingPreview" : "Preview##FramingPreview");

        if (isPreviewOpen)
            ImGui.PopStyleColor(3);

        if (previewClicked && this.framingPreviewOverlayWindow is not null)
            this.framingPreviewOverlayWindow.IsOpen = !this.framingPreviewOverlayWindow.IsOpen;

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Toggle click-through framing preview overlay while posing in GPose.");

        if (summary.IsRegionOutOfBounds && this.configuration.Region is { } outOfBoundsRegion)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, WarningTextColor);
            ImGui.TextWrapped("Region exceeds current viewport and will be clamped.");
            ImGui.PopStyleColor();

            if (ImGui.SmallButton("Clamp to Viewport##RegionClamp"))
            {
                var clamped = ClampRegion(outOfBoundsRegion, viewportWidth, viewportHeight);
                this.configuration.Region = clamped;
                this.configuration.Save();
                this.SyncRegionDraft(clamped);
            }
        }

        ImGui.BeginDisabled(!this.configuration.RegionEnabled);

        this.DrawRegionQuickActions(viewportWidth, viewportHeight);
        this.DrawRegionNumericInputs(viewportWidth, viewportHeight, ref textInputActive);

        ImGui.EndDisabled();

        this.DrawGuideControls(ref textInputActive);
    }

    private void DrawRegionQuickActions(int viewportWidth, int viewportHeight)
    {
        var style = ImGui.GetStyle();
        var rowStartX = ImGui.GetCursorScreenPos().X;
        var rowRight = rowStartX + ImGui.GetContentRegionAvail().X;
        var currentX = rowStartX;
        var activeRegion = this.configuration.RegionEnabled ? this.configuration.Region : null;

        foreach (var preset in RegionAspectPreset.Presets)
        {
            var state = activeRegion is not null
                ? preset.GetDisplayState(activeRegion)
                : new RegionAspectPresetState(preset.Label, IsActive: false, IsFlipped: false, NextRatio: preset.Ratio, NextLabel: preset.Label);
            var flippedWidth = preset.FlippedLabel is not null
                ? ImGui.CalcTextSize(preset.FlippedLabel).X + (style.FramePadding.X * 2f)
                : 0f;
            var buttonWidth = MathF.Max(
                ImGui.CalcTextSize(preset.Label).X + (style.FramePadding.X * 2f),
                flippedWidth);
            if (currentX > rowStartX && currentX + buttonWidth <= rowRight)
                ImGui.SameLine();

            if (state.IsActive)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, ActiveButtonColor);
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ActiveButtonHoveredColor);
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, ActiveButtonActiveColor);
            }

            var clicked = ImGui.SmallButton($"{state.DisplayLabel}##RegionPreset_{preset.Label}");

            if (state.IsActive)
                ImGui.PopStyleColor(3);

            currentX = ImGui.GetItemRectMax().X + style.ItemSpacing.X;

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(preset.BuildTooltip(state));

            if (clicked)
            {
                var nextRegion = RegionAspectPreset.ApplyOrFlip(this.configuration.Region, preset, viewportWidth, viewportHeight);
                this.configuration.Region = nextRegion;
                this.configuration.RegionEnabled = true;
                this.configuration.Save();
                this.SyncRegionDraft(nextRegion);
            }
        }

        var centerWidth = ImGui.CalcTextSize("Center").X + (style.FramePadding.X * 2f);
        if (currentX > rowStartX && currentX + centerWidth <= rowRight)
            ImGui.SameLine();

        if (ImGui.SmallButton("Center##Region"))
        {
            var current = this.configuration.Region ?? RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight);
            var centered = new RegionSelectionState(current.X, current.Y, current.Width, current.Height).CenterInViewport(viewportWidth, viewportHeight);
            var nextRegion = new CaptureRegion(centered.X, centered.Y, centered.Width, centered.Height);
            this.configuration.Region = nextRegion;
            this.configuration.RegionEnabled = true;
            this.configuration.Save();
            this.SyncRegionDraft(nextRegion);
        }

        currentX = ImGui.GetItemRectMax().X + style.ItemSpacing.X;

        var resetWidth = ImGui.CalcTextSize("Reset 75%").X + (style.FramePadding.X * 2f);
        if (currentX > rowStartX && currentX + resetWidth <= rowRight)
            ImGui.SameLine();

        if (ImGui.SmallButton("Reset 75%##Region"))
        {
            var nextRegion = RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight);
            this.configuration.Region = nextRegion;
            this.configuration.RegionEnabled = true;
            this.configuration.Save();
            this.SyncRegionDraft(nextRegion);
        }
    }

    private void DrawRegionNumericInputs(int viewportWidth, int viewportHeight, ref bool textInputActive)
    {
        var displayRegion = this.configuration.Region ?? CaptureRegion.Full(viewportWidth, viewportHeight);
        if ((!this.isRegionDraftDirty || !this.configuration.RegionEnabled) && this.lastSyncedRegion != displayRegion)
            this.SyncRegionDraft(displayRegion);

        ImGui.SetNextItemWidth(NumberInputWidth);
        var xSubmitted = ImGui.InputInt("X##RegionX", ref this.regionDraftX, 0, 0, "%d", ImGuiInputTextFlags.EnterReturnsTrue);
        var edited = ImGui.IsItemEdited();
        var commit = xSubmitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();

        ImGui.SameLine();
        ImGui.SetNextItemWidth(NumberInputWidth);
        var ySubmitted = ImGui.InputInt("Y##RegionY", ref this.regionDraftY, 0, 0, "%d", ImGuiInputTextFlags.EnterReturnsTrue);
        edited |= ImGui.IsItemEdited();
        commit |= ySubmitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();

        ImGui.SetNextItemWidth(NumberInputWidth);
        var wSubmitted = ImGui.InputInt("W##RegionW", ref this.regionDraftW, 0, 0, "%d", ImGuiInputTextFlags.EnterReturnsTrue);
        edited |= ImGui.IsItemEdited();
        commit |= wSubmitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();

        ImGui.SameLine();
        ImGui.SetNextItemWidth(NumberInputWidth);
        var hSubmitted = ImGui.InputInt("H##RegionH", ref this.regionDraftH, 0, 0, "%d", ImGuiInputTextFlags.EnterReturnsTrue);
        edited |= ImGui.IsItemEdited();
        commit |= hSubmitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();

        if (edited)
            this.isRegionDraftDirty = true;

        if (commit)
            this.CommitRegionDraft(viewportWidth, viewportHeight);
    }

    private void DrawGuideControls(ref bool textInputActive)
    {
        ImGui.Spacing();
        ImGui.TextUnformatted("Overlay Guides");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Shown in Region Overlay and Framing Preview. Never captured.");

        var guideIndex = Math.Clamp((int)this.configuration.GuideMode, 0, GuideModeLabels.Length - 1);
        ImGui.SetNextItemWidth(160f);
        if (ImGui.Combo("Guide Mode", ref guideIndex, GuideModeLabels, GuideModeLabels.Length))
        {
            this.configuration.GuideMode = (GuideMode)guideIndex;
            this.configuration.Save();
        }

        if (this.configuration.GuideMode != GuideMode.Grid)
            return;

        if (!this.isGridDraftDirty)
        {
            this.gridRowsDraft = this.configuration.GridRows;
            this.gridColumnsDraft = this.configuration.GridColumns;
        }

        ImGui.SetNextItemWidth(NumberInputWidth);
        var rowsSubmitted = ImGui.InputInt("Rows", ref this.gridRowsDraft, 0, 0, "%d", ImGuiInputTextFlags.EnterReturnsTrue);
        var edited = ImGui.IsItemEdited();
        var commit = rowsSubmitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();

        ImGui.SameLine();
        ImGui.SetNextItemWidth(NumberInputWidth);
        var colsSubmitted = ImGui.InputInt("Columns", ref this.gridColumnsDraft, 0, 0, "%d", ImGuiInputTextFlags.EnterReturnsTrue);
        edited |= ImGui.IsItemEdited();
        commit |= colsSubmitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();

        if (edited)
            this.isGridDraftDirty = true;

        if (commit)
            this.CommitGridDraft();
    }

    private void DrawOutputControls(ref bool textInputActive)
    {
        DrawSectionTitle("Output");
        this.DrawSavePathControls(ref textInputActive);
        this.DrawFormatControls();
    }

    private void DrawSavePathControls(ref bool textInputActive)
    {
        var browseButtonSize = new Vector2(ImGui.GetFrameHeight(), ImGui.GetFrameHeight());
        var inputWidth = Math.Max(
            1f,
            ImGui.GetContentRegionAvail().X - browseButtonSize.X - ImGui.GetStyle().ItemSpacing.X);

        ImGui.SetNextItemWidth(inputWidth);
        var submitted = ImGui.InputText(
            "##SavePath",
            ref this.savePathDraft,
            SavePathInputLength,
            ImGuiInputTextFlags.EnterReturnsTrue);
        var edited = ImGui.IsItemEdited();
        var commitDraft = submitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();
        if (ImGui.IsItemHovered() && !string.IsNullOrEmpty(this.savePathDraft))
            ImGui.SetTooltip(this.savePathDraft);

        if (edited)
        {
            this.isSavePathDraftDirty = true;
            this.savePathError = null;
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButton("SelectSavePathFolder", FontAwesomeIcon.FolderOpen, browseButtonSize))
            this.OpenSavePathFolderDialog();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Select Folder");

        if (commitDraft)
            this.CommitSavePathDraft();

        var isUsingDefault = this.configuration.SaveDirectory is null;
        ImGui.BeginDisabled(isUsingDefault);
        if (ImGui.Button("Use Default##SavePath"))
        {
            this.configuration.SaveDirectory = null;
            this.configuration.Save();
            this.savePathDraft = this.pathService.GetScreenshotDirectory();
            this.savePathError = null;
            this.isSavePathDraftDirty = false;
        }
        ImGui.EndDisabled();

        ImGui.SameLine();
        if (ImGui.Button("Open Folder##SavePath"))
            this.OpenScreenshotFolder();

        if (this.savePathError is not null)
        {
            ImGui.SameLine();
            if (ImGui.Button("Revert##SavePath"))
            {
                this.savePathDraft = this.configuration.SaveDirectory ?? this.pathService.GetScreenshotDirectory();
                this.savePathError = null;
                this.isSavePathDraftDirty = false;
            }
        }

        if (this.savePathError is not null)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, ErrorTextColor);
            ImGui.TextWrapped(this.savePathError);
            ImGui.PopStyleColor();
        }
    }

    private void DrawFormatControls()
    {
        var formatIndex = Array.IndexOf(ImageFormats, this.configuration.ImageFormat);
        if (formatIndex < 0)
            formatIndex = 0;

        ImGui.SetNextItemWidth(160f);
        if (ImGui.Combo("Image Format", ref formatIndex, ImageFormatLabels, ImageFormatLabels.Length))
        {
            this.configuration.ImageFormat = ImageFormats[formatIndex];
            this.configuration.Save();
        }
    }

    private void DrawShortcutControls()
    {
        DrawSectionTitle("Shortcut");
        ImGui.TextUnformatted($"Current: {KeyboardShortcut.Format(this.configuration.Shortcut)}");
        if (ImGui.Button("Set Shortcut"))
            this.shortcutOverlayWindow.OpenRecording();

        ImGui.SameLine();
        ImGui.BeginDisabled(this.configuration.Shortcut is null);
        if (ImGui.Button("Clear Shortcut"))
        {
            this.configuration.Shortcut = null;
            this.configuration.Save();
        }
        ImGui.EndDisabled();
    }

    private void DrawFeedbackControls()
    {
        DrawSectionTitle("Feedback");
        var changed = false;

        var showProgressHud = this.configuration.ShowCaptureProgressHud;
        if (ImGui.Checkbox("Show capture progress HUD", ref showProgressHud))
        {
            this.configuration.ShowCaptureProgressHud = showProgressHud;
            changed = true;
        }

        var enableShutterFlash = this.configuration.EnableShutterFlash;
        if (ImGui.Checkbox("Shutter flash", ref enableShutterFlash))
        {
            this.configuration.EnableShutterFlash = enableShutterFlash;
            changed = true;
        }

        var enableShutterSound = this.configuration.EnableShutterSound;
        if (ImGui.Checkbox("Shutter sound (FF14 SE)", ref enableShutterSound))
        {
            this.configuration.EnableShutterSound = enableShutterSound;
            changed = true;
        }

        if (this.testShutterSound is not null)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Test##ShutterSoundTest"))
                _ = this.testShutterSound();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Play FF14 native screenshot sound (SE 33)");
        }

        var showCompletionToast = this.configuration.ShowCompletionToast;
        if (ImGui.Checkbox("Show completion toast", ref showCompletionToast))
        {
            this.configuration.ShowCompletionToast = showCompletionToast;
            changed = true;
        }

        if (changed)
            this.configuration.Save();
    }

    private void DrawAdvancedControls(ref bool textInputActive)
    {
        var advancedLabel = this.configuration.ExtraWaitFrames > 0
            ? $"Advanced (Extra wait: +{this.configuration.ExtraWaitFrames}f)###Advanced"
            : "Advanced###Advanced";

        if (!ImGui.CollapsingHeader(advancedLabel))
            return;

        ImGui.TextWrapped("Focus recovery is automatic. Usually no adjustment is needed.");

        if (!this.isExtraWaitDraftDirty)
            this.extraWaitFramesDraft = this.configuration.ExtraWaitFrames;

        ImGui.SetNextItemWidth(NumberInputWidth);
        var submitted = ImGui.InputInt(
            "Additional wait frames",
            ref this.extraWaitFramesDraft,
            0,
            0,
            "%d",
            ImGuiInputTextFlags.EnterReturnsTrue);
        var edited = ImGui.IsItemEdited();
        var commit = submitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();

        if (edited)
            this.isExtraWaitDraftDirty = true;

        if (commit)
            this.CommitExtraWaitDraft();

        var displayFrames = Math.Clamp(this.extraWaitFramesDraft, 0, ReShadeCaptureReadiness.MaxExtraFrames);
        ImGui.SameLine();
        ImGui.TextUnformatted(string.Create(CultureInfo.InvariantCulture, $"~{displayFrames / 60.0:0.0}s @ 60fps"));

        if (this.configuration.ExtraWaitFrames > 0)
        {
            if (ImGui.SmallButton("Reset (0)##ExtraWait"))
            {
                this.configuration.ExtraWaitFrames = 0;
                this.configuration.Save();
                this.extraWaitFramesDraft = 0;
                this.isExtraWaitDraftDirty = false;
            }
        }

        ImGui.TextWrapped("Default: 0. Adds a delay after automatic focus recovery for unusual presets.");
    }

    private string GetAvailabilityText(CaptureOutputSummary summary)
    {
        if (this.captureUiState.IsCapturing)
            return "Capturing...";
        if (this.captureUiState.IsShortcutRecording)
            return "Shortcut recording...";
        if (this.captureUiState.HasInvalidScaleDraft)
            return "Finish editing scale";
        if (summary.ExceedsDeviceLimit)
            return "Scale exceeds limit";
        if (this.captureUiState.IsTextInputActive)
            return "Editing text";
        return "Ready";
    }

    private void ValidateScaleDraft(double maxSafeScale)
    {
        if (TryParseScaleDraft(this.customScaleText, maxSafeScale, out _, out var error))
        {
            this.scaleError = null;
            this.captureUiState.HasInvalidScaleDraft = false;
            return;
        }

        this.scaleError = error;
        this.captureUiState.HasInvalidScaleDraft = true;
    }

    private void ApplyScaleDraft(double maxSafeScale)
    {
        if (!TryParseScaleDraft(this.customScaleText, maxSafeScale, out var scale, out var error))
        {
            this.scaleError = error;
            this.captureUiState.HasInvalidScaleDraft = true;
            return;
        }

        this.configuration.Scale = scale;
        this.configuration.Save();
        this.customScaleText = FormatScale(this.configuration.Scale);
        this.scaleError = null;
        this.isScaleDraftDirty = false;
        this.captureUiState.HasInvalidScaleDraft = false;
    }

    private void CommitSavePathDraft()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(this.savePathDraft))
            {
                this.configuration.SaveDirectory = null;
                this.savePathDraft = this.pathService.GetScreenshotDirectory();
            }
            else
            {
                Directory.CreateDirectory(this.savePathDraft);
                this.configuration.SaveDirectory = this.savePathDraft;
            }

            this.configuration.Save();
            this.savePathError = null;
            this.isSavePathDraftDirty = false;
        }
        catch (Exception ex)
        {
            this.savePathError = ex.Message;
            PluginServices.Log.Warning(ex, "Failed to apply configured screenshot directory.");
        }
    }

    private void CommitRegionDraft(int viewportWidth, int viewportHeight)
    {
        var clamped = ClampRegion(
            new CaptureRegion(
                this.regionDraftX,
                this.regionDraftY,
                Math.Max(1, this.regionDraftW),
                Math.Max(1, this.regionDraftH)),
            viewportWidth,
            viewportHeight);
        this.configuration.Region = clamped;
        this.configuration.RegionEnabled = true;
        this.configuration.Save();
        this.SyncRegionDraft(clamped);
    }

    private void SyncRegionDraftFromConfiguration(int viewportWidth, int viewportHeight)
    {
        this.SyncRegionDraft(this.configuration.Region ?? CaptureRegion.Full(viewportWidth, viewportHeight));
    }

    private void SyncRegionDraft(CaptureRegion region)
    {
        this.regionDraftX = region.X;
        this.regionDraftY = region.Y;
        this.regionDraftW = region.Width;
        this.regionDraftH = region.Height;
        this.lastSyncedRegion = region;
        this.isRegionDraftDirty = false;
    }

    private void CommitGridDraft()
    {
        var rows = GuideLayout.ClampGridDivision(this.gridRowsDraft);
        var columns = GuideLayout.ClampGridDivision(this.gridColumnsDraft);
        this.configuration.GridRows = rows;
        this.configuration.GridColumns = columns;
        this.configuration.Save();
        this.gridRowsDraft = rows;
        this.gridColumnsDraft = columns;
        this.isGridDraftDirty = false;
    }

    private void CommitExtraWaitDraft()
    {
        var clamped = Math.Clamp(this.extraWaitFramesDraft, 0, ReShadeCaptureReadiness.MaxExtraFrames);
        this.configuration.ExtraWaitFrames = clamped;
        this.configuration.Save();
        this.extraWaitFramesDraft = clamped;
        this.isExtraWaitDraftDirty = false;
    }

    private void OpenSavePathFolderDialog()
    {
        this.folderDialogManager.OpenFolderDialog(
            "Select Screenshot Folder",
            this.OnSavePathFolderSelected,
            this.GetFolderDialogStartPath(),
            isModal: true);
    }

    private string GetFolderDialogStartPath()
    {
        if (!string.IsNullOrWhiteSpace(this.savePathDraft) && Directory.Exists(this.savePathDraft))
            return this.savePathDraft;

        return this.pathService.GetScreenshotDirectory();
    }

    private void OnSavePathFolderSelected(bool success, string path)
    {
        if (!success || string.IsNullOrWhiteSpace(path))
            return;

        this.savePathDraft = path;
        this.isSavePathDraftDirty = true;
        this.CommitSavePathDraft();
    }

    private void OpenScreenshotFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = this.pathService.GetScreenshotDirectory(),
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            this.savePathError = ex.Message;
            PluginServices.Log.Warning(ex, "Failed to open screenshot directory.");
        }
    }

    private void OpenCapturedFile(string outputPath)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = outputPath,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            PluginServices.Log.Warning(ex, "Failed to open captured screenshot file: {Path}", outputPath);
        }
    }

    private void OpenCapturedFolder(string outputPath)
    {
        try
        {
            var folder = Path.GetDirectoryName(outputPath);
            if (string.IsNullOrWhiteSpace(folder))
                folder = this.pathService.GetScreenshotDirectory();

            Process.Start(new ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            PluginServices.Log.Warning(ex, "Failed to open captured screenshot folder for: {Path}", outputPath);
        }
    }

    internal static CaptureRegion ResolveRegionForActivation(
        CaptureRegion? existingRegion,
        bool regionCurrentlyEnabled,
        int viewportWidth,
        int viewportHeight)
    {
        if (regionCurrentlyEnabled)
            return RegionSelectionDefaults.CreateCenteredOrClampExisting(existingRegion, viewportWidth, viewportHeight);

        var fullFrame = CaptureRegion.Full(viewportWidth, viewportHeight);
        return existingRegion is null || existingRegion.Value == fullFrame
            ? RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight)
            : RegionSelectionDefaults.ClampRegion(existingRegion.Value, viewportWidth, viewportHeight);
    }

    private void EnableRegionFromToggle(int viewportWidth, int viewportHeight)
    {
        var nextRegion = ResolveRegionForActivation(
            this.configuration.Region,
            regionCurrentlyEnabled: false,
            viewportWidth,
            viewportHeight);
        this.configuration.Region = nextRegion;
        this.configuration.RegionEnabled = true;
        this.configuration.Save();
        this.SyncRegionDraft(nextRegion);
    }

    private void DisableRegion()
    {
        this.configuration.RegionEnabled = false;
        this.configuration.Save();
        this.isRegionDraftDirty = false;
        this.lastSyncedRegion = null;
        this.regionOverlayWindow.CloseEditor();
    }

    private void EnableRegionForEditingFromViewport()
    {
        var (viewportWidth, viewportHeight) = GetViewportSize();

        this.configuration.Region = ResolveRegionForActivation(
            this.configuration.Region,
            this.configuration.RegionEnabled,
            viewportWidth,
            viewportHeight);
        this.configuration.RegionEnabled = true;
        this.configuration.Save();
    }

    private static void DrawSectionTitle(string title)
    {
        ImGui.Spacing();
        ImGui.TextColored(SectionTitleColor, $"[ {title} ]");
    }

    private static (int Width, int Height) GetViewportSize()
    {
        var viewport = ImGui.GetMainViewport();
        return (
            Math.Max(1, (int)viewport.Size.X),
            Math.Max(1, (int)viewport.Size.Y));
    }

    private static CaptureRegion ClampRegion(CaptureRegion region, int viewportWidth, int viewportHeight)
    {
        return RegionSelectionDefaults.ClampRegion(region, viewportWidth, viewportHeight);
    }

    internal static bool TryParseScaleDraft(string text, double maxSafeScale, out double scale, out string? error)
    {
        scale = 0;
        error = null;
        var trimmed = text.Trim();
        var decimalIndex = trimmed.IndexOf('.', StringComparison.Ordinal);
        if (decimalIndex >= 0 && trimmed.Length - decimalIndex - 1 > 2)
        {
            error = "Scale accepts up to two decimal places.";
            return false;
        }

        if (!double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out scale))
        {
            error = "Scale must be a number.";
            return false;
        }

        scale = CaptureScalePolicy.Normalize(scale);
        if (!CaptureScalePolicy.IsValid(scale, out error))
            return false;

        if (Math.Abs(scale - 1.0) > double.Epsilon && CaptureScalePolicy.ExceedsSafeScale(scale, maxSafeScale))
        {
            error = $"Scale exceeds the {ResizeProbeService.MaxDeviceRouteDimension}px device limit for this viewport (max {FormatScale(maxSafeScale)}x).";
            return false;
        }

        return true;
    }

    private static string FormatScale(double scale)
    {
        return scale.ToString("0.00", CultureInfo.InvariantCulture);
    }
}
