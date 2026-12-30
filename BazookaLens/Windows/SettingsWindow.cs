using System;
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
using BazookaLens.Windows.Sections;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Windowing;

namespace BazookaLens.Windows;

internal sealed class SettingsWindow : Window, IDisposable
{
    private static readonly Vector2 InitialWindowSize = new(500f, 520f);
    private static readonly Vector2 MinWindowSize = new(400f, 380f);
    private static readonly Vector2 MaxWindowSize = new(760f, 980f);

    private readonly Configuration configuration;
    private readonly OwnUiSuppressionController ownUiSuppressionController;
    private readonly CapturePathService pathService;
    private readonly CaptureDraftState draftState;
    private readonly TextInputFocusTracker focusTracker;
    private readonly CaptureOutputActions outputActions;
    private readonly ShortcutCaptureOverlayWindow shortcutOverlayWindow;
    private readonly FileDialogManager folderDialogManager = new();
    private readonly Func<bool>? testShutterSound;
    private readonly Func<ReShadeDiagnosticsSnapshot>? diagnosticsSnapshotProvider;
    private readonly Func<Task>? refreshReShadeAsync;
    private readonly Func<Task>? restoreDisplayAsync;
    private readonly Func<Task>? restoreUiAsync;
    private readonly Func<int, int, string>? buildDiagnosticReport;
    private readonly Action<UiLanguage>? onLanguageChanged;
    private bool pushedWindowChrome;

    public SettingsWindow(
        Configuration configuration,
        OwnUiSuppressionController ownUiSuppressionController,
        CapturePathService pathService,
        CaptureDraftState draftState,
        TextInputFocusTracker focusTracker,
        CaptureOutputActions outputActions,
        ShortcutCaptureOverlayWindow shortcutOverlayWindow,
        Func<bool>? testShutterSound = null,
        Func<ReShadeDiagnosticsSnapshot>? diagnosticsSnapshotProvider = null,
        Func<Task>? refreshReShadeAsync = null,
        Func<Task>? restoreDisplayAsync = null,
        Func<Task>? restoreUiAsync = null,
        Func<int, int, string>? buildDiagnosticReport = null,
        Action<UiLanguage>? onLanguageChanged = null)
        : base("Bazooka Lens Settings###BazookaLensSettings", ImGuiWindowFlags.None, forceMainWindow: true)
    {
        this.configuration = configuration;
        this.ownUiSuppressionController = ownUiSuppressionController;
        this.pathService = pathService;
        this.draftState = draftState;
        this.focusTracker = focusTracker;
        this.outputActions = outputActions;
        this.shortcutOverlayWindow = shortcutOverlayWindow;
        this.testShutterSound = testShutterSound;
        this.diagnosticsSnapshotProvider = diagnosticsSnapshotProvider;
        this.refreshReShadeAsync = refreshReShadeAsync;
        this.restoreDisplayAsync = restoreDisplayAsync;
        this.restoreUiAsync = restoreUiAsync;
        this.buildDiagnosticReport = buildDiagnosticReport;
        this.onLanguageChanged = onLanguageChanged;

        this.Size = InitialWindowSize;
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = MinWindowSize,
            MaximumSize = MaxWindowSize,
        };
    }

    public void Dispose()
    {
        this.focusTracker.ClearSource(TextInputFocusTracker.SettingsWindowSource);
    }

    public override void OnClose()
    {
        this.focusTracker.ClearSource(TextInputFocusTracker.SettingsWindowSource);
        this.draftState.ResetSettingsWindowDraftsOnClose(this.configuration, this.pathService);
    }

    public override bool DrawConditions()
    {
        return !this.ownUiSuppressionController.IsSuppressed;
    }

    public override void PreDraw()
    {
        this.WindowName = $"{Loc.T("window.settings")}###BazookaLensSettings";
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
        var viewport = ImGui.GetMainViewport();
        var viewportWidth = Math.Max(1, (int)viewport.Size.X);
        var viewportHeight = Math.Max(1, (int)viewport.Size.Y);
        var maxSafeScale = CaptureScalePolicy.ComputeMaxSafeScale(viewportWidth, viewportHeight);

        SettingsSectionsRenderer.DrawAll(
            this.configuration,
            this.pathService,
            this.draftState,
            this.outputActions,
            this.shortcutOverlayWindow,
            this.OpenSavePathFolderDialog,
            this.testShutterSound,
            this.diagnosticsSnapshotProvider,
            this.refreshReShadeAsync,
            this.restoreDisplayAsync,
            this.restoreUiAsync,
            this.buildDiagnosticReport,
            this.ApplyLanguage,
            viewportWidth,
            viewportHeight,
            maxSafeScale,
            uiScale,
            ref textInputActive);

        this.folderDialogManager.Draw();
        this.focusTracker.ReportSourceActive(TextInputFocusTracker.SettingsWindowSource, textInputActive);
    }

    private void ApplyLanguage(UiLanguage language)
    {
        if (this.onLanguageChanged is not null)
            this.onLanguageChanged(language);
        else
            Loc.Apply(language, PluginServices.PluginInterface?.UiLanguage);
    }

    private void OpenSavePathFolderDialog()
    {
        this.folderDialogManager.OpenFolderDialog(
            Loc.T("settings.save_folder.dialog_title"),
            this.OnSavePathFolderSelected,
            this.GetFolderDialogStartPath(),
            isModal: true);
    }

    private string GetFolderDialogStartPath()
    {
        if (!string.IsNullOrWhiteSpace(this.draftState.SavePathDraft) && Directory.Exists(this.draftState.SavePathDraft))
            return this.draftState.SavePathDraft;

        return this.pathService.GetScreenshotDirectory();
    }

    private void OnSavePathFolderSelected(bool success, string path)
    {
        if (!success || string.IsNullOrWhiteSpace(path))
            return;

        this.draftState.SavePathDraft = path;
        this.draftState.MarkSavePathEdited();
        if (!this.draftState.CommitSavePathDraft(this.configuration, this.pathService))
            PluginServices.Log?.Warning("Failed to apply selected screenshot folder: {Error}", this.draftState.SavePathError ?? "<unknown>");
    }
}
