using BazookaLens.Capture;
using BazookaLens.UI;

namespace BazookaLens.Tests;

public sealed class CaptureProgressStepperTests
{
    [Fact]
    public void ScaledReShadeCaptureShowsAllFiveStepsWithAccurateProgression()
    {
        var t0 = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
        var snapshot = MakeSnapshot(
            CaptureProgressStage.WaitingForDofFocus,
            origW: 1920,
            origH: 1080,
            targetW: 3840,
            targetH: 2160,
            activeDof: "ADOF",
            t0: t0);

        var vm = CaptureProgressStepper.Build(snapshot, t0.AddSeconds(2), cancelShortcutLabel: "Ctrl+F10", isReShadeActive: true);

        Assert.Equal(
            [CaptureStepId.Resize, CaptureStepId.ReShade, CaptureStepId.Focus, CaptureStepId.Shot, CaptureStepId.Restore],
            vm.Steps.Select(s => s.Id).ToArray());
        Assert.Equal(
            [CaptureStepStatus.Completed, CaptureStepStatus.Completed, CaptureStepStatus.Active, CaptureStepStatus.Pending, CaptureStepStatus.Pending],
            vm.Steps.Select(s => s.Status).ToArray());
        Assert.Equal("Press Ctrl+F10 again to cancel", vm.CancelHint);
    }

    [Fact]
    public void ScaledViewportCaptureOmitsReShadeAndFocusSteps()
    {
        var t0 = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
        var snapshot = MakeSnapshot(
            CaptureProgressStage.ResizingTarget,
            origW: 1920,
            origH: 1080,
            targetW: 3840,
            targetH: 2160,
            activeDof: null,
            t0: t0);

        var steps = CaptureProgressStepper.BuildSteps(snapshot, isReShadeActive: false);

        Assert.Equal([CaptureStepId.Resize, CaptureStepId.Shot, CaptureStepId.Restore], steps.Select(s => s.Id).ToArray());
        Assert.Equal([CaptureStepStatus.Active, CaptureStepStatus.Pending, CaptureStepStatus.Pending], steps.Select(s => s.Status).ToArray());
    }

    [Fact]
    public void OneXCapturesOmitResizeReShadeReloadAndRestore()
    {
        var t0 = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);

        var oneXReShade = MakeSnapshot(CaptureProgressStage.WaitingForDofFocus, 1920, 1080, 1920, 1080, "CinematicDOF", t0);
        var reShadeSteps = CaptureProgressStepper.BuildSteps(oneXReShade, isReShadeActive: true);
        Assert.Equal([CaptureStepId.Focus, CaptureStepId.Shot], reShadeSteps.Select(s => s.Id).ToArray());
        Assert.Equal([CaptureStepStatus.Active, CaptureStepStatus.Pending], reShadeSteps.Select(s => s.Status).ToArray());

        var oneXViewport = MakeSnapshot(CaptureProgressStage.CapturingCleanFrame, 1920, 1080, 1920, 1080, null, t0);
        var viewportSteps = CaptureProgressStepper.BuildSteps(oneXViewport, isReShadeActive: false);
        Assert.Equal([CaptureStepId.Shot], viewportSteps.Select(s => s.Id).ToArray());
        Assert.Equal([CaptureStepStatus.Active], viewportSteps.Select(s => s.Status).ToArray());
    }

    [Fact]
    public void SavingStageMarksAllStepsCompletedAndComputesDeterminateProgressOnlyForFrameStages()
    {
        var t0 = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
        var saving = MakeSnapshot(CaptureProgressStage.SavingImage, 1920, 1080, 3840, 2160, null, t0);
        var steps = CaptureProgressStepper.BuildSteps(saving, isReShadeActive: true);

        Assert.All(steps, step => Assert.Equal(CaptureStepStatus.Completed, step.Status));
        Assert.Null(CaptureProgressStepper.ComputeDeterminateProgress(saving));

        var waitingFrames = MakeSnapshot(CaptureProgressStage.WaitingForDofFocus, 1920, 1080, 3840, 2160, "ADOF", t0) with
        {
            CurrentFrames = 15,
            TargetFrames = 60,
            MeasuredFocus = 0.8765f,
            StableSamples = 2,
            RequiredStableSamples = 4,
            MeasuredFps = 30.0,
        };
        var vm = CaptureProgressStepper.Build(waitingFrames, t0.AddSeconds(1), "F12", isReShadeActive: true);

        Assert.Equal(0.25f, vm.DeterminateProgress!.Value, precision: 4);
        Assert.Equal("15 / 60 frames \u00B7 ~1.5s left \u00B7 locking 2/4", vm.Subtext);
        Assert.DoesNotContain("0.8765", vm.Subtext, StringComparison.Ordinal);
    }

    private static CaptureProgressSnapshot MakeSnapshot(
        CaptureProgressStage stage,
        int origW,
        int origH,
        int targetW,
        int targetH,
        string? activeDof,
        DateTimeOffset t0)
    {
        return new CaptureProgressSnapshot(
            IsActive: true,
            HideHudForCleanCapture: false,
            Stage: stage,
            StartedUtc: t0,
            StageStartedUtc: t0,
            TargetWidth: targetW,
            TargetHeight: targetH,
            OriginalWidth: origW,
            OriginalHeight: origH,
            PresetName: null,
            ActiveDofName: activeDof,
            CurrentFrames: 0,
            TargetFrames: 0,
            StableSamples: 0,
            RequiredStableSamples: 0,
            MeasuredFocus: null,
            MeasuredFps: 0,
            PreviousReloadDuration: null,
            DetailText: null);
    }
}
