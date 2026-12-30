using System;
using System.Globalization;
using System.IO;
using System.Numerics;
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
    private const float LogicalComboWidth = 170f;
    private const float LogicalNumberInputWidth = 84f;

    private static readonly CaptureImageFormat[] ImageFormats =
    [
        CaptureImageFormat.Png,
        CaptureImageFormat.Jpeg,
        CaptureImageFormat.Bmp,
    ];

    private static readonly string[] ImageFormatLabels =
    [
        "PNG",
        "JPEG",
        "BMP",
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
        DrawOutputSection(
            configuration,
            pathService,
            draftState,
            outputActions,
            openFolderDialog,
            diagnosticsSnapshotProvider,
            viewportWidth,
            viewportHeight,
            uiScale,
            ref textInputActive);
        ImGui.Separator();

        DrawShortcutSection(configuration, shortcutOverlayWindow);
        ImGui.Separator();

        DrawCaptureBehaviorSection(configuration);
        ImGui.Separator();

        DrawGuidesAndOverlaySection(configuration, uiScale);
        ImGui.Separator();

        DrawFeedbackAndMiniBarSection(configuration, testShutterSound, uiScale);
        ImGui.Separator();

        DrawDiagnosticsAndRecoverySection(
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
    }

    private static void DrawOutputSection(
        Configuration configuration,
        CapturePathService pathService,
        CaptureDraftState draftState,
        CaptureOutputActions outputActions,
        Action openFolderDialog,
        Func<ReShadeDiagnosticsSnapshot>? diagnosticsSnapshotProvider,
        int viewportWidth,
        int viewportHeight,
        float uiScale,
        ref bool textInputActive)
    {
        ScaleSectionRenderer.DrawSectionHeader("Output");
        DrawSavePathControls(configuration, pathService, draftState, outputActions, openFolderDialog, ref textInputActive);
        ImGui.Spacing();
        DrawFormatControls(configuration, uiScale);
        ImGui.Spacing();
        DrawFilenameTemplateAndMetadataControls(
            configuration,
            draftState,
            diagnosticsSnapshotProvider,
            viewportWidth,
            viewportHeight,
            uiScale,
            ref textInputActive);
    }

    private static void DrawSavePathControls(
        Configuration configuration,
        CapturePathService pathService,
        CaptureDraftState draftState,
        CaptureOutputActions outputActions,
        Action openFolderDialog,
        ref bool textInputActive)
    {
        var browseButtonSize = new Vector2(ImGui.GetFrameHeight(), ImGui.GetFrameHeight());
        var inputWidth = MathF.Max(
            1f,
            ImGui.GetContentRegionAvail().X - browseButtonSize.X - ImGui.GetStyle().ItemSpacing.X);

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
    }

    private static void DrawFilenameTemplateAndMetadataControls(
        Configuration configuration,
        CaptureDraftState draftState,
        Func<ReShadeDiagnosticsSnapshot>? diagnosticsSnapshotProvider,
        int viewportWidth,
        int viewportHeight,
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

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Filename template");
        var isCustomTemplate = !string.Equals(
            configuration.FileNameTemplate,
            CapturePathTemplate.DefaultTemplate,
            StringComparison.Ordinal);
        if (isCustomTemplate)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Reset##SettingsTemplateReset"))
                draftState.ResetFileNameTemplate(configuration);
        }

        ImGui.SetNextItemWidth(MathF.Max(BazookaLensTheme.Scaled(180f, uiScale), ImGui.GetContentRegionAvail().X));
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

        // Quick clickable token chips (wrapped neatly inside available width).
        var availRight = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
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

        // Live filename preview using current output resolution and active ReShade preset (if available).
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

        ImGui.TextColored(BazookaLensTheme.MutedText, "Preview:");
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Text, BazookaLensTheme.InfoText);
        ImGui.TextWrapped(preview);
        ImGui.PopStyleColor();

        ImGui.Spacing();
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

    private static void DrawShortcutSection(Configuration configuration, ShortcutCaptureOverlayWindow shortcutOverlayWindow)
    {
        ScaleSectionRenderer.DrawSectionHeader("Shortcut");
        ImGui.TextUnformatted($"Current: {KeyboardShortcut.Format(configuration.Shortcut)}");
        if (ImGui.Button("Set Shortcut##SettingsShortcut"))
            shortcutOverlayWindow.OpenRecording();

        ImGui.SameLine();
        ImGui.BeginDisabled(configuration.Shortcut is null);
        if (ImGui.Button("Clear Shortcut##SettingsShortcut"))
        {
            configuration.Shortcut = null;
            configuration.Save();
        }

        ImGui.EndDisabled();
    }

    private static void DrawCaptureBehaviorSection(Configuration configuration)
    {
        ScaleSectionRenderer.DrawSectionHeader("Capture Behavior");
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
    }

    private static void DrawGuidesAndOverlaySection(Configuration configuration, float uiScale)
    {
        ScaleSectionRenderer.DrawSectionHeader("Guides & Overlay Style");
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
            if (ImGui.SmallButton("Reset##SettingsGuideColorReset"))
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
    }

    private static void DrawFeedbackAndMiniBarSection(
        Configuration configuration,
        Func<bool>? testShutterSound,
        float uiScale)
    {
        ScaleSectionRenderer.DrawSectionHeader("Feedback & Mini Bar");
        var comboWidth = BazookaLensTheme.Scaled(LogicalComboWidth, uiScale);
        var changed = false;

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
            if (ImGui.SmallButton("Test##ShutterSoundTest"))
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

        ImGui.Spacing();
        ImGui.TextColored(BazookaLensTheme.MutedText, "GPose Mini Viewfinder Bar");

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
            if (ImGui.SmallButton("Center##SettingsMiniCenter"))
            {
                configuration.MiniBarOffsetX = 0f;
                changed = true;
            }
        }

        if (changed)
            configuration.Save();
    }

    private static void DrawDiagnosticsAndRecoverySection(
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
        var headerLabel = configuration.ExtraWaitFrames > 0
            ? $"Diagnostics & Recovery (Extra wait: +{configuration.ExtraWaitFrames}f)###Diagnostics"
            : "Diagnostics & Recovery###Diagnostics";

        if (!ImGui.CollapsingHeader(headerLabel))
            return;

        draftState.SyncExtraWaitIfClean(configuration);

        ImGui.TextWrapped("Focus recovery is automatic. Usually no extra delay is needed.");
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
        ImGui.TextColored(
            BazookaLensTheme.MutedText,
            string.Create(CultureInfo.InvariantCulture, $"~{displayFrames / 60.0:0.0}s @ 60fps"));

        if (configuration.ExtraWaitFrames > 0)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Reset (0)##ExtraWait"))
                draftState.ResetExtraWait(configuration);
        }

        ImGui.Spacing();
        ImGui.Separator();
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

        ImGui.TextUnformatted(string.Create(
            CultureInfo.InvariantCulture,
            $"Viewport: {viewportWidth}x{viewportHeight} (Max safe: {CaptureDraftState.FormatScale(maxSafeScale)}x)"));
        ImGui.TextUnformatted($"ReShade: {diag.UiStatus.ShortLabel} (v{versionLabel})");
        ImGui.TextUnformatted($"Preset: {presetLabel}");
        ImGui.TextUnformatted($"Active DOF: {dofLabel} | Active techniques: {techniqueLabel}");
        ImGui.TextUnformatted($"Last focus: {focusLabel}");

        ImGui.Spacing();

        if (refreshReShadeAsync is not null)
        {
            if (ImGui.SmallButton("Refresh ReShade##Diag"))
            {
                _ = refreshReShadeAsync();
                outputActions.SetFeedback("Refreshing ReShade status...", isError: false);
            }

            ImGui.SameLine();
        }

        if (restoreDisplayAsync is not null)
        {
            if (ImGui.SmallButton("Restore Display##Diag"))
                _ = restoreDisplayAsync();
            ImGui.SameLine();
        }

        if (restoreUiAsync is not null)
        {
            if (ImGui.SmallButton("Restore UI##Diag"))
                _ = restoreUiAsync();
        }

        if (buildDiagnosticReport is not null)
        {
            if (ImGui.SmallButton("Copy Diagnostic Report##Diag"))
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
}
