using BazookaLens.Capture;
using BazookaLens.UI;
using BazookaLens.Windows;

namespace BazookaLens.Tests;

public sealed class WindowGposeVisibilityTests
{
    [Fact]
    public void MainWindowIsForcedIntoMainGameWindowForGpose()
    {
        var configuration = new Configuration { SaveDirectory = Path.GetTempPath() };
        var suppressionController = new OwnUiSuppressionController();
        var regionOverlay = new RegionOverlayWindow(configuration, suppressionController);
        var shortcutOverlay = new ShortcutCaptureOverlayWindow(configuration, suppressionController, new CaptureUiState());
        var mainWindow = new BazookaLensWindow(
            configuration,
            () => Task.CompletedTask,
            new CaptureUiState(),
            new CapturePathService(() => configuration.SaveDirectory),
            regionOverlay,
            shortcutOverlay);

        Assert.True(mainWindow.ForceMainWindow);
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
            () => true);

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
