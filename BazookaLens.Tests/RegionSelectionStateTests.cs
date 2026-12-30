using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.UI;
using BazookaLens.Windows;
using Dalamud.Bindings.ImGui;

namespace BazookaLens.Tests;

public sealed class RegionSelectionStateTests
{
    [Fact]
    public void DefaultRegionUsesCenteredViewportFraction()
    {
        var region = RegionSelectionDefaults.CreateCenteredRegion(2560, 1440, 0.75);

        Assert.Equal(320, region.X);
        Assert.Equal(180, region.Y);
        Assert.Equal(1920, region.Width);
        Assert.Equal(1080, region.Height);
    }

    [Fact]
    public void ExistingRegionForEditingIsClampedInsteadOfReset()
    {
        var region = RegionSelectionDefaults.CreateCenteredOrClampExisting(
            new CaptureRegion(2400, 1300, 400, 300),
            2560,
            1440);

        Assert.Equal(new CaptureRegion(2160, 1140, 400, 300), region);
    }

    [Fact]
    public void MissingRegionForEditingUsesCenteredDefault()
    {
        var region = RegionSelectionDefaults.CreateCenteredOrClampExisting(null, 2560, 1440);

        Assert.Equal(new CaptureRegion(320, 180, 1920, 1080), region);
    }

    [Fact]
    public void OverlayInputResolvesCornersEdgesAndCenterMoveHandleWhileLeavingInteriorClickThrough()
    {
        var region = new UiScreenRect(100, 100, 400, 300);

        Assert.Equal(RegionDragHandle.TopLeft, RegionOverlayInput.ResolveHandle(new Vector2(100, 100), region));
        Assert.Equal(RegionDragHandle.TopRight, RegionOverlayInput.ResolveHandle(new Vector2(500, 100), region));
        Assert.Equal(RegionDragHandle.BottomLeft, RegionOverlayInput.ResolveHandle(new Vector2(100, 400), region));
        Assert.Equal(RegionDragHandle.BottomRight, RegionOverlayInput.ResolveHandle(new Vector2(500, 400), region));
        Assert.Equal(RegionDragHandle.Move, RegionOverlayInput.ResolveHandle(new Vector2(300, 250), region));

        // Open interior away from center grip and exterior both return null for click-through camera control.
        Assert.Null(RegionOverlayInput.ResolveHandle(new Vector2(200, 200), region));
        Assert.Null(RegionOverlayInput.ResolveHandle(new Vector2(420, 300), region));
        Assert.Null(RegionOverlayInput.ResolveHandle(new Vector2(50, 50), region));
    }

    [Fact]
    public void OverlayInputKeepsAnchorHitZoneInsideCornerBracketBounds()
    {
        var region = new UiScreenRect(100, 100, 400, 300);

        Assert.Equal(RegionDragHandle.TopLeft, RegionOverlayInput.ResolveHandle(new Vector2(123, 123), region));
        Assert.Null(RegionOverlayInput.ResolveHandle(new Vector2(125, 125), region));
    }

    [Fact]
    public void OverlayAnchorBracketSegmentsStayInsideAnchorZone()
    {
        var zone = new UiScreenRect(100, 100, 24, 24);

        foreach (var handle in new[]
                 {
                     RegionDragHandle.TopLeft,
                     RegionDragHandle.TopRight,
                     RegionDragHandle.BottomLeft,
                     RegionDragHandle.BottomRight,
                 })
        {
            var segments = RegionOverlayInput.CreateAnchorBracketSegments(zone, handle, 3f);

            Assert.All(segments, segment =>
            {
                Assert.True(segment.X >= zone.X);
                Assert.True(segment.Y >= zone.Y);
                Assert.True(segment.Right <= zone.Right);
                Assert.True(segment.Bottom <= zone.Bottom);
            });
        }
    }

    [Fact]
    public void MoveClampsRegionInsideViewport()
    {
        var state = new RegionSelectionState(90, 80, 40, 30);

        var moved = state.ApplyDrag(RegionDragHandle.Move, 100, 100, 160, 120);

        Assert.Equal(new RegionSelectionState(120, 90, 40, 30), moved);
    }

    [Fact]
    public void NudgeMovesByExactPixelsAndClampsInsideViewport()
    {
        var state = new RegionSelectionState(100, 100, 200, 150);

        Assert.Equal(new RegionSelectionState(101, 100, 200, 150), state.Nudge(1, 0, 1920, 1080));
        Assert.Equal(new RegionSelectionState(90, 110, 200, 150), state.Nudge(-10, 10, 1920, 1080));
        Assert.Equal(new RegionSelectionState(0, 0, 200, 150), state.Nudge(-500, -500, 1920, 1080));
        Assert.Equal(new RegionSelectionState(1720, 930, 200, 150), state.Nudge(5000, 5000, 1920, 1080));
    }

    [Theory]
    [InlineData((int)RegionDragHandle.TopLeft, 30, 20, 30, 30)]
    [InlineData((int)RegionDragHandle.TopRight, 20, 20, 50, 30)]
    [InlineData((int)RegionDragHandle.BottomLeft, 30, 10, 30, 50)]
    [InlineData((int)RegionDragHandle.BottomRight, 20, 10, 50, 50)]
    public void ResizePreservesOppositeCorner(int handle, int expectedX, int expectedY, int expectedWidth, int expectedHeight)
    {
        var state = new RegionSelectionState(20, 10, 40, 40);

        var resized = state.ApplyDrag((RegionDragHandle)handle, 10, 10, 100, 100);

        Assert.Equal(new RegionSelectionState(expectedX, expectedY, expectedWidth, expectedHeight), resized);
    }

    [Fact]
    public void ResizeClampsToMinimumRegionSize()
    {
        var state = new RegionSelectionState(20, 20, 40, 40);

        var resized = state.ApplyDrag(RegionDragHandle.BottomRight, -100, -100, 100, 100);

        Assert.Equal(new RegionSelectionState(20, 20, 16, 16), resized);
    }

    [Fact]
    public void ResizeClampsInsideViewport()
    {
        var state = new RegionSelectionState(20, 20, 40, 40);

        var resized = state.ApplyDrag(RegionDragHandle.TopLeft, -100, -100, 100, 100);

        Assert.Equal(new RegionSelectionState(0, 0, 60, 60), resized);
    }

    [Fact]
    public void ViewportSmallerThanMinimumUsesLargestAvailableRegion()
    {
        var state = new RegionSelectionState(0, 0, 10, 10);

        var resized = state.ApplyDrag(RegionDragHandle.BottomRight, 10, 10, 12, 8);

        Assert.Equal(new RegionSelectionState(0, 0, 12, 8), resized);
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(100, 0)]
    [InlineData(-1, 100)]
    [InlineData(100, -1)]
    public void DragRejectsInvalidViewportInputs(int viewportWidth, int viewportHeight)
    {
        var state = new RegionSelectionState(0, 0, 16, 16);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            state.ApplyDrag(RegionDragHandle.Move, 0, 0, viewportWidth, viewportHeight));
    }

    [Theory]
    [InlineData((int)RegionDragHandle.Top, 10, 15, 20, 25, 40, 25)]
    [InlineData((int)RegionDragHandle.Bottom, 10, 15, 20, 10, 40, 55)]
    [InlineData((int)RegionDragHandle.Left, 12, 15, 32, 10, 28, 40)]
    [InlineData((int)RegionDragHandle.Right, 12, 15, 20, 10, 52, 40)]
    public void EdgeResizeAdjustsSingleAxisAndPreservesOppositeEdge(
        int handle,
        int deltaX,
        int deltaY,
        int expectedX,
        int expectedY,
        int expectedWidth,
        int expectedHeight)
    {
        var state = new RegionSelectionState(20, 10, 40, 40);

        var resized = state.ApplyDrag((RegionDragHandle)handle, deltaX, deltaY, 100, 100);

        Assert.Equal(new RegionSelectionState(expectedX, expectedY, expectedWidth, expectedHeight), resized);
    }

    [Fact]
    public void EdgeResizeClampsToMinimumAndViewportBounds()
    {
        var state = new RegionSelectionState(20, 20, 40, 40);

        Assert.Equal(new RegionSelectionState(20, 44, 40, 16), state.ApplyDrag(RegionDragHandle.Top, 0, 100, 100, 100));
        Assert.Equal(new RegionSelectionState(20, 0, 40, 60), state.ApplyDrag(RegionDragHandle.Top, 0, -100, 100, 100));
        Assert.Equal(new RegionSelectionState(20, 20, 40, 80), state.ApplyDrag(RegionDragHandle.Bottom, 0, 100, 100, 100));
        Assert.Equal(new RegionSelectionState(0, 20, 60, 40), state.ApplyDrag(RegionDragHandle.Left, -100, 0, 100, 100));
        Assert.Equal(new RegionSelectionState(20, 20, 16, 40), state.ApplyDrag(RegionDragHandle.Right, -100, 0, 100, 100));
    }

    [Fact]
    public void LockedAspectEdgeResizeAnchorsOppositeEdgeAndExpandsSymmetricallyAroundCenter()
    {
        var state = new RegionSelectionState(400, 300, 200, 200);

        // Top edge dragged up by 100 -> Bottom stays at 500, height=300, width=300 centered at x=500 -> x=350.
        var topResized = state.ApplyDrag(RegionDragHandle.Top, 0, -100, 1000, 1000, 1.0);
        Assert.Equal(new RegionSelectionState(350, 200, 300, 300), topResized);

        // Bottom edge dragged down by 100 -> Top stays at 300, height=300, width=300 centered at x=500 -> x=350.
        var bottomResized = state.ApplyDrag(RegionDragHandle.Bottom, 0, 100, 1000, 1000, 1.0);
        Assert.Equal(new RegionSelectionState(350, 300, 300, 300), bottomResized);

        // Left edge dragged left by 100 -> Right stays at 600, width=300, height=300 centered at y=400 -> y=250.
        var leftResized = state.ApplyDrag(RegionDragHandle.Left, -100, 0, 1000, 1000, 1.0);
        Assert.Equal(new RegionSelectionState(300, 250, 300, 300), leftResized);

        // Right edge dragged right by 100 -> Left stays at 400, width=300, height=300 centered at y=400 -> y=250.
        var rightResized = state.ApplyDrag(RegionDragHandle.Right, 100, 0, 1000, 1000, 1.0);
        Assert.Equal(new RegionSelectionState(400, 250, 300, 300), rightResized);
    }

    [Fact]
    public void LockedAspectEdgeResizeClampsWithinViewportWithoutBreakingRatio()
    {
        // 2:1 ratio on 1000x1000 viewport; dragging Bottom way down hits width=1000 cap so height stops at 500.
        var wide = new RegionSelectionState(100, 100, 800, 400);
        var clampedWide = wide.ApplyDrag(RegionDragHandle.Bottom, 0, 500, 1000, 1000, 2.0);
        Assert.Equal(new RegionSelectionState(0, 100, 1000, 500), clampedWide);

        // 1:2 portrait ratio on 1000x1000 viewport; dragging Right way out hits height=1000 cap so width stops at 500.
        var tall = new RegionSelectionState(100, 100, 400, 800);
        var clampedTall = tall.ApplyDrag(RegionDragHandle.Right, 500, 0, 1000, 1000, 0.5);
        Assert.Equal(new RegionSelectionState(100, 0, 500, 1000), clampedTall);

        // Minimum clamp on 16:9 Right edge does not squish below ratio-preserving min width (~28x16).
        var minClamped = new RegionSelectionState(100, 100, 160, 90)
            .ApplyDrag(RegionDragHandle.Right, -500, 0, 1000, 1000, 16.0 / 9.0);
        Assert.Equal(28, minClamped.Width);
        Assert.Equal(16, minClamped.Height);
    }

    [Fact]
    public void RegionSnapperSnapsMoveToViewportEdgesAndCenterlinesWithinThreshold()
    {
        // Near top-left corner within 8px.
        var nearOrigin = RegionSnapper.ApplySnap(
            new RegionSelectionState(6, 7, 400, 300),
            RegionDragHandle.Move,
            1920,
            1080);
        Assert.Equal(new RegionSelectionState(0, 0, 400, 300), nearOrigin.State);
        Assert.Equal(0, nearOrigin.SnapGuideX);
        Assert.Equal(0, nearOrigin.SnapGuideY);

        // Near bottom-right corner within 8px.
        var nearBottomRight = RegionSnapper.ApplySnap(
            new RegionSelectionState(1514, 775, 400, 300),
            RegionDragHandle.Move,
            1920,
            1080);
        Assert.Equal(new RegionSelectionState(1520, 780, 400, 300), nearBottomRight.State);
        Assert.Equal(1920, nearBottomRight.SnapGuideX);
        Assert.Equal(1080, nearBottomRight.SnapGuideY);

        // Near viewport centerlines (centered position for 400x300 on 1920x1080 is x=760, y=390).
        var nearCenter = RegionSnapper.ApplySnap(
            new RegionSelectionState(766, 384, 400, 300),
            RegionDragHandle.Move,
            1920,
            1080);
        Assert.Equal(new RegionSelectionState(760, 390, 400, 300), nearCenter.State);
        Assert.Equal(960, nearCenter.SnapGuideX);
        Assert.Equal(540, nearCenter.SnapGuideY);

        // Outside 8px threshold -> no snap.
        var outside = RegionSnapper.ApplySnap(
            new RegionSelectionState(9, 9, 400, 300),
            RegionDragHandle.Move,
            1920,
            1080);
        Assert.Equal(new RegionSelectionState(9, 9, 400, 300), outside.State);
        Assert.Null(outside.SnapGuideX);
        Assert.Null(outside.SnapGuideY);
    }

    [Fact]
    public void RegionSnapperSnapsUnlockedAndLockedResizeEdgesAndCorners()
    {
        // Unlocked Right edge snaps to viewport centerline (960).
        var rightUnlocked = RegionSnapper.ApplySnap(
            new RegionSelectionState(200, 100, 755, 400),
            RegionDragHandle.Right,
            1920,
            1080);
        Assert.Equal(new RegionSelectionState(200, 100, 760, 400), rightUnlocked.State);
        Assert.Equal(960, rightUnlocked.SnapGuideX);
        Assert.Null(rightUnlocked.SnapGuideY);

        // Locked 1:1 Bottom edge snaps to viewport bottom (1080) while preserving 1:1 ratio.
        var bottomLocked = RegionSnapper.ApplySnap(
            new RegionSelectionState(500, 500, 574, 574),
            RegionDragHandle.Bottom,
            1920,
            1080,
            lockedAspectRatio: 1.0);
        Assert.Equal(1080, bottomLocked.State.Y + bottomLocked.State.Height);
        Assert.Equal(580, bottomLocked.State.Height);
        Assert.Equal(580, bottomLocked.State.Width);
        Assert.Equal(1080, bottomLocked.SnapGuideY);

        // Locked 16:9 BottomRight corner snaps Right edge to centerline (960) while keeping anchor (100, 100) and ratio.
        var cornerLocked = RegionSnapper.ApplySnap(
            new RegionSelectionState(100, 100, 855, 481),
            RegionDragHandle.BottomRight,
            1920,
            1080,
            lockedAspectRatio: 16.0 / 9.0);
        Assert.Equal(100, cornerLocked.State.X);
        Assert.Equal(100, cornerLocked.State.Y);
        Assert.Equal(860, cornerLocked.State.Width);
        Assert.Equal(484, cornerLocked.State.Height);
        Assert.Equal(960, cornerLocked.SnapGuideX);
    }

    [Fact]
    public void RegionUndoStackMaintainsLifoOrderAndCapsAtThirtyTwoEntries()
    {
        var stack = new RegionUndoStack();
        Assert.False(stack.CanUndo);
        Assert.Equal(0, stack.Count);
        Assert.False(stack.TryPop(out _));

        for (var i = 1; i <= 40; i++)
            stack.Push(new CaptureRegion(i, i, 100, 100));

        Assert.True(stack.CanUndo);
        Assert.Equal(RegionUndoStack.DefaultCapacity, stack.Count);

        for (var expected = 40; expected >= 9; expected--)
        {
            Assert.True(stack.TryPop(out var popped));
            Assert.Equal(new CaptureRegion(expected, expected, 100, 100), popped);
        }

        Assert.False(stack.CanUndo);
        Assert.False(stack.TryPop(out _));
    }

    [Fact]
    public void OverlayInputResolvesEdgeHandlesAndGivesCornersPriority()
    {
        Assert.True(RegionOverlayInput.DefaultEdgeThickness <= 10f);

        var region = new UiScreenRect(100, 100, 400, 300);

        Assert.Equal(RegionDragHandle.Top, RegionOverlayInput.ResolveHandle(new Vector2(300, 104), region));
        Assert.Equal(RegionDragHandle.Bottom, RegionOverlayInput.ResolveHandle(new Vector2(300, 396), region));
        Assert.Equal(RegionDragHandle.Left, RegionOverlayInput.ResolveHandle(new Vector2(104, 250), region));
        Assert.Equal(RegionDragHandle.Right, RegionOverlayInput.ResolveHandle(new Vector2(496, 250), region));

        // Corner zones take priority over edge zones right at the corner boundary.
        Assert.Equal(RegionDragHandle.TopLeft, RegionOverlayInput.ResolveHandle(new Vector2(124, 104), region));
        Assert.Equal(RegionDragHandle.TopRight, RegionOverlayInput.ResolveHandle(new Vector2(476, 104), region));
        Assert.Equal(RegionDragHandle.BottomLeft, RegionOverlayInput.ResolveHandle(new Vector2(104, 376), region));
        Assert.Equal(RegionDragHandle.BottomRight, RegionOverlayInput.ResolveHandle(new Vector2(496, 376), region));

        // Too-small regions skip invalid edge zones cleanly.
        Assert.Empty(RegionOverlayInput.CreateEdgeZones(new UiScreenRect(0, 0, 40, 40)));
    }

    [Theory]
    [InlineData((int)RegionDragHandle.TopLeft, 80, 60, 140, 130, 80, 60)]
    [InlineData((int)RegionDragHandle.TopRight, 100, 60, 100, 130, 80, 60)]
    [InlineData((int)RegionDragHandle.BottomLeft, 80, 100, 140, 100, 80, 60)]
    [InlineData((int)RegionDragHandle.BottomRight, 100, 100, 100, 100, 80, 60)]
    public void LockedAspectCornerResizeAnchorsOppositeCornerAndPreservesRatio(
        int handle,
        int width,
        int height,
        int expectedX,
        int expectedY,
        int expectedWidth,
        int expectedHeight)
    {
        var state = new RegionSelectionState(100, 100, width, height);
        var ratio = 16.0 / 9.0;

        var resized = state.ApplyDrag((RegionDragHandle)handle, 0, 0, 500, 500, ratio);
        Assert.InRange(resized.Width / (double)resized.Height, ratio - 0.05, ratio + 0.05);

        // Start from an exact 4:3 region and drag diagonally along 4:3.
        var fourByThree = new RegionSelectionState(100, 100, 120, 90);
        var dx = handle is (int)RegionDragHandle.TopLeft or (int)RegionDragHandle.BottomLeft ? 40 : -40;
        var dy = handle is (int)RegionDragHandle.TopLeft or (int)RegionDragHandle.TopRight ? 30 : -30;
        var scaled = fourByThree.ApplyDrag((RegionDragHandle)handle, dx, dy, 500, 500, 4.0 / 3.0);

        Assert.Equal(new RegionSelectionState(expectedX, expectedY, expectedWidth, expectedHeight), scaled);
    }

    [Fact]
    public void LockedAspectCornerResizeClampsBothAxesAtViewportBoundaryWithoutSquishing()
    {
        var state = new RegionSelectionState(200, 50, 200, 200);

        var resized = state.ApplyDrag(RegionDragHandle.TopLeft, -200, -200, 1000, 1000, 1.0);

        Assert.Equal(new RegionSelectionState(150, 0, 250, 250), resized);
    }

    [Fact]
    public void LockedAspectCornerResizeClampsAtMinimumWithoutSquishing()
    {
        var state = new RegionSelectionState(100, 100, 90, 160);

        var resized = state.ApplyDrag(RegionDragHandle.BottomRight, -500, -500, 1000, 1000, 9.0 / 16.0);

        Assert.Equal(16, resized.Width);
        Assert.Equal(28, resized.Height);
    }

    [Fact]
    public void CenterInViewportKeepsSizeAndCentersWithinBounds()
    {
        var state = new RegionSelectionState(20, 30, 800, 400);
        Assert.Equal(new RegionSelectionState(560, 340, 800, 400), state.CenterInViewport(1920, 1080));

        var oversized = new RegionSelectionState(50, 50, 3000, 2000);
        Assert.Equal(new RegionSelectionState(0, 0, 1920, 1080), oversized.CenterInViewport(1920, 1080));
    }

    [Fact]
    public void AspectPresetAppliesExpectedGeometryAndFormatting()
    {
        Assert.Equal(
            new CaptureRegion(320, 180, 1920, 1080),
            RegionAspectPreset.ApplyPreset(null, null, 2560, 1440));

        var existing = new CaptureRegion(2400, 1300, 400, 300);
        Assert.Equal(
            new CaptureRegion(2160, 1140, 400, 300),
            RegionAspectPreset.ApplyPreset(existing, null, 2560, 1440));

        var squareFromNull = RegionAspectPreset.ApplyPreset(null, 1.0, 2560, 1440);
        Assert.Equal(new CaptureRegion(560, 0, 1440, 1440), squareFromNull);

        var portraitFromExisting = RegionAspectPreset.ApplyPreset(new CaptureRegion(640, 360, 1280, 720), 4.0 / 5.0, 2560, 1440);
        Assert.InRange(portraitFromExisting.Width / (double)portraitFromExisting.Height, 0.79, 0.81);
        Assert.InRange(portraitFromExisting.Width * portraitFromExisting.Height, 850_000, 990_000);
        Assert.True(portraitFromExisting.X >= 0 && portraitFromExisting.X + portraitFromExisting.Width <= 2560);
        Assert.True(portraitFromExisting.Y >= 0 && portraitFromExisting.Y + portraitFromExisting.Height <= 1440);

        Assert.Equal("16:9", RegionAspectPreset.FormatAspectRatio(1920, 1080));
        Assert.Equal("9:16", RegionAspectPreset.FormatAspectRatio(810, 1440));
        Assert.Equal("4:5", RegionAspectPreset.FormatAspectRatio(800, 1000));
        Assert.Equal("1:1", RegionAspectPreset.FormatAspectRatio(1440, 1440));
        Assert.Equal("3:2", RegionAspectPreset.FormatAspectRatio(1500, 1000));
        Assert.Equal("4:3", RegionAspectPreset.FormatAspectRatio(1600, 1200));
        Assert.Equal("21:9", RegionAspectPreset.FormatAspectRatio(2520, 1080));
        Assert.Equal("9:21", RegionAspectPreset.FormatAspectRatio(1080, 2520));
        Assert.Equal("16:10", RegionAspectPreset.FormatAspectRatio(1920, 1200));
        Assert.Equal("10:16", RegionAspectPreset.FormatAspectRatio(1200, 1920));
        Assert.Equal("2:1", RegionAspectPreset.FormatAspectRatio(1000, 500));
        Assert.Equal("1:2", RegionAspectPreset.FormatAspectRatio(500, 1000));
        Assert.Equal("1.37:1", RegionAspectPreset.FormatAspectRatio(1370, 1000));
        Assert.Equal("2.74:1", RegionAspectPreset.FormatAspectRatio(1370, 500));
    }

    [Fact]
    public void AspectPresetDropdownOptionsAndFlipOrientationWorkForAllRatios()
    {
        Assert.Equal("Free", RegionAspectPreset.DropdownOptions[0].Label);
        Assert.Null(RegionAspectPreset.DropdownOptions[0].Ratio);
        Assert.Contains(RegionAspectPreset.DropdownOptions, option => option.Label == "4:5");
        Assert.Contains(RegionAspectPreset.DropdownOptions, option => option.Label == "16:9");
        Assert.Contains(RegionAspectPreset.DropdownOptions, option => option.Label == "9:16");

        var portrait = new CaptureRegion(600, 100, 800, 1000);
        Assert.Equal("Free", RegionAspectPreset.FormatDropdownPreview(portrait, aspectLock: false));
        Assert.Equal("4:5", RegionAspectPreset.FormatDropdownPreview(portrait, aspectLock: true));

        var flipped = RegionAspectPreset.FlipOrientation(portrait, 2560, 1440);
        Assert.Equal("5:4", RegionAspectPreset.FormatAspectRatio(flipped.Width, flipped.Height));

        var freeOption = RegionAspectPreset.DropdownOptions[0];
        var fourFiveOption = RegionAspectPreset.DropdownOptions.Single(o => o.Label == "4:5");
        Assert.True(RegionAspectPreset.IsDropdownOptionSelected(freeOption, portrait, aspectLock: false));
        Assert.False(RegionAspectPreset.IsDropdownOptionSelected(fourFiveOption, portrait, aspectLock: false));
        Assert.True(RegionAspectPreset.IsDropdownOptionSelected(fourFiveOption, portrait, aspectLock: true));
    }

    [Fact]
    public void ComputeLabelPositionPrefersAboveThenBelowThenInside()
    {
        var viewport = new UiScreenRect(0, 0, 1920, 1080);
        var labelSize = new Vector2(260, 28);

        var above = RegionOverlayInput.ComputeLabelPosition(new UiScreenRect(300, 120, 500, 400), viewport, labelSize);
        Assert.Equal(new Vector2(300, 84), above);

        var below = RegionOverlayInput.ComputeLabelPosition(new UiScreenRect(300, 20, 500, 400), viewport, labelSize);
        Assert.Equal(new Vector2(300, 428), below);

        var inside = RegionOverlayInput.ComputeLabelPosition(new UiScreenRect(0, 0, 1920, 1080), viewport, labelSize);
        Assert.Equal(new Vector2(8, 32), inside);
    }

    [Fact]
    public void FramingPreviewOverlayIsClickThroughAndYieldsWhileEditingOrSuppressed()
    {
        var configuration = new Configuration();
        var suppression = new OwnUiSuppressionController();
        var regionOverlay = new RegionOverlayWindow(configuration, suppression);
        var preview = new FramingPreviewOverlayWindow(configuration, suppression, regionOverlay);

        Assert.True(preview.ForceMainWindow);
        Assert.True(preview.AllowClickthrough);
        Assert.True(preview.IsClickthrough);
        Assert.NotEqual(ImGuiWindowFlags.None, preview.Flags & ImGuiWindowFlags.NoInputs);
        Assert.True(preview.DrawConditions());

        regionOverlay.IsOpen = true;
        Assert.False(preview.DrawConditions());
        regionOverlay.IsOpen = false;
        Assert.True(preview.DrawConditions());

        using (suppression.Suppress())
        {
            Assert.False(preview.DrawConditions());
        }

        Assert.True(preview.DrawConditions());
    }

    [Fact]
    public void AspectPresetGetDisplayStateAndApplyOrFlipToggleOrientation()
    {
        Assert.Equal(8, RegionAspectPreset.RatioPresets.Count);
        Assert.Equal(9, RegionAspectPreset.Presets.Count);

        var sixteenByNine = RegionAspectPreset.Presets.Single(preset => preset.Label == "16:9");
        Assert.True(sixteenByNine.CanFlip);

        var inactive = sixteenByNine.GetDisplayState(new CaptureRegion(0, 0, 1000, 1000));
        Assert.False(inactive.IsActive);
        Assert.False(inactive.IsFlipped);
        Assert.Equal("16:9", inactive.DisplayLabel);

        var landscape = RegionAspectPreset.ApplyOrFlip(new CaptureRegion(640, 360, 1000, 1000), sixteenByNine, 2560, 1440);
        Assert.Equal("16:9", RegionAspectPreset.FormatAspectRatio(landscape.Width, landscape.Height));

        var activeLandscape = sixteenByNine.GetDisplayState(landscape);
        Assert.True(activeLandscape.IsActive);
        Assert.False(activeLandscape.IsFlipped);
        Assert.Equal("16:9", activeLandscape.DisplayLabel);
        Assert.Equal("9:16", activeLandscape.NextLabel);

        var portrait = RegionAspectPreset.ApplyOrFlip(landscape, sixteenByNine, 2560, 1440);
        Assert.Equal("9:16", RegionAspectPreset.FormatAspectRatio(portrait.Width, portrait.Height));

        var activePortrait = sixteenByNine.GetDisplayState(portrait);
        Assert.True(activePortrait.IsActive);
        Assert.True(activePortrait.IsFlipped);
        Assert.Equal("9:16", activePortrait.DisplayLabel);
        Assert.Equal("16:9", activePortrait.NextLabel);

        var flippedBack = RegionAspectPreset.ApplyOrFlip(portrait, sixteenByNine, 2560, 1440);
        Assert.Equal("16:9", RegionAspectPreset.FormatAspectRatio(flippedBack.Width, flippedBack.Height));
    }

    [Theory]
    [InlineData("5:4", "4:5")]
    [InlineData("4:3", "3:4")]
    [InlineData("3:2", "2:3")]
    [InlineData("16:10", "10:16")]
    [InlineData("16:9", "9:16")]
    [InlineData("2:1", "1:2")]
    [InlineData("21:9", "9:21")]
    public void AllFlippablePresetsToggleBetweenLandscapeAndPortrait(string landscapeLabel, string portraitLabel)
    {
        var preset = RegionAspectPreset.RatioPresets.Single(item => item.Label == landscapeLabel);
        var landscape = RegionAspectPreset.ApplyOrFlip(null, preset, 2560, 1440);
        Assert.Equal(landscapeLabel, RegionAspectPreset.FormatAspectRatio(landscape.Width, landscape.Height));

        var portrait = RegionAspectPreset.ApplyOrFlip(landscape, preset, 2560, 1440);
        Assert.Equal(portraitLabel, RegionAspectPreset.FormatAspectRatio(portrait.Width, portrait.Height));

        var backToLandscape = RegionAspectPreset.ApplyOrFlip(portrait, preset, 2560, 1440);
        Assert.Equal(landscapeLabel, RegionAspectPreset.FormatAspectRatio(backToLandscape.Width, backToLandscape.Height));
    }

    [Fact]
    public void SymmetricOneToOnePresetRemainsOneToOneOnRepeatClick()
    {
        var squarePreset = RegionAspectPreset.RatioPresets.Single(item => item.Label == "1:1");
        Assert.False(squarePreset.CanFlip);

        var first = RegionAspectPreset.ApplyOrFlip(null, squarePreset, 2560, 1440);
        var state = squarePreset.GetDisplayState(first);
        Assert.True(state.IsActive);
        Assert.False(state.IsFlipped);
        Assert.Equal("1:1", state.DisplayLabel);

        var second = RegionAspectPreset.ApplyOrFlip(first, squarePreset, 2560, 1440);
        Assert.Equal("1:1", RegionAspectPreset.FormatAspectRatio(second.Width, second.Height));
    }
}
