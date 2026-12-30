using System;
using BazookaLens.Capture;
using BazookaLens.Diagnostics;
using BazookaLens.UI;
using Dalamud.Configuration;

namespace BazookaLens;

[Serializable]
internal sealed class Configuration : IPluginConfiguration
{
    public const int DefaultJpegQuality = 92;
    public const int MinJpegQuality = 80;
    public const int MaxJpegQuality = 100;
    public const int DefaultShareJpgMaxEdge = 2048;
    public const int LargeShareJpgMaxEdge = 4096;

    public int Version { get; set; }

    public double Scale { get; set; } = CaptureScalePolicy.DefaultScale;

    public int ExtraWaitFrames { get; set; }

    public ReShadeWaitPolicy WaitPolicy { get; set; } = ReShadeWaitPolicy.Auto;

    public bool RegionEnabled { get; set; }

    public CaptureRegion? Region { get; set; }

    public string? SaveDirectory { get; set; }

    public CaptureImageFormat ImageFormat { get; set; } = CaptureImageFormat.Png;

    public int JpegQuality { get; set; } = DefaultJpegQuality;

    public int ShareJpgMaxEdge { get; set; } = DefaultShareJpgMaxEdge;

    public bool AutoCopyFileOnCapture { get; set; }

    public KeyboardShortcut? Shortcut { get; set; }

    public GuideMode GuideMode { get; set; } = GuideMode.RuleOfThirds;

    public int GridRows { get; set; } = GuideLayout.DefaultGridRows;

    public int GridColumns { get; set; } = GuideLayout.DefaultGridColumns;

    public bool ShowCaptureProgressHud { get; set; } = true;

    public bool EnableShutterFlash { get; set; } = true;

    public bool EnableShutterSound { get; set; } = true;

    public bool ShowCompletionToast { get; set; } = true;

    public void Sanitize()
    {
        this.ExtraWaitFrames = Math.Clamp(this.ExtraWaitFrames, 0, ReShadeCaptureReadiness.MaxExtraFrames);
        if (!Enum.IsDefined(this.WaitPolicy))
            this.WaitPolicy = ReShadeWaitPolicy.Auto;

        this.Scale = CaptureScalePolicy.Normalize(this.Scale);
        if (!CaptureScalePolicy.IsValid(this.Scale, out _))
            this.Scale = CaptureScalePolicy.DefaultScale;

        this.GridRows = GuideLayout.ClampGridDivision(this.GridRows);
        this.GridColumns = GuideLayout.ClampGridDivision(this.GridColumns);
        if (!Enum.IsDefined(this.ImageFormat))
            this.ImageFormat = CaptureImageFormat.Png;

        this.JpegQuality = Math.Clamp(this.JpegQuality, MinJpegQuality, MaxJpegQuality);
        this.ShareJpgMaxEdge = this.ShareJpgMaxEdge == LargeShareJpgMaxEdge
            ? LargeShareJpgMaxEdge
            : DefaultShareJpgMaxEdge;
    }

    public void Save()
    {
        this.Sanitize();
        PluginServices.PluginInterface.SavePluginConfig(this);
    }
}
