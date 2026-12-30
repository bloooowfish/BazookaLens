using System;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using BazookaLens.Capture;
using BazookaLens.Diagnostics;
using BazookaLens.UI;
using BazookaLens.UI.Actions;
using BazookaLens.UI.State;
using BazookaLens.UI.Theme;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;

namespace BazookaLens.Windows.Sections;

internal static class SettingsSectionsRenderer
{
    public const int SavePathInputLength = 512;
    private const float LogicalComboWidth = 180f;
    private const float LogicalNumberInputWidth = 84f;

    private static readonly CaptureImageFormat[] ImageFormats =
    [
        CaptureImageFormat.Png,
        CaptureImageFormat.Jpeg,
        CaptureImageFormat.Bmp,
    ];

    private static readonly string[] ImageFormatLabels =
    [
        "PNG (24-bit RGB)",
        "JPEG (4:4:4)",
        "BMP (Lossless)",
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

    private static readonly string[] ToastPositionLabels =
    [
        "Top Center",
        "Top Right",
        "Bottom Right",
        "Bottom Center",
    ];

    private static readonly MiniBarDockEdge[] DockEdges =
    [
        MiniBarDockEdge.Top,
        MiniBarDockEdge.Bottom,
        MiniBarDockEdge.Floating,
    ];

    private static readonly string[] DockEdgeLabels =
    [
        "Top",
        "Bottom",
        "Floating",
    ];

    private static readonly ReShadeDiagnosticsSnapshot DefaultDiagnosticsSnapshot = new(
        BridgeActive: false,
        RuntimeDetected: false,
        DofRuntimeApiSupported: false,
        RuntimeVersion: null,
        PresetPath: null,
        ActiveDofName: null,
        EffectsEnabled: null,
        EnabledTechniqueCount: null,
        LastMeasuredFocus: null,
        UiStatus: new ReShadeUiStatus(
            ReShadeUiMode.ViewportOnly,
            "Capture: Viewport",
            "ReShade not detected. Capturing direct viewport."));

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
        int viewportWidth,
        int viewportHeight,
        double maxSafeScale,
        float uiScale,
        ref bool textInputActive)
    {
        if (!ImGui.BeginTabBar("##SettingsTabs"))
            return;

        if (ImGui.BeginTabItem("Output##SettingsTabOutput"))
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
                viewportWidth,
                viewportHeight,
                uiScale,
                ref textInputActive);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Capture & Guides##SettingsTabCapture"))
        {
            ImGui.Spacing();
            DrawCaptureBehaviorCard(configuration, uiScale);
            ImGui.Spacing();
            DrawGuidesAndOverlayCard(configuration, uiScale);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Feedback & Bar##SettingsTabFeedback"))
        {
            ImGui.Spacing();
            DrawFeedbackAndMiniBarTab(configuration, testShutterSound, uiScale);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Diagnostics##SettingsTabDiagnostics"))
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
        int viewportWidth,
        int viewportHeight,
        float uiScale,
        ref bool textInputActive)
    {
        var card1 = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(8f, 7f));
        ScaleSectionRenderer.DrawSectionHeader("SHORTCUT & SAVE FOLDER");
        ImGui.Spacing();
        DrawShortcutRow(configuration, shortcutOverlayWindow, uiScale);
        ImGui.Spacing();
        DrawSavePathControls(configuration, pathService, draftState, outputActions, openFolderDialog, card1.InnerWidth, ref textInputActive);
        BazookaLensTheme.EndSurfaceCard(in card1);

        ImGui.Spacing();

        var card2 = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(8f, 7f));
        ScaleSectionRenderer.DrawSectionHeader("FILENAME TEMPLATE");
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

        var card3 = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(8f, 7f));
        ScaleSectionRenderer.DrawSectionHeader("IMAGE FORMAT & SHARE JPG");
        ImGui.Spacing();
        DrawFormatControls(configuration, uiScale);
        BazookaLensTheme.EndSurfaceCard(in card3);
    }

    private static void DrawShortcutRow(Configuration configuration, ShortcutCaptureOverlayWindow shortcutOverlayWindow, float uiScale)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(BazookaLensTheme.MutedText, "Shortcut");
        ImGui.SameLine();
        ImGui.TextUnformatted(KeyboardShortcut.Format(configuration.Shortcut));

        var style = ImGui.GetStyle();
        var setText = "Set Shortcut";
        var clearText = "Clear";
        var rightButtonsWidth = ImGui.CalcTextSize(setText).X + ImGui.CalcTextSize(clearText).X + (style.FramePadding.X * 4f) + style.ItemSpacing.X;
        var rowScreenY = ImGui.GetItemRectMin().Y;
        var itemRightScreenX = ImGui.GetItemRectMax().X;
        var availRightScreenX = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        if (itemRightScreenX + style.ItemSpacing.X + rightButtonsWidth <= availRightScreenX)
        {
            ImGui.SetCursorScreenPos(new Vector2(availRightScreenX - rightButtonsWidth, rowScreenY));
        }
        else
        {
            ImGui.SameLine();
        }

        if (ImGui.Button("Set Shortcut##SettingsShortcut"))
            shortcutOverlayWindow.OpenRecording();

        ImGui.SameLine();
        ImGui.BeginDisabled(configuration.Shortcut is null);
        if (ImGui.Button("Clear##SettingsShortcut"))
        {
            configuration.Shortcut = null;
            configuration.Save();
        }

        ImGui.EndDisabled();
        _ = uiScale;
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
        if (ImGuiComponents.IconButton("SelectSavePathFolder", FontAwesomeIcon.FolderOpen, browseButtonSize))
            openFolderDialog();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Select Folder");

        if (commitDraft && !draftState.CommitSavePathDraft(configuration, pathService))
            PluginServices.Log?.Warning("Failed to apply configured screenshot directory: {Error}", draftState.SavePathError ?? "<unknown>");

        var isUsingDefault = configuration.SaveDirectory is null;
        ImGui.BeginDisabled(isUsingDefault);
        if (ImGui.Button("Use Default##SavePath"))
            draftState.UseDefaultSavePath(configuration, pathService);
        ImGui.EndDisabled();

        ImGui.SameLine();
        if (ImGui.Button("Open Folder##SavePath"))
        {
            if (!outputActions.TryOpenScreenshotDirectory(out var openError))
                draftState.SavePathError = openError;
        }

        if (draftState.SavePathError is not null)
        {
            ImGui.SameLine();
            if (ImGui.Button("Revert##SavePath"))
                draftState.RevertSavePathDraft(configuration, pathService);

            ImGui.PushStyleColor(ImGuiCol.Text, BazookaLensTheme.ErrorText);
            ImGui.TextWrapped(draftState.SavePathError);
            ImGui.PopStyleColor();
        }
    }

    private static void DrawFormatControls(Configuration configuration, float uiScale)
    {
        var comboWidth = BazookaLensTheme.Scaled(LogicalComboWidth, uiScale);
        var formatIndex = Array.IndexOf(ImageFormats, configuration.ImageFormat);
        if (formatIndex < 0)
            formatIndex = 0;

        ImGui.SetNextItemWidth(comboWidth);
        if (ImGui.Combo("Image Format##SettingsFormat", ref formatIndex, ImageFormatLabels, ImageFormatLabels.Length))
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
            if (ImGui.SliderInt("JPEG Quality##SettingsJpegQuality", ref jpegQuality, Configuration.MinJpegQuality, Configuration.MaxJpegQuality))
            {
                configuration.JpegQuality = jpegQuality;
                configuration.Save();
            }
        }

        var shareEdgeIndex = Array.IndexOf(ShareJpgEdgeValues, configuration.ShareJpgMaxEdge);
        if (shareEdgeIndex < 0)
            shareEdgeIndex = 0;
        ImGui.SetNextItemWidth(comboWidth);
        if (ImGui.Combo("Share JPG Max Edge##SettingsShareEdge", ref shareEdgeIndex, ShareJpgEdgeLabels, ShareJpgEdgeLabels.Length))
        {
            configuration.ShareJpgMaxEdge = ShareJpgEdgeValues[shareEdgeIndex];
            configuration.Save();
        }

        var autoCopy = configuration.AutoCopyFileOnCapture;
        if (ImGui.Checkbox("Auto-copy saved file to clipboard##SettingsAutoCopy", ref autoCopy))
        {
            configuration.AutoCopyFileOnCapture = autoCopy;
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Automatically copy each saved screenshot file (CF_HDROP) to the clipboard.");

        var embedMetadata = configuration.EmbedMetadata;
        if (ImGui.Checkbox("Embed technical metadata in PNG/JPEG (opt-in)##SettingsEmbedMetadata", ref embedMetadata))
        {
            configuration.EmbedMetadata = embedMetadata;
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                "Embeds scale, source/output resolution, capture source, ReShade preset filename, zone name, and UTC timestamp.\nCharacter name, world name, and OS username are never included.");
        }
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
        if (ImGui.Checkbox("Organize into date subfolders (yyyy-MM-dd)##SettingsDateSubfolder", ref useDateSubfolder))
        {
            configuration.UseDateSubfolder = useDateSubfolder;
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Saves screenshots into a yyyy-MM-dd subfolder inside your output directory.");

        var isCustomTemplate = !string.Equals(
            configuration.FileNameTemplate,
            CapturePathTemplate.DefaultTemplate,
            StringComparison.Ordinal);
        var resetButtonReserve = isCustomTemplate ? BazookaLensTheme.Scaled(58f, uiScale) : 0f;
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
            if (ImGui.Button("Reset##SettingsTemplateReset"))
                draftState.ResetFileNameTemplate(configuration);
        }

        // Quick clickable token chips wrapped cleanly inside the card width.
        var rowStartScreenX = ImGui.GetCursorScreenPos().X;
        var availRight = rowStartScreenX + innerWidth;
        var spacingX = ImGui.GetStyle().ItemSpacing.X;
        var framePadX = ImGui.GetStyle().FramePadding.X * 2f;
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
                ImGui.SetTooltip($"Insert {token}: {description}");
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
            ZoneName: "Limsa Lominsa",
            PresetName: string.IsNullOrWhiteSpace(activePreset) ? "StudioPreset.ini" : activePreset,
            Timestamp: DateTimeOffset.Now);
        var preview = CapturePathTemplate.RenderPreview(
            draftState.FileNameTemplateDraft,
            configuration.UseDateSubfolder,
            extension,
            sampleContext);

        ImGui.Spacing();
        var previewPad = BazookaLensTheme.Scaled(new Vector2(6f, 4f), uiScale);
        var previewText = $"Preview: {preview}";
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
        var card = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(8f, 7f));
        ScaleSectionRenderer.DrawSectionHeader("CAPTURE BEHAVIOR");
        ImGui.Spacing();

        var keepGameUi = configuration.KeepGameUi;
        if (ImGui.Checkbox("Keep game UI##SettingsKeepGameUi", ref keepGameUi))
        {
            configuration.KeepGameUi = keepGameUi;
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("When enabled, Bazooka Lens will not hide the FFXIV HUD before capturing.");

        if (configuration.KeepGameUi)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, BazookaLensTheme.WarningText);
            ImGui.TextWrapped(
                "Note: Capture runs after ImGui. Other open Dalamud plugin windows will also be included in the screenshot while Keep game UI is enabled.");
            ImGui.PopStyleColor();
        }

        var saveRawCopy = configuration.SaveRawCopy;
        if (ImGui.Checkbox("Save pre-ReShade raw copy (_raw)##SettingsSaveRawCopy", ref saveRawCopy))
        {
            configuration.SaveRawCopy = saveRawCopy;
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("When ReShade post-effects capture is active, also saves the exact same frame before ReShade effects as {name}_raw.{ext}.");

        BazookaLensTheme.EndSurfaceCard(in card);
    }

    private static void DrawGuidesAndOverlayCard(Configuration configuration, float uiScale)
    {
        var card = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(8f, 7f));
        ScaleSectionRenderer.DrawSectionHeader("GUIDES & OVERLAY STYLE");
        ImGui.Spacing();

        var sliderWidth = BazookaLensTheme.Scaled(LogicalComboWidth, uiScale);
        var changed = false;

        var guideOpacityPct = Math.Clamp(configuration.GuideOpacity, Configuration.MinGuideOpacity, Configuration.MaxGuideOpacity) * 100f;
        ImGui.SetNextItemWidth(sliderWidth);
        if (ImGui.SliderFloat("Guide opacity##SettingsGuideOpacity", ref guideOpacityPct, 15f, 100f, "%.0f%%"))
        {
            configuration.GuideOpacity = Math.Clamp(guideOpacityPct / 100f, Configuration.MinGuideOpacity, Configuration.MaxGuideOpacity);
            changed = true;
        }

        var guideColor = BazookaLensTheme.ColorFromRgba(configuration.GuideColorRgba, 1f);
        var guideRgb = new Vector3(guideColor.X, guideColor.Y, guideColor.Z);
        if (ImGui.ColorEdit3("Guide color##SettingsGuideColor", ref guideRgb, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.DisplayHex))
        {
            configuration.GuideColorRgba = BazookaLensTheme.RgbaFromColor(new Vector4(guideRgb.X, guideRgb.Y, guideRgb.Z, 1f));
            changed = true;
        }

        if (configuration.GuideColorRgba != Configuration.DefaultGuideColorRgba)
        {
            ImGui.SameLine();
            if (ImGui.Button("Reset##SettingsGuideColorReset"))
            {
                configuration.GuideColorRgba = Configuration.DefaultGuideColorRgba;
                changed = true;
            }
        }

        var overlayVeilPct = Math.Clamp(configuration.OverlayVeilOpacity, Configuration.MinVeilOpacity, Configuration.MaxVeilOpacity) * 100f;
        ImGui.SetNextItemWidth(sliderWidth);
        if (ImGui.SliderFloat("Edit overlay veil##SettingsOverlayVeil", ref overlayVeilPct, 0f, 85f, "%.0f%%"))
        {
            configuration.OverlayVeilOpacity = Math.Clamp(overlayVeilPct / 100f, Configuration.MinVeilOpacity, Configuration.MaxVeilOpacity);
            changed = true;
        }

        var previewVeilPct = Math.Clamp(configuration.PreviewVeilOpacity, Configuration.MinVeilOpacity, Configuration.MaxVeilOpacity) * 100f;
        ImGui.SetNextItemWidth(sliderWidth);
        if (ImGui.SliderFloat("Preview veil##SettingsPreviewVeil", ref previewVeilPct, 0f, 85f, "%.0f%%"))
        {
            configuration.PreviewVeilOpacity = Math.Clamp(previewVeilPct / 100f, Configuration.MinVeilOpacity, Configuration.MaxVeilOpacity);
            changed = true;
        }

        var snapEnabled = configuration.RegionSnapEnabled;
        if (ImGui.Checkbox("Magnetic snap in Region Editor##SettingsRegionSnap", ref snapEnabled))
        {
            configuration.RegionSnapEnabled = snapEnabled;
            changed = true;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Snap crop edges and center to viewport centerlines and borders (hold Alt to temporarily bypass).");

        if (changed)
            configuration.Save();

        BazookaLensTheme.EndSurfaceCard(in card);
    }

    private static void DrawFeedbackAndMiniBarTab(
        Configuration configuration,
        Func<bool>? testShutterSound,
        float uiScale)
    {
        var comboWidth = BazookaLensTheme.Scaled(LogicalComboWidth, uiScale);
        var changed = false;

        var card1 = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(8f, 7f));
        ScaleSectionRenderer.DrawSectionHeader("CAPTURE FEEDBACK");
        ImGui.Spacing();

        var showProgressHud = configuration.ShowCaptureProgressHud;
        if (ImGui.Checkbox("Show capture progress HUD##SettingsProgressHud", ref showProgressHud))
        {
            configuration.ShowCaptureProgressHud = showProgressHud;
            changed = true;
        }

        var enableShutterFlash = configuration.EnableShutterFlash;
        if (ImGui.Checkbox("Shutter flash##SettingsShutterFlash", ref enableShutterFlash))
        {
            configuration.EnableShutterFlash = enableShutterFlash;
            changed = true;
        }

        var enableShutterSound = configuration.EnableShutterSound;
        if (ImGui.Checkbox("Shutter sound (FF14 SE)##SettingsShutterSound", ref enableShutterSound))
        {
            configuration.EnableShutterSound = enableShutterSound;
            changed = true;
        }

        if (testShutterSound is not null)
        {
            ImGui.SameLine();
            if (ImGui.Button("Test##ShutterSoundTest"))
                _ = testShutterSound();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Play FF14 native screenshot sound (SE 33)");
        }

        var showCompletionToast = configuration.ShowCompletionToast;
        if (ImGui.Checkbox("Show completion toast##SettingsCompletionToast", ref showCompletionToast))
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
        if (ImGui.Combo("Toast position##SettingsToastPosition", ref toastPosIndex, ToastPositionLabels, ToastPositionLabels.Length))
        {
            configuration.ToastPosition = ToastPositions[toastPosIndex];
            changed = true;
        }

        var showToastThumb = configuration.ShowToastThumbnail;
        if (ImGui.Checkbox("Show toast thumbnail##SettingsToastThumb", ref showToastThumb))
        {
            configuration.ShowToastThumbnail = showToastThumb;
            changed = true;
        }

        ImGui.Unindent(BazookaLensTheme.Scaled(16f, uiScale));
        ImGui.EndDisabled();

        BazookaLensTheme.EndSurfaceCard(in card1);

        ImGui.Spacing();

        var card2 = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(8f, 7f));
        ScaleSectionRenderer.DrawSectionHeader("GPOSE MINI VIEWFINDER BAR");
        ImGui.Spacing();

        var autoOpenMini = configuration.MiniBarAutoOpenInGpose;
        if (ImGui.Checkbox("Auto-open Mini Bar when entering GPose##SettingsMiniAutoOpen", ref autoOpenMini))
        {
            configuration.MiniBarAutoOpenInGpose = autoOpenMini;
            changed = true;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Opens the compact viewfinder bar on entering GPose if the main window is closed.");

        var autoCloseMini = configuration.MiniBarAutoCloseOnLeaveGpose;
        if (ImGui.Checkbox("Auto-close Mini Bar when leaving GPose##SettingsMiniAutoClose", ref autoCloseMini))
        {
            configuration.MiniBarAutoCloseOnLeaveGpose = autoCloseMini;
            changed = true;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Closes the Mini Bar on leaving GPose if it was automatically opened for that session.");

        var dockIndex = Array.IndexOf(DockEdges, configuration.MiniBarDockEdge);
        if (dockIndex < 0)
            dockIndex = 0;
        ImGui.SetNextItemWidth(comboWidth);
        if (ImGui.Combo("Mini Bar dock edge##SettingsMiniDockEdge", ref dockIndex, DockEdgeLabels, DockEdgeLabels.Length))
        {
            configuration.MiniBarDockEdge = DockEdges[dockIndex];
            changed = true;
        }

        if (configuration.MiniBarDockEdge != MiniBarDockEdge.Floating && MathF.Abs(configuration.MiniBarOffsetX) > 1f)
        {
            ImGui.SameLine();
            if (ImGui.Button("Center##SettingsMiniCenter"))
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

        var card1 = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(8f, 7f));
        ScaleSectionRenderer.DrawSectionHeader("EXTRA WAIT FRAMES");
        ImGui.Spacing();
        ImGui.TextColored(BazookaLensTheme.MutedText, "Focus recovery is automatic. Usually no extra delay is needed.");

        ImGui.SetNextItemWidth(BazookaLensTheme.Scaled(LogicalNumberInputWidth, uiScale));
        var extraWait = draftState.ExtraWaitFramesDraft;
        var submitted = ImGui.InputInt(
            "Additional wait frames##SettingsExtraWait",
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
            string.Create(CultureInfo.InvariantCulture, $"~{displayFrames / 60.0:0.0}s @ 60fps"));

        if (configuration.ExtraWaitFrames > 0)
        {
            ImGui.SameLine();
            if (ImGui.Button("Reset (0)##ExtraWait"))
                draftState.ResetExtraWait(configuration);
        }

        BazookaLensTheme.EndSurfaceCard(in card1);

        ImGui.Spacing();

        var diag = diagnosticsSnapshotProvider?.Invoke() ?? DefaultDiagnosticsSnapshot;
        var presetLabel = string.IsNullOrWhiteSpace(diag.PresetPath)
            ? "<none>"
            : Path.GetFileName(diag.PresetPath.Trim());
        var dofLabel = string.IsNullOrWhiteSpace(diag.ActiveDofName) ? "None" : diag.ActiveDofName;
        var techniqueLabel = diag.EnabledTechniqueCount?.ToString(CultureInfo.InvariantCulture) ?? "N/A";
        var focusLabel = diag.LastMeasuredFocus is { } focus
            ? focus.ToString("0.0000", CultureInfo.InvariantCulture)
            : "N/A";
        var versionLabel = string.IsNullOrWhiteSpace(diag.RuntimeVersion) ? "N/A" : diag.RuntimeVersion;

        var card2 = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(8f, 7f));
        ScaleSectionRenderer.DrawSectionHeader("RUNTIME STATUS");
        ImGui.Spacing();

        if (ImGui.BeginTable("##DiagnosticsStatusTable", 2, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Key", ImGuiTableColumnFlags.WidthFixed, BazookaLensTheme.Scaled(120f, uiScale));
            ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthStretch);

            DrawStatusRow("Viewport", string.Create(CultureInfo.InvariantCulture, $"{viewportWidth}x{viewportHeight} (Max safe: {CaptureDraftState.FormatScale(maxSafeScale)}x)"));
            DrawStatusRow("ReShade", $"{diag.UiStatus.ShortLabel} (v{versionLabel})");
            DrawStatusRow("Preset", presetLabel);
            DrawStatusRow("Active DOF", dofLabel);
            DrawStatusRow("Active techniques", techniqueLabel);
            DrawStatusRow("Last focus:", focusLabel);

            ImGui.EndTable();
        }

        BazookaLensTheme.EndSurfaceCard(in card2);

        ImGui.Spacing();

        // Recovery action buttons (uniform full height).
        var first = true;
        if (refreshReShadeAsync is not null)
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.SyncAlt, "Refresh ReShade##Diag"))
            {
                _ = refreshReShadeAsync();
                outputActions.SetFeedback("Refreshing ReShade status...", isError: false);
            }

            first = false;
        }

        if (restoreDisplayAsync is not null)
        {
            if (!first) ImGui.SameLine();
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Expand, "Restore Display##Diag"))
                _ = restoreDisplayAsync();
            first = false;
        }

        if (restoreUiAsync is not null)
        {
            if (!first) ImGui.SameLine();
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Eye, "Restore UI##Diag"))
                _ = restoreUiAsync();
            first = false;
        }

        if (buildDiagnosticReport is not null)
        {
            if (!first) ImGui.SameLine();
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Copy, "Copy Report##Diag"))
            {
                try
                {
                    var report = buildDiagnosticReport(viewportWidth, viewportHeight);
                    ImGui.SetClipboardText(report);
                    outputActions.SetFeedback("Diagnostic report copied (user paths redacted).", isError: false);
                }
                catch (Exception ex)
                {
                    PluginServices.Log?.Warning(ex, "Failed to build diagnostic report.");
                    outputActions.SetFeedback($"Diagnostic report failed: {ex.Message}", isError: true);
                }
            }
        }
    }

    private static void DrawStatusRow(string key, string value)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextColored(BazookaLensTheme.MutedText, key);
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(value);
    }
}
