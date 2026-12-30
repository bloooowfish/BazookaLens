using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.UI;

namespace BazookaLens.Tests;

public sealed class MiniBarResponsiveLayoutTests
{
    [Fact]
    public void ProgressiveHidingFollowsExactReversePriorityOrder()
    {
        // Wide: everything visible.
        var wide = MiniBarResponsiveLayout.ComputeVisibility(800f, uiScale: 1f);
        Assert.True(wide.ShowScale);
        Assert.True(wide.ShowAspect);
        Assert.True(wide.ShowGuide);
        Assert.True(wide.ShowReShadeDot);

        // First hidden: ReShade dot.
        var noReShade = MiniBarResponsiveLayout.ComputeVisibility(620f, uiScale: 1f);
        Assert.True(noReShade.ShowScale);
        Assert.True(noReShade.ShowAspect);
        Assert.True(noReShade.ShowGuide);
        Assert.False(noReShade.ShowReShadeDot);

        // Second hidden: Guide.
        var noGuide = MiniBarResponsiveLayout.ComputeVisibility(520f, uiScale: 1f);
        Assert.True(noGuide.ShowScale);
        Assert.True(noGuide.ShowAspect);
        Assert.False(noGuide.ShowGuide);
        Assert.False(noGuide.ShowReShadeDot);

        // Third hidden: Aspect.
        var noAspect = MiniBarResponsiveLayout.ComputeVisibility(400f, uiScale: 1f);
        Assert.True(noAspect.ShowScale);
        Assert.False(noAspect.ShowAspect);
        Assert.False(noAspect.ShowGuide);
        Assert.False(noAspect.ShowReShadeDot);

        // Narrowest: only Shoot + output resolution + Expand/Close remain.
        var narrow = MiniBarResponsiveLayout.ComputeVisibility(280f, uiScale: 1f);
        Assert.False(narrow.ShowScale);
        Assert.False(narrow.ShowAspect);
        Assert.False(narrow.ShowGuide);
        Assert.False(narrow.ShowReShadeDot);
    }

    [Fact]
    public void ResponsiveThresholdsScaleWithGlobalScale()
    {
        // At 1.5x GlobalScale, 700px is narrower than 660 * 1.5 = 990px.
        var scaled = MiniBarResponsiveLayout.ComputeVisibility(700f, uiScale: 1.5f);
        Assert.True(scaled.ShowScale);
        Assert.True(scaled.ShowAspect);
        Assert.False(scaled.ShowGuide);
        Assert.False(scaled.ShowReShadeDot);
    }

    [Fact]
    public void ComputePositionAndDragSnappingHandleTopBottomAndFloating()
    {
        var vpPos = new Vector2(100f, 50f);
        var vpSize = new Vector2(1920f, 1080f);
        var barSize = new Vector2(500f, 40f);

        var top = MiniBarResponsiveLayout.ComputePosition(vpPos, vpSize, barSize, MiniBarDockEdge.Top, offsetX: 0f, floatingPosition: null, uiScale: 1f);
        Assert.Equal(100f + ((1920f - 500f) * 0.5f), top.X, precision: 2);
        Assert.Equal(50f + MiniBarResponsiveLayout.LogicalEdgeMargin, top.Y, precision: 2);

        var bottom = MiniBarResponsiveLayout.ComputePosition(vpPos, vpSize, barSize, MiniBarDockEdge.Bottom, offsetX: 60f, floatingPosition: null, uiScale: 1f);
        Assert.Equal(top.X + 60f, bottom.X, precision: 2);
        Assert.Equal(50f + 1080f - 40f - MiniBarResponsiveLayout.LogicalEdgeMargin, bottom.Y, precision: 2);

        var floating = MiniBarResponsiveLayout.ComputePosition(vpPos, vpSize, barSize, MiniBarDockEdge.Floating, offsetX: 0f, floatingPosition: new Vector2(400f, 300f), uiScale: 1f);
        Assert.Equal(new Vector2(400f, 300f), floating);

        // Snap back to Top when dragged near top edge.
        var snappedTop = MiniBarResponsiveLayout.ResolveDockAfterDrag(new Vector2(top.X + 45f, top.Y + 10f), barSize, vpPos, vpSize, 1f, out var offsetTop);
        Assert.Equal(MiniBarDockEdge.Top, snappedTop);
        Assert.Equal(45f, offsetTop, precision: 2);

        // Snap to Bottom when dragged near bottom edge.
        var snappedBottom = MiniBarResponsiveLayout.ResolveDockAfterDrag(new Vector2(top.X - 30f, bottom.Y - 12f), barSize, vpPos, vpSize, 1f, out var offsetBottom);
        Assert.Equal(MiniBarDockEdge.Bottom, snappedBottom);
        Assert.Equal(-30f, offsetBottom, precision: 2);

        // Stay Floating in the middle of viewport.
        var stayFloat = MiniBarResponsiveLayout.ResolveDockAfterDrag(new Vector2(500f, 500f), barSize, vpPos, vpSize, 1f, out var offsetFloat);
        Assert.Equal(MiniBarDockEdge.Floating, stayFloat);
        Assert.Equal(0f, offsetFloat, precision: 2);
    }

    [Fact]
    public void MiniViewfinderStateTransitionsToCompletedAndAutoRevertsAfterFiveSeconds()
    {
        var state = new MiniViewfinderState();
        var t0 = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var oldResult = new CaptureResult("old.png", new CaptureRecovery(false, []), "Viewport", 1920, 1080);
        var queuedResult = new CaptureResult("new.png", new CaptureRecovery(true, []), "ReShade", 3840, 2160, QueuedForSave: true);
        var finalResult = new CaptureResult("new.png", new CaptureRecovery(true, []), "ReShade", 3840, 2160, QueuedForSave: false);

        // Seeding prevents stale results from flashing Completed when the bar first opens.
        state.SeedLastResult(oldResult);
        Assert.Equal(MiniBarDisplayMode.Idle, state.Update(oldResult, isCapturing: false, t0));

        // Queued-for-save stays Idle until final save completes.
        Assert.Equal(MiniBarDisplayMode.Idle, state.Update(queuedResult, isCapturing: false, t0.AddSeconds(1)));

        // Final saved result triggers Completed for 5 seconds.
        Assert.Equal(MiniBarDisplayMode.Completed, state.Update(finalResult, isCapturing: false, t0.AddSeconds(2)));
        Assert.Equal(finalResult, state.CompletedResult);
        Assert.Equal(MiniBarDisplayMode.Completed, state.Update(finalResult, isCapturing: false, t0.AddSeconds(6.9)));

        // Auto-reverts cleanly at 5 seconds.
        Assert.Equal(MiniBarDisplayMode.Idle, state.Update(finalResult, isCapturing: false, t0.AddSeconds(7.0)));
        Assert.Null(state.CompletedResult);

        // Does not re-trigger on same result.
        Assert.Equal(MiniBarDisplayMode.Idle, state.Update(finalResult, isCapturing: false, t0.AddSeconds(8.0)));
    }

    [Fact]
    public void MiniViewfinderStatePrioritizesRegionEditAndReturnsToIdleWhenClosed()
    {
        var state = new MiniViewfinderState();
        var t0 = new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero);
        var result = new CaptureResult("shot.png", new CaptureRecovery(false, []), "Viewport", 1920, 1080, QueuedForSave: false);

        // Entering Completed first, then RegionEdit must clear Completed and prioritize RegionEdit even over Countdown/Capturing.
        Assert.Equal(MiniBarDisplayMode.Completed, state.Update(result, isCapturing: false, isCountdownActive: false, isRegionEditing: false, t0));
        Assert.Equal(MiniBarDisplayMode.RegionEdit, state.Update(result, isCapturing: true, isCountdownActive: true, isRegionEditing: true, t0.AddSeconds(1)));
        Assert.Null(state.CompletedResult);

        // Closing RegionEdit returns cleanly to Idle without re-flashing the prior completed result.
        Assert.Equal(MiniBarDisplayMode.Idle, state.Update(result, isCapturing: false, isCountdownActive: false, isRegionEditing: false, t0.AddSeconds(2)));
    }
}
