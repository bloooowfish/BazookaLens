using System;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using BazookaLens.Capture;
using BazookaLens.Commands;
using BazookaLens.Diagnostics;
using BazookaLens.Localization;
using BazookaLens.UI;
using BazookaLens.UI.Actions;
using BazookaLens.UI.State;
using BazookaLens.Windows;
using Dalamud;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace BazookaLens;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/blens";

    [PluginService]
    internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;

    [PluginService]
    internal static ICommandManager CommandManager { get; private set; } = null!;

    [PluginService]
    internal static IChatGui ChatGui { get; private set; } = null!;

    [PluginService]
    internal static IPluginLog Log { get; private set; } = null!;

    [PluginService]
    internal static IFramework Framework { get; private set; } = null!;

    [PluginService]
    internal static ITextureProvider TextureProvider { get; private set; } = null!;

    [PluginService]
    internal static ITextureReadbackProvider TextureReadbackProvider { get; private set; } = null!;

    [PluginService]
    internal static IGameConfig GameConfig { get; private set; } = null!;

    [PluginService]
    internal static IGameInteropProvider GameInteropProvider { get; private set; } = null!;

    [PluginService]
    internal static IKeyState KeyState { get; private set; } = null!;

    [PluginService]
    internal static IClientState ClientState { get; private set; } = null!;

    [PluginService]
    internal static IDataManager DataManager { get; private set; } = null!;

    private readonly CancellationTokenSource unloadCts = new();
    private readonly WindowSystem windowSystem = new("BazookaLens");
    private readonly RuntimeStatusService statusService;
    private readonly ResizeProbeService resizeProbeService;
    private readonly ViewportCaptureService viewportCaptureService;
    private readonly AsyncCaptureSaveQueue saveQueue;
    private readonly ReShadeEventBridge reShadeEventBridge;
    private readonly CaptureCoordinator captureCoordinator;
    private readonly CommandRouter commandRouter;
    private readonly Configuration configuration;
    private readonly CaptureSettingsProvider captureSettingsProvider;
    private readonly CaptureUiState captureUiState = new();
    private readonly CaptureProgressState captureProgressState = new();
    private readonly CountdownController countdownController = new();
    private readonly ShutterSoundService shutterSoundService = new();
    private readonly OwnUiSuppressionController ownUiSuppressionController = new();
    private readonly CaptureHistoryService captureHistoryService;
    private readonly CaptureRequestService captureRequestService;
    private readonly CapturePathService pathService;
    private readonly CaptureDraftState captureDraftState;
    private readonly TextInputFocusTracker textInputFocusTracker;
    private readonly CaptureOutputActions captureOutputActions;
    private readonly GposeAutoOpenPolicy gposeAutoOpenPolicy;
    private readonly HotkeyService hotkeyService;
    private readonly BazookaLensWindow mainWindow;
    private readonly SettingsWindow settingsWindow;
    private readonly MiniViewfinderWindow miniViewfinderWindow;
    private readonly RecentCapturesWindow recentCapturesWindow;
    private readonly CaptureLoupeWindow captureLoupeWindow;
    private readonly RegionOverlayWindow regionOverlayWindow;
    private readonly FramingPreviewOverlayWindow framingPreviewOverlayWindow;
    private readonly ShortcutCaptureOverlayWindow shortcutCaptureOverlayWindow;
    private readonly CaptureFeedbackOverlayWindow captureFeedbackOverlayWindow;
    private readonly IFontHandle? hudHighResFontHandle;
    private int cachedViewportWidth = 1920;
    private int cachedViewportHeight = 1080;
    private volatile bool disposing;

    public Plugin()
    {
        PluginServices.Initialize(
            PluginInterface,
            CommandManager,
            ChatGui,
            Log,
            Framework,
            TextureProvider,
            TextureReadbackProvider,
            GameConfig,
            GameInteropProvider,
            KeyState);

        UiBuilderVisibilityPolicy.Apply(PluginInterface.UiBuilder);

        this.configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        this.configuration.MigrateAndSanitize();
        Loc.Apply(
            this.configuration.Language,
            PluginInterface.UiLanguage,
            ClientState.ClientLanguage.ToString());
        PluginInterface.LanguageChanged += this.OnDalamudLanguageChanged;

        Log.Information(
            "Bazooka Lens initializing: Version={Version}, ConfigDirectory={ConfigDirectory}, Assembly={Assembly}",
            PluginInterface.Manifest.AssemblyVersion,
            PluginInterface.ConfigDirectory.FullName,
            PluginInterface.AssemblyLocation.FullName);

        this.statusService = new RuntimeStatusService();
        var reShadeExportProbe = new ReShadeExportProbe();
        this.reShadeEventBridge = new ReShadeEventBridge(reShadeExportProbe);
        this.resizeProbeService = new ResizeProbeService();
        this.captureSettingsProvider = new CaptureSettingsProvider(this.configuration);
        this.pathService = new CapturePathService(
            () => this.captureSettingsProvider.ConfiguredSaveDirectory,
            () => this.configuration.FileNameTemplate,
            () => this.configuration.UseDateSubfolder);
        var encoderService = new ImageEncoderService(() => this.configuration.ImageFormat);
        this.viewportCaptureService = new ViewportCaptureService(encoderService, this.pathService);
        var uiVisibilityController = new UiVisibilityController();

        this.captureHistoryService = new CaptureHistoryService(this.CreateHistoryThumbnailTexture);

        this.saveQueue = new AsyncCaptureSaveQueue(
            this.SaveQueuedJobAsync,
            () => Path.Combine(PluginInterface.ConfigDirectory.FullName, "Screenshots"),
            this.OnAsyncSaveCompleted);

        this.captureCoordinator = new CaptureCoordinator(
            this.viewportCaptureService,
            uiVisibilityController,
            this.resizeProbeService,
            this.reShadeEventBridge,
            progressState: this.captureProgressState,
            onShutterCaptured: () => this.shutterSoundService.PlayIfEnabled(this.configuration.EnableShutterSound),
            isProgressHudEnabled: () => this.configuration.ShowCaptureProgressHud,
            saveQueue: this.saveQueue,
            jpegQualityProvider: () => this.configuration.JpegQuality,
            autoCopyFileProvider: () => this.configuration.AutoCopyFileOnCapture,
            embedMetadataProvider: () => this.configuration.EmbedMetadata);

        this.captureDraftState = new CaptureDraftState(this.configuration, this.pathService);
        this.textInputFocusTracker = new TextInputFocusTracker(this.captureUiState);
        this.captureOutputActions = new CaptureOutputActions(
            this.pathService,
            this.CopyCapturedFileToClipboard,
            this.ExportShareJpgAsync);
        this.gposeAutoOpenPolicy = new GposeAutoOpenPolicy(ClientState.IsGPosing);

        this.captureLoupeWindow = new CaptureLoupeWindow(
            this.configuration,
            this.ownUiSuppressionController,
            this.captureHistoryService,
            this.captureOutputActions);
        this.recentCapturesWindow = new RecentCapturesWindow(
            this.configuration,
            this.ownUiSuppressionController,
            this.captureHistoryService,
            this.captureOutputActions,
            this.OpenLoupeForEntry);

        this.regionOverlayWindow = new RegionOverlayWindow(
            this.configuration,
            this.ownUiSuppressionController,
            () => this.captureUiState.IsTextInputActive,
            this.IsPointerOverMiniBar);
        this.regionOverlayWindow.EditorOpened += this.OnRegionOverlayOpened;
        this.regionOverlayWindow.EditorClosed += this.OnRegionOverlayClosed;
        this.framingPreviewOverlayWindow = new FramingPreviewOverlayWindow(
            this.configuration,
            this.ownUiSuppressionController,
            this.regionOverlayWindow);
        this.captureRequestService = new CaptureRequestService(
            this.captureSettingsProvider,
            this.captureCoordinator,
            this.ownUiSuppressionController,
            this.captureUiState,
            closeRegionEditorForCapture: this.regionOverlayWindow.CloseEditorForCapture,
            progressState: this.captureProgressState,
            enterFeedbackVisibilityScope: () => UiBuilderVisibilityPolicy.EnterCaptureFeedbackVisibilityScope(PluginInterface.UiBuilder),
            isSaveQueueFull: () => this.saveQueue.IsFull,
            closeLoupeForCapture: this.captureLoupeWindow.CloseAndDisposeForCapture,
            countdownController: this.countdownController,
            countdownSecondsProvider: () => this.configuration.CountdownSeconds,
            viewportSizeProvider: this.GetCachedViewportSize,
            zoneNameProvider: GetCurrentZoneName,
            presetNameProvider: () => this.reShadeEventBridge.LastPresetPath,
            embedMetadataProvider: () => this.configuration.EmbedMetadata,
            historyService: this.captureHistoryService);
        this.shortcutCaptureOverlayWindow = new ShortcutCaptureOverlayWindow(
            this.configuration,
            this.ownUiSuppressionController,
            this.captureUiState);
        this.hudHighResFontHandle = CreateHudHighResFontHandle(PluginInterface.UiBuilder);
        this.captureFeedbackOverlayWindow = new CaptureFeedbackOverlayWindow(
            this.captureProgressState,
            () => this.configuration.ShowCaptureProgressHud,
            () => this.configuration.EnableShutterFlash,
            () => this.configuration.ShowCompletionToast,
            cancelShortcutLabelProvider: () => this.configuration.Shortcut?.ToString(),
            toastPositionProvider: () => this.configuration.ToastPosition,
            showToastThumbnailProvider: () => this.configuration.ShowToastThumbnail,
            toastThumbnailProvider: this.TryGetToastThumbnailHandle,
            isReShadeActiveProvider: () => this.reShadeEventBridge.IsActive,
            countdownController: this.countdownController,
            hudFontHandle: this.hudHighResFontHandle);

        this.settingsWindow = new SettingsWindow(
            this.configuration,
            this.ownUiSuppressionController,
            this.pathService,
            this.captureDraftState,
            this.textInputFocusTracker,
            this.captureOutputActions,
            this.shortcutCaptureOverlayWindow,
            testShutterSound: () => this.shutterSoundService.TryPlayNativeShutterSound(),
            diagnosticsSnapshotProvider: () => this.reShadeEventBridge.GetDiagnosticsSnapshot(),
            refreshReShadeAsync: this.RefreshReShadeDiagnosticsAsync,
            restoreDisplayAsync: this.RestoreDisplayFromUiAsync,
            restoreUiAsync: this.RestoreUiFromUiAsync,
            buildDiagnosticReport: this.BuildDiagnosticReport,
            onLanguageChanged: this.ApplyConfiguredLanguage);
        this.miniViewfinderWindow = new MiniViewfinderWindow(
            this.configuration,
            this.ownUiSuppressionController,
            this.captureUiState,
            this.captureDraftState,
            this.captureOutputActions,
            this.RunGuiCaptureAsync,
            () => this.reShadeEventBridge.GetUiStatus(),
            isSaveQueueFullProvider: () => this.saveQueue.IsFull,
            onExpandToMain: this.SwitchFromMiniToMain,
            onManualClose: this.gposeAutoOpenPolicy.NotifyManualClose,
            countdownController: this.countdownController,
            onCancelCountdown: this.CancelCurrentCaptureOrCountdown,
            thumbnailProvider: this.TryGetThumbnailForUi,
            openLoupeForEntry: this.OpenLoupeForEntry,
            regionOverlayWindow: this.regionOverlayWindow,
            onOpenRegionEditor: this.OpenRegionEditorFromMiniBar);
        this.mainWindow = new BazookaLensWindow(
            this.configuration,
            this.RunGuiCaptureAsync,
            this.captureUiState,
            this.pathService,
            this.regionOverlayWindow,
            this.shortcutCaptureOverlayWindow,
            this.framingPreviewOverlayWindow,
            () => this.reShadeEventBridge.GetUiStatus(),
            cancelCapture: this.captureRequestService.TryCancelCurrentCapture,
            pendingSaveCountProvider: () => this.saveQueue.PendingCount,
            isSaveQueueFullProvider: () => this.saveQueue.IsFull,
            currentSavingFileProvider: () => this.saveQueue.CurrentSavingFileName,
            draftState: this.captureDraftState,
            focusTracker: this.textInputFocusTracker,
            outputActions: this.captureOutputActions,
            toggleSettingsUi: this.ToggleSettingsUi,
            switchToMiniBar: this.SwitchFromMainToMini,
            countdownController: this.countdownController,
            historyCountProvider: () => this.captureHistoryService.Count,
            toggleHistoryWindow: this.ToggleRecentCapturesUi,
            thumbnailProvider: this.TryGetThumbnailForUi,
            openLoupeForEntry: this.OpenLoupeForEntry,
            activeZoneNameProvider: GetCurrentZoneName,
            activePresetNameProvider: () => this.reShadeEventBridge.LastPresetPath);

        this.windowSystem.AddWindow(this.mainWindow);
        this.windowSystem.AddWindow(this.settingsWindow);
        this.windowSystem.AddWindow(this.miniViewfinderWindow);
        this.windowSystem.AddWindow(this.recentCapturesWindow);
        this.windowSystem.AddWindow(this.captureLoupeWindow);
        this.windowSystem.AddWindow(this.shortcutCaptureOverlayWindow);
        this.windowSystem.AddWindow(this.regionOverlayWindow);
        this.windowSystem.AddWindow(this.framingPreviewOverlayWindow);
        this.windowSystem.AddWindow(this.captureFeedbackOverlayWindow);
        this.ownUiSuppressionController.Register(this.mainWindow);
        this.ownUiSuppressionController.Register(this.settingsWindow);
        this.ownUiSuppressionController.Register(this.miniViewfinderWindow);
        this.ownUiSuppressionController.Register(this.recentCapturesWindow);
        this.ownUiSuppressionController.Register(this.captureLoupeWindow);
        this.ownUiSuppressionController.Register(this.regionOverlayWindow);
        this.ownUiSuppressionController.Register(this.framingPreviewOverlayWindow);
        this.ownUiSuppressionController.Register(this.shortcutCaptureOverlayWindow);
        PluginInterface.UiBuilder.Draw += this.windowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi += this.ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi += this.ToggleSettingsUi;

        this.hotkeyService = new HotkeyService(
            KeyState,
            () => this.configuration.Shortcut,
            () => this.captureUiState.CanTriggerInteractiveCapture
                && !this.ownUiSuppressionController.IsSuppressed
                && !this.saveQueue.IsFull,
            this.RunHotkeyCaptureAsync,
            isCapturingProvider: () => this.captureUiState.IsCapturing,
            onCancelCapture: this.captureRequestService.TryCancelCurrentCapture);
        Framework.Update += this.OnFrameworkUpdate;

        this.commandRouter = new CommandRouter(
            this.statusService,
            reShadeExportProbe,
            this.reShadeEventBridge,
            this.resizeProbeService,
            this.captureCoordinator,
            this.pathService,
            this.unloadCts.Token,
            this.captureRequestService,
            this.regionOverlayWindow.CloseEditorForCapture,
            this.OpenMainUi,
            shootProfileAsync: this.ShootProfileFromCommandAsync,
            applyProfile: this.ApplyProfileByName);

        CommandManager.AddHandler(CommandName, new CommandInfo(this.commandRouter.OnCommand)
        {
            HelpMessage = "Open Bazooka Lens. Use /blens help for commands.",
        });

        this.reShadeEventBridge.TriggerBackgroundProbe();

        Log.Information("Bazooka Lens initialized and command registered: {CommandName}", CommandName);
    }

    private static IFontHandle? CreateHudHighResFontHandle(IUiBuilder uiBuilder)
    {
        try
        {
            var glyphRanges = HudFontGlyphRangeBuilder.BuildImGuiGlyphRanges();
            return uiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk =>
            {
                var sizePx = HudFontGlyphRangeBuilder.ComputeBakedFontSizePx(uiBuilder.FontDefaultSizePx);
                tk.AddDalamudAssetFont(
                    DalamudAsset.NotoSansCjkMedium,
                    new SafeFontConfig
                    {
                        FontNo = 3, // Korean Noto Sans CJK Medium (thicker stems resist DXGI downscale drop-out)
                        SizePx = sizePx,
                        OversampleH = 2,
                        OversampleV = 1,
                        PixelSnapH = false,
                        RasterizerMultiply = 1.15f,
                        GlyphRanges = glyphRanges,
                    });
            }));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to initialize high-resolution HUD font; falling back to default font.");
            return null;
        }
    }

    private void ToggleMainUi() => this.mainWindow.Toggle();

    private void ToggleSettingsUi() => this.settingsWindow.Toggle();

    private void ToggleRecentCapturesUi() => this.recentCapturesWindow.Toggle();

    private void OpenMainUi() => this.mainWindow.IsOpen = true;

    private void OpenLoupeForEntry(Guid entryId)
    {
        this.captureLoupeWindow.OpenEntry(entryId);
    }

    private void CancelCurrentCaptureOrCountdown()
    {
        _ = this.captureRequestService.TryCancelCurrentCapture();
    }

    private void OnRegionOverlayOpened()
    {
        this.miniViewfinderWindow.OpenForRegionEdit();
    }

    private void OnRegionOverlayClosed()
    {
        this.miniViewfinderWindow.NotifyRegionEditClosed();
    }

    private void OpenRegionEditorFromMiniBar()
    {
        var (vw, vh) = this.GetCachedViewportSize();
        BazookaLens.Windows.Sections.RegionAndGuidesSectionRenderer.EnableRegionForEditing(
            this.configuration,
            this.captureDraftState,
            vw,
            vh);
        this.regionOverlayWindow.OpenEditor();
    }

    private bool IsPointerOverMiniBar(Vector2 mousePos)
    {
        return this.miniViewfinderWindow?.IsBlockingOverlayAt(mousePos) == true;
    }

    private (ImTextureID Handle, Vector2 Size)? TryGetThumbnailForUi(Guid? entryId)
    {
        var targetId = entryId ?? Guid.Empty;
        return this.captureHistoryService.TryGetThumbnailHandle(targetId, out var handle, out var size)
            ? (handle, size)
            : null;
    }

    private ImTextureID? TryGetToastThumbnailHandle(Guid entryId)
    {
        return this.captureHistoryService.TryGetThumbnailHandle(entryId, out var handle, out _)
            ? handle
            : null;
    }

    private IDalamudTextureWrap? CreateHistoryThumbnailTexture(ThumbnailImage thumb)
    {
        try
        {
            return TextureProvider.CreateFromRaw(
                RawImageSpecification.Rgba32(thumb.Width, thumb.Height),
                thumb.RgbaBytes,
                "BazookaLens history thumbnail");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to upload history thumbnail texture ({Width}x{Height}).", thumb.Width, thumb.Height);
            return null;
        }
    }

    private (int Width, int Height) GetCachedViewportSize()
    {
        return (
            Math.Max(1, Volatile.Read(ref this.cachedViewportWidth)),
            Math.Max(1, Volatile.Read(ref this.cachedViewportHeight)));
    }

    private static string? GetCurrentZoneName()
    {
        try
        {
            var territoryId = ClientState?.TerritoryType ?? 0;
            if (territoryId == 0)
                return null;

            var sheet = DataManager?.GetExcelSheet<TerritoryType>();
            if (sheet is null || !sheet.TryGetRow(territoryId, out var territory))
                return null;

            var placeName = territory.PlaceName.ValueNullable?.Name.ExtractText();
            return string.IsNullOrWhiteSpace(placeName) ? null : placeName.Trim();
        }
        catch
        {
            return null;
        }
    }

    private bool ApplyProfileByName(string profileName)
    {
        var profile = CaptureProfile.FindByName(this.configuration.Profiles, profileName);
        if (profile is null)
            return false;

        var (vw, vh) = this.GetCachedViewportSize();
        profile.ApplyToConfiguration(this.configuration, vw, vh);
        this.configuration.Save();
        this.captureDraftState.SyncAllFromConfiguration(this.configuration, this.captureUiState);
        return true;
    }

    private async Task ShootProfileFromCommandAsync(string profileName, double? scaleOverride)
    {
        var output = await this.captureRequestService
            .CaptureFromProfileAsync(profileName, scaleOverride, requireInteractiveAvailability: false, this.unloadCts.Token)
            .ConfigureAwait(false);
        if (output.QueuedForSave)
        {
            Log.Information("Profile command capture queued for save: Profile={Profile}, Path={Path}", profileName, output.OutputPath);
        }
        else
        {
            ChatGui.Print($"Bazooka Lens: {output.Message}");
            Log.Information("Profile command capture saved: Profile={Profile}, Path={Path}", profileName, output.OutputPath);
        }
    }

    private void ApplyConfiguredLanguage(UiLanguage language)
    {
        Loc.Apply(language, PluginInterface.UiLanguage, ClientState.ClientLanguage.ToString());
    }

    private void OnDalamudLanguageChanged(string langCode)
    {
        if (this.configuration.Language != UiLanguage.Auto)
            return;

        Loc.Apply(UiLanguage.Auto, langCode, ClientState.ClientLanguage.ToString());
    }

    private void SwitchFromMainToMini()
    {
        this.mainWindow.IsOpen = false;
        this.gposeAutoOpenPolicy.NotifyManualOpen();
        this.miniViewfinderWindow.IsOpen = true;
    }

    private void SwitchFromMiniToMain()
    {
        this.miniViewfinderWindow.IsOpen = false;
        this.gposeAutoOpenPolicy.NotifyManualClose();
        this.mainWindow.IsOpen = true;
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        try
        {
            var viewport = ImGui.GetMainViewport();
            var width = (int)MathF.Round(viewport.Size.X);
            var height = (int)MathF.Round(viewport.Size.Y);
            if (width >= 1 && height >= 1)
            {
                Volatile.Write(ref this.cachedViewportWidth, width);
                Volatile.Write(ref this.cachedViewportHeight, height);
            }
        }
        catch
        {
        }

        this.hotkeyService.OnFrameworkUpdate(framework);

        var action = this.gposeAutoOpenPolicy.Update(
            ClientState.IsGPosing,
            this.configuration.MiniBarAutoOpenInGpose,
            this.configuration.MiniBarAutoCloseOnLeaveGpose,
            this.miniViewfinderWindow.IsOpen,
            this.mainWindow.IsOpen);
        if (action == GposeMiniBarAction.OpenMiniBar)
            this.miniViewfinderWindow.IsOpen = true;
        else if (action == GposeMiniBarAction.CloseMiniBar)
            this.miniViewfinderWindow.IsOpen = false;
    }

    private async Task<CaptureSaveOutcome> SaveQueuedJobAsync(CaptureSaveJob job, CancellationToken cancellationToken)
    {
        var savedPath = await this.viewportCaptureService
            .SaveRawFrameAsync(job.Frame, job.PreparedSave, job.JpegQuality, cancellationToken, job.Metadata)
            .ConfigureAwait(false);

        string? savedRawPath = null;
        if (job.RawFrame is not null && !string.IsNullOrWhiteSpace(job.RawOutputPath))
        {
            var rawPrepared = new PreparedCaptureSave(job.RawOutputPath, job.PreparedSave.Encoder);
            var rawMetadata = job.Metadata is not null
                ? job.Metadata with { CaptureSource = "ReShadeBeginEffectsRaw" }
                : null;
            savedRawPath = await this.viewportCaptureService
                .SaveRawFrameAsync(job.RawFrame, rawPrepared, job.JpegQuality, cancellationToken, rawMetadata)
                .ConfigureAwait(false);
        }

        ThumbnailImage? thumbnail = null;
        try
        {
            thumbnail = WicImageWriter.CreateThumbnailRgba(job.Frame, maxWidth: 320, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warning(ex, "Failed to generate 320px thumbnail for capture: {Path}", savedPath);
        }

        var fileSizeBytes = 0L;
        try
        {
            if (File.Exists(savedPath))
                fileSizeBytes = new FileInfo(savedPath).Length;
        }
        catch
        {
        }

        if (job.AutoCopyFile && !ClipboardService.TryCopyFileToClipboard(savedPath, out var clipError))
            Log.Warning("Auto-copy captured file to clipboard failed: {Error}", clipError ?? "<unknown>");

        return new CaptureSaveOutcome(savedPath, savedRawPath, fileSizeBytes, thumbnail);
    }

    private void OnAsyncSaveCompleted(CaptureSaveCompletion completion)
    {
        if (this.disposing)
            return;

        if (completion.Succeeded)
        {
            var result = new CaptureResult(
                completion.OutputPath,
                completion.Recovery,
                completion.CaptureSource,
                completion.OutputWidth,
                completion.OutputHeight,
                QueuedForSave: false);
            this.captureUiState.RecordSuccess(result);

            var historyEntry = this.captureHistoryService.RecordCapture(
                completion.OutputPath,
                completion.OutputWidth,
                completion.OutputHeight,
                completion.Format,
                completion.FileSizeBytes,
                rawFilePath: completion.RawOutputPath,
                presetName: completion.PresetName,
                capturedAtUtc: completion.CapturedAtUtc,
                thumbnail: completion.Thumbnail);

            var hasWarning = completion.UsedFallbackDirectory || completion.Recovery.HasWarnings;
            var title = completion.UsedFallbackDirectory
                ? Loc.T("toast.saved_fallback")
                : completion.Recovery.HasWarnings
                    ? Loc.T("toast.saved_warning")
                    : completion.OutputWidth > 0 && completion.OutputHeight > 0
                        ? Loc.Tf("toast.saved_size", completion.OutputWidth, completion.OutputHeight)
                        : Loc.T("toast.saved_generic");
            var rawNotice = !string.IsNullOrWhiteSpace(completion.RawOutputPath) ? " (+ RAW)" : string.Empty;
            var detail = completion.UsedFallbackDirectory
                ? $"{result.Message}{rawNotice} {Loc.T("toast.fallback_folder_suffix")}"
                : $"{result.Message}{rawNotice}";

            this.captureProgressState.ShowToast(
                hasWarning ? CaptureToastKind.Warning : CaptureToastKind.Success,
                title,
                detail,
                historyEntryId: historyEntry.Id);
            ChatGui.Print($"Bazooka Lens: {detail}");
            Log.Information(
                "Async capture saved: Path={Path}, RawPath={RawPath}, UsedFallback={UsedFallback}, Size={Width}x{Height}",
                completion.OutputPath,
                completion.RawOutputPath ?? "<none>",
                completion.UsedFallbackDirectory,
                completion.OutputWidth,
                completion.OutputHeight);
            return;
        }

        var error = completion.ErrorMessage ?? Loc.T("toast.save_failed_default");
        this.captureUiState.RecordFailure(error);
        this.captureProgressState.ShowToast(
            CaptureToastKind.Error,
            Loc.T("toast.save_failed"),
            error,
            TimeSpan.FromSeconds(5));
        ChatGui.PrintError($"Bazooka Lens save failed: {error}");
        Log.Error("Async capture save failed: {Error}", error);
    }

    private (bool Ok, string? Error) CopyCapturedFileToClipboard(string filePath)
    {
        var ok = ClipboardService.TryCopyFileToClipboard(filePath, out var error);
        if (ok)
        {
            this.captureProgressState.ShowToast(
                CaptureToastKind.Info,
                Loc.T("toast.copied"),
                Path.GetFileName(filePath));
        }
        else
        {
            Log.Warning("Copy file to clipboard failed: {Error}", error ?? "<unknown>");
        }

        return (ok, error);
    }

    private async Task<(bool Ok, string? SharePath, string? Error)> ExportShareJpgAsync(string sourcePath)
    {
        try
        {
            var sharePath = await this.viewportCaptureService
                .ExportShareJpgAsync(
                    sourcePath,
                    this.configuration.ShareJpgMaxEdge,
                    Configuration.DefaultJpegQuality,
                    this.unloadCts.Token)
                .ConfigureAwait(false);
            this.captureHistoryService.SetSharePathByFilePath(sourcePath, sharePath);
            var copied = ClipboardService.TryCopyImageFileToClipboard(sharePath, out var clipError);
            if (!copied)
            {
                Log.Warning("Share JPG saved, but image clipboard copy failed: {Error}", clipError ?? "<unknown>");
                this.captureProgressState.ShowToast(
                    CaptureToastKind.Warning,
                    Loc.T("toast.share_saved"),
                    Loc.Tf("toast.share_saved_copy_failed_toast", Path.GetFileName(sharePath), clipError ?? string.Empty));
                return (true, sharePath, Loc.Tf("toast.share_saved_copy_failed_inline", clipError ?? string.Empty));
            }

            this.captureProgressState.ShowToast(
                CaptureToastKind.Success,
                Loc.T("toast.share_saved_copied"),
                Path.GetFileName(sharePath));
            return (true, sharePath, null);
        }
        catch (OperationCanceledException) when (this.unloadCts.IsCancellationRequested)
        {
            return (false, null, Loc.T("toast.share_canceled_unload"));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Share JPG export failed for {Path}", sourcePath);
            this.captureProgressState.ShowToast(
                CaptureToastKind.Error,
                Loc.T("toast.share_failed"),
                ex.Message,
                TimeSpan.FromSeconds(5));
            return (false, null, ex.Message);
        }
    }

    private Task RefreshReShadeDiagnosticsAsync()
    {
        return this.reShadeEventBridge.RefreshDiagnosticsAsync();
    }

    private async Task RestoreDisplayFromUiAsync()
    {
        try
        {
            var status = await this.resizeProbeService
                .RestoreDisplayModeAsync(new RestoreDisplayOptions(ForceWindowRefresh: false), this.unloadCts.Token)
                .ConfigureAwait(false);
            Log.Information("UI restore-display result:\n{Status}", status);
            this.captureProgressState.ShowToast(
                CaptureToastKind.Info,
                Loc.T("toast.display_restored"),
                Loc.T("toast.display_restored_detail"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error(ex, "UI restore-display failed.");
            this.captureProgressState.ShowToast(CaptureToastKind.Error, Loc.T("toast.display_restore_failed"), ex.Message, TimeSpan.FromSeconds(5));
        }
    }

    private async Task RestoreUiFromUiAsync()
    {
        try
        {
            await this.captureCoordinator.RestoreUiAsync(this.unloadCts.Token).ConfigureAwait(false);
            this.captureProgressState.ShowToast(
                CaptureToastKind.Info,
                Loc.T("toast.ui_restored"),
                Loc.T("toast.ui_restored_detail"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error(ex, "UI restore-ui failed.");
            this.captureProgressState.ShowToast(CaptureToastKind.Error, Loc.T("toast.ui_restore_failed"), ex.Message, TimeSpan.FromSeconds(5));
        }
    }

    private string BuildDiagnosticReport(int viewportWidth, int viewportHeight)
    {
        return this.statusService.BuildRedactedDiagnosticReport(
            viewportWidth,
            viewportHeight,
            this.reShadeEventBridge.GetDiagnosticsSnapshot(),
            this.configuration,
            PluginInterface.Manifest.AssemblyVersion.ToString());
    }

    private Task RunGuiCaptureAsync()
    {
        return this.RunConfiguredCaptureAsync("GUI", requireInteractiveAvailability: true);
    }

    private Task RunHotkeyCaptureAsync()
    {
        return this.RunConfiguredCaptureAsync("Hotkey", requireInteractiveAvailability: true);
    }

    private async Task RunConfiguredCaptureAsync(string source, bool requireInteractiveAvailability)
    {
        try
        {
            var output = await this.captureRequestService
                .CaptureFromConfiguredSettingsAsync(null, requireInteractiveAvailability, this.unloadCts.Token)
                .ConfigureAwait(false);
            if (output.QueuedForSave)
            {
                PluginServices.Log.Information("{CaptureSource} capture queued for save: {Path}", source, output.OutputPath);
            }
            else
            {
                PluginServices.ChatGui.Print($"Bazooka Lens: {output.Message}");
                PluginServices.Log.Information("{CaptureSource} capture saved: {Path}", source, output.OutputPath);
            }
        }
        catch (CaptureUserCanceledException)
        {
            PluginServices.Log.Information("{CaptureSource} capture canceled by user.", source);
        }
        catch (OperationCanceledException) when (this.unloadCts.IsCancellationRequested)
        {
            PluginServices.Log.Information("{CaptureSource} capture cancelled because Bazooka Lens is unloading.", source);
        }
        catch (Exception ex)
        {
            PluginServices.Log.Error(ex, "{CaptureSource} capture failed.", source);
            PluginServices.ChatGui.PrintError($"Bazooka Lens {source.ToLowerInvariant()} capture failed: {ex.Message}");
        }
    }

    public void Dispose()
    {
        this.disposing = true;
        Log.Information("Bazooka Lens disposing: cancelling active operations.");
        this.countdownController.Cancel();
        this.captureCoordinator.RequestUnload();
        this.unloadCts.Cancel();

        Framework.Update -= this.OnFrameworkUpdate;
        PluginInterface.LanguageChanged -= this.OnDalamudLanguageChanged;
        PluginInterface.UiBuilder.Draw -= this.windowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= this.ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi -= this.ToggleSettingsUi;
        this.windowSystem.RemoveAllWindows();
        this.captureLoupeWindow.CloseAndDisposeForCapture();
        this.captureLoupeWindow.Dispose();
        this.recentCapturesWindow.Dispose();
        this.mainWindow.Dispose();
        this.settingsWindow.Dispose();
        this.miniViewfinderWindow.Dispose();
        this.regionOverlayWindow.EditorOpened -= this.OnRegionOverlayOpened;
        this.regionOverlayWindow.EditorClosed -= this.OnRegionOverlayClosed;
        this.regionOverlayWindow.Dispose();
        this.framingPreviewOverlayWindow.Dispose();
        this.shortcutCaptureOverlayWindow.Dispose();
        this.captureFeedbackOverlayWindow.Dispose();
        try
        {
            this.hudHighResFontHandle?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Best-effort HUD high-resolution font disposal failed.");
        }

        try
        {
            Log.Information("Draining pending background capture saves on unload (Pending={PendingCount}).", this.saveQueue.PendingCount);
            this.saveQueue.DrainOnUnload(TimeSpan.FromSeconds(10));
            this.saveQueue.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Best-effort capture save queue drain failed.");
        }

        try
        {
            this.captureHistoryService.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Best-effort capture history disposal failed.");
        }

        try
        {
            this.reShadeEventBridge.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Best-effort ReShade event bridge disposal failed.");
        }

        try
        {
            if (Framework.IsInFrameworkUpdateThread)
            {
                this.captureCoordinator.RestoreUiForUnloadOnFrameworkThread();
            }
            else if (!Framework.IsFrameworkUnloading)
            {
                _ = this.captureCoordinator.RestoreUiAsync().ContinueWith(
                    task => Log.Warning(task.Exception, "Asynchronous unload UI restore failed."),
                    TaskContinuationOptions.OnlyOnFaulted);
            }
            else
            {
                Log.Warning("Skipped unload UI restore because Dispose is off the framework thread while the framework is unloading.");
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Best-effort UI restore during unload failed.");
        }

        CommandManager.RemoveHandler(CommandName);
        this.unloadCts.Dispose();
        Log.Information("Bazooka Lens disposed and command removed: {CommandName}", CommandName);
    }
}
