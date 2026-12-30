using BazookaLens.Capture;
using BazookaLens.Diagnostics;

namespace BazookaLens.Tests;

public sealed class CaptureProgressStateTests
{
    [Fact]
    public void InitialStateIsIdleAndClean()
    {
        var state = new CaptureProgressState();
        var snapshot = state.GetSnapshot();

        Assert.False(state.IsActive);
        Assert.False(state.HideHudForCleanCapture);
        Assert.Null(state.LastShutterFlashUtc);
        Assert.Null(state.ActiveToast);
        Assert.Null(state.LastUpscaleReloadDuration);
        Assert.False(snapshot.IsActive);
        Assert.False(snapshot.HideHudForCleanCapture);
        Assert.Equal(CaptureProgressStage.Idle, snapshot.Stage);
    }

    [Fact]
    public void BeginSetStageSetPresetUpdateReadinessAndEndCaptureManageLifecycle()
    {
        var state = new CaptureProgressState();
        var t0 = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var t1 = t0.AddSeconds(2);
        var t2 = t0.AddSeconds(4);
        var t3 = t0.AddSeconds(7);

        state.RecordUpscaleReloadDuration(TimeSpan.FromSeconds(14));
        state.TriggerShutterFlash(t0);
        state.ShowToast(CaptureToastKind.Success, "Saved", "shot.png", nowUtc: t0);

        state.BeginCapture(1920, 1080, 3840, 2160, t1);
        var began = state.GetSnapshot();
        Assert.True(state.IsActive);
        Assert.True(began.IsActive);
        Assert.False(began.HideHudForCleanCapture);
        Assert.Equal(CaptureProgressStage.Idle, began.Stage);
        Assert.Equal(t1, began.StartedUtc);
        Assert.Equal(t1, began.StageStartedUtc);
        Assert.Equal(1920, began.OriginalWidth);
        Assert.Equal(1080, began.OriginalHeight);
        Assert.Equal(3840, began.TargetWidth);
        Assert.Equal(2160, began.TargetHeight);
        Assert.Equal(TimeSpan.FromSeconds(14), began.PreviousReloadDuration);

        // Same stage preserves StageStartedUtc; new stage updates StageStartedUtc.
        state.SetStage(CaptureProgressStage.WaitingForReShadeReload, "Reloading...", t1.AddSeconds(1));
        Assert.Equal(t1.AddSeconds(1), state.GetSnapshot().StageStartedUtc);
        state.SetStage(CaptureProgressStage.WaitingForReShadeReload, "Still reloading...", t2);
        Assert.Equal(t1.AddSeconds(1), state.GetSnapshot().StageStartedUtc);
        Assert.Equal("Still reloading...", state.GetSnapshot().DetailText);

        state.SetPresetName(@"C:\FFXIV\reshade-presets\Maya Gridania life.ini");
        Assert.Equal("Maya Gridania life.ini", state.GetSnapshot().PresetName);
        state.SetPresetName("   ");
        Assert.Null(state.GetSnapshot().PresetName);
        state.SetPresetName(@"C:\FFXIV\presets\");
        Assert.Equal(@"C:\FFXIV\presets\", state.GetSnapshot().PresetName);

        state.UpdateReadiness(
            CaptureProgressStage.WaitingForDofFocus,
            "ADOF",
            18,
            689,
            17,
            24,
            0.1234f,
            58.5,
            "Locking...",
            t3);

        var reading = state.GetSnapshot();
        Assert.Equal(CaptureProgressStage.WaitingForDofFocus, reading.Stage);
        Assert.Equal(t3, reading.StageStartedUtc);
        Assert.Equal("ADOF", reading.ActiveDofName);
        Assert.Equal(18, reading.CurrentFrames);
        Assert.Equal(689, reading.TargetFrames);
        Assert.Equal(17, reading.StableSamples);
        Assert.Equal(24, reading.RequiredStableSamples);
        Assert.Equal(0.1234f, reading.MeasuredFocus);
        Assert.Equal(58.5, reading.MeasuredFps);
        Assert.Equal("Locking...", reading.DetailText);

        // Same stage in UpdateReadiness preserves StageStartedUtc.
        state.UpdateReadiness(
            CaptureProgressStage.WaitingForDofFocus,
            "ADOF",
            19,
            689,
            18,
            24,
            0.1234f,
            59.0,
            "Locking...",
            t3.AddSeconds(1));
        Assert.Equal(t3, state.GetSnapshot().StageStartedUtc);

        state.SetHideHudForCleanCapture(true);
        Assert.True(state.HideHudForCleanCapture);

        state.EndCapture();
        var ended = state.GetSnapshot();
        Assert.False(state.IsActive);
        Assert.False(state.HideHudForCleanCapture);
        Assert.False(ended.IsActive);
        Assert.False(ended.HideHudForCleanCapture);
        Assert.Equal(CaptureProgressStage.Idle, ended.Stage);
        Assert.Null(ended.PresetName);
        Assert.Null(ended.ActiveDofName);
        Assert.Equal(0, ended.CurrentFrames);
        Assert.Equal(0, ended.TargetFrames);
        Assert.Null(ended.MeasuredFocus);
        Assert.Null(ended.DetailText);

        // Preserves flash, toast, and reload duration across captures.
        Assert.Equal(t0, state.LastShutterFlashUtc);
        Assert.NotNull(state.ActiveToast);
        Assert.Equal(TimeSpan.FromSeconds(3.5), state.ActiveToast!.Duration);
        Assert.Equal(TimeSpan.FromSeconds(14), state.LastUpscaleReloadDuration);
    }

    [Fact]
    public async Task CleanCaptureGateHidesHudBeforeCopyingAndResetsOnInvalidateAndCompletion()
    {
        var gateHistory = new List<bool>();
        var copyCount = 0;
        var request = new ReShadePostEffectsCaptureRequest(
            null,
            new(1920, 1080),
            waitForReadiness: false,
            cleanCaptureFrames: 3,
            onCleanCaptureGateChanged: hide => gateHistory.Add(hide));

        var profile = new ReShadeDofProfile(true, false, []);
        // Ready frame 1 enters clean gate and hides HUD without calling copyFrame.
        Assert.False(request.ObserveFrame(1, TimeSpan.FromMilliseconds(16), () => profile, () =>
        {
            copyCount++;
            return null;
        }));
        Assert.Equal([true], gateHistory);
        Assert.Equal(0, copyCount);

        // Ready frame 2 (cleanFramesObserved = 1 < 3) still skips copyFrame.
        Assert.False(request.ObserveFrame(1, TimeSpan.FromMilliseconds(32), () => profile, () =>
        {
            copyCount++;
            return null;
        }));
        Assert.Equal(0, copyCount);

        // Invalidate resets the gate and notifies false.
        request.Invalidate(1, TimeSpan.FromMilliseconds(48));
        Assert.Equal([true, false], gateHistory);

        // WaitAsync finally also clears the gate cleanly on cancellation/timeout.
        var error = await Assert.ThrowsAsync<TimeoutException>(() =>
            request.WaitAsync(TimeSpan.Zero, CancellationToken.None, () => { }));
        Assert.NotNull(error);
        Assert.False(gateHistory[^1]);
    }

    [Fact]
    public void ShowToastSupportsInfoKindForUserCancellation()
    {
        var state = new CaptureProgressState();
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        state.ShowToast(CaptureToastKind.Info, "Capture canceled", "Display and UI restored.", nowUtc: now);

        Assert.NotNull(state.ActiveToast);
        Assert.Equal(CaptureToastKind.Info, state.ActiveToast!.Kind);
        Assert.Equal("Capture canceled", state.ActiveToast.Title);
        Assert.Equal("Display and UI restored.", state.ActiveToast.Detail);
        Assert.Null(state.ActiveToast.HistoryEntryId);
    }

    [Fact]
    public void ShowToastPreservesOptionalHistoryEntryId()
    {
        var state = new CaptureProgressState();
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var entryId = Guid.NewGuid();

        state.ShowToast(CaptureToastKind.Success, "Saved 5120x2880", "shot.png", nowUtc: now, historyEntryId: entryId);

        Assert.NotNull(state.ActiveToast);
        Assert.Equal(entryId, state.ActiveToast!.HistoryEntryId);
    }
}
