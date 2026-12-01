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

        Assert.True(regionOverlay.ForceMainWindow);
        Assert.True(previewOverlay.ForceMainWindow);
        Assert.True(previewOverlay.IsClickthrough);
        Assert.True(new ShortcutCaptureOverlayWindow(configuration, suppressionController, new CaptureUiState()).ForceMainWindow);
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
        Assert.True(feedbackOverlay.IsOpen);
        Assert.True(feedbackOverlay.DrawConditions());

        using (suppressionController.Suppress())
        {
            Assert.False(regionOverlay.IsOpen);
            Assert.True(feedbackOverlay.IsOpen);
            Assert.True(feedbackOverlay.DrawConditions());
        }

        Assert.True(regionOverlay.IsOpen);

        progressState.SetHideHudForCleanCapture(true);
        Assert.False(feedbackOverlay.DrawConditions());

        progressState.SetHideHudForCleanCapture(false);
        Assert.True(feedbackOverlay.DrawConditions());
    }
}
