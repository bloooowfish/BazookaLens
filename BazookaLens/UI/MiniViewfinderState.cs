using System;
using System.Numerics;
using BazookaLens.Capture;

namespace BazookaLens.UI;

internal enum MiniBarDisplayMode
{
    Idle,
    RegionEdit,
    Countdown,
    Completed,
}

internal sealed class MiniViewfinderState
{
    public static readonly TimeSpan CompletedDisplayDuration = TimeSpan.FromSeconds(5);

    private CaptureResult? lastAnnouncedResult;
    private DateTimeOffset? completedUntilUtc;

    public MiniBarDisplayMode DisplayMode { get; private set; } = MiniBarDisplayMode.Idle;

    public CaptureResult? CompletedResult { get; private set; }

    public Vector2? FloatingPosition { get; set; }

    public bool IsDraggingGrip { get; private set; }

    public Vector2 DragStartMousePos { get; private set; }

    public Vector2 DragStartWindowPos { get; private set; }

    public void SeedLastResult(CaptureResult? existingResult)
    {
        this.lastAnnouncedResult = existingResult;
        this.DisplayMode = MiniBarDisplayMode.Idle;
        this.CompletedResult = null;
        this.completedUntilUtc = null;
    }

    public MiniBarDisplayMode Update(CaptureResult? latestResult, bool isCapturing, DateTimeOffset nowUtc)
    {
        return this.Update(latestResult, isCapturing, isCountdownActive: false, nowUtc);
    }

    public MiniBarDisplayMode Update(
        CaptureResult? latestResult,
        bool isCapturing,
        bool isCountdownActive,
        DateTimeOffset nowUtc)
    {
        return this.Update(latestResult, isCapturing, isCountdownActive, isRegionEditing: false, nowUtc);
    }

    public MiniBarDisplayMode Update(
        CaptureResult? latestResult,
        bool isCapturing,
        bool isCountdownActive,
        bool isRegionEditing,
        DateTimeOffset nowUtc)
    {
        if (isRegionEditing)
        {
            this.DisplayMode = MiniBarDisplayMode.RegionEdit;
            this.CompletedResult = null;
            this.completedUntilUtc = null;
            return this.DisplayMode;
        }

        if (isCountdownActive)
        {
            this.DisplayMode = MiniBarDisplayMode.Countdown;
            this.CompletedResult = null;
            this.completedUntilUtc = null;
            return this.DisplayMode;
        }

        if (isCapturing)
        {
            this.DisplayMode = MiniBarDisplayMode.Idle;
            this.CompletedResult = null;
            this.completedUntilUtc = null;
            return this.DisplayMode;
        }

        if (latestResult is { QueuedForSave: false } && !ReferenceEquals(latestResult, this.lastAnnouncedResult))
        {
            this.lastAnnouncedResult = latestResult;
            this.CompletedResult = latestResult;
            this.completedUntilUtc = nowUtc + CompletedDisplayDuration;
            this.DisplayMode = MiniBarDisplayMode.Completed;
            return this.DisplayMode;
        }

        if (this.DisplayMode == MiniBarDisplayMode.Completed &&
            (this.completedUntilUtc is null || nowUtc >= this.completedUntilUtc.Value))
        {
            this.DisplayMode = MiniBarDisplayMode.Idle;
            this.CompletedResult = null;
            this.completedUntilUtc = null;
        }
        else if (this.DisplayMode is MiniBarDisplayMode.Countdown or MiniBarDisplayMode.RegionEdit)
        {
            this.DisplayMode = MiniBarDisplayMode.Idle;
        }

        return this.DisplayMode;
    }

    public void DismissCompleted()
    {
        this.DisplayMode = MiniBarDisplayMode.Idle;
        this.CompletedResult = null;
        this.completedUntilUtc = null;
    }

    public void BeginGripDrag(Vector2 mousePos, Vector2 windowPos)
    {
        this.IsDraggingGrip = true;
        this.DragStartMousePos = mousePos;
        this.DragStartWindowPos = windowPos;
        this.FloatingPosition = windowPos;
    }

    public Vector2 UpdateGripDrag(Vector2 currentMousePos, Vector2 barSize, Vector2 viewportPos, Vector2 viewportSize, float uiScale)
    {
        var delta = currentMousePos - this.DragStartMousePos;
        var margin = MiniBarResponsiveLayout.LogicalEdgeMargin * MathF.Max(0.5f, uiScale);
        var clamped = MiniBarResponsiveLayout.ClampPositionToViewport(
            this.DragStartWindowPos + delta,
            barSize,
            viewportPos,
            viewportSize,
            margin);
        this.FloatingPosition = clamped;
        return clamped;
    }

    public MiniBarDockEdge EndGripDrag(
        Vector2 barSize,
        Vector2 viewportPos,
        Vector2 viewportSize,
        float uiScale,
        out float newOffsetX)
    {
        this.IsDraggingGrip = false;
        var pos = this.FloatingPosition ?? this.DragStartWindowPos;
        var dock = MiniBarResponsiveLayout.ResolveDockAfterDrag(pos, barSize, viewportPos, viewportSize, uiScale, out newOffsetX);
        if (dock != MiniBarDockEdge.Floating)
            this.FloatingPosition = null;
        return dock;
    }
}
