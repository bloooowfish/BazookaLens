using System;
using BazookaLens.Capture;
using BazookaLens.UI;
using Dalamud.Configuration;

namespace BazookaLens;

[Serializable]
internal sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; }

    public double Scale { get; set; } = CaptureScalePolicy.DefaultScale;

    public int ExtraWaitFrames { get; set; }

    public bool RegionEnabled { get; set; }

    public CaptureRegion? Region { get; set; }

    public string? SaveDirectory { get; set; }

    public CaptureImageFormat ImageFormat { get; set; } = CaptureImageFormat.Png;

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
        this.ExtraWaitFrames = Math.Clamp(this.ExtraWaitFrames, 0, Diagnostics.ReShadeCaptureReadiness.MaxExtraFrames);
        this.Scale = CaptureScalePolicy.Normalize(this.Scale);
        if (!CaptureScalePolicy.IsValid(this.Scale, out _))
            this.Scale = CaptureScalePolicy.DefaultScale;

        this.GridRows = GuideLayout.ClampGridDivision(this.GridRows);
        this.GridColumns = GuideLayout.ClampGridDivision(this.GridColumns);
        if (!Enum.IsDefined(this.ImageFormat))
            this.ImageFormat = CaptureImageFormat.Png;
    }

    public void Save()
    {
        this.Sanitize();
        PluginServices.PluginInterface.SavePluginConfig(this);
    }
}
