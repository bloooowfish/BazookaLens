using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.UI;
using BazookaLens.UI.Actions;
using BazookaLens.UI.State;
using BazookaLens.Windows;

namespace BazookaLens.Tests;

public sealed class WindowGposeVisibilityTests
{
    [Fact]
    public void MainWindowIsForcedIntoMainGameWindowWithLogicalDimensionsAndTitleBarButtons()
    {
        var configuration = new Configuration { SaveDirectory = Path.GetTempPath() };
        var suppressionController = new OwnUiSuppressionController();
        var regionOverlay = new RegionOverlayWindow(configuration, suppressionController);
        var shortcutOverlay = new ShortcutCaptureOverlayWindow(configuration, suppressionController, new CaptureUiState());
        using var mainWindow = new BazookaLensWindow(
            configuration,
            () => Task.CompletedTask,
            new CaptureUiState(),
            new CapturePathService(() => configuration.SaveDirectory),
            regionOverlay,
            shortcutOverlay);

        Assert.True(mainWindow.ForceMainWindow);
        Assert.Equal(new Vector2(380f, 465f), mainWindow.Size);
        Assert.NotNull(mainWindow.SizeConstraints);
        Assert.Equal(new Vector2(355f, 420f), mainWindow.SizeConstraints!.Value.MinimumSize);
        Assert.Equal(new Vector2(640f, 900f), mainWindow.SizeConstraints!.Value.MaximumSize);
        Assert.Equal(2, mainWindow.TitleBarButtons.Count);
    }

    [Fact]
    public void SettingsWindowIsForcedIntoMainGameWindowAndHonorsSuppression()
    {
        var configuration = new Configuration { SaveDirectory = Path.GetTempPath() };
        var suppressionController = new OwnUiSuppressionController();
        var pathService = new CapturePathService(() => configuration.SaveDirectory);
        var captureUiState = new CaptureUiState();
        var draftState = new CaptureDraftState(configuration, pathService);
        var focusTracker = new TextInputFocusTracker(captureUiState);
        var outputActions = new CaptureOutputActions(pathService);
        using var shortcutOverlay = new ShortcutCaptureOverlayWindow(configuration, suppressionController, captureUiState);
        using var settingsWindow = new SettingsWindow(
            configuration,
            suppressionController,
            pathService,
            draftState,
            focusTracker,
            outputActions,
            shortcutOverlay);

        suppressionController.Register(settingsWindow);
        settingsWindow.IsOpen = true;

        Assert.True(settingsWindow.ForceMainWindow);
        Assert.True(settingsWindow.DrawConditions());

        using (suppressionController.Suppress())
        {
            Assert.True(settingsWindow.IsOpen);
            Assert.False(settingsWindow.DrawConditions());
        }

        Assert.True(settingsWindow.IsOpen);
        Assert.True(settingsWindow.DrawConditions());
    }

    [Fact]
    public void MiniViewfinderWindowIsConfiguredForGposeAndHidesDuringSuppressionAndCapture()
    {
        var configuration = new Configuration { SaveDirectory = Path.GetTempPath() };
        var suppressionController = new OwnUiSuppressionController();
        var pathService = new CapturePathService(() => configuration.SaveDirectory);
        var captureUiState = new CaptureUiState();
        var draftState = new CaptureDraftState(configuration, pathService);
        var outputActions = new CaptureOutputActions(pathService);
        using var miniBar = new MiniViewfinderWindow(
            configuration,
            suppressionController,
            captureUiState,
            draftState,
            outputActions,
            () => Task.CompletedTask);

        suppressionController.Register(miniBar);
        miniBar.IsOpen = true;

        Assert.True(miniBar.ForceMainWindow);
        Assert.False(miniBar.RespectCloseHotkey);
        Assert.True(miniBar.DisableFadeInFadeOut);
        Assert.True(miniBar.DisableWindowSounds);
        Assert.True(miniBar.DrawConditions());

        using (suppressionController.Suppress())
        {
            Assert.True(miniBar.IsOpen);
            Assert.False(miniBar.DrawConditions());
        }

        Assert.True(miniBar.DrawConditions());

        using (captureUiState.BeginCapture())
        {
            Assert.True(miniBar.IsOpen);
            Assert.False(miniBar.DrawConditions());
        }

        Assert.True(miniBar.DrawConditions());
    }

    [Fact]
    public void OverlayWindowsAreForcedIntoMainGameWindowForGpose()
    {
        var configuration = new Configuration();
        var suppressionController = new OwnUiSuppressionController();
        var regionOverlay = new RegionOverlayWindow(configuration, suppressionController);
        var previewOverlay = new FramingPreviewOverlayWindow(configuration, suppressionController, regionOverlay);
        var shortcutOverlay = new ShortcutCaptureOverlayWindow(configuration, suppressionController, new CaptureUiState());

        Assert.True(regionOverlay.ForceMainWindow);
        Assert.True(regionOverlay.DisableFadeInFadeOut);
        Assert.True(regionOverlay.DisableWindowSounds);
        Assert.True(previewOverlay.ForceMainWindow);
        Assert.True(previewOverlay.IsClickthrough);
        Assert.True(previewOverlay.DisableFadeInFadeOut);
        Assert.True(previewOverlay.DisableWindowSounds);
        Assert.True(shortcutOverlay.ForceMainWindow);
        Assert.True(shortcutOverlay.DisableFadeInFadeOut);
        Assert.True(shortcutOverlay.DisableWindowSounds);
    }

    [Fact]
    public void CaptureFeedbackOverlayIsUnaffectedByOwnUiSuppressionAndHidesForCleanCapture()
    {
        var configuration = new Configuration();
        var suppressionController = new OwnUiSuppressionController();
        var regionOverlay = new RegionOverlayWindow(configuration, suppressionController);
        regionOverlay.IsOpen = true;
        suppressionController.Register(regionOverlay);

        var progressState = new CaptureProgressState();
        progressState.BeginCapture(1920, 1080, 3840, 2160);
        using var feedbackOverlay = new CaptureFeedbackOverlayWindow(
            progressState,
            () => true,
            () => true,
            () => true,
            reducedMotionProvider: () => false);

        Assert.True(feedbackOverlay.ForceMainWindow);
        Assert.True(feedbackOverlay.IsClickthrough);
        Assert.True(feedbackOverlay.DisableFadeInFadeOut);
        Assert.True(feedbackOverlay.DisableWindowSounds);
        Assert.True(feedbackOverlay.IsOpen);
        Assert.True(feedbackOverlay.DrawConditions());
        Assert.True(regionOverlay.DrawConditions());

        using (suppressionController.Suppress())
        {
            Assert.True(regionOverlay.IsOpen);
            Assert.False(regionOverlay.DrawConditions());
            Assert.True(feedbackOverlay.IsOpen);
            Assert.True(feedbackOverlay.DrawConditions());
        }

        Assert.True(regionOverlay.IsOpen);
        Assert.True(regionOverlay.DrawConditions());

        progressState.SetHideHudForCleanCapture(true);
        Assert.False(feedbackOverlay.DrawConditions());

        progressState.SetHideHudForCleanCapture(false);
        Assert.True(feedbackOverlay.DrawConditions());
    }
}
