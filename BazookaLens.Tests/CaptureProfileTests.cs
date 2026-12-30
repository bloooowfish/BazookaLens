using System.Text.Json;
using BazookaLens.Capture;
using BazookaLens.Diagnostics;
using BazookaLens.UI;

namespace BazookaLens.Tests;

public sealed class CaptureProfileTests
{
    [Fact]
    public void NormalizedRegionPreservesRelativeFramingAcrossViewportResizes()
    {
        // Centered 50% width x 75% height region on 1920x1080.
        var original = new CaptureRegion(480, 135, 960, 810);
        var normalized = NormalizedRegion.FromCaptureRegion(original, 1920, 1080);

        Assert.Equal(0.25f, normalized.X, precision: 4);
        Assert.Equal(0.125f, normalized.Y, precision: 4);
        Assert.Equal(0.50f, normalized.Width, precision: 4);
        Assert.Equal(0.75f, normalized.Height, precision: 4);

        // Resized to 2560x1440: exact proportional framing preserved.
        var on1440p = normalized.ToCaptureRegion(2560, 1440);
        Assert.Equal(new CaptureRegion(640, 180, 1280, 1080), on1440p);

        // Resized to 3840x2160: exact proportional framing preserved.
        var on4K = normalized.ToCaptureRegion(3840, 2160);
        Assert.Equal(new CaptureRegion(960, 270, 1920, 1620), on4K);

        // Resized down to 1280x720: exact proportional framing preserved.
        var on720p = normalized.ToCaptureRegion(1280, 720);
        Assert.Equal(new CaptureRegion(320, 90, 640, 540), on720p);
    }

    [Fact]
    public void NormalizedRegionPreservesFlushRightAndBottomEdgesAcrossResizes()
    {
        var rightEdge = new CaptureRegion(960, 540, 960, 540);
        var normalized = NormalizedRegion.FromCaptureRegion(rightEdge, 1920, 1080);

        var on2560 = normalized.ToCaptureRegion(2560, 1440);
        Assert.Equal(2560, on2560.X + on2560.Width);
        Assert.Equal(1440, on2560.Y + on2560.Height);
    }

    [Fact]
    public void NormalizedRegionSanitizeRecoversFromInvalidFloatsAndOverflow()
    {
        var nan = new NormalizedRegion(float.NaN, 0.2f, 0.5f, 0.5f).Sanitize();
        Assert.Equal(NormalizedRegion.DefaultCentered, nan);

        var inf = new NormalizedRegion(0.1f, float.PositiveInfinity, 0.5f, 0.5f).Sanitize();
        Assert.Equal(NormalizedRegion.DefaultCentered, inf);

        var outOfBounds = new NormalizedRegion(0.8f, 0.9f, 0.9f, 0.9f).Sanitize();
        Assert.True(outOfBounds.X >= 0f && outOfBounds.X + outOfBounds.Width <= 1.0001f);
        Assert.True(outOfBounds.Y >= 0f && outOfBounds.Y + outOfBounds.Height <= 1.0001f);
    }

    [Fact]
    public void ProfileCreateApplyAndJsonRoundTripPreserveAllFields()
    {
        var sourceConfig = new Configuration
        {
            SizeMode = CaptureSizeMode.TargetLongEdge,
            Scale = 2.5,
            TargetLongEdge = 5120,
            RegionEnabled = true,
            Region = new CaptureRegion(480, 135, 960, 810),
            AspectLock = true,
            GuideMode = GuideMode.GoldenSpiral,
            GridRows = 5,
            GridColumns = 7,
            ImageFormat = CaptureImageFormat.Jpeg,
            WaitPolicy = ReShadeWaitPolicy.Long,
            SaveRawCopy = true,
        };

        var profile = CaptureProfile.CreateFromConfiguration(sourceConfig, "Portrait 4:5", 1920, 1080);

        // Round-trip through JSON.
        var json = JsonSerializer.Serialize(profile);
        var restored = JsonSerializer.Deserialize<CaptureProfile>(json)!;
        restored.Sanitize();

        Assert.Equal(profile.Id, restored.Id);
        Assert.Equal("Portrait 4:5", restored.Name);
        Assert.Equal(CaptureSizeMode.TargetLongEdge, restored.SizeMode);
        Assert.Equal(2.5, restored.Scale);
        Assert.Equal(5120, restored.TargetLongEdge);
        Assert.True(restored.RegionEnabled);
        Assert.NotNull(restored.NormalizedRegion);
        Assert.True(restored.AspectLock);
        Assert.Equal(GuideMode.GoldenSpiral, restored.GuideMode);
        Assert.Equal(5, restored.GridRows);
        Assert.Equal(7, restored.GridColumns);
        Assert.Equal(CaptureImageFormat.Jpeg, restored.ImageFormat);
        Assert.Equal(ReShadeWaitPolicy.Long, restored.WaitPolicy);
        Assert.True(restored.SaveRawCopy);

        // Apply on a different monitor resolution (2560x1440).
        var targetConfig = new Configuration();
        restored.ApplyToConfiguration(targetConfig, 2560, 1440);

        Assert.Equal(restored.Id, targetConfig.ActiveProfileId);
        Assert.Equal(CaptureSizeMode.TargetLongEdge, targetConfig.SizeMode);
        Assert.Equal(2.5, targetConfig.Scale);
        Assert.Equal(5120, targetConfig.TargetLongEdge);
        Assert.True(targetConfig.RegionEnabled);
        Assert.Equal(new CaptureRegion(640, 180, 1280, 1080), targetConfig.Region);
        Assert.True(targetConfig.AspectLock);
        Assert.Equal(GuideMode.GoldenSpiral, targetConfig.GuideMode);
        Assert.Equal(5, targetConfig.GridRows);
        Assert.Equal(7, targetConfig.GridColumns);
        Assert.Equal(CaptureImageFormat.Jpeg, targetConfig.ImageFormat);
        Assert.Equal(ReShadeWaitPolicy.Long, targetConfig.WaitPolicy);
        Assert.True(targetConfig.SaveRawCopy);
    }

    [Fact]
    public void FindByNameMatchesCaseInsensitivelyAndStripsLeadingAtSign()
    {
        var profiles = new List<CaptureProfile>
        {
            new() { Id = "p1", Name = "Portrait 4:5" },
            new() { Id = "p2", Name = "Cinema" },
        };

        Assert.Equal("p1", CaptureProfile.FindByName(profiles, "portrait 4:5")?.Id);
        Assert.Equal("p1", CaptureProfile.FindByName(profiles, "@Portrait 4:5")?.Id);
        Assert.Equal("p2", CaptureProfile.FindByName(profiles, "@CINEMA")?.Id);
        Assert.Null(CaptureProfile.FindByName(profiles, "Missing"));
        Assert.Null(CaptureProfile.FindByName(profiles, "@"));
    }

    [Fact]
    public void GenerateUniqueNameDeduplicatesCaseInsensitively()
    {
        var profiles = new List<CaptureProfile>
        {
            new() { Name = "Portrait" },
            new() { Name = "portrait 2" },
        };

        Assert.Equal("Portrait 3", CaptureProfile.GenerateUniqueName(profiles, "Portrait"));
        Assert.Equal("Landscape", CaptureProfile.GenerateUniqueName(profiles, "Landscape"));
    }

    [Fact]
    public void SanitizeFixesCorruptProfileFields()
    {
        var corrupt = new CaptureProfile
        {
            Id = "   ",
            Name = "@@@",
            SizeMode = (CaptureSizeMode)99,
            Scale = -5,
            TargetLongEdge = 10,
            GuideMode = (GuideMode)99,
            GridRows = 0,
            GridColumns = 100,
            ImageFormat = (CaptureImageFormat)99,
            WaitPolicy = (ReShadeWaitPolicy)99,
            NormalizedRegion = new NormalizedRegion(float.NaN, -1f, 2f, 2f),
        };

        corrupt.Sanitize();

        Assert.False(string.IsNullOrWhiteSpace(corrupt.Id));
        Assert.Equal(CaptureProfile.DefaultName, corrupt.Name);
        Assert.Equal(CaptureSizeMode.Scale, corrupt.SizeMode);
        Assert.Equal(CaptureScalePolicy.DefaultScale, corrupt.Scale);
        Assert.Equal(TargetResolutionSolver.MinTargetLongEdge, corrupt.TargetLongEdge);
        Assert.Equal(GuideMode.RuleOfThirds, corrupt.GuideMode);
        Assert.Equal(1, corrupt.GridRows);
        Assert.Equal(24, corrupt.GridColumns);
        Assert.Equal(CaptureImageFormat.Png, corrupt.ImageFormat);
        Assert.Equal(ReShadeWaitPolicy.Auto, corrupt.WaitPolicy);
        Assert.Equal(NormalizedRegion.DefaultCentered, corrupt.NormalizedRegion);
    }
}
