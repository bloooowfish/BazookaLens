using System;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using BazookaLens.Capture;
using BazookaLens.Diagnostics;
using BazookaLens.Localization;
using BazookaLens.UI;
using BazookaLens.UI.Actions;
using BazookaLens.UI.State;
using BazookaLens.UI.Theme;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace BazookaLens.Windows.Sections;

internal static class SettingsSectionsRenderer
{
    public const int SavePathInputLength = 512;
    private const float LogicalComboWidth = 190f;
    private const float LogicalNumberInputWidth = 84f;

    private static readonly UiLanguage[] LanguageValues =
    [
        UiLanguage.Auto,
        UiLanguage.English,
        UiLanguage.Korean,
    ];

    private static readonly CaptureImageFormat[] ImageFormats =
    [
        CaptureImageFormat.Png,
        CaptureImageFormat.Jpeg,
        CaptureImageFormat.Bmp,
    ];

    private static readonly int[] ShareJpgEdgeValues =
    [
        Configuration.DefaultShareJpgMaxEdge,
        Configuration.LargeShareJpgMaxEdge,
    ];

    private static readonly string[] ShareJpgEdgeLabels =
    [
        "2048 px",
        "4096 px",
    ];

    private static readonly ToastPosition[] ToastPositions =
    [
        ToastPosition.TopCenter,
        ToastPosition.TopRight,
        ToastPosition.BottomRight,
        ToastPosition.BottomCenter,
    ];

    private static readonly MiniBarDockEdge[] DockEdges =
    [
        MiniBarDockEdge.Top,
        MiniBarDockEdge.Bottom,
        MiniBarDockEdge.Floating,
    ];

    private static ReShadeDiagnosticsSnapshot CreateDefaultDiagnosticsSnapshot() => new(
        BridgeActive: false,
        RuntimeDetected: false,
        DofRuntimeApiSupported: false,
        RuntimeVersion: null,
        PresetPath: null,
        ActiveDofName: null,
        EffectsEnabled: null,
        EnabledTechniqueCount: null,
        LastMeasuredFocus: null,
        UiStatus: ReShadeEventBridge.CreateDefaultViewportUiStatus());

    public static void DrawAll(
        Configuration configuration,
        CapturePathService pathService,
        CaptureDraftState draftState,
        CaptureOutputActions outputActions,
        ShortcutCaptureOverlayWindow shortcutOverlayWindow,
        Action openFolderDialog,
        Func<bool>? testShutterSound,
        Func<ReShadeDiagnosticsSnapshot>? diagnosticsSnapshotProvider,
        Func<Task>? refreshReShadeAsync,
        Func<Task>? restoreDisplayAsync,
        Func<Task>? restoreUiAsync,
        Func<int, int, string>? buildDiagnosticReport,
        Action<UiLanguage>? onLanguageChanged,
        int viewportWidth,
        int viewportHeight,
        double maxSafeScale,
        float uiScale,
        ref bool textInputActive)
    {
        if (!ImGui.BeginTabBar("##SettingsTabs"))
            return;

        if (ImGui.BeginTabItem($"{Loc.T("settings.tab.output")}###SettingsTabOutput"))
        {
            ImGui.Spacing();
            DrawOutputTab(
                configuration,
                pathService,
                draftState,
                outputActions,
                shortcutOverlayWindow,
                openFolderDialog,
                diagnosticsSnapshotProvider,
                onLanguageChanged,
                viewportWidth,
                viewportHeight,
                uiScale,
                ref textInputActive);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{Loc.T("settings.tab.capture")}###SettingsTabCapture"))
        {
            ImGui.Spacing();
            DrawCaptureBehaviorCard(configuration, uiScale);
            ImGui.Spacing();
            DrawGuidesAndOverlayCard(configuration, uiScale);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{Loc.T("settings.tab.feedback")}###SettingsTabFeedback"))
        {
            ImGui.Spacing();
            DrawFeedbackAndMiniBarTab(configuration, testShutterSound, uiScale);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{Loc.T("settings.tab.diagnostics")}###SettingsTabDiagnostics"))
        {
            ImGui.Spacing();
            DrawDiagnosticsAndRecoveryTab(
                configuration,
                draftState,
                outputActions,
                diagnosticsSnapshotProvider,
                refreshReShadeAsync,
                restoreDisplayAsync,
                restoreUiAsync,
                buildDiagnosticReport,
                viewportWidth,
                viewportHeight,
                maxSafeScale,
                uiScale,
                ref textInputActive);
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private static void DrawOutputTab(
        Configuration configuration,
        CapturePathService pathService,
        CaptureDraftState draftState,
        CaptureOutputActions outputActions,
        ShortcutCaptureOverlayWindow shortcutOverlayWindow,
        Action openFolderDialog,
        Func<ReShadeDiagnosticsSnapshot>? diagnosticsSnapshotProvider,
        Action<UiLanguage>? onLanguageChanged,
        int viewportWidth,
        int viewportHeight,
        float uiScale,
        ref bool textInputActive)
    {
        var cardPad = new Vector2(10f, 8f);

        var card1 = BazookaLensTheme.BeginSurfaceCard(uiScale, cardPad);
        ScaleSectionRenderer.DrawSectionHeader(Loc.T("settings.section.general"));
        ImGui.Spacing();
        DrawLanguageRow(configuration, onLanguageChanged, card1.InnerRight, uiScale);
        ImGui.Spacing();
        DrawShortcutRow(configuration, shortcutOverlayWindow, card1.InnerRight);
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ScaleSectionRenderer.DrawSectionHeader(Loc.T("settings.section.folder"));
        ImGui.Spacing();
        DrawSavePathControls(configuration, pathService, draftState, outputActions, openFolderDialog, card1.InnerWidth, ref textInputActive);
        BazookaLensTheme.EndSurfaceCard(in card1);

        ImGui.Spacing();

        var card2 = BazookaLensTheme.BeginSurfaceCard(uiScale, cardPad);
        ScaleSectionRenderer.DrawSectionHeader(Loc.T("settings.section.template"));
        ImGui.Spacing();
        DrawFilenameTemplateControls(
            configuration,
            draftState,
            diagnosticsSnapshotProvider,
            viewportWidth,
            viewportHeight,
            card2.InnerWidth,
            uiScale,
            ref textInputActive);
        BazookaLensTheme.EndSurfaceCard(in card2);

        ImGui.Spacing();

        var card3 = BazookaLensTheme.BeginSurfaceCard(uiScale, cardPad);
        ScaleSectionRenderer.DrawSectionHeader(Loc.T("settings.section.format"));
        ImGui.Spacing();
        DrawFormatControls(configuration, uiScale);
        BazookaLensTheme.EndSurfaceCard(in card3);
    }

    private static void DrawLanguageRow(
        Configuration configuration,
        Action<UiLanguage>? onLanguageChanged,
        float cardInnerRight,
        float uiScale)
    {
        var languageLabels = new[]
        {
            Loc.T("settings.language.auto"),
            Loc.T("settings.language.en"),
            Loc.T("settings.language.ko"),
        };

        var rowScreenY = ImGui.GetCursorScreenPos().Y;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(BazookaLensTheme.MutedText, Loc.T("settings.language"));

        var comboWidth = BazookaLensTheme.Scaled(LogicalComboWidth, uiScale);
        var comboScreenX = cardInnerRight - comboWidth;
        if (comboScreenX > ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X)
            ImGui.SetCursorScreenPos(new Vector2(comboScreenX, rowScreenY));
        else
            ImGui.SameLine();

        var currentIndex = Array.IndexOf(LanguageValues, configuration.Language);
        if (currentIndex < 0)
            currentIndex = 0;

        ImGui.SetNextItemWidth(comboWidth);
        if (ImGui.Combo("##SettingsLanguage", ref currentIndex, languageLabels, languageLabels.Length))
        {
            var selected = LanguageValues[currentIndex];
            configuration.Language = selected;
            configuration.Save();
            if (onLanguageChanged is not null)
                onLanguageChanged(selected);
            else
                Loc.Apply(selected, PluginServices.PluginInterface?.UiLanguage);
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("settings.language_tooltip"));
    }

    private static void DrawShortcutRow(
        Configuration configuration,
        ShortcutCaptureOverlayWindow shortcutOverlayWindow,
        float cardInnerRight)
    {
        var rowScreenY = ImGui.GetCursorScreenPos().Y;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(BazookaLensTheme.MutedText, Loc.T("settings.shortcut"));
        ImGui.SameLine();
        ImGui.TextUnformatted(KeyboardShortcut.Format(configuration.Shortcut));

        var style = ImGui.GetStyle();
        var setText = Loc.T("settings.shortcut.set");
        var clearText = Loc.T("settings.shortcut.clear");
        var setWidth = ImGui.CalcTextSize(setText).X + (style.FramePadding.X * 2f);
        var clearWidth = ImGui.CalcTextSize(clearText).X + (style.FramePadding.X * 2f);
        var rightButtonsWidth = setWidth + clearWidth + style.ItemSpacing.X;
        var itemRightScreenX = ImGui.GetItemRectMax().X;
        var targetX = cardInnerRight - rightButtonsWidth;

        if (itemRightScreenX + style.ItemSpacing.X <= targetX)
            ImGui.SetCursorScreenPos(new Vector2(targetX, rowScreenY));
        else
            ImGui.SameLine();

        if (ImGui.Button($"{setText}##SettingsShortcut"))
            shortcutOverlayWindow.OpenRecording();

        ImGui.SameLine();
        ImGui.BeginDisabled(configuration.Shortcut is null);
        if (ImGui.Button($"{clearText}##SettingsShortcut"))
        {
            configuration.Shortcut = null;
            configuration.Save();
        }

        ImGui.EndDisabled();
    }

    private static void DrawSavePathControls(
        Configuration configuration,
        CapturePathService pathService,
        CaptureDraftState draftState,
        CaptureOutputActions outputActions,
        Action openFolderDialog,
        float innerWidth,
        ref bool textInputActive)
    {
        var browseButtonSize = new Vector2(ImGui.GetFrameHeight(), ImGui.GetFrameHeight());
        var inputWidth = MathF.Max(1f, innerWidth - browseButtonSize.X - ImGui.GetStyle().ItemSpacing.X);

        ImGui.SetNextItemWidth(inputWidth);
        var pathDraft = draftState.SavePathDraft;
        var submitted = ImGui.InputText(
            "##SavePath",
            ref pathDraft,
            SavePathInputLength,
            ImGuiInputTextFlags.EnterReturnsTrue);
        draftState.SavePathDraft = pathDraft;

        var edited = ImGui.IsItemEdited();
        var commitDraft = submitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();
        if (ImGui.IsItemHovered() && !string.IsNullOrEmpty(draftState.SavePathDraft))
            ImGui.SetTooltip(draftState.SavePathDraft);

        if (edited)
            draftState.MarkSavePathEdited();

        ImGui.SameLine();
        if (BazookaLensTheme.DrawIconButton("SelectSavePathFolder", FontAwesomeIcon.FolderOpen, browseButtonSize))
            openFolderDialog();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("settings.save_folder.select_tooltip"));

        if (commitDraft && !draftState.CommitSavePathDraft(configuration, pathService))
            PluginServices.Log?.Warning("Failed to apply configured screenshot directory: {Error}", draftState.SavePathError ?? "<unknown>");

        var isUsingDefault = configuration.SaveDirectory is null;
        ImGui.BeginDisabled(isUsingDefault);
        if (ImGui.Button($"{Loc.T("settings.save_folder.use_default")}##SavePath"))
            draftState.UseDefaultSavePath(configuration, pathService);
        ImGui.EndDisabled();

        ImGui.SameLine();
        if (ImGui.Button($"{Loc.T("settings.save_folder.open")}##SavePath"))
        {
            if (!outputActions.TryOpenScreenshotDirectory(out var openError))
                draftState.SavePathError = openError;
        }

        if (draftState.SavePathError is not null)
        {
            ImGui.SameLine();
            if (ImGui.Button($"{Loc.T("settings.save_folder.revert")}##SavePath"))
                draftState.RevertSavePathDraft(configuration, pathService);

            ImGui.PushStyleColor(ImGuiCol.Text, BazookaLensTheme.ErrorText);
            ImGui.TextWrapped(draftState.SavePathError);
            ImGui.PopStyleColor();
        }
    }

    private static void DrawFormatControls(Configuration configuration, float uiScale)
    {
        var formatLabels = new[]
        {
            Loc.T("settings.format.png"),
            Loc.T("settings.format.jpeg"),
            Loc.T("settings.format.bmp"),
        };

        var comboWidth = BazookaLensTheme.Scaled(LogicalComboWidth, uiScale);
        var formatIndex = Array.IndexOf(ImageFormats, configuration.ImageFormat);
        if (formatIndex < 0)
            formatIndex = 0;

        ImGui.SetNextItemWidth(comboWidth);
        if (ImGui.Combo($"{Loc.T("settings.format.label")}##SettingsFormat", ref formatIndex, formatLabels, formatLabels.Length))
        {
            configuration.ImageFormat = ImageFormats[formatIndex];
            configuration.Save();
        }

        if (configuration.ImageFormat == CaptureImageFormat.Jpeg)
        {
            var jpegQuality = Math.Clamp(
                configuration.JpegQuality,
                Configuration.MinJpegQuality,
                Configuration.MaxJpegQuality);
            ImGui.SetNextItemWidth(comboWidth);
            if (ImGui.SliderInt($"{Loc.T("settings.format.jpeg_quality")}##SettingsJpegQuality", ref jpegQuality, Configuration.MinJpegQuality, Configuration.MaxJpegQuality))
            {
                configuration.JpegQuality = jpegQuality;
                configuration.Save();
            }
        }

        var shareEdgeIndex = Array.IndexOf(ShareJpgEdgeValues, configuration.ShareJpgMaxEdge);
        if (shareEdgeIndex < 0)
            shareEdgeIndex = 0;
        ImGui.SetNextItemWidth(comboWidth);
        if (ImGui.Combo($"{Loc.T("settings.format.share_edge")}##SettingsShareEdge", ref shareEdgeIndex, ShareJpgEdgeLabels, ShareJpgEdgeLabels.Length))
        {
            configuration.ShareJpgMaxEdge = ShareJpgEdgeValues[shareEdgeIndex];
            configuration.Save();
        }

        var autoCopy = configuration.AutoCopyFileOnCapture;
        if (ImGui.Checkbox($"{Loc.T("settings.format.auto_copy")}##SettingsAutoCopy", ref autoCopy))
        {
            configuration.AutoCopyFileOnCapture = autoCopy;
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("settings.format.auto_copy_tooltip"));

        var embedMetadata = configuration.EmbedMetadata;
        if (ImGui.Checkbox($"{Loc.T("settings.format.embed_metadata")}##SettingsEmbedMetadata", ref embedMetadata))
        {
            configuration.EmbedMetadata = embedMetadata;
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("settings.format.embed_metadata_tooltip"));
    }

    private static void DrawFilenameTemplateControls(
        Configuration configuration,
        CaptureDraftState draftState,
        Func<ReShadeDiagnosticsSnapshot>? diagnosticsSnapshotProvider,
        int viewportWidth,
        int viewportHeight,
        float innerWidth,
        float uiScale,
        ref bool textInputActive)
    {
        draftState.SyncFileNameTemplateIfClean(configuration);

        var useDateSubfolder = configuration.UseDateSubfolder;
        if (ImGui.Checkbox($"{Loc.T("settings.template.date_subfolder")}##SettingsDateSubfolder", ref useDateSubfolder))
        {
            configuration.UseDateSubfolder = useDateSubfolder;
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("settings.template.date_subfolder_tooltip"));

        var isCustomTemplate = !string.Equals(
            configuration.FileNameTemplate,
            CapturePathTemplate.DefaultTemplate,
            StringComparison.Ordinal);
        var style = ImGui.GetStyle();
        var resetLabel = Loc.T("common.reset");
        var resetButtonReserve = isCustomTemplate
            ? ImGui.CalcTextSize(resetLabel).X + (style.FramePadding.X * 2f) + style.ItemSpacing.X
            : 0f;
        ImGui.SetNextItemWidth(MathF.Max(BazookaLensTheme.Scaled(160f, uiScale), innerWidth - resetButtonReserve));
        var templateText = draftState.FileNameTemplateDraft;
        var submitted = ImGui.InputText(
            "##SettingsFileNameTemplate",
            ref templateText,
            CapturePathTemplate.MaxTemplateLength,
            ImGuiInputTextFlags.EnterReturnsTrue);
        draftState.FileNameTemplateDraft = templateText;

        var edited = ImGui.IsItemEdited();
        var commit = submitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();

        if (edited)
            draftState.MarkFileNameTemplateEdited();

        if (commit)
            draftState.CommitFileNameTemplateDraft(configuration);

        if (isCustomTemplate)
        {
            ImGui.SameLine();
            if (ImGui.Button($"{resetLabel}##SettingsTemplateReset"))
                draftState.ResetFileNameTemplate(configuration);
        }

        // Quick clickable token chips wrapped cleanly inside the card width.
        var rowStartScreenX = ImGui.GetCursorScreenPos().X;
        var availRight = rowStartScreenX + innerWidth;
        var spacingX = style.ItemSpacing.X;
        var framePadX = style.FramePadding.X * 2f;
        for (var i = 0; i < CapturePathTemplate.SupportedTokens.Length; i++)
        {
            var (token, description) = CapturePathTemplate.SupportedTokens[i];
            if (i > 0)
            {
                var nextWidth = ImGui.CalcTextSize(token).X + framePadX;
                if (ImGui.GetItemRectMax().X + spacingX + nextWidth <= availRight)
                    ImGui.SameLine();
            }

            if (ImGui.SmallButton($"{token}##TemplateToken_{i}"))
            {
                var current = draftState.FileNameTemplateDraft;
                var separator = string.IsNullOrEmpty(current) || current.EndsWith('-') || current.EndsWith('_')
                    ? string.Empty
                    : "-";
                draftState.FileNameTemplateDraft = current + separator + token;
                draftState.MarkFileNameTemplateEdited();
                draftState.CommitFileNameTemplateDraft(configuration);
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Loc.Tf("settings.template.insert_tooltip", token, GetLocalizedTokenDescription(token, description)));
        }

        // Live filename preview inside a subtle recessed dark box.
        var summary = CaptureOutputSummary.Compute(
            viewportWidth,
            viewportHeight,
            configuration.RegionEnabled,
            configuration.Region,
            configuration.SizeMode,
            configuration.Scale,
            configuration.TargetLongEdge,
            configuration.ImageFormat);
        var extension = configuration.ImageFormat switch
        {
            CaptureImageFormat.Jpeg => ".jpg",
            CaptureImageFormat.Bmp => ".bmp",
            _ => ".png",
        };
        var activePreset = diagnosticsSnapshotProvider?.Invoke().PresetPath;
        var sampleContext = new CapturePathContext(
            Region: configuration.RegionEnabled ? summary.EffectiveSourceRegion : null,
            OutputWidth: summary.OutputWidth,
            OutputHeight: summary.OutputHeight,
            Scale: summary.Scale,
            ZoneName: Loc.T("settings.template.sample_zone"),
            PresetName: string.IsNullOrWhiteSpace(activePreset) ? "StudioPreset.ini" : activePreset,
            Timestamp: DateTimeOffset.Now);
        var preview = CapturePathTemplate.RenderPreview(
            draftState.FileNameTemplateDraft,
            configuration.UseDateSubfolder,
            extension,
            sampleContext);

        ImGui.Spacing();
        var previewPad = BazookaLensTheme.Scaled(new Vector2(8f, 5f), uiScale);
        var previewText = Loc.Tf("settings.template.preview", preview);
        var boxTextWidth = MathF.Max(60f, innerWidth - (previewPad.X * 2f));
        var textSize = ImGui.CalcTextSize(previewText, false, boxTextWidth);
        var boxMin = ImGui.GetCursorScreenPos();
        var boxMax = new Vector2(boxMin.X + innerWidth, boxMin.Y + textSize.Y + (previewPad.Y * 2f));
        var rounding = BazookaLensTheme.Scaled(BazookaLensTheme.ButtonRounding, uiScale);
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(boxMin, boxMax, ImGui.GetColorU32(BazookaLensTheme.SurfaceCardAltFill), rounding);
        drawList.AddRect(boxMin, boxMax, ImGui.GetColorU32(BazookaLensTheme.SurfaceCardBorder), rounding, ImDrawFlags.None, 1f);
        drawList.AddText(ImGui.GetFont(), ImGui.GetFontSize(), boxMin + previewPad, ImGui.GetColorU32(BazookaLensTheme.InfoText), previewText, boxTextWidth);
        ImGui.Dummy(new Vector2(innerWidth, boxMax.Y - boxMin.Y));
    }

    private static void DrawCaptureBehaviorCard(Configuration configuration, float uiScale)
    {
        var card = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(10f, 8f));
        ScaleSectionRenderer.DrawSectionHeader(Loc.T("settings.section.behavior"));
        ImGui.Spacing();

        var keepGameUi = configuration.KeepGameUi;
        if (ImGui.Checkbox($"{Loc.T("settings.behavior.keep_ui")}##SettingsKeepGameUi", ref keepGameUi))
        {
            configuration.KeepGameUi = keepGameUi;
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("settings.behavior.keep_ui_tooltip"));

        if (configuration.KeepGameUi)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, BazookaLensTheme.WarningText);
            ImGui.TextWrapped(Loc.T("settings.behavior.keep_ui_note"));
            ImGui.PopStyleColor();
        }

        var saveRawCopy = configuration.SaveRawCopy;
        if (ImGui.Checkbox($"{Loc.T("settings.behavior.save_raw")}##SettingsSaveRawCopy", ref saveRawCopy))
        {
            configuration.SaveRawCopy = saveRawCopy;
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("settings.behavior.save_raw_tooltip"));

        BazookaLensTheme.EndSurfaceCard(in card);
    }

    private static void DrawGuidesAndOverlayCard(Configuration configuration, float uiScale)
    {
        var card = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(10f, 8f));
        ScaleSectionRenderer.DrawSectionHeader(Loc.T("settings.section.guides"));
        ImGui.Spacing();

        var sliderWidth = BazookaLensTheme.Scaled(LogicalComboWidth, uiScale);
        var changed = false;

        var guideOpacityPct = Math.Clamp(configuration.GuideOpacity, Configuration.MinGuideOpacity, Configuration.MaxGuideOpacity) * 100f;
        ImGui.SetNextItemWidth(sliderWidth);
        if (ImGui.SliderFloat($"{Loc.T("settings.guides.opacity")}##SettingsGuideOpacity", ref guideOpacityPct, 15f, 100f, "%.0f%%"))
        {
            configuration.GuideOpacity = Math.Clamp(guideOpacityPct / 100f, Configuration.MinGuideOpacity, Configuration.MaxGuideOpacity);
            changed = true;
        }

        var guideColor = BazookaLensTheme.ColorFromRgba(configuration.GuideColorRgba, 1f);
        var guideRgb = new Vector3(guideColor.X, guideColor.Y, guideColor.Z);
        if (ImGui.ColorEdit3($"{Loc.T("settings.guides.color")}##SettingsGuideColor", ref guideRgb, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.DisplayHex))
        {
            configuration.GuideColorRgba = BazookaLensTheme.RgbaFromColor(new Vector4(guideRgb.X, guideRgb.Y, guideRgb.Z, 1f));
            changed = true;
        }

        if (configuration.GuideColorRgba != Configuration.DefaultGuideColorRgba)
        {
            ImGui.SameLine();
            if (ImGui.Button($"{Loc.T("common.reset")}##SettingsGuideColorReset"))
            {
                configuration.GuideColorRgba = Configuration.DefaultGuideColorRgba;
                changed = true;
            }
        }

        var overlayVeilPct = Math.Clamp(configuration.OverlayVeilOpacity, Configuration.MinVeilOpacity, Configuration.MaxVeilOpacity) * 100f;
        ImGui.SetNextItemWidth(sliderWidth);
        if (ImGui.SliderFloat($"{Loc.T("settings.guides.overlay_veil")}##SettingsOverlayVeil", ref overlayVeilPct, 0f, 85f, "%.0f%%"))
        {
            configuration.OverlayVeilOpacity = Math.Clamp(overlayVeilPct / 100f, Configuration.MinVeilOpacity, Configuration.MaxVeilOpacity);
            changed = true;
        }

        var previewVeilPct = Math.Clamp(configuration.PreviewVeilOpacity, Configuration.MinVeilOpacity, Configuration.MaxVeilOpacity) * 100f;
        ImGui.SetNextItemWidth(sliderWidth);
        if (ImGui.SliderFloat($"{Loc.T("settings.guides.preview_veil")}##SettingsPreviewVeil", ref previewVeilPct, 0f, 85f, "%.0f%%"))
        {
            configuration.PreviewVeilOpacity = Math.Clamp(previewVeilPct / 100f, Configuration.MinVeilOpacity, Configuration.MaxVeilOpacity);
            changed = true;
        }

        var snapEnabled = configuration.RegionSnapEnabled;
        if (ImGui.Checkbox($"{Loc.T("settings.guides.snap")}##SettingsRegionSnap", ref snapEnabled))
        {
            configuration.RegionSnapEnabled = snapEnabled;
            changed = true;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("settings.guides.snap_tooltip"));

        if (changed)
            configuration.Save();

        BazookaLensTheme.EndSurfaceCard(in card);
    }

    private static void DrawFeedbackAndMiniBarTab(
        Configuration configuration,
        Func<bool>? testShutterSound,
        float uiScale)
    {
        var toastPositionLabels = new[]
        {
            Loc.T("settings.toast_pos.top_center"),
            Loc.T("settings.toast_pos.top_right"),
            Loc.T("settings.toast_pos.bottom_right"),
            Loc.T("settings.toast_pos.bottom_center"),
        };

        var dockEdgeLabels = new[]
        {
            Loc.T("settings.dock.top"),
            Loc.T("settings.dock.bottom"),
            Loc.T("settings.dock.floating"),
        };

        var comboWidth = BazookaLensTheme.Scaled(LogicalComboWidth, uiScale);
        var changed = false;

        var card1 = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(10f, 8f));
        ScaleSectionRenderer.DrawSectionHeader(Loc.T("settings.section.feedback"));
        ImGui.Spacing();

        var showProgressHud = configuration.ShowCaptureProgressHud;
        if (ImGui.Checkbox($"{Loc.T("settings.feedback.hud")}##SettingsProgressHud", ref showProgressHud))
        {
            configuration.ShowCaptureProgressHud = showProgressHud;
            changed = true;
        }

        var enableShutterFlash = configuration.EnableShutterFlash;
        if (ImGui.Checkbox($"{Loc.T("settings.feedback.flash")}##SettingsShutterFlash", ref enableShutterFlash))
        {
            configuration.EnableShutterFlash = enableShutterFlash;
            changed = true;
        }

        var enableShutterSound = configuration.EnableShutterSound;
        if (ImGui.Checkbox($"{Loc.T("settings.feedback.sound")}##SettingsShutterSound", ref enableShutterSound))
        {
            configuration.EnableShutterSound = enableShutterSound;
            changed = true;
        }

        if (testShutterSound is not null)
        {
            ImGui.SameLine();
            if (ImGui.Button($"{Loc.T("settings.feedback.test")}##ShutterSoundTest"))
                _ = testShutterSound();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Loc.T("settings.feedback.test_tooltip"));
        }

        var showCompletionToast = configuration.ShowCompletionToast;
        if (ImGui.Checkbox($"{Loc.T("settings.feedback.toast")}##SettingsCompletionToast", ref showCompletionToast))
        {
            configuration.ShowCompletionToast = showCompletionToast;
            changed = true;
        }

        ImGui.BeginDisabled(!configuration.ShowCompletionToast);
        ImGui.Indent(BazookaLensTheme.Scaled(16f, uiScale));

        var toastPosIndex = Array.IndexOf(ToastPositions, configuration.ToastPosition);
        if (toastPosIndex < 0)
            toastPosIndex = 0;
        ImGui.SetNextItemWidth(comboWidth);
        if (ImGui.Combo($"{Loc.T("settings.feedback.toast_pos")}##SettingsToastPosition", ref toastPosIndex, toastPositionLabels, toastPositionLabels.Length))
        {
            configuration.ToastPosition = ToastPositions[toastPosIndex];
            changed = true;
        }

        var showToastThumb = configuration.ShowToastThumbnail;
        if (ImGui.Checkbox($"{Loc.T("settings.feedback.toast_thumb")}##SettingsToastThumb", ref showToastThumb))
        {
            configuration.ShowToastThumbnail = showToastThumb;
            changed = true;
        }

        ImGui.Unindent(BazookaLensTheme.Scaled(16f, uiScale));
        ImGui.EndDisabled();

        BazookaLensTheme.EndSurfaceCard(in card1);

        ImGui.Spacing();

        var card2 = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(10f, 8f));
        ScaleSectionRenderer.DrawSectionHeader(Loc.T("settings.section.minibar"));
        ImGui.Spacing();

        var autoOpenMini = configuration.MiniBarAutoOpenInGpose;
        if (ImGui.Checkbox($"{Loc.T("settings.minibar.auto_open")}##SettingsMiniAutoOpen", ref autoOpenMini))
        {
            configuration.MiniBarAutoOpenInGpose = autoOpenMini;
            changed = true;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("settings.minibar.auto_open_tooltip"));

        var autoCloseMini = configuration.MiniBarAutoCloseOnLeaveGpose;
        if (ImGui.Checkbox($"{Loc.T("settings.minibar.auto_close")}##SettingsMiniAutoClose", ref autoCloseMini))
        {
            configuration.MiniBarAutoCloseOnLeaveGpose = autoCloseMini;
            changed = true;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("settings.minibar.auto_close_tooltip"));

        var dockIndex = Array.IndexOf(DockEdges, configuration.MiniBarDockEdge);
        if (dockIndex < 0)
            dockIndex = 0;
        ImGui.SetNextItemWidth(comboWidth);
        if (ImGui.Combo($"{Loc.T("settings.minibar.dock")}##SettingsMiniDockEdge", ref dockIndex, dockEdgeLabels, dockEdgeLabels.Length))
        {
            configuration.MiniBarDockEdge = DockEdges[dockIndex];
            changed = true;
        }

        if (configuration.MiniBarDockEdge != MiniBarDockEdge.Floating && MathF.Abs(configuration.MiniBarOffsetX) > 1f)
        {
            ImGui.SameLine();
            if (ImGui.Button($"{Loc.T("settings.minibar.center")}##SettingsMiniCenter"))
            {
                configuration.MiniBarOffsetX = 0f;
                changed = true;
            }
        }

        BazookaLensTheme.EndSurfaceCard(in card2);

        if (changed)
            configuration.Save();
    }

    private static void DrawDiagnosticsAndRecoveryTab(
        Configuration configuration,
        CaptureDraftState draftState,
        CaptureOutputActions outputActions,
        Func<ReShadeDiagnosticsSnapshot>? diagnosticsSnapshotProvider,
        Func<Task>? refreshReShadeAsync,
        Func<Task>? restoreDisplayAsync,
        Func<Task>? restoreUiAsync,
        Func<int, int, string>? buildDiagnosticReport,
        int viewportWidth,
        int viewportHeight,
        double maxSafeScale,
        float uiScale,
        ref bool textInputActive)
    {
        draftState.SyncExtraWaitIfClean(configuration);

        var card1 = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(10f, 8f));
        ScaleSectionRenderer.DrawSectionHeader(Loc.T("settings.section.extra_wait"));
        ImGui.Spacing();
        ImGui.TextColored(BazookaLensTheme.MutedText, Loc.T("settings.diag.extra_wait_hint"));

        ImGui.SetNextItemWidth(BazookaLensTheme.Scaled(LogicalNumberInputWidth, uiScale));
        var extraWait = draftState.ExtraWaitFramesDraft;
        var submitted = ImGui.InputInt(
            $"{Loc.T("settings.diag.extra_wait_label")}##SettingsExtraWait",
            ref extraWait,
            0,
            0,
            "%d",
            ImGuiInputTextFlags.EnterReturnsTrue);
        draftState.ExtraWaitFramesDraft = extraWait;

        var edited = ImGui.IsItemEdited();
        var commit = submitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();

        if (edited)
            draftState.MarkExtraWaitEdited();

        if (commit)
            draftState.CommitExtraWaitDraft(configuration);

        var displayFrames = Math.Clamp(draftState.ExtraWaitFramesDraft, 0, ReShadeCaptureReadiness.MaxExtraFrames);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(
            BazookaLensTheme.MutedText,
            Loc.Tf("settings.diag.extra_wait_approx", (displayFrames / 60.0).ToString("0.0", CultureInfo.InvariantCulture)));

        if (configuration.ExtraWaitFrames > 0)
        {
            ImGui.SameLine();
            if (ImGui.Button($"{Loc.T("settings.diag.reset_zero")}##ExtraWait"))
                draftState.ResetExtraWait(configuration);
        }

        BazookaLensTheme.EndSurfaceCard(in card1);

        ImGui.Spacing();

        var diag = diagnosticsSnapshotProvider?.Invoke() ?? CreateDefaultDiagnosticsSnapshot();
        var presetLabel = string.IsNullOrWhiteSpace(diag.PresetPath)
            ? Loc.T("common.none")
            : Path.GetFileName(diag.PresetPath.Trim());
        var dofLabel = string.IsNullOrWhiteSpace(diag.ActiveDofName) ? Loc.T("common.none") : diag.ActiveDofName;
        var techniqueLabel = diag.EnabledTechniqueCount?.ToString(CultureInfo.InvariantCulture) ?? Loc.T("common.na");
        var focusLabel = diag.LastMeasuredFocus is { } focus
            ? focus.ToString("0.0000", CultureInfo.InvariantCulture)
            : Loc.T("common.na");
        var versionLabel = string.IsNullOrWhiteSpace(diag.RuntimeVersion) ? Loc.T("common.na") : diag.RuntimeVersion;

        var card2 = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(10f, 8f));
        ScaleSectionRenderer.DrawSectionHeader(Loc.T("settings.section.runtime_status"));
        ImGui.Spacing();

        if (ImGui.BeginTable("##DiagnosticsStatusTable", 2, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Key", ImGuiTableColumnFlags.WidthFixed, BazookaLensTheme.Scaled(126f, uiScale));
            ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthStretch);

            DrawStatusRow(Loc.T("settings.diag.key_viewport"), string.Create(CultureInfo.InvariantCulture, $"{viewportWidth}x{viewportHeight} ({Loc.Tf("size.max_scale", CaptureDraftState.FormatScale(maxSafeScale))})"));
            DrawStatusRow(Loc.T("settings.diag.key_reshade"), $"{diag.UiStatus.ShortLabel} (v{versionLabel})");
            DrawStatusRow(Loc.T("settings.diag.key_preset"), presetLabel);
            DrawStatusRow(Loc.T("settings.diag.key_dof"), dofLabel);
            DrawStatusRow(Loc.T("settings.diag.key_techniques"), techniqueLabel);
            DrawStatusRow(Loc.T("settings.diag.key_focus"), focusLabel);

            ImGui.EndTable();
        }

        BazookaLensTheme.EndSurfaceCard(in card2);

        ImGui.Spacing();

        // Recovery action buttons wrapped cleanly inside available width.
        var availRight = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        var spacingX = ImGui.GetStyle().ItemSpacing.X;
        var first = true;

        void PlaceNext(float btnWidth)
        {
            if (first)
            {
                first = false;
                return;
            }

            if (ImGui.GetItemRectMax().X + spacingX + btnWidth <= availRight)
                ImGui.SameLine();
        }

        if (refreshReShadeAsync is not null)
        {
            var label = Loc.T("settings.diag.refresh_reshade");
            PlaceNext(BazookaLensTheme.MeasureIconTextButtonWidth(FontAwesomeIcon.SyncAlt, label, uiScale));
            if (BazookaLensTheme.DrawIconTextButton("DiagRefresh", FontAwesomeIcon.SyncAlt, label, uiScale))
            {
                _ = refreshReShadeAsync();
                outputActions.SetFeedback(Loc.T("settings.diag.refresh_started"), isError: false);
            }
        }

        if (restoreDisplayAsync is not null)
        {
            var label = Loc.T("settings.diag.restore_display");
            PlaceNext(BazookaLensTheme.MeasureIconTextButtonWidth(FontAwesomeIcon.Expand, label, uiScale));
            if (BazookaLensTheme.DrawIconTextButton("DiagRestoreDisp", FontAwesomeIcon.Expand, label, uiScale))
                _ = restoreDisplayAsync();
        }

        if (restoreUiAsync is not null)
        {
            var label = Loc.T("settings.diag.restore_ui");
            PlaceNext(BazookaLensTheme.MeasureIconTextButtonWidth(FontAwesomeIcon.Eye, label, uiScale));
            if (BazookaLensTheme.DrawIconTextButton("DiagRestoreUi", FontAwesomeIcon.Eye, label, uiScale))
                _ = restoreUiAsync();
        }

        if (buildDiagnosticReport is not null)
        {
            var label = Loc.T("settings.diag.copy_report");
            PlaceNext(BazookaLensTheme.MeasureIconTextButtonWidth(FontAwesomeIcon.Copy, label, uiScale));
            if (BazookaLensTheme.DrawIconTextButton("DiagCopyReport", FontAwesomeIcon.Copy, label, uiScale))
            {
                try
                {
                    var report = buildDiagnosticReport(viewportWidth, viewportHeight);
                    ImGui.SetClipboardText(report);
                    outputActions.SetFeedback(Loc.T("settings.diag.report_copied"), isError: false);
                }
                catch (Exception ex)
                {
                    PluginServices.Log?.Warning(ex, "Failed to build diagnostic report.");
                    outputActions.SetFeedback(Loc.Tf("settings.diag.report_failed", ex.Message), isError: true);
                }
            }
        }
    }

    private static string GetLocalizedTokenDescription(string token, string fallback) => token switch
    {
        "{date}" => Loc.T("settings.template.token.date"),
        "{time}" => Loc.T("settings.template.token.time"),
        "{zone}" => Loc.T("settings.template.token.zone"),
        "{preset}" => Loc.T("settings.template.token.preset"),
        "{w}" => Loc.T("settings.template.token.w"),
        "{h}" => Loc.T("settings.template.token.h"),
        "{scale}" => Loc.T("settings.template.token.scale"),
        "{aspect}" => Loc.T("settings.template.token.aspect"),
        "{mode}" => Loc.T("settings.template.token.mode"),
        "{seq}" => Loc.T("settings.template.token.seq"),
        _ => fallback,
    };

    private static void DrawStatusRow(string key, string value)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextColored(BazookaLensTheme.MutedText, key);
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(value);
    }
}
