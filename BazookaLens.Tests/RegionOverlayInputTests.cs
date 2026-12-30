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
    public void ShouldCaptureMouseOnlyWhenInteractingWithUnblockedHandlesOrActiveDrag()
    {
        // Idle open space -> pass straight through to GPose camera.
        Assert.False(RegionOverlayInput.ShouldCaptureMouse(
            hasActiveHandle: false,
            hoveredHandle: null,
            isPointerBlockedByUi: false));

        // Hovering a handle when not blocked by Mini Bar -> capture mouse.
        Assert.True(RegionOverlayInput.ShouldCaptureMouse(
            hasActiveHandle: false,
            hoveredHandle: RegionDragHandle.Move,
            isPointerBlockedByUi: false));

        // Hovering a handle underneath Mini Bar / edit bar -> yield to bar.
        Assert.False(RegionOverlayInput.ShouldCaptureMouse(
            hasActiveHandle: false,
            hoveredHandle: RegionDragHandle.Move,
            isPointerBlockedByUi: true));

        // Actively dragging a handle locks mouse capture even when cursor crosses over UI.
        Assert.True(RegionOverlayInput.ShouldCaptureMouse(
            hasActiveHandle: true,
            hoveredHandle: null,
            isPointerBlockedByUi: false));
        Assert.True(RegionOverlayInput.ShouldCaptureMouse(
            hasActiveHandle: true,
            hoveredHandle: null,
            isPointerBlockedByUi: true));
    }

    [Fact]
    public void RegionOverlayEventsAndToolbarActionsManageSnapshotUndoFlipCenterAndReset()
    {
        var originalRegion = new CaptureRegion(160, 90, 960, 540);
        var config = new Configuration
        {
            Region = originalRegion,
            RegionEnabled = true,
        };
        var suppression = new OwnUiSuppressionController();
        var overlay = new RegionOverlayWindow(config, suppression, isExternalTextInputActive: () => false);
        var openedCount = 0;
        var closedCount = 0;
        overlay.EditorOpened += () => openedCount++;
        overlay.EditorClosed += () => closedCount++;

        Assert.False(overlay.CanUndo);
        overlay.OpenEditor();
        Assert.Equal(1, openedCount);
        Assert.Equal(0, closedCount);

        overlay.FlipOrientation(1920, 1080);
        Assert.True(overlay.CanUndo);
        Assert.NotEqual(originalRegion, config.Region);
        var flipped = config.Region!.Value;

        overlay.CenterInViewport(1920, 1080);
        overlay.ResetToDefault(1920, 1080);
        Assert.True(overlay.TryUndo()); // undo reset -> centered
        Assert.True(overlay.TryUndo()); // undo centered -> flipped
        Assert.Equal(flipped, config.Region);
        Assert.True(overlay.TryUndo()); // undo flip -> original
        Assert.Equal(originalRegion, config.Region);
        Assert.False(overlay.CanUndo);

        // ApplyAspectOption locks on ratio, unlocks on Free.
        overlay.ApplyAspectOption(new RegionAspectDropdownOption("1:1", 1.0), 1920, 1080);
        Assert.True(config.AspectLock);
        overlay.ApplyAspectOption(new RegionAspectDropdownOption("Free", null), 1920, 1080);
        Assert.False(config.AspectLock);

        overlay.CancelEditor();
        Assert.Equal(1, closedCount);
        Assert.Equal(originalRegion, config.Region);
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
