using BazookaLens.Capture;
using BazookaLens.Diagnostics;

namespace BazookaLens.Tests;

public sealed class CaptureSettingsProviderTests
{
    [Fact]
    public void BuildsDefaultShootOptionsFromConfiguration()
    {
        var config = new Configuration();
        var provider = new CaptureSettingsProvider(config);

        var options = provider.CreateShootOptions(scaleOverride: null);

        Assert.Equal(CaptureTiming.AfterImGui, options.Timing);
        Assert.True(options.HideGameUi);
        Assert.Null(options.Region);
        Assert.Equal(2.0, options.Scale);
        Assert.Equal(ReShadeWaitPolicy.Auto, options.WaitPolicy);
    }

    [Fact]
    public void UsesStoredRegionWhenEnabled()
    {
        var config = new Configuration
        {
            RegionEnabled = true,
            Region = new CaptureRegion(100, 100, 400, 300),
        };
        var provider = new CaptureSettingsProvider(config);

        var options = provider.CreateShootOptions(scaleOverride: null);

        Assert.Equal(new CaptureRegion(100, 100, 400, 300), options.Region);
    }

    [Fact]
    public void FullFramePreservesStoredRegionButDoesNotUseIt()
    {
        var config = new Configuration
        {
            RegionEnabled = false,
            Region = new CaptureRegion(100, 100, 400, 300),
        };
        var provider = new CaptureSettingsProvider(config);

        var options = provider.CreateShootOptions(scaleOverride: null);

        Assert.Null(options.Region);
        Assert.Equal(new CaptureRegion(100, 100, 400, 300), config.Region);
    }

    [Fact]
    public void ScaleOverrideDoesNotPersistToConfiguration()
    {
        var config = new Configuration { Scale = 2.0 };
        var provider = new CaptureSettingsProvider(config);

        var options = provider.CreateShootOptions(scaleOverride: 1.5);

        Assert.Equal(1.5, options.Scale);
        Assert.Equal(2.0, config.Scale);
    }

    [Fact]
    public void SettingsSnapshotIncludesImageFormat()
    {
        var config = new Configuration { ImageFormat = CaptureImageFormat.Bmp };
        var provider = new CaptureSettingsProvider(config);

        var settings = provider.CreateSettings();

        Assert.Equal(CaptureImageFormat.Bmp, settings.ImageFormat);
    }

    [Fact]
    public void AdditionalWaitIsSnapshottedForTheShot()
    {
        var config = new Configuration { ExtraWaitFrames = 42 };
        var options = new CaptureSettingsProvider(config).CreateShootOptions(null);
        config.ExtraWaitFrames = 100;
        Assert.Equal(42, options.ExtraWaitFrames);
    }

    [Fact]
    public void WaitPolicyIsSnapshottedForTheShot()
    {
        var config = new Configuration { WaitPolicy = ReShadeWaitPolicy.Fast };
        var options = new CaptureSettingsProvider(config).CreateShootOptions(null);
        config.WaitPolicy = ReShadeWaitPolicy.Long;
        Assert.Equal(ReShadeWaitPolicy.Fast, options.WaitPolicy);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void KeepGameUiInvertsHideGameUiInShootOptions(bool keepGameUi, bool expectedHideGameUi)
    {
        var config = new Configuration { KeepGameUi = keepGameUi };
        var provider = new CaptureSettingsProvider(config);

        var options = provider.CreateShootOptions(scaleOverride: null);

        Assert.Equal(expectedHideGameUi, options.HideGameUi);
        Assert.Equal(CaptureTiming.AfterImGui, options.Timing);
    }

    [Fact]
    public void ViewportOverloadResolvesTargetLongEdgeClampedToMaxSafeScaleAndPropagatesRawCopyAndContext()
    {
        var config = new Configuration
        {
            SizeMode = CaptureSizeMode.TargetLongEdge,
            TargetLongEdge = 5120,
            RegionEnabled = true,
            Region = new CaptureRegion(960, 330, 1920, 1500),
            SaveRawCopy = true,
        };
        var provider = new CaptureSettingsProvider(config);

        var options = provider.CreateShootOptions(
            viewportWidth: 3840,
            viewportHeight: 2160,
            zoneName: "Limsa Lominsa",
            presetName: "Studio.ini");

        Assert.Equal(2.13, options.Scale, precision: 6);
        Assert.Equal(config.Region, options.Region);
        Assert.True(options.SaveRawCopy);
        Assert.Equal("Limsa Lominsa", options.ZoneName);
        Assert.Equal("Studio.ini", options.PresetName);

        // Explicit scale override beats TargetLongEdge.
        var overridden = provider.CreateShootOptions(
            viewportWidth: 3840,
            viewportHeight: 2160,
            scaleOverride: 1.5);
        Assert.Equal(1.5, overridden.Scale, precision: 6);
    }

    [Fact]
    public void ProfileOverrideUsesProfileSettingsAndDenormalizedRegionWithoutMutatingConfiguration()
    {
        var config = new Configuration
        {
            SizeMode = CaptureSizeMode.Scale,
            Scale = 2.0,
            RegionEnabled = false,
            WaitPolicy = ReShadeWaitPolicy.Auto,
            SaveRawCopy = false,
        };
        var profile = new CaptureProfile
        {
            Name = "Portrait",
            SizeMode = CaptureSizeMode.TargetLongEdge,
            TargetLongEdge = 3840,
            RegionEnabled = true,
            NormalizedRegion = new NormalizedRegion(0.25f, 0.125f, 0.50f, 0.75f),
            WaitPolicy = ReShadeWaitPolicy.Long,
            SaveRawCopy = true,
            ImageFormat = CaptureImageFormat.Jpeg,
        };

        var provider = new CaptureSettingsProvider(config);
        var options = provider.CreateShootOptions(
            viewportWidth: 2560,
            viewportHeight: 1440,
            profileOverride: profile);

        // Denormalized region on 2560x1440 is 1280x1080 -> long edge 1280 -> 3840/1280 = 3.00x (<= 3.20 max safe).
        Assert.Equal(new CaptureRegion(640, 180, 1280, 1080), options.Region);
        Assert.Equal(3.00, options.Scale, precision: 6);
        Assert.Equal(ReShadeWaitPolicy.Long, options.WaitPolicy);
        Assert.True(options.SaveRawCopy);
        Assert.Equal(CaptureImageFormat.Jpeg, provider.ResolveImageFormat(profile));

        // Configuration remained untouched.
        Assert.Equal(CaptureSizeMode.Scale, config.SizeMode);
        Assert.False(config.RegionEnabled);
        Assert.False(config.SaveRawCopy);
    }
}
