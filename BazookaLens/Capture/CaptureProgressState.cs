using System;
using System.IO;

namespace BazookaLens.Capture;

internal enum CaptureProgressStage
{
    Idle,
    ResizingTarget,
    WaitingForReShadeReload,
    WaitingForDofFocus,
    WaitingForFallbackFrames,
    WaitingForExtraFrames,
    CapturingCleanFrame,
    RestoringResolution,
    WaitingForReShadeRecovery,
    SavingImage,
}

internal enum CaptureToastKind { Success, Warning, Error, Info }

internal sealed record CaptureToastNotification(
    CaptureToastKind Kind,
    string Title,
    string Detail,
    DateTimeOffset CreatedUtc,
    TimeSpan Duration,
    Guid? HistoryEntryId = null);

internal readonly record struct CaptureProgressSnapshot(
    bool IsActive,
    bool HideHudForCleanCapture,
    CaptureProgressStage Stage,
    DateTimeOffset StartedUtc,
    DateTimeOffset StageStartedUtc,
    int TargetWidth,
    int TargetHeight,
    int OriginalWidth,
    int OriginalHeight,
    string? PresetName,
    string? ActiveDofName,
    int CurrentFrames,
    int TargetFrames,
    int StableSamples,
    int RequiredStableSamples,
    float? MeasuredFocus,
    double MeasuredFps,
    TimeSpan? PreviousReloadDuration,
    string? DetailText);

internal sealed class CaptureProgressState
{
    private static readonly TimeSpan DefaultToastDuration = TimeSpan.FromSeconds(3.5);

    private readonly object gate = new();

    private bool isActive;
    private bool hideHudForCleanCapture;
    private CaptureProgressStage stage = CaptureProgressStage.Idle;
    private DateTimeOffset startedUtc;
    private DateTimeOffset stageStartedUtc;
    private int targetWidth;
    private int targetHeight;
    private int originalWidth;
    private int originalHeight;
    private string? presetName;
    private string? activeDofName;
    private int currentFrames;
    private int targetFrames;
    private int stableSamples;
    private int requiredStableSamples;
    private float? measuredFocus;
    private double measuredFps;
    private string? detailText;
    private DateTimeOffset? lastShutterFlashUtc;
    private CaptureToastNotification? activeToast;
    private TimeSpan? lastUpscaleReloadDuration;

    public bool HideHudForCleanCapture
    {
        get
        {
            lock (this.gate)
                return this.hideHudForCleanCapture;
        }
    }

    public bool IsActive
    {
        get
        {
            lock (this.gate)
                return this.isActive;
        }
    }

    public DateTimeOffset? LastShutterFlashUtc
    {
        get
        {
            lock (this.gate)
                return this.lastShutterFlashUtc;
        }
    }

    public CaptureToastNotification? ActiveToast
    {
        get
        {
            lock (this.gate)
                return this.activeToast;
        }
    }

    public TimeSpan? LastUpscaleReloadDuration
    {
        get
        {
            lock (this.gate)
                return this.lastUpscaleReloadDuration;
        }
    }

    public CaptureProgressSnapshot GetSnapshot()
    {
        lock (this.gate)
        {
            return new CaptureProgressSnapshot(
                this.isActive,
                this.hideHudForCleanCapture,
                this.stage,
                this.startedUtc,
                this.stageStartedUtc,
                this.targetWidth,
                this.targetHeight,
                this.originalWidth,
                this.originalHeight,
                this.presetName,
                this.activeDofName,
                this.currentFrames,
                this.targetFrames,
                this.stableSamples,
                this.requiredStableSamples,
                this.measuredFocus,
                this.measuredFps,
                this.lastUpscaleReloadDuration,
                this.detailText);
        }
    }

    public void BeginCapture(int originalWidth, int originalHeight, int targetWidth, int targetHeight, DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (this.gate)
        {
            this.isActive = true;
            this.hideHudForCleanCapture = false;
            this.stage = CaptureProgressStage.Idle;
            this.startedUtc = now;
            this.stageStartedUtc = now;
            this.originalWidth = originalWidth;
            this.originalHeight = originalHeight;
            this.targetWidth = targetWidth;
            this.targetHeight = targetHeight;
            this.presetName = null;
            this.activeDofName = null;
            this.currentFrames = 0;
            this.targetFrames = 0;
            this.stableSamples = 0;
            this.requiredStableSamples = 0;
            this.measuredFocus = null;
            this.measuredFps = 0;
            this.detailText = null;
        }
    }

    public void SetStage(CaptureProgressStage stage, string? detailText = null, DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (this.gate)
        {
            if (stage != this.stage || this.stageStartedUtc == default)
                this.stageStartedUtc = now;
            this.stage = stage;
            this.detailText = detailText;
        }
    }

    public void SetPresetName(string? presetPathOrName)
    {
        string? normalized = null;
        if (!string.IsNullOrWhiteSpace(presetPathOrName))
        {
            var trimmed = presetPathOrName.Trim();
            var fileName = Path.GetFileName(trimmed);
            normalized = string.IsNullOrEmpty(fileName) ? trimmed : fileName;
        }

        lock (this.gate)
            this.presetName = normalized;
    }

    public void UpdateReadiness(
        CaptureProgressStage stage,
        string? activeDofName,
        int currentFrames,
        int targetFrames,
        int stableSamples,
        int requiredStableSamples,
        float? measuredFocus,
        double measuredFps,
        string? detailText,
        DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (this.gate)
        {
            if (stage != this.stage || this.stageStartedUtc == default)
                this.stageStartedUtc = now;
            this.stage = stage;
            this.activeDofName = activeDofName;
            this.currentFrames = currentFrames;
            this.targetFrames = targetFrames;
            this.stableSamples = stableSamples;
            this.requiredStableSamples = requiredStableSamples;
            this.measuredFocus = measuredFocus;
            this.measuredFps = measuredFps;
            this.detailText = detailText;
        }
    }

    public void SetHideHudForCleanCapture(bool hide)
    {
        lock (this.gate)
            this.hideHudForCleanCapture = hide;
    }

    public void RecordUpscaleReloadDuration(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
            return;

        lock (this.gate)
            this.lastUpscaleReloadDuration = duration;
    }

    public void TriggerShutterFlash(DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (this.gate)
            this.lastShutterFlashUtc = now;
    }

    public void ShowToast(
        CaptureToastKind kind,
        string title,
        string detail,
        TimeSpan? duration = null,
        DateTimeOffset? nowUtc = null,
        Guid? historyEntryId = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var resolvedDuration = duration ?? DefaultToastDuration;
        lock (this.gate)
            this.activeToast = new CaptureToastNotification(kind, title, detail, now, resolvedDuration, historyEntryId);
    }

    public void EndCapture()
    {
        lock (this.gate)
        {
            this.isActive = false;
            this.hideHudForCleanCapture = false;
            this.stage = CaptureProgressStage.Idle;
            this.startedUtc = default;
            this.stageStartedUtc = default;
            this.targetWidth = 0;
            this.targetHeight = 0;
            this.originalWidth = 0;
            this.originalHeight = 0;
            this.presetName = null;
            this.activeDofName = null;
            this.currentFrames = 0;
            this.targetFrames = 0;
            this.stableSamples = 0;
            this.requiredStableSamples = 0;
            this.measuredFocus = null;
            this.measuredFps = 0;
            this.detailText = null;
        }
    }
}
