using BazookaLens.Capture;
using BazookaLens.UI;
using BazookaLens.Windows;
using Dalamud.Bindings.ImGui;

namespace BazookaLens.Tests;

public sealed class CaptureFeedbackOverlayTests
{
    [Fact]
    public void WindowFlagsAndClickthroughAreConfiguredForCleanOverlay()
    {
        var state = new CaptureProgressState();
        using var window = new CaptureFeedbackOverlayWindow(
            state,
            () => true,
            () => true,
            () => true);

        Assert.True(window.ForceMainWindow);
        Assert.False(window.ShowCloseButton);
        Assert.False(window.RespectCloseHotkey);
        Assert.True(window.AllowClickthrough);
        Assert.True(window.IsClickthrough);
        Assert.True(window.IsOpen);
        Assert.True(window.Flags.HasFlag(ImGuiWindowFlags.NoInputs));
        Assert.True(window.Flags.HasFlag(ImGuiWindowFlags.NoDecoration));
        Assert.True(window.Flags.HasFlag(ImGuiWindowFlags.NoBackground));
        Assert.True(window.Flags.HasFlag(ImGuiWindowFlags.NoNav));
        Assert.True(window.Flags.HasFlag(ImGuiWindowFlags.NoFocusOnAppearing));
        Assert.True(window.Flags.HasFlag(ImGuiWindowFlags.NoBringToFrontOnFocus));
    }

    [Fact]
    public void DrawConditionsReturnsFalseWhenHiddenForCleanCapture()
    {
        var now = DateTimeOffset.UtcNow;
        var state = new CaptureProgressState();
        state.BeginCapture(1920, 1080, 3840, 2160, now);
        state.TriggerShutterFlash(now);
        state.ShowToast(CaptureToastKind.Success, "Saved", "shot.png", TimeSpan.FromSeconds(4), now);
        state.SetHideHudForCleanCapture(true);

        using var window = new CaptureFeedbackOverlayWindow(
            state,
            () => true,
            () => true,
            () => true,
            reducedMotionProvider: () => false);

        Assert.False(window.DrawConditions());
    }

    [Fact]
    public void DrawConditionsRespectsEachTogglePredicateAndReducedMotion()
    {
        var now = DateTimeOffset.UtcNow;

        var progressOnlyState = new CaptureProgressState();
        progressOnlyState.BeginCapture(1920, 1080, 3840, 2160, now);
        using (var hidden = new CaptureFeedbackOverlayWindow(progressOnlyState, () => false, () => true, () => true, reducedMotionProvider: () => false))
        using (var shown = new CaptureFeedbackOverlayWindow(progressOnlyState, () => true, () => false, () => false, reducedMotionProvider: () => false))
        {
            Assert.False(hidden.DrawConditions());
            Assert.True(shown.DrawConditions());
        }

        var flashOnlyState = new CaptureProgressState();
        flashOnlyState.TriggerShutterFlash(now);
        using (var hidden = new CaptureFeedbackOverlayWindow(flashOnlyState, () => true, () => false, () => true, reducedMotionProvider: () => false))
        using (var shown = new CaptureFeedbackOverlayWindow(flashOnlyState, () => false, () => true, () => false, reducedMotionProvider: () => false))
        using (var reduced = new CaptureFeedbackOverlayWindow(flashOnlyState, () => false, () => true, () => false, reducedMotionProvider: () => true))
        {
            Assert.False(hidden.DrawConditions());
            Assert.True(shown.DrawConditions());
            Assert.False(reduced.DrawConditions());
        }

        var toastOnlyState = new CaptureProgressState();
        toastOnlyState.ShowToast(CaptureToastKind.Success, "Captured", "shot.png", TimeSpan.FromSeconds(5), now);
        using (var hidden = new CaptureFeedbackOverlayWindow(toastOnlyState, () => true, () => true, () => false, reducedMotionProvider: () => false))
        using (var shown = new CaptureFeedbackOverlayWindow(toastOnlyState, () => false, () => false, () => true, reducedMotionProvider: () => false))
        {
            Assert.False(hidden.DrawConditions());
            Assert.True(shown.DrawConditions());
        }
    }

    [Fact]
    public void ComputeShutterFlashAlphaFollowsEaseOutCurveAndRespectsReducedMotion()
    {
        var flashUtc = new DateTimeOffset(2026, 5, 24, 12, 0, 0, TimeSpan.Zero);

        Assert.Equal(0f, CaptureFeedbackOverlayWindow.ComputeShutterFlashAlpha(null, flashUtc));
        Assert.Equal(0f, CaptureFeedbackOverlayWindow.ComputeShutterFlashAlpha(flashUtc, flashUtc.AddMilliseconds(-1)));
        Assert.Equal(0.26f, CaptureFeedbackOverlayWindow.ComputeShutterFlashAlpha(flashUtc, flashUtc), precision: 5);
        Assert.Equal(0.065f, CaptureFeedbackOverlayWindow.ComputeShutterFlashAlpha(flashUtc, flashUtc.AddMilliseconds(110)), precision: 5);
        Assert.Equal(0f, CaptureFeedbackOverlayWindow.ComputeShutterFlashAlpha(flashUtc, flashUtc.AddMilliseconds(220)));
        Assert.Equal(0f, CaptureFeedbackOverlayWindow.ComputeShutterFlashAlpha(flashUtc, flashUtc.AddMilliseconds(500)));
        Assert.Equal(0f, CaptureFeedbackOverlayWindow.ComputeShutterFlashAlpha(flashUtc, flashUtc, reducedMotion: true));
    }

    [Fact]
    public void ComputeToastAlphaHandlesFadeInMiddleFadeOutShortDurationsAndReducedMotion()
    {
        var start = new DateTimeOffset(2026, 5, 24, 12, 0, 0, TimeSpan.Zero);
        var toast = new CaptureToastNotification(
            CaptureToastKind.Success,
            "Captured",
            "shot.png",
            start,
            TimeSpan.FromMilliseconds(2000));

        Assert.Equal(0f, CaptureFeedbackOverlayWindow.ComputeToastAlpha(null, start));
        Assert.Equal(0f, CaptureFeedbackOverlayWindow.ComputeToastAlpha(toast, start.AddMilliseconds(-1)));
        Assert.Equal(0f, CaptureFeedbackOverlayWindow.ComputeToastAlpha(toast, start));
        Assert.Equal(0.5f, CaptureFeedbackOverlayWindow.ComputeToastAlpha(toast, start.AddMilliseconds(60)), precision: 4);
        Assert.Equal(1f, CaptureFeedbackOverlayWindow.ComputeToastAlpha(toast, start.AddMilliseconds(120)), precision: 4);
        Assert.Equal(1f, CaptureFeedbackOverlayWindow.ComputeToastAlpha(toast, start.AddMilliseconds(1600)), precision: 4);
        Assert.Equal(0.5f, CaptureFeedbackOverlayWindow.ComputeToastAlpha(toast, start.AddMilliseconds(1800)), precision: 4);
        Assert.Equal(0f, CaptureFeedbackOverlayWindow.ComputeToastAlpha(toast, start.AddMilliseconds(2000)));

        // Reduced motion skips fade ramps while remaining active across the full duration.
        Assert.Equal(1f, CaptureFeedbackOverlayWindow.ComputeToastAlpha(toast, start, reducedMotion: true));
        Assert.Equal(1f, CaptureFeedbackOverlayWindow.ComputeToastAlpha(toast, start.AddMilliseconds(1999), reducedMotion: true));
        Assert.Equal(0f, CaptureFeedbackOverlayWindow.ComputeToastAlpha(toast, start.AddMilliseconds(2000), reducedMotion: true));

        var shortToast = new CaptureToastNotification(
            CaptureToastKind.Warning,
            "Warning",
            "Short",
            start,
            TimeSpan.FromMilliseconds(200));

        Assert.Equal(0f, CaptureFeedbackOverlayWindow.ComputeToastAlpha(shortToast, start));
        Assert.True(CaptureFeedbackOverlayWindow.ComputeToastAlpha(shortToast, start.AddMilliseconds(25)) > 0f);
        Assert.Equal(1f, CaptureFeedbackOverlayWindow.ComputeToastAlpha(shortToast, start.AddMilliseconds(50)), precision: 4);
        Assert.True(CaptureFeedbackOverlayWindow.ComputeToastAlpha(shortToast, start.AddMilliseconds(199)) > 0f);
        Assert.Equal(0f, CaptureFeedbackOverlayWindow.ComputeToastAlpha(shortToast, start.AddMilliseconds(200)));

        var zeroToast = new CaptureToastNotification(CaptureToastKind.Error, "Error", "None", start, TimeSpan.Zero);
        Assert.Equal(0f, CaptureFeedbackOverlayWindow.ComputeToastAlpha(zeroToast, start));
    }

    [Fact]
    public void FormatProgressHeadlineMatchesEachCaptureStage()
    {
        var start = new DateTimeOffset(2026, 5, 24, 12, 0, 0, TimeSpan.Zero);
        var stageStart = start.AddSeconds(2);
        var now = stageStart.AddSeconds(1.5);

        CaptureProgressSnapshot MakeSnapshot(CaptureProgressStage stage, string? activeDofName = null) =>
            new(
                IsActive: true,
                HideHudForCleanCapture: false,
                Stage: stage,
                StartedUtc: start,
                StageStartedUtc: stageStart,
                TargetWidth: 3840,
                TargetHeight: 2160,
                OriginalWidth: 1920,
                OriginalHeight: 1080,
                PresetName: null,
                ActiveDofName: activeDofName,
                CurrentFrames: 0,
                TargetFrames: 0,
                StableSamples: 0,
                RequiredStableSamples: 0,
                MeasuredFocus: null,
                MeasuredFps: 0,
                PreviousReloadDuration: null,
                DetailText: null);

        Assert.Equal(
            "Resizing to 3840\u00D72160... (1.5s)",
            CaptureFeedbackOverlayWindow.FormatProgressHeadline(MakeSnapshot(CaptureProgressStage.ResizingTarget), now));
        Assert.Equal(
            "Loading ReShade... (1.5s)",
            CaptureFeedbackOverlayWindow.FormatProgressHeadline(MakeSnapshot(CaptureProgressStage.WaitingForReShadeReload), now));
        Assert.Equal(
            "Waiting for CinematicDOF focus (1.5s)",
            CaptureFeedbackOverlayWindow.FormatProgressHeadline(MakeSnapshot(CaptureProgressStage.WaitingForDofFocus, "CinematicDOF"), now));
        Assert.Equal(
            "Waiting for DOF focus (1.5s)",
            CaptureFeedbackOverlayWindow.FormatProgressHeadline(MakeSnapshot(CaptureProgressStage.WaitingForDofFocus, null), now));
        Assert.Equal(
            "Settling ReShade (1.5s)",
            CaptureFeedbackOverlayWindow.FormatProgressHeadline(MakeSnapshot(CaptureProgressStage.WaitingForFallbackFrames), now));
        Assert.Equal(
            "Additional delay (1.5s)",
            CaptureFeedbackOverlayWindow.FormatProgressHeadline(MakeSnapshot(CaptureProgressStage.WaitingForExtraFrames), now));
        Assert.Equal(
            "Capturing clean frame...",
            CaptureFeedbackOverlayWindow.FormatProgressHeadline(MakeSnapshot(CaptureProgressStage.CapturingCleanFrame), now));
        Assert.Equal(
            "Restoring 1920\u00D71080... (1.5s)",
            CaptureFeedbackOverlayWindow.FormatProgressHeadline(MakeSnapshot(CaptureProgressStage.RestoringResolution), now));
        Assert.Equal(
            "Restoring ReShade... (1.5s)",
            CaptureFeedbackOverlayWindow.FormatProgressHeadline(MakeSnapshot(CaptureProgressStage.WaitingForReShadeRecovery), now));
        Assert.Equal(
            "Saving image... (1.5s)",
            CaptureFeedbackOverlayWindow.FormatProgressHeadline(MakeSnapshot(CaptureProgressStage.SavingImage), now));
    }

    [Fact]
    public void FormatProgressSubtextOmitsFourDecimalFocusValueAndKeepsEtaAndLockProgress()
    {
        var now = DateTimeOffset.UtcNow;

        var reloadSnapshot = new CaptureProgressSnapshot(
            true, false, CaptureProgressStage.WaitingForReShadeReload, now, now,
            3840, 2160, 1920, 1080,
            "Maya Gridania life.ini", null, 0, 0, 0, 0, null, 0,
            TimeSpan.FromSeconds(19.2), "fallback detail");
        Assert.Equal("Maya Gridania life.ini \u00B7 prev ~19s", CaptureFeedbackOverlayWindow.FormatProgressSubtext(reloadSnapshot));

        var dofLockingSnapshot = new CaptureProgressSnapshot(
            true, false, CaptureProgressStage.WaitingForDofFocus, now, now,
            3840, 2160, 1920, 1080,
            null, "CinematicDOF", 12, 60, 2, 3, 0.4231f, 30.0, null, null);
        var lockingText = CaptureFeedbackOverlayWindow.FormatProgressSubtext(dofLockingSnapshot);
        Assert.Equal("12 / 60 frames \u00B7 ~1.6s left \u00B7 locking 2/3", lockingText);
        Assert.DoesNotContain("0.4231", lockingText, StringComparison.Ordinal);

        var dofConvergingSnapshot = dofLockingSnapshot with { StableSamples = 0, MeasuredFps = 0 };
        Assert.Equal(
            "12 / 60 frames \u00B7 converging",
            CaptureFeedbackOverlayWindow.FormatProgressSubtext(dofConvergingSnapshot));

        var clampedLockingSnapshot = dofLockingSnapshot with { StableSamples = 31, RequiredStableSamples = 24 };
        Assert.Equal(
            "12 / 60 frames \u00B7 ~1.6s left \u00B7 locking 24/24",
            CaptureFeedbackOverlayWindow.FormatProgressSubtext(clampedLockingSnapshot));

        var fallbackFramesSnapshot = new CaptureProgressSnapshot(
            true, false, CaptureProgressStage.WaitingForFallbackFrames, now, now,
            3840, 2160, 1920, 1080,
            null, null, 5, 20, 0, 0, null, 60.0, null, null);
        Assert.Equal(
            "5 / 20 frames \u00B7 ~0.3s left",
            CaptureFeedbackOverlayWindow.FormatProgressSubtext(fallbackFramesSnapshot));

        var extraFramesDetailFallback = new CaptureProgressSnapshot(
            true, false, CaptureProgressStage.WaitingForExtraFrames, now, now,
            3840, 2160, 1920, 1080,
            null, null, 0, 0, 0, 0, null, 0, null, "Waiting 2 extra frames");
        Assert.Equal("Waiting 2 extra frames", CaptureFeedbackOverlayWindow.FormatProgressSubtext(extraFramesDetailFallback));

        var savingSnapshot = new CaptureProgressSnapshot(
            true, false, CaptureProgressStage.SavingImage, now, now,
            3840, 2160, 1920, 1080,
            null, null, 0, 0, 0, 0, null, 0, null, "shot.png");
        Assert.Equal("shot.png", CaptureFeedbackOverlayWindow.FormatProgressSubtext(savingSnapshot));
    }

    [Fact]
    public void ShutterSoundServiceUsesNativeScreenshotSoundEffectId33()
    {
        Assert.Equal(33, ShutterSoundService.NativeScreenshotSoundEffectId);
    }

    [Fact]
    public void ComputeHudScaleScalesForUpscaledViewportsAndClampsBounds()
    {
        var now = DateTimeOffset.UtcNow;
        var active2x = new CaptureProgressSnapshot(
            true, false, CaptureProgressStage.WaitingForDofFocus, now, now,
            5120, 2880, 2560, 1440,
            null, "ADOF", 0, 0, 0, 0, null, 0, null, null);
        Assert.Equal(2f, CaptureFeedbackOverlayWindow.ComputeHudScale(new(5120f, 2880f), active2x));
        Assert.Equal(1f, CaptureFeedbackOverlayWindow.ComputeHudScale(new(2560f, 1440f), active2x));
        Assert.Equal(4f, CaptureFeedbackOverlayWindow.ComputeHudScale(new(12800f, 7200f), active2x));

        var inactive = active2x with { IsActive = false };
        Assert.Equal(1f, CaptureFeedbackOverlayWindow.ComputeHudScale(new(5120f, 2880f), inactive));
    }

    [Theory]
    [InlineData("Idle", "Ctrl+F10", "Press Ctrl+F10 again to cancel")]
    [InlineData("ResizingTarget", "Ctrl+F10", "Press Ctrl+F10 again to cancel")]
    [InlineData("WaitingForReShadeReload", "F12", "Press F12 again to cancel")]
    [InlineData("WaitingForDofFocus", "Ctrl+Shift+P", "Press Ctrl+Shift+P again to cancel")]
    [InlineData("WaitingForFallbackFrames", "F12", "Press F12 again to cancel")]
    [InlineData("WaitingForExtraFrames", "F12", "Press F12 again to cancel")]
    [InlineData("CapturingCleanFrame", "Ctrl+F10", null)]
    [InlineData("RestoringResolution", "Ctrl+F10", null)]
    [InlineData("WaitingForReShadeRecovery", "Ctrl+F10", null)]
    [InlineData("SavingImage", "Ctrl+F10", null)]
    [InlineData("WaitingForDofFocus", null, null)]
    [InlineData("WaitingForDofFocus", "   ", null)]
    public void FormatCancelHintShowsShortcutOnlyDuringPreShutterCancellableStages(
        string stageName,
        string? shortcutLabel,
        string? expectedHint)
    {
        var stage = Enum.Parse<CaptureProgressStage>(stageName);
        Assert.Equal(expectedHint, CaptureFeedbackOverlayWindow.FormatCancelHint(stage, shortcutLabel));
    }

    [Fact]
    public void DrawConditionsShowsInfoToastWithOptionalHistoryEntryId()
    {
        var now = DateTimeOffset.UtcNow;
        var state = new CaptureProgressState();
        var historyId = Guid.NewGuid();
        state.ShowToast(
            CaptureToastKind.Info,
            "Capture canceled",
            "Display and UI restored.",
            TimeSpan.FromSeconds(4),
            now,
            historyEntryId: historyId);

        using var window = new CaptureFeedbackOverlayWindow(
            state,
            () => false,
            () => false,
            () => true,
            cancelShortcutLabelProvider: () => "Ctrl+F10",
            toastPositionProvider: () => ToastPosition.BottomRight,
            showToastThumbnailProvider: () => true,
            reducedMotionProvider: () => false);

        Assert.True(window.DrawConditions());
        Assert.Equal(historyId, state.ActiveToast!.HistoryEntryId);
    }

    [Fact]
    public async Task DrawConditionsShowsCountdownPillWhileCountdownIsActive()
    {
        var state = new CaptureProgressState();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var countdown = new CountdownController(
            delayAsync: async (_, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            });

        using var shownWindow = new CaptureFeedbackOverlayWindow(
            state,
            () => true,
            () => false,
            () => false,
            reducedMotionProvider: () => false,
            countdownController: countdown);
        using var hiddenWindow = new CaptureFeedbackOverlayWindow(
            state,
            () => false,
            () => false,
            () => false,
            reducedMotionProvider: () => false,
            countdownController: countdown);

        Assert.False(shownWindow.DrawConditions());
        Assert.Equal("Capturing in 3s...", CaptureFeedbackOverlayWindow.FormatCountdownHeadline(3));
        Assert.Equal("Capturing in 1s...", CaptureFeedbackOverlayWindow.FormatCountdownHeadline(0));

        var runTask = countdown.RunAsync(3, CancellationToken.None, CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(shownWindow.DrawConditions());
        Assert.False(hiddenWindow.DrawConditions());

        state.SetHideHudForCleanCapture(true);
        Assert.False(shownWindow.DrawConditions());

        countdown.Cancel();
        Assert.False(await runTask);
    }
}
