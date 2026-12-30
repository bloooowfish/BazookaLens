using System;
using System.Globalization;
using System.IO;
using BazookaLens.Capture;
using BazookaLens.Diagnostics;

namespace BazookaLens.UI.State;

internal sealed class CaptureDraftState
{
    private readonly Func<string> defaultDirectoryProvider;

    public string CustomScaleText { get; set; }

    public string? ScaleError { get; private set; }

    public bool IsScaleDraftDirty { get; private set; }

    public int TargetLongEdgeDraft { get; set; }

    public bool IsTargetLongEdgeDraftDirty { get; private set; }

    public string FileNameTemplateDraft { get; set; }

    public bool IsFileNameTemplateDraftDirty { get; private set; }

    public string NewProfileNameDraft { get; set; } = string.Empty;

    public string SavePathDraft { get; set; }

    public string? SavePathError { get; set; }

    public bool IsSavePathDraftDirty { get; private set; }

    public CaptureRegion? LastSyncedRegion { get; private set; }

    public int RegionDraftX { get; set; }

    public int RegionDraftY { get; set; }

    public int RegionDraftW { get; set; }

    public int RegionDraftH { get; set; }

    public bool IsRegionDraftDirty { get; private set; }

    public int GridRowsDraft { get; set; }

    public int GridColumnsDraft { get; set; }

    public bool IsGridDraftDirty { get; private set; }

    public int ExtraWaitFramesDraft { get; set; }

    public bool IsExtraWaitDraftDirty { get; private set; }

    public CaptureDraftState(
        Configuration configuration,
        CapturePathService pathService,
        Func<string>? defaultDirectoryProvider = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(pathService);

        this.defaultDirectoryProvider = defaultDirectoryProvider ?? pathService.GetScreenshotDirectory;
        this.CustomScaleText = FormatScale(configuration.Scale);
        this.TargetLongEdgeDraft = TargetResolutionSolver.ClampTargetLongEdge(configuration.TargetLongEdge);
        this.FileNameTemplateDraft = string.IsNullOrWhiteSpace(configuration.FileNameTemplate)
            ? CapturePathTemplate.DefaultTemplate
            : configuration.FileNameTemplate;
        this.SavePathDraft = configuration.SaveDirectory ?? this.defaultDirectoryProvider();
        this.GridRowsDraft = configuration.GridRows;
        this.GridColumnsDraft = configuration.GridColumns;
        this.ExtraWaitFramesDraft = configuration.ExtraWaitFrames;
    }

    public static string FormatScale(double scale)
    {
        return scale.ToString("0.00", CultureInfo.InvariantCulture);
    }

    public static bool TryParseScaleDraft(string text, double maxSafeScale, out double scale, out string? error)
    {
        scale = 0;
        error = null;
        var trimmed = text.Trim();
        var decimalIndex = trimmed.IndexOf('.', StringComparison.Ordinal);
        if (decimalIndex >= 0 && trimmed.Length - decimalIndex - 1 > 2)
        {
            error = "Scale accepts up to two decimal places.";
            return false;
        }

        if (!double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out scale))
        {
            error = "Scale must be a number.";
            return false;
        }

        scale = CaptureScalePolicy.Normalize(scale);
        if (!CaptureScalePolicy.IsValid(scale, out error))
            return false;

        if (Math.Abs(scale - 1.0) > double.Epsilon && CaptureScalePolicy.ExceedsSafeScale(scale, maxSafeScale))
        {
            error = $"Scale exceeds the {ResizeProbeService.MaxDeviceRouteDimension}px device limit for this viewport (max {FormatScale(maxSafeScale)}x).";
            return false;
        }

        return true;
    }

    public static CaptureRegion ResolveRegionForActivation(
        CaptureRegion? existingRegion,
        bool regionCurrentlyEnabled,
        int viewportWidth,
        int viewportHeight)
    {
        if (regionCurrentlyEnabled)
            return RegionSelectionDefaults.CreateCenteredOrClampExisting(existingRegion, viewportWidth, viewportHeight);

        var fullFrame = CaptureRegion.Full(viewportWidth, viewportHeight);
        return existingRegion is null || existingRegion.Value == fullFrame
            ? RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight)
            : RegionSelectionDefaults.ClampRegion(existingRegion.Value, viewportWidth, viewportHeight);
    }

    public bool ValidateScaleDraft(double maxSafeScale, CaptureUiState? captureUiState = null)
    {
        this.IsScaleDraftDirty = true;
        if (TryParseScaleDraft(this.CustomScaleText, maxSafeScale, out _, out var error))
        {
            this.ScaleError = null;
            if (captureUiState is not null)
                captureUiState.HasInvalidScaleDraft = false;
            return true;
        }

        this.ScaleError = error;
        if (captureUiState is not null)
            captureUiState.HasInvalidScaleDraft = true;
        return false;
    }

    public void RevalidateScaleDraftIfError(double maxSafeScale, CaptureUiState? captureUiState = null)
    {
        if (this.IsScaleDraftDirty && this.ScaleError is not null)
            this.ValidateScaleDraft(maxSafeScale, captureUiState);
    }

    public bool TryCommitScaleDraft(
        Configuration configuration,
        double maxSafeScale,
        CaptureUiState? captureUiState = null,
        Action? saveConfiguration = null)
    {
        if (!TryParseScaleDraft(this.CustomScaleText, maxSafeScale, out var scale, out var error))
        {
            this.ScaleError = error;
            if (captureUiState is not null)
                captureUiState.HasInvalidScaleDraft = true;
            return false;
        }

        configuration.Scale = scale;
        (saveConfiguration ?? configuration.Save)();
        this.CustomScaleText = FormatScale(configuration.Scale);
        this.ScaleError = null;
        this.IsScaleDraftDirty = false;
        if (captureUiState is not null)
            captureUiState.HasInvalidScaleDraft = false;
        return true;
    }

    public void SyncScaleFromConfiguration(double scale, CaptureUiState? captureUiState = null)
    {
        this.CustomScaleText = FormatScale(scale);
        this.ScaleError = null;
        this.IsScaleDraftDirty = false;
        if (captureUiState is not null)
            captureUiState.HasInvalidScaleDraft = false;
    }

    public void SyncTargetLongEdgeIfClean(Configuration configuration)
    {
        if (!this.IsTargetLongEdgeDraftDirty)
            this.TargetLongEdgeDraft = TargetResolutionSolver.ClampTargetLongEdge(configuration.TargetLongEdge);
    }

    public void SyncTargetLongEdgeFromConfiguration(int targetLongEdge)
    {
        this.TargetLongEdgeDraft = TargetResolutionSolver.ClampTargetLongEdge(targetLongEdge);
        this.IsTargetLongEdgeDraftDirty = false;
    }

    public void MarkTargetLongEdgeEdited()
    {
        this.IsTargetLongEdgeDraftDirty = true;
    }

    public void CommitTargetLongEdgeDraft(Configuration configuration, Action? saveConfiguration = null)
    {
        var clamped = TargetResolutionSolver.ClampTargetLongEdge(this.TargetLongEdgeDraft);
        configuration.TargetLongEdge = clamped;
        (saveConfiguration ?? configuration.Save)();
        this.TargetLongEdgeDraft = clamped;
        this.IsTargetLongEdgeDraftDirty = false;
    }

    public void SyncFileNameTemplateIfClean(Configuration configuration)
    {
        if (!this.IsFileNameTemplateDraftDirty)
        {
            this.FileNameTemplateDraft = string.IsNullOrWhiteSpace(configuration.FileNameTemplate)
                ? CapturePathTemplate.DefaultTemplate
                : configuration.FileNameTemplate;
        }
    }

    public void MarkFileNameTemplateEdited()
    {
        this.IsFileNameTemplateDraftDirty = true;
    }

    public void CommitFileNameTemplateDraft(Configuration configuration, Action? saveConfiguration = null)
    {
        var normalized = string.IsNullOrWhiteSpace(this.FileNameTemplateDraft)
            ? CapturePathTemplate.DefaultTemplate
            : this.FileNameTemplateDraft.Trim();
        if (normalized.Length > CapturePathTemplate.MaxTemplateLength)
            normalized = normalized[..CapturePathTemplate.MaxTemplateLength].Trim();

        configuration.FileNameTemplate = normalized;
        (saveConfiguration ?? configuration.Save)();
        this.FileNameTemplateDraft = configuration.FileNameTemplate;
        this.IsFileNameTemplateDraftDirty = false;
    }

    public void ResetFileNameTemplate(Configuration configuration, Action? saveConfiguration = null)
    {
        configuration.FileNameTemplate = CapturePathTemplate.DefaultTemplate;
        (saveConfiguration ?? configuration.Save)();
        this.FileNameTemplateDraft = configuration.FileNameTemplate;
        this.IsFileNameTemplateDraftDirty = false;
    }

    public void SyncAllFromConfiguration(Configuration configuration, CaptureUiState? captureUiState = null)
    {
        this.SyncScaleFromConfiguration(configuration.Scale, captureUiState);
        this.SyncTargetLongEdgeFromConfiguration(configuration.TargetLongEdge);
        if (configuration.Region is { } region)
            this.SyncRegion(region);
        else
            this.ClearRegionSync();
        this.GridRowsDraft = configuration.GridRows;
        this.GridColumnsDraft = configuration.GridColumns;
        this.IsGridDraftDirty = false;
        this.ExtraWaitFramesDraft = configuration.ExtraWaitFrames;
        this.IsExtraWaitDraftDirty = false;
        this.FileNameTemplateDraft = string.IsNullOrWhiteSpace(configuration.FileNameTemplate)
            ? CapturePathTemplate.DefaultTemplate
            : configuration.FileNameTemplate;
        this.IsFileNameTemplateDraftDirty = false;
    }

    public void MarkSavePathEdited()
    {
        this.IsSavePathDraftDirty = true;
        this.SavePathError = null;
    }

    public bool CommitSavePathDraft(
        Configuration configuration,
        CapturePathService pathService,
        Action<string>? ensureDirectory = null,
        Action? saveConfiguration = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(this.SavePathDraft))
            {
                configuration.SaveDirectory = null;
                this.SavePathDraft = this.defaultDirectoryProvider();
            }
            else
            {
                (ensureDirectory ?? (static path => Directory.CreateDirectory(path)))(this.SavePathDraft);
                configuration.SaveDirectory = this.SavePathDraft;
            }

            (saveConfiguration ?? configuration.Save)();
            this.SavePathError = null;
            this.IsSavePathDraftDirty = false;
            return true;
        }
        catch (Exception ex)
        {
            this.SavePathError = ex.Message;
            return false;
        }
    }

    public void UseDefaultSavePath(
        Configuration configuration,
        CapturePathService pathService,
        Action? saveConfiguration = null)
    {
        configuration.SaveDirectory = null;
        (saveConfiguration ?? configuration.Save)();
        this.SavePathDraft = this.defaultDirectoryProvider();
        this.SavePathError = null;
        this.IsSavePathDraftDirty = false;
    }

    public void RevertSavePathDraft(Configuration configuration, CapturePathService pathService)
    {
        this.SavePathDraft = configuration.SaveDirectory ?? this.defaultDirectoryProvider();
        this.SavePathError = null;
        this.IsSavePathDraftDirty = false;
    }

    public void SyncRegionIfClean(CaptureRegion displayRegion, bool regionEnabled)
    {
        if ((!this.IsRegionDraftDirty || !regionEnabled) && this.LastSyncedRegion != displayRegion)
            this.SyncRegion(displayRegion);
    }

    public void SyncRegion(CaptureRegion region)
    {
        this.RegionDraftX = region.X;
        this.RegionDraftY = region.Y;
        this.RegionDraftW = region.Width;
        this.RegionDraftH = region.Height;
        this.LastSyncedRegion = region;
        this.IsRegionDraftDirty = false;
    }

    public void MarkRegionEdited()
    {
        this.IsRegionDraftDirty = true;
    }

    public void ClearRegionSync()
    {
        this.IsRegionDraftDirty = false;
        this.LastSyncedRegion = null;
    }

    public CaptureRegion CommitRegionDraft(
        Configuration configuration,
        int viewportWidth,
        int viewportHeight,
        Action? saveConfiguration = null)
    {
        var clamped = RegionSelectionDefaults.ClampRegion(
            new CaptureRegion(
                this.RegionDraftX,
                this.RegionDraftY,
                Math.Max(1, this.RegionDraftW),
                Math.Max(1, this.RegionDraftH)),
            viewportWidth,
            viewportHeight);
        configuration.Region = clamped;
        configuration.RegionEnabled = true;
        (saveConfiguration ?? configuration.Save)();
        this.SyncRegion(clamped);
        return clamped;
    }

    public void SyncGridIfClean(Configuration configuration)
    {
        if (!this.IsGridDraftDirty)
        {
            this.GridRowsDraft = configuration.GridRows;
            this.GridColumnsDraft = configuration.GridColumns;
        }
    }

    public void MarkGridEdited()
    {
        this.IsGridDraftDirty = true;
    }

    public void CommitGridDraft(Configuration configuration, Action? saveConfiguration = null)
    {
        var rows = GuideLayout.ClampGridDivision(this.GridRowsDraft);
        var columns = GuideLayout.ClampGridDivision(this.GridColumnsDraft);
        configuration.GridRows = rows;
        configuration.GridColumns = columns;
        (saveConfiguration ?? configuration.Save)();
        this.GridRowsDraft = rows;
        this.GridColumnsDraft = columns;
        this.IsGridDraftDirty = false;
    }

    public void SyncExtraWaitIfClean(Configuration configuration)
    {
        if (!this.IsExtraWaitDraftDirty)
            this.ExtraWaitFramesDraft = configuration.ExtraWaitFrames;
    }

    public void MarkExtraWaitEdited()
    {
        this.IsExtraWaitDraftDirty = true;
    }

    public void CommitExtraWaitDraft(Configuration configuration, Action? saveConfiguration = null)
    {
        var clamped = Math.Clamp(this.ExtraWaitFramesDraft, 0, ReShadeCaptureReadiness.MaxExtraFrames);
        configuration.ExtraWaitFrames = clamped;
        (saveConfiguration ?? configuration.Save)();
        this.ExtraWaitFramesDraft = clamped;
        this.IsExtraWaitDraftDirty = false;
    }

    public void ResetExtraWait(Configuration configuration, Action? saveConfiguration = null)
    {
        configuration.ExtraWaitFrames = 0;
        (saveConfiguration ?? configuration.Save)();
        this.ExtraWaitFramesDraft = 0;
        this.IsExtraWaitDraftDirty = false;
    }

    public void CommitPendingDraftsBeforeShoot(
        Configuration configuration,
        CapturePathService pathService,
        CaptureUiState captureUiState,
        int viewportWidth,
        int viewportHeight,
        double maxSafeScale,
        Action<string>? ensureDirectory = null,
        Action? saveConfiguration = null)
    {
        if (configuration.SizeMode == CaptureSizeMode.TargetLongEdge)
        {
            if (this.IsTargetLongEdgeDraftDirty)
                this.CommitTargetLongEdgeDraft(configuration, saveConfiguration);
        }
        else if (this.IsScaleDraftDirty || !string.Equals(this.CustomScaleText, FormatScale(configuration.Scale), StringComparison.Ordinal))
        {
            this.TryCommitScaleDraft(configuration, maxSafeScale, captureUiState, saveConfiguration);
        }

        if (this.IsSavePathDraftDirty)
            this.CommitSavePathDraft(configuration, pathService, ensureDirectory, saveConfiguration);

        if (this.IsFileNameTemplateDraftDirty)
            this.CommitFileNameTemplateDraft(configuration, saveConfiguration);

        if (configuration.RegionEnabled && this.IsRegionDraftDirty)
            this.CommitRegionDraft(configuration, viewportWidth, viewportHeight, saveConfiguration);

        if (this.IsGridDraftDirty)
            this.CommitGridDraft(configuration, saveConfiguration);

        if (this.IsExtraWaitDraftDirty)
            this.CommitExtraWaitDraft(configuration, saveConfiguration);
    }

    public void ResetMainWindowDraftsOnClose(Configuration configuration, CaptureUiState captureUiState)
    {
        captureUiState.HasInvalidScaleDraft = false;
        this.CustomScaleText = FormatScale(configuration.Scale);
        this.ScaleError = null;
        this.IsScaleDraftDirty = false;
        this.TargetLongEdgeDraft = TargetResolutionSolver.ClampTargetLongEdge(configuration.TargetLongEdge);
        this.IsTargetLongEdgeDraftDirty = false;
        this.NewProfileNameDraft = string.Empty;
        this.IsRegionDraftDirty = false;
        this.LastSyncedRegion = null;
        this.IsGridDraftDirty = false;
        this.GridRowsDraft = configuration.GridRows;
        this.GridColumnsDraft = configuration.GridColumns;
    }

    public void ResetSettingsWindowDraftsOnClose(Configuration configuration, CapturePathService pathService)
    {
        if (this.SavePathError is not null)
        {
            this.SavePathDraft = configuration.SaveDirectory ?? this.defaultDirectoryProvider();
            this.SavePathError = null;
            this.IsSavePathDraftDirty = false;
        }

        this.IsFileNameTemplateDraftDirty = false;
        this.FileNameTemplateDraft = string.IsNullOrWhiteSpace(configuration.FileNameTemplate)
            ? CapturePathTemplate.DefaultTemplate
            : configuration.FileNameTemplate;

        this.IsExtraWaitDraftDirty = false;
        this.ExtraWaitFramesDraft = configuration.ExtraWaitFrames;
    }
}
