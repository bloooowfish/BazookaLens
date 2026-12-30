using System;
using System.Collections.Generic;
using System.Globalization;
using BazookaLens.Capture;

namespace BazookaLens.UI;

internal enum CaptureStepId
{
    Resize,
    ReShade,
    Focus,
    Shot,
    Restore,
}

internal enum CaptureStepStatus
{
    Pending,
    Active,
    Completed,
}

internal readonly record struct CaptureProgressStep(
    CaptureStepId Id,
    string Label,
    CaptureStepStatus Status);

internal sealed record CaptureProgressViewModel(
    IReadOnlyList<CaptureProgressStep> Steps,
    string Headline,
    string? Subtext,
    string? CancelHint,
    float? DeterminateProgress);

internal static class CaptureProgressStepper
{
    public static CaptureProgressViewModel Build(
        CaptureProgressSnapshot snapshot,
        DateTimeOffset nowUtc,
        string? cancelShortcutLabel = null,
        bool? isReShadeActive = null)
    {
        var steps = BuildSteps(snapshot, isReShadeActive);
        var headline = FormatHeadline(snapshot, nowUtc);
        var subtext = FormatSubtext(snapshot);
        var cancelHint = FormatCancelHint(snapshot.Stage, cancelShortcutLabel);
        var progress = ComputeDeterminateProgress(snapshot);
        return new CaptureProgressViewModel(steps, headline, subtext, cancelHint, progress);
    }

    public static IReadOnlyList<CaptureProgressStep> BuildSteps(
        CaptureProgressSnapshot snapshot,
        bool? isReShadeActive = null)
    {
        var hasResize = (snapshot.TargetWidth > 0 && snapshot.OriginalWidth > 0
                && (snapshot.TargetWidth != snapshot.OriginalWidth || snapshot.TargetHeight != snapshot.OriginalHeight))
            || snapshot.Stage is CaptureProgressStage.ResizingTarget or CaptureProgressStage.RestoringResolution;

        var snapshotIndicatesReShade = snapshot.Stage is CaptureProgressStage.WaitingForReShadeReload
                or CaptureProgressStage.WaitingForDofFocus
                or CaptureProgressStage.WaitingForFallbackFrames
                or CaptureProgressStage.WaitingForExtraFrames
                or CaptureProgressStage.WaitingForReShadeRecovery
            || !string.IsNullOrWhiteSpace(snapshot.PresetName)
            || !string.IsNullOrWhiteSpace(snapshot.ActiveDofName)
            || snapshot.PreviousReloadDuration is not null
            || snapshot.TargetFrames > 0;

        var hasReShade = snapshotIndicatesReShade || (isReShadeActive == true);
        var hasReShadeReload = (hasResize && hasReShade)
            || snapshot.Stage == CaptureProgressStage.WaitingForReShadeReload;
        var hasRestore = hasResize
            || snapshot.Stage is CaptureProgressStage.RestoringResolution or CaptureProgressStage.WaitingForReShadeRecovery;

        var activeIds = new List<CaptureStepId>(5);
        if (hasResize)
            activeIds.Add(CaptureStepId.Resize);
        if (hasReShadeReload)
            activeIds.Add(CaptureStepId.ReShade);
        if (hasReShade)
            activeIds.Add(CaptureStepId.Focus);
        activeIds.Add(CaptureStepId.Shot);
        if (hasRestore)
            activeIds.Add(CaptureStepId.Restore);

        var currentStep = MapStageToStep(snapshot.Stage, activeIds);
        var allComplete = snapshot.Stage == CaptureProgressStage.SavingImage;

        var steps = new List<CaptureProgressStep>(activeIds.Count);
        var passedCurrent = false;
        foreach (var id in activeIds)
        {
            CaptureStepStatus status;
            if (allComplete)
            {
                status = CaptureStepStatus.Completed;
            }
            else if (id == currentStep)
            {
                status = CaptureStepStatus.Active;
                passedCurrent = true;
            }
            else
            {
                status = passedCurrent ? CaptureStepStatus.Pending : CaptureStepStatus.Completed;
            }

            steps.Add(new CaptureProgressStep(id, GetStepLabel(id), status));
        }

        return steps;
    }

    public static string FormatHeadline(CaptureProgressSnapshot snapshot, DateTimeOffset nowUtc)
    {
        var stageStart = snapshot.StageStartedUtc != default ? snapshot.StageStartedUtc : snapshot.StartedUtc;
        var elapsedSeconds = stageStart == default ? 0d : Math.Max(0d, (nowUtc - stageStart).TotalSeconds);
        var elapsed = elapsedSeconds.ToString("0.0", CultureInfo.InvariantCulture);

        return snapshot.Stage switch
        {
            CaptureProgressStage.ResizingTarget =>
                $"Resizing to {snapshot.TargetWidth}\u00D7{snapshot.TargetHeight}... ({elapsed}s)",
            CaptureProgressStage.WaitingForReShadeReload =>
                $"Loading ReShade... ({elapsed}s)",
            CaptureProgressStage.WaitingForDofFocus =>
                $"Waiting for {(string.IsNullOrWhiteSpace(snapshot.ActiveDofName) ? "DOF" : snapshot.ActiveDofName)} focus ({elapsed}s)",
            CaptureProgressStage.WaitingForFallbackFrames =>
                $"Settling ReShade ({elapsed}s)",
            CaptureProgressStage.WaitingForExtraFrames =>
                $"Additional delay ({elapsed}s)",
            CaptureProgressStage.CapturingCleanFrame =>
                "Capturing clean frame...",
            CaptureProgressStage.RestoringResolution =>
                $"Restoring {snapshot.OriginalWidth}\u00D7{snapshot.OriginalHeight}... ({elapsed}s)",
            CaptureProgressStage.WaitingForReShadeRecovery =>
                $"Restoring ReShade... ({elapsed}s)",
            CaptureProgressStage.SavingImage =>
                $"Saving image... ({elapsed}s)",
            _ =>
                $"Capturing... ({elapsed}s)",
        };
    }

    public static string? FormatSubtext(CaptureProgressSnapshot snapshot)
    {
        switch (snapshot.Stage)
        {
            case CaptureProgressStage.WaitingForReShadeReload:
            case CaptureProgressStage.WaitingForReShadeRecovery:
            {
                var parts = new List<string>(2);
                if (!string.IsNullOrWhiteSpace(snapshot.PresetName))
                    parts.Add(snapshot.PresetName.Trim());

                if (snapshot.PreviousReloadDuration is { } prev && prev > TimeSpan.Zero)
                {
                    var prevSeconds = prev.TotalSeconds;
                    var prevText = prevSeconds >= 1d
                        ? Math.Round(prevSeconds).ToString("0", CultureInfo.InvariantCulture)
                        : prevSeconds.ToString("0.0", CultureInfo.InvariantCulture);
                    parts.Add($"prev ~{prevText}s");
                }

                return parts.Count > 0 ? string.Join(" \u00B7 ", parts) : NormalizeDetailText(snapshot.DetailText);
            }

            case CaptureProgressStage.WaitingForDofFocus:
            case CaptureProgressStage.WaitingForFallbackFrames:
            case CaptureProgressStage.WaitingForExtraFrames:
            {
                var parts = new List<string>(3);
                if (snapshot.TargetFrames > 0)
                {
                    var currentFrames = Math.Max(0, snapshot.CurrentFrames);
                    parts.Add($"{currentFrames} / {snapshot.TargetFrames} frames");

                    if (snapshot.MeasuredFps > 0.5d && snapshot.TargetFrames > currentFrames)
                    {
                        var etaSeconds = (snapshot.TargetFrames - currentFrames) / snapshot.MeasuredFps;
                        var etaText = etaSeconds >= 10d
                            ? Math.Round(etaSeconds).ToString("0", CultureInfo.InvariantCulture)
                            : etaSeconds.ToString("0.0", CultureInfo.InvariantCulture);
                        parts.Add($"~{etaText}s left");
                    }
                }

                if (snapshot.Stage == CaptureProgressStage.WaitingForDofFocus && snapshot.MeasuredFocus is not null)
                {
                    var stableSamples = snapshot.RequiredStableSamples > 0
                        ? Math.Min(snapshot.StableSamples, snapshot.RequiredStableSamples)
                        : snapshot.StableSamples;
                    var focusStatus = snapshot.RequiredStableSamples > 0 && stableSamples > 0
                        ? $"locking {stableSamples}/{snapshot.RequiredStableSamples}"
                        : "converging";
                    parts.Add(focusStatus);
                }

                return parts.Count > 0 ? string.Join(" \u00B7 ", parts) : NormalizeDetailText(snapshot.DetailText);
            }

            default:
                return NormalizeDetailText(snapshot.DetailText);
        }
    }

    public static string? FormatCancelHint(CaptureProgressStage stage, string? shortcutLabel)
    {
        if (string.IsNullOrWhiteSpace(shortcutLabel))
            return null;

        return stage is CaptureProgressStage.Idle
            or CaptureProgressStage.ResizingTarget
            or CaptureProgressStage.WaitingForReShadeReload
            or CaptureProgressStage.WaitingForDofFocus
            or CaptureProgressStage.WaitingForFallbackFrames
            or CaptureProgressStage.WaitingForExtraFrames
            ? $"Press {shortcutLabel.Trim()} again to cancel"
            : null;
    }

    public static float? ComputeDeterminateProgress(CaptureProgressSnapshot snapshot)
    {
        if (snapshot.TargetFrames > 0 && snapshot.Stage is
                CaptureProgressStage.WaitingForDofFocus or
                CaptureProgressStage.WaitingForFallbackFrames or
                CaptureProgressStage.WaitingForExtraFrames)
        {
            return Math.Clamp(snapshot.CurrentFrames / (float)snapshot.TargetFrames, 0f, 1f);
        }

        return null;
    }

    private static CaptureStepId MapStageToStep(CaptureProgressStage stage, IReadOnlyList<CaptureStepId> activeIds)
    {
        var preferred = stage switch
        {
            CaptureProgressStage.Idle => activeIds[0],
            CaptureProgressStage.ResizingTarget => CaptureStepId.Resize,
            CaptureProgressStage.WaitingForReShadeReload => CaptureStepId.ReShade,
            CaptureProgressStage.WaitingForDofFocus => CaptureStepId.Focus,
            CaptureProgressStage.WaitingForFallbackFrames => CaptureStepId.Focus,
            CaptureProgressStage.WaitingForExtraFrames => CaptureStepId.Focus,
            CaptureProgressStage.CapturingCleanFrame => CaptureStepId.Shot,
            CaptureProgressStage.RestoringResolution => CaptureStepId.Restore,
            CaptureProgressStage.WaitingForReShadeRecovery => CaptureStepId.Restore,
            CaptureProgressStage.SavingImage => activeIds[^1],
            _ => activeIds[0],
        };

        for (var i = 0; i < activeIds.Count; i++)
        {
            if (activeIds[i] == preferred)
                return preferred;
        }

        return activeIds[0];
    }

    private static string GetStepLabel(CaptureStepId id)
    {
        return id switch
        {
            CaptureStepId.Resize => "Resize",
            CaptureStepId.ReShade => "ReShade",
            CaptureStepId.Focus => "Focus",
            CaptureStepId.Shot => "Shot",
            CaptureStepId.Restore => "Restore",
            _ => id.ToString(),
        };
    }

    private static string? NormalizeDetailText(string? detailText)
    {
        return string.IsNullOrWhiteSpace(detailText) ? null : detailText.Trim();
    }
}
