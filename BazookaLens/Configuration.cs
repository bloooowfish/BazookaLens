using System;
using System.Collections.Generic;
using BazookaLens.Capture;
using BazookaLens.Diagnostics;
using BazookaLens.Localization;
using BazookaLens.UI;
using Dalamud.Configuration;

namespace BazookaLens;

[Serializable]
internal sealed class Configuration : IPluginConfiguration
{
    public const int CurrentVersion = 2;
    public const int DefaultJpegQuality = 92;
    public const int MinJpegQuality = 80;
    public const int MaxJpegQuality = 100;
    public const int DefaultShareJpgMaxEdge = 2048;
    public const int LargeShareJpgMaxEdge = 4096;
    public const int MinTargetLongEdge = TargetResolutionSolver.MinTargetLongEdge;
    public const int MaxTargetLongEdge = TargetResolutionSolver.MaxTargetLongEdge;
    public const int DefaultTargetLongEdge = TargetResolutionSolver.DefaultTargetLongEdge;
    public const float MinGuideOpacity = 0.15f;
    public const float MaxGuideOpacity = 1.0f;
    public const float DefaultGuideOpacity = 0.75f;
    public const uint DefaultGuideColorRgba = 0xFFFFFFFFu;
    public const float MinVeilOpacity = 0.0f;
    public const float MaxVeilOpacity = 0.85f;
    public const float DefaultOverlayVeilOpacity = 0.58f;
    public const float DefaultPreviewVeilOpacity = 0.30f;

    public int Version { get; set; } = CurrentVersion;

    public UiLanguage Language { get; set; } = UiLanguage.Auto;

    public CaptureSizeMode SizeMode { get; set; } = CaptureSizeMode.Scale;

    public double Scale { get; set; } = CaptureScalePolicy.DefaultScale;

    public int TargetLongEdge { get; set; } = DefaultTargetLongEdge;

    public int CountdownSeconds { get; set; }

    public List<CaptureProfile> Profiles { get; set; } = [];

    public string? ActiveProfileId { get; set; }

    public string FileNameTemplate { get; set; } = CapturePathTemplate.DefaultTemplate;

    public bool UseDateSubfolder { get; set; }

    public bool EmbedMetadata { get; set; }

    public bool SaveRawCopy { get; set; }

    public int ExtraWaitFrames { get; set; }

    public ReShadeWaitPolicy WaitPolicy { get; set; } = ReShadeWaitPolicy.Auto;

    public bool KeepGameUi { get; set; }

    public bool RegionEnabled { get; set; }

    public CaptureRegion? Region { get; set; }

    public bool AspectLock { get; set; }

    public bool RegionSnapEnabled { get; set; } = true;

    public string? SaveDirectory { get; set; }

    public CaptureImageFormat ImageFormat { get; set; } = CaptureImageFormat.Png;

    public int JpegQuality { get; set; } = DefaultJpegQuality;

    public int ShareJpgMaxEdge { get; set; } = DefaultShareJpgMaxEdge;

    public bool AutoCopyFileOnCapture { get; set; }

    public KeyboardShortcut? Shortcut { get; set; }

    public GuideMode GuideMode { get; set; } = GuideMode.RuleOfThirds;

    public int GridRows { get; set; } = GuideLayout.DefaultGridRows;

    public int GridColumns { get; set; } = GuideLayout.DefaultGridColumns;

    public int GoldenSpiralOrientation { get; set; }

    public float GuideOpacity { get; set; } = DefaultGuideOpacity;

    public uint GuideColorRgba { get; set; } = DefaultGuideColorRgba;

    public float OverlayVeilOpacity { get; set; } = DefaultOverlayVeilOpacity;

    public float PreviewVeilOpacity { get; set; } = DefaultPreviewVeilOpacity;

    public bool ShowCaptureProgressHud { get; set; } = true;

    public bool EnableShutterFlash { get; set; } = true;

    public bool EnableShutterSound { get; set; } = true;

    public bool ShowCompletionToast { get; set; } = true;

    public ToastPosition ToastPosition { get; set; } = ToastPosition.TopCenter;

    public bool ShowToastThumbnail { get; set; } = true;

    public bool MiniBarAutoOpenInGpose { get; set; }

    public bool MiniBarAutoCloseOnLeaveGpose { get; set; } = true;

    public MiniBarDockEdge MiniBarDockEdge { get; set; } = MiniBarDockEdge.Top;

    public float MiniBarOffsetX { get; set; }

    public void MigrateAndSanitize()
    {
        if (this.Version < CurrentVersion)
        {
            // v0/v1 -> v2 idempotent migration: preserve every existing field verbatim
            // while ensuring new v2 fields/collections have valid defaults.
            this.Profiles ??= [];
            if (string.IsNullOrWhiteSpace(this.FileNameTemplate))
                this.FileNameTemplate = CapturePathTemplate.DefaultTemplate;
            this.Version = CurrentVersion;
        }

        this.SanitizeFields();
    }

    public void Sanitize()
    {
        this.MigrateAndSanitize();
    }

    private void SanitizeFields()
    {
        if (!Enum.IsDefined(this.Language))
            this.Language = UiLanguage.Auto;

        if (!Enum.IsDefined(this.SizeMode))
            this.SizeMode = CaptureSizeMode.Scale;

        this.TargetLongEdge = TargetResolutionSolver.ClampTargetLongEdge(this.TargetLongEdge);
        this.CountdownSeconds = CountdownController.SnapSeconds(this.CountdownSeconds);

        this.Profiles ??= [];
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var sanitizedProfiles = new List<CaptureProfile>(this.Profiles.Count);
        foreach (var profile in this.Profiles)
        {
            if (profile is null)
                continue;

            profile.Sanitize();
            if (!seenIds.Add(profile.Id))
            {
                profile.Id = Guid.NewGuid().ToString("N");
                seenIds.Add(profile.Id);
            }

            sanitizedProfiles.Add(profile);
        }

        this.Profiles = sanitizedProfiles;
        if (string.IsNullOrWhiteSpace(this.ActiveProfileId) || !seenIds.Contains(this.ActiveProfileId.Trim()))
            this.ActiveProfileId = null;
        else
            this.ActiveProfileId = this.ActiveProfileId.Trim();

        this.FileNameTemplate = string.IsNullOrWhiteSpace(this.FileNameTemplate)
            ? CapturePathTemplate.DefaultTemplate
            : this.FileNameTemplate.Trim();
        if (this.FileNameTemplate.Length > CapturePathTemplate.MaxTemplateLength)
            this.FileNameTemplate = this.FileNameTemplate[..CapturePathTemplate.MaxTemplateLength].Trim();

        this.ExtraWaitFrames = Math.Clamp(this.ExtraWaitFrames, 0, ReShadeCaptureReadiness.MaxExtraFrames);
        if (!Enum.IsDefined(this.WaitPolicy))
            this.WaitPolicy = ReShadeWaitPolicy.Auto;

        this.Scale = CaptureScalePolicy.Normalize(this.Scale);
        if (!CaptureScalePolicy.IsValid(this.Scale, out _))
            this.Scale = CaptureScalePolicy.DefaultScale;

        if (!Enum.IsDefined(this.GuideMode))
            this.GuideMode = GuideMode.RuleOfThirds;

        this.GridRows = GuideLayout.ClampGridDivision(this.GridRows);
        this.GridColumns = GuideLayout.ClampGridDivision(this.GridColumns);
        this.GoldenSpiralOrientation = Math.Clamp(this.GoldenSpiralOrientation, 0, 3);
        this.GuideOpacity = SanitizeFloat(this.GuideOpacity, MinGuideOpacity, MaxGuideOpacity, DefaultGuideOpacity);
        this.OverlayVeilOpacity = SanitizeFloat(this.OverlayVeilOpacity, MinVeilOpacity, MaxVeilOpacity, DefaultOverlayVeilOpacity);
        this.PreviewVeilOpacity = SanitizeFloat(this.PreviewVeilOpacity, MinVeilOpacity, MaxVeilOpacity, DefaultPreviewVeilOpacity);

        if (!Enum.IsDefined(this.ImageFormat))
            this.ImageFormat = CaptureImageFormat.Png;

        this.JpegQuality = Math.Clamp(this.JpegQuality, MinJpegQuality, MaxJpegQuality);
        this.ShareJpgMaxEdge = this.ShareJpgMaxEdge == LargeShareJpgMaxEdge
            ? LargeShareJpgMaxEdge
            : DefaultShareJpgMaxEdge;

        if (!Enum.IsDefined(this.ToastPosition))
            this.ToastPosition = ToastPosition.TopCenter;

        if (!Enum.IsDefined(this.MiniBarDockEdge))
            this.MiniBarDockEdge = MiniBarDockEdge.Top;

        if (float.IsNaN(this.MiniBarOffsetX) || float.IsInfinity(this.MiniBarOffsetX))
            this.MiniBarOffsetX = 0f;
    }

    private static float SanitizeFloat(float value, float min, float max, float fallback)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
            return fallback;

        return Math.Clamp(value, min, max);
    }

    public void Save()
    {
        this.Sanitize();
        PluginServices.PluginInterface.SavePluginConfig(this);
    }
}
