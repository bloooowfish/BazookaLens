using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.UI;
using BazookaLens.Windows;

namespace BazookaLens.Tests;

public sealed class RegionOverlayInputTests
{
    [Fact]
    public void CreateCenterMoveZoneCentersOnRegionAndClampsOnSmallRegions()
    {
        var normal = new UiScreenRect(100, 200, 400, 300);
        var centerZone = RegionOverlayInput.CreateCenterMoveZone(normal);

        Assert.Equal(RegionOverlayInput.DefaultCenterHandleSize, centerZone.Width);
        Assert.Equal(RegionOverlayInput.DefaultCenterHandleSize, centerZone.Height);
        Assert.Equal(300f, centerZone.X + (centerZone.Width * 0.5f));
        Assert.Equal(350f, centerZone.Y + (centerZone.Height * 0.5f));

        // On a 70x70 region with 24px corners, clearance between corners is 22px so center zone clamps to 22x22 without colliding.
        var compact = new UiScreenRect(10, 20, 70, 70);
        var compactCenter = RegionOverlayInput.CreateCenterMoveZone(compact, handleSize: 36f, anchorSize: 24f, edgeThickness: 8f);
        Assert.Equal(22f, compactCenter.Width);
        Assert.Equal(22f, compactCenter.Height);
        Assert.True(compactCenter.X >= compact.X + 24f);
        Assert.True(compactCenter.Right <= compact.Right - 24f);

        // Even on an ultra-tiny 20x20 region, center zone stays positive and inside the region.
        var tiny = new UiScreenRect(50, 50, 20, 20);
        var tinyCenter = RegionOverlayInput.CreateCenterMoveZone(tiny);
        Assert.True(tinyCenter.Width >= 1f && tinyCenter.Height >= 1f);
        Assert.True(tinyCenter.X >= tiny.X && tinyCenter.Right <= tiny.Right);
        Assert.True(tinyCenter.Y >= tiny.Y && tinyCenter.Bottom <= tiny.Bottom);
    }

    [Fact]
    public void ResolveHandleChecksCornersEdgesThenCenterAndLeavesInteriorAndExteriorNull()
    {
        var region = new UiScreenRect(200, 100, 600, 400);

        // (1) Corners
        Assert.Equal(RegionDragHandle.TopLeft, RegionOverlayInput.ResolveHandle(new Vector2(210, 110), region));
        Assert.Equal(RegionDragHandle.TopRight, RegionOverlayInput.ResolveHandle(new Vector2(790, 110), region));
        Assert.Equal(RegionDragHandle.BottomLeft, RegionOverlayInput.ResolveHandle(new Vector2(210, 490), region));
        Assert.Equal(RegionDragHandle.BottomRight, RegionOverlayInput.ResolveHandle(new Vector2(790, 490), region));

        // (2) Edges
        Assert.Equal(RegionDragHandle.Top, RegionOverlayInput.ResolveHandle(new Vector2(500, 104), region));
        Assert.Equal(RegionDragHandle.Bottom, RegionOverlayInput.ResolveHandle(new Vector2(500, 496), region));
        Assert.Equal(RegionDragHandle.Left, RegionOverlayInput.ResolveHandle(new Vector2(204, 300), region));
        Assert.Equal(RegionDragHandle.Right, RegionOverlayInput.ResolveHandle(new Vector2(796, 300), region));

        // (3) Center move handle (+) around (500, 300) +/- 18px
        Assert.Equal(RegionDragHandle.Move, RegionOverlayInput.ResolveHandle(new Vector2(500, 300), region));
        Assert.Equal(RegionDragHandle.Move, RegionOverlayInput.ResolveHandle(new Vector2(517, 317), region));

        // (4) Interior outside center grip -> null (passes right-click drag to GPose camera!)
        Assert.Null(RegionOverlayInput.ResolveHandle(new Vector2(500, 260), region));
        Assert.Null(RegionOverlayInput.ResolveHandle(new Vector2(320, 220), region));
        Assert.Null(RegionOverlayInput.ResolveHandle(new Vector2(680, 380), region));

        // (5) Exterior -> null
        Assert.Null(RegionOverlayInput.ResolveHandle(new Vector2(50, 50), region));
        Assert.Null(RegionOverlayInput.ResolveHandle(new Vector2(950, 300), region));
    }

    [Fact]
    public void ShouldCaptureMouseOnlyWhenInteractingWithHandlesToolbarPopupOrActiveDrag()
    {
        var toolbar = new UiScreenRect(1400, 100, 236, 160);
        var insideToolbar = new Vector2(1450, 150);
        var openSpace = new Vector2(500, 500);

        Assert.False(RegionOverlayInput.ShouldCaptureMouse(
            hasActiveHandle: false,
            isPopupOpen: false,
            isToolbarVisible: true,
            toolbarRect: toolbar,
            hoveredHandle: null,
            mousePos: openSpace));

        Assert.True(RegionOverlayInput.ShouldCaptureMouse(
            hasActiveHandle: false,
            isPopupOpen: false,
            isToolbarVisible: true,
            toolbarRect: toolbar,
            hoveredHandle: null,
            mousePos: insideToolbar));

        // Hidden toolbar never captures mouse.
        Assert.False(RegionOverlayInput.ShouldCaptureMouse(
            hasActiveHandle: false,
            isPopupOpen: false,
            isToolbarVisible: false,
            toolbarRect: toolbar,
            hoveredHandle: null,
            mousePos: insideToolbar));

        Assert.True(RegionOverlayInput.ShouldCaptureMouse(
            hasActiveHandle: false,
            isPopupOpen: false,
            isToolbarVisible: true,
            toolbarRect: toolbar,
            hoveredHandle: RegionDragHandle.Move,
            mousePos: openSpace));

        Assert.True(RegionOverlayInput.ShouldCaptureMouse(
            hasActiveHandle: true,
            isPopupOpen: false,
            isToolbarVisible: false,
            toolbarRect: toolbar,
            hoveredHandle: null,
            mousePos: openSpace));

        Assert.True(RegionOverlayInput.ShouldCaptureMouse(
            hasActiveHandle: false,
            isPopupOpen: true,
            isToolbarVisible: true,
            toolbarRect: toolbar,
            hoveredHandle: null,
            mousePos: openSpace));
    }

    [Fact]
    public void ComputeToolbarPlacementPrefersRightThenLeftForVerticalPortraits()
    {
        var viewport = new UiScreenRect(0, 0, 1920, 1080);
        var toolbarSize = new Vector2(236, 164);

        // Centered 4:5 portrait -> equal space on Left/Right -> picks Right outside frame.
        var centeredPortrait = new UiScreenRect(600, 90, 720, 900);
        var rightPlacement = RegionOverlayInput.ComputeToolbarPlacement(centeredPortrait, viewport, toolbarSize, margin: 12f);
        Assert.Equal(ToolbarPlacementSide.Right, rightPlacement.Side);
        Assert.False(rightPlacement.IsInsideFrame);
        Assert.True(rightPlacement.Rect.X >= centeredPortrait.Right + 12f);
        Assert.True(rightPlacement.Rect.Right <= viewport.Right);

        // Portrait pushed to right edge -> picks Left outside frame.
        var rightEdgePortrait = new UiScreenRect(1180, 90, 720, 900);
        var leftPlacement = RegionOverlayInput.ComputeToolbarPlacement(rightEdgePortrait, viewport, toolbarSize, margin: 12f);
        Assert.Equal(ToolbarPlacementSide.Left, leftPlacement.Side);
        Assert.False(leftPlacement.IsInsideFrame);
        Assert.True(leftPlacement.Rect.Right <= rightEdgePortrait.X - 12f);
        Assert.True(leftPlacement.Rect.X >= viewport.X);

        // Vertical portrait where bottomSpace (450) > rightSpace (300), but Right still fits:
        // must still prefer Right/Left so vertical framing remains clear.
        var squareViewport = new UiScreenRect(0, 0, 1200, 1200);
        var upperPortrait = new UiScreenRect(400, 125, 500, 625);
        var sidePreferred = RegionOverlayInput.ComputeToolbarPlacement(upperPortrait, squareViewport, toolbarSize, margin: 12f);
        Assert.Equal(ToolbarPlacementSide.Left, sidePreferred.Side);
        Assert.False(sidePreferred.IsInsideFrame);
    }

    [Fact]
    public void ComputeToolbarPlacementSelectsLargestOutsideSpaceForLandscapeAndFallsBackInsideWhenFull()
    {
        var viewport = new UiScreenRect(0, 0, 1920, 1080);
        var toolbarSize = new Vector2(236, 164);

        // Letterbox filling width with room below -> Bottom.
        var letterboxTop = new UiScreenRect(0, 80, 1920, 680);
        var bottomPlacement = RegionOverlayInput.ComputeToolbarPlacement(letterboxTop, viewport, toolbarSize, margin: 12f);
        Assert.Equal(ToolbarPlacementSide.Bottom, bottomPlacement.Side);
        Assert.False(bottomPlacement.IsInsideFrame);
        Assert.True(bottomPlacement.Rect.Y >= letterboxTop.Bottom + 12f);
        Assert.True(bottomPlacement.Rect.Bottom <= viewport.Bottom);

        // Letterbox pushed to bottom -> Top.
        var letterboxBottom = new UiScreenRect(0, 400, 1920, 680);
        var topPlacement = RegionOverlayInput.ComputeToolbarPlacement(letterboxBottom, viewport, toolbarSize, margin: 12f);
        Assert.Equal(ToolbarPlacementSide.Top, topPlacement.Side);
        Assert.False(topPlacement.IsInsideFrame);
        Assert.True(topPlacement.Rect.Bottom <= letterboxBottom.Y - 12f);
        Assert.True(topPlacement.Rect.Y >= viewport.Y);

        // Full-viewport crop -> falls back to InsideBottom inside viewport.
        var fullCrop = new UiScreenRect(0, 0, 1920, 1080);
        var fallback = RegionOverlayInput.ComputeToolbarPlacement(fullCrop, viewport, toolbarSize, margin: 12f);
        Assert.Equal(ToolbarPlacementSide.InsideBottom, fallback.Side);
        Assert.True(fallback.IsInsideFrame);
        Assert.True(fallback.Rect.X >= viewport.X && fallback.Rect.Right <= viewport.Right);
        Assert.True(fallback.Rect.Y >= viewport.Y && fallback.Rect.Bottom <= viewport.Bottom);
    }

    [Fact]
    public void RegionOverlayCancelRestoresInitialSnapshotAndDoesNotUseDalamudClickthroughPersistence()
    {
        var originalRegion = new CaptureRegion(160, 90, 960, 540);
        var config = new Configuration
        {
            Region = originalRegion,
            RegionEnabled = false,
        };
        var suppression = new OwnUiSuppressionController();
        var overlay = new RegionOverlayWindow(config, suppression, isExternalTextInputActive: () => false);

        Assert.False(overlay.AllowClickthrough);
        Assert.False(overlay.IsClickthrough);

        overlay.OpenEditor();
        Assert.True(overlay.IsOpen);

        // Simulate in-session edits before canceling.
        config.Region = new CaptureRegion(300, 200, 500, 500);
        config.RegionEnabled = true;

        overlay.CancelEditor();
        Assert.False(overlay.IsOpen);
        Assert.Equal(originalRegion, config.Region);
        Assert.False(config.RegionEnabled);
    }
}
