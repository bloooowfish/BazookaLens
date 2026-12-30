using BazookaLens.Capture;
using BazookaLens.UI;
using BazookaLens.Windows;
using Dalamud.Interface.Windowing;

namespace BazookaLens.Tests;

public sealed class OwnUiSuppressionControllerTests
{
    [Fact]
    public void SuppressTogglesIsSuppressedWithoutMutatingRegisteredWindowIsOpen()
    {
        var controller = new OwnUiSuppressionController();
        var openWindow = new TestWindow { IsOpen = true };
        var closedWindow = new TestWindow { IsOpen = false };
        controller.Register(openWindow);
        controller.Register(closedWindow);

        using (controller.Suppress())
        {
            Assert.True(controller.IsSuppressed);
            Assert.True(openWindow.IsOpen);
            Assert.False(closedWindow.IsOpen);
            Assert.Equal(0, openWindow.OnCloseCallCount);
        }

        Assert.False(controller.IsSuppressed);
        Assert.True(openWindow.IsOpen);
        Assert.False(closedWindow.IsOpen);
        Assert.Equal(0, openWindow.OnCloseCallCount);
    }

    [Fact]
    public void NestedSuppressReleasesOnlyAfterOuterScopeDisposesAndPreservesIsOpen()
    {
        var controller = new OwnUiSuppressionController();
        var window = new TestWindow { IsOpen = true };
        controller.Register(window);

        using var outer = controller.Suppress();
        var inner = controller.Suppress();
        Assert.True(controller.IsSuppressed);
        Assert.True(window.IsOpen);

        inner.Dispose();
        inner.Dispose();

        Assert.True(controller.IsSuppressed);
        Assert.True(window.IsOpen);

        outer.Dispose();

        Assert.False(controller.IsSuppressed);
        Assert.True(window.IsOpen);
        Assert.Equal(0, window.OnCloseCallCount);
    }

    [Fact]
    public void OverlayWindowsDisableFadeAndSoundsAndHideViaDrawConditionsWithoutMutatingIsOpen()
    {
        var configuration = new Configuration { SaveDirectory = Path.GetTempPath() };
        var controller = new OwnUiSuppressionController();
        var uiState = new CaptureUiState();
        var progressState = new CaptureProgressState();
        progressState.BeginCapture(1920, 1080, 3840, 2160);

        using var regionOverlay = new RegionOverlayWindow(configuration, controller);
        using var framingPreview = new FramingPreviewOverlayWindow(configuration, controller, regionOverlay);
        using var shortcutOverlay = new ShortcutCaptureOverlayWindow(configuration, controller, uiState);
        using var feedbackOverlay = new CaptureFeedbackOverlayWindow(progressState, () => true, () => true, () => true);
        using var mainWindow = new BazookaLensWindow(
            configuration,
            () => Task.CompletedTask,
            uiState,
            new CapturePathService(() => configuration.SaveDirectory),
            regionOverlay,
            shortcutOverlay,
            framingPreview);

        Assert.True(regionOverlay.DisableFadeInFadeOut);
        Assert.True(regionOverlay.DisableWindowSounds);
        Assert.True(framingPreview.DisableFadeInFadeOut);
        Assert.True(framingPreview.DisableWindowSounds);
        Assert.True(shortcutOverlay.DisableFadeInFadeOut);
        Assert.True(shortcutOverlay.DisableWindowSounds);
        Assert.True(feedbackOverlay.DisableFadeInFadeOut);
        Assert.True(feedbackOverlay.DisableWindowSounds);

        mainWindow.IsOpen = true;
        framingPreview.IsOpen = true;
        shortcutOverlay.IsOpen = true;
        controller.Register(mainWindow);
        controller.Register(regionOverlay);
        controller.Register(framingPreview);
        controller.Register(shortcutOverlay);

        Assert.True(mainWindow.DrawConditions());
        Assert.True(regionOverlay.DrawConditions());
        Assert.True(framingPreview.DrawConditions());
        Assert.True(shortcutOverlay.DrawConditions());
        Assert.True(feedbackOverlay.DrawConditions());

        using (controller.Suppress())
        {
            Assert.True(mainWindow.IsOpen);
            Assert.False(mainWindow.DrawConditions());
            Assert.False(regionOverlay.DrawConditions());
            Assert.True(framingPreview.IsOpen);
            Assert.False(framingPreview.DrawConditions());
            Assert.True(shortcutOverlay.IsOpen);
            Assert.False(shortcutOverlay.DrawConditions());
            Assert.True(feedbackOverlay.IsOpen);
            Assert.True(feedbackOverlay.DrawConditions());
        }

        Assert.True(mainWindow.IsOpen);
        Assert.True(mainWindow.DrawConditions());
        Assert.True(regionOverlay.DrawConditions());
        Assert.True(framingPreview.IsOpen);
        Assert.True(framingPreview.DrawConditions());
        Assert.True(shortcutOverlay.IsOpen);
        Assert.True(shortcutOverlay.DrawConditions());

        regionOverlay.IsOpen = true;
        using (controller.Suppress())
        {
            Assert.True(regionOverlay.IsOpen);
            Assert.False(regionOverlay.DrawConditions());
        }

        Assert.True(regionOverlay.IsOpen);
        Assert.True(regionOverlay.DrawConditions());
    }

    private sealed class TestWindow : Window
    {
        public TestWindow()
            : base("Test###OwnUiSuppressionControllerTests")
        {
        }

        public int OnCloseCallCount { get; private set; }

        public override void OnClose()
        {
            this.OnCloseCallCount++;
        }

        public override void Draw()
        {
        }
    }
}
