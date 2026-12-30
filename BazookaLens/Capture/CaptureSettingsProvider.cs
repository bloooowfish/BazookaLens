namespace BazookaLens.Capture;

internal sealed class CaptureSettingsProvider
{
    private readonly Configuration configuration;

    public CaptureSettingsProvider(Configuration configuration)
    {
        this.configuration = configuration;
    }

    public string? ConfiguredSaveDirectory => this.configuration.SaveDirectory;

    public CaptureImageFormat ResolveImageFormat(CaptureProfile? profileOverride = null)
    {
        return profileOverride?.ImageFormat ?? this.configuration.ImageFormat;
    }

    public CaptureProfile? FindProfileByName(string? profileName)
    {
        return CaptureProfile.FindByName(this.configuration.Profiles, profileName);
    }

    public CaptureOptions CreateShootOptions(double? scaleOverride)
    {
        var scale = CaptureScalePolicy.NormalizeOrThrow(scaleOverride ?? this.configuration.Scale);
        var region = this.configuration.RegionEnabled ? this.configuration.Region : null;
        return new CaptureOptions(
            CaptureTiming.AfterImGui,
            HideGameUi: !this.configuration.KeepGameUi,
            region,
            scale,
            this.configuration.ExtraWaitFrames,
            this.configuration.WaitPolicy,
            SaveRawCopy: this.configuration.SaveRawCopy);
    }

    public CaptureOptions CreateShootOptions(
        int viewportWidth,
        int viewportHeight,
        double? scaleOverride = null,
        CaptureProfile? profileOverride = null,
        string? zoneName = null,
        string? presetName = null)
    {
        var sizeMode = profileOverride?.SizeMode ?? this.configuration.SizeMode;
        var configuredScale = profileOverride?.Scale ?? this.configuration.Scale;
        var targetLongEdge = profileOverride?.TargetLongEdge ?? this.configuration.TargetLongEdge;
        var regionEnabled = profileOverride?.RegionEnabled ?? this.configuration.RegionEnabled;
        var region = profileOverride is not null
            ? profileOverride.ResolveRegionForViewport(viewportWidth, viewportHeight)
            : (regionEnabled ? this.configuration.Region : null);
        var waitPolicy = profileOverride?.WaitPolicy ?? this.configuration.WaitPolicy;
        var saveRawCopy = profileOverride?.SaveRawCopy ?? this.configuration.SaveRawCopy;

        double effectiveScale;
        if (scaleOverride is { } explicitScale)
        {
            effectiveScale = CaptureScalePolicy.NormalizeOrThrow(explicitScale);
        }
        else if (sizeMode == CaptureSizeMode.TargetLongEdge)
        {
            var solved = TargetResolutionSolver.Solve(
                viewportWidth,
                viewportHeight,
                regionEnabled,
                region,
                targetLongEdge);
            effectiveScale = solved.EffectiveScale;
        }
        else
        {
            effectiveScale = CaptureScalePolicy.NormalizeOrThrow(configuredScale);
        }

        return new CaptureOptions(
            CaptureTiming.AfterImGui,
            HideGameUi: !this.configuration.KeepGameUi,
            region,
            effectiveScale,
            this.configuration.ExtraWaitFrames,
            waitPolicy,
            SaveRawCopy: saveRawCopy,
            Metadata: null,
            ZoneName: zoneName,
            PresetName: presetName);
    }

    public CaptureSettings CreateSettings()
    {
        return new CaptureSettings(
            this.configuration.Scale,
            this.configuration.RegionEnabled,
            this.configuration.Region,
            this.configuration.SaveDirectory,
            this.configuration.ImageFormat);
    }
}
