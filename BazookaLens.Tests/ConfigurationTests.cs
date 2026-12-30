using BazookaLens.Capture;
using BazookaLens.Diagnostics;
using BazookaLens.UI;
using Dalamud.Game.ClientState.Keys;
using System.Text.Json;

namespace BazookaLens.Tests;

public sealed class ConfigurationTests
{
    [Fact]
    public void DefaultsMatchGuiSpec()
    {
        var config = new Configuration();

        Assert.Equal(Configuration.CurrentVersion, config.Version);
        Assert.Equal(2, config.Version);
        Assert.Equal(CaptureSizeMode.Scale, config.SizeMode);
        Assert.Equal(2.0, config.Scale);
        Assert.Equal(3840, config.TargetLongEdge);
        Assert.Equal(0, config.CountdownSeconds);
        Assert.NotNull(config.Profiles);
        Assert.Empty(config.Profiles);
        Assert.Null(config.ActiveProfileId);
        Assert.Equal(CapturePathTemplate.DefaultTemplate, config.FileNameTemplate);
        Assert.False(config.UseDateSubfolder);
        Assert.False(config.EmbedMetadata);
        Assert.False(config.SaveRawCopy);
        Assert.Equal(0, config.ExtraWaitFrames);
        Assert.Equal(ReShadeWaitPolicy.Auto, config.WaitPolicy);
        Assert.False(config.RegionEnabled);
        Assert.Null(config.Region);
        Assert.Null(config.SaveDirectory);
        Assert.Equal(CaptureImageFormat.Png, config.ImageFormat);
        Assert.Equal(92, config.JpegQuality);
        Assert.Equal(2048, config.ShareJpgMaxEdge);
        Assert.False(config.AutoCopyFileOnCapture);
        Assert.Null(config.Shortcut);
        Assert.Equal(GuideMode.RuleOfThirds, config.GuideMode);
        Assert.Equal(3, config.GridRows);
        Assert.Equal(3, config.GridColumns);
        Assert.True(config.ShowCaptureProgressHud);
        Assert.True(config.EnableShutterFlash);
        Assert.True(config.EnableShutterSound);
        Assert.True(config.ShowCompletionToast);
        Assert.False(config.KeepGameUi);
        Assert.False(config.AspectLock);
        Assert.True(config.RegionSnapEnabled);
        Assert.Equal(0, config.GoldenSpiralOrientation);
        Assert.Equal(0.75f, config.GuideOpacity, precision: 4);
        Assert.Equal(0xFFFFFFFFu, config.GuideColorRgba);
        Assert.Equal(0.58f, config.OverlayVeilOpacity, precision: 4);
        Assert.Equal(0.30f, config.PreviewVeilOpacity, precision: 4);
        Assert.Equal(ToastPosition.TopCenter, config.ToastPosition);
        Assert.True(config.ShowToastThumbnail);
        Assert.False(config.MiniBarAutoOpenInGpose);
        Assert.True(config.MiniBarAutoCloseOnLeaveGpose);
        Assert.Equal(MiniBarDockEdge.Top, config.MiniBarDockEdge);
        Assert.Equal(0f, config.MiniBarOffsetX, precision: 4);
    }

    [Fact]
    public void SanitizeNormalizesScaleAndGridValues()
    {
        var config = new Configuration
        {
            Scale = 1.234,
            GridRows = 0,
            GridColumns = 99,
        };

        config.Sanitize();

        Assert.Equal(1.23, config.Scale);
        Assert.Equal(1, config.GridRows);
        Assert.Equal(24, config.GridColumns);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(4.01)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void SanitizeRestoresInvalidScaleToDefault(double scale)
    {
        var config = new Configuration { Scale = scale };

        config.Sanitize();

        Assert.Equal(2.0, config.Scale);
    }

    [Fact]
    public void ConfigurationRoundTripsPersistedGuiFields()
    {
        var config = new Configuration
        {
            Scale = 1.5,
            ExtraWaitFrames = 37,
            WaitPolicy = ReShadeWaitPolicy.Long,
            RegionEnabled = true,
            Region = new(10, 20, 300, 200),
            SaveDirectory = @"D:\shots",
            ImageFormat = CaptureImageFormat.Jpeg,
            JpegQuality = 96,
            ShareJpgMaxEdge = 4096,
            AutoCopyFileOnCapture = true,
            Shortcut = new KeyboardShortcut([VirtualKey.CONTROL, VirtualKey.F12]),
            GuideMode = GuideMode.Grid,
            GridRows = 4,
            GridColumns = 5,
            ShowCaptureProgressHud = false,
            EnableShutterFlash = false,
            EnableShutterSound = false,
            ShowCompletionToast = false,
            KeepGameUi = true,
            AspectLock = true,
            RegionSnapEnabled = false,
            GoldenSpiralOrientation = 3,
            GuideOpacity = 0.50f,
            GuideColorRgba = 0x112233FFu,
            OverlayVeilOpacity = 0.72f,
            PreviewVeilOpacity = 0.45f,
            ToastPosition = ToastPosition.BottomRight,
            ShowToastThumbnail = false,
            MiniBarAutoOpenInGpose = true,
            MiniBarAutoCloseOnLeaveGpose = false,
            MiniBarDockEdge = MiniBarDockEdge.Bottom,
            MiniBarOffsetX = -128.5f,
        };

        var json = JsonSerializer.Serialize(config);
        var roundTrip = JsonSerializer.Deserialize<Configuration>(json)!;

        Assert.Equal(config.Scale, roundTrip.Scale);
        Assert.Equal(config.ExtraWaitFrames, roundTrip.ExtraWaitFrames);
        Assert.Equal(config.WaitPolicy, roundTrip.WaitPolicy);
        Assert.Equal(config.RegionEnabled, roundTrip.RegionEnabled);
        Assert.Equal(config.Region, roundTrip.Region);
        Assert.Equal(config.SaveDirectory, roundTrip.SaveDirectory);
        Assert.Equal(config.ImageFormat, roundTrip.ImageFormat);
        Assert.Equal(config.JpegQuality, roundTrip.JpegQuality);
        Assert.Equal(config.ShareJpgMaxEdge, roundTrip.ShareJpgMaxEdge);
        Assert.Equal(config.AutoCopyFileOnCapture, roundTrip.AutoCopyFileOnCapture);
        Assert.NotNull(roundTrip.Shortcut);
        Assert.Equal(config.Shortcut.Keys, roundTrip.Shortcut.Keys);
        Assert.Equal(config.GuideMode, roundTrip.GuideMode);
        Assert.Equal(config.GridRows, roundTrip.GridRows);
        Assert.Equal(config.GridColumns, roundTrip.GridColumns);
        Assert.Equal(config.ShowCaptureProgressHud, roundTrip.ShowCaptureProgressHud);
        Assert.Equal(config.EnableShutterFlash, roundTrip.EnableShutterFlash);
        Assert.Equal(config.EnableShutterSound, roundTrip.EnableShutterSound);
        Assert.Equal(config.ShowCompletionToast, roundTrip.ShowCompletionToast);
        Assert.Equal(config.KeepGameUi, roundTrip.KeepGameUi);
        Assert.Equal(config.AspectLock, roundTrip.AspectLock);
        Assert.Equal(config.RegionSnapEnabled, roundTrip.RegionSnapEnabled);
        Assert.Equal(config.GoldenSpiralOrientation, roundTrip.GoldenSpiralOrientation);
        Assert.Equal(config.GuideOpacity, roundTrip.GuideOpacity, precision: 4);
        Assert.Equal(config.GuideColorRgba, roundTrip.GuideColorRgba);
        Assert.Equal(config.OverlayVeilOpacity, roundTrip.OverlayVeilOpacity, precision: 4);
        Assert.Equal(config.PreviewVeilOpacity, roundTrip.PreviewVeilOpacity, precision: 4);
        Assert.Equal(config.ToastPosition, roundTrip.ToastPosition);
        Assert.Equal(config.ShowToastThumbnail, roundTrip.ShowToastThumbnail);
        Assert.Equal(config.MiniBarAutoOpenInGpose, roundTrip.MiniBarAutoOpenInGpose);
        Assert.Equal(config.MiniBarAutoCloseOnLeaveGpose, roundTrip.MiniBarAutoCloseOnLeaveGpose);
        Assert.Equal(config.MiniBarDockEdge, roundTrip.MiniBarDockEdge);
        Assert.Equal(config.MiniBarOffsetX, roundTrip.MiniBarOffsetX, precision: 4);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(99999, 3600)]
    public void ExtraWaitFramesAreBounded(int input, int expected)
    {
        var config = new Configuration { ExtraWaitFrames = input };
        config.Sanitize();
        Assert.Equal(expected, config.ExtraWaitFrames);
    }

    [Theory]
    [InlineData(0, 80)]
    [InlineData(79, 80)]
    [InlineData(80, 80)]
    [InlineData(92, 92)]
    [InlineData(100, 100)]
    [InlineData(150, 100)]
    public void JpegQualityIsClampedBetween80And100(int input, int expected)
    {
        var config = new Configuration { JpegQuality = input };
        config.Sanitize();
        Assert.Equal(expected, config.JpegQuality);
    }

    [Theory]
    [InlineData(1024, 2048)]
    [InlineData(2048, 2048)]
    [InlineData(3000, 2048)]
    [InlineData(4096, 4096)]
    [InlineData(8192, 2048)]
    public void ShareJpgMaxEdgeOnlyAllows2048Or4096(int input, int expected)
    {
        var config = new Configuration { ShareJpgMaxEdge = input };
        config.Sanitize();
        Assert.Equal(expected, config.ShareJpgMaxEdge);
    }

    [Fact]
    public void SanitizeResetsInvalidWaitPolicyToAuto()
    {
        var config = new Configuration { WaitPolicy = (ReShadeWaitPolicy)99 };
        config.Sanitize();
        Assert.Equal(ReShadeWaitPolicy.Auto, config.WaitPolicy);
    }

    [Fact]
    public void SanitizeClampsPhase3OverlayToastAndMiniBarSettings()
    {
        var config = new Configuration
        {
            GoldenSpiralOrientation = 9,
            GuideOpacity = 0.01f,
            OverlayVeilOpacity = 1.5f,
            PreviewVeilOpacity = -0.2f,
            ToastPosition = (ToastPosition)99,
            MiniBarDockEdge = (MiniBarDockEdge)99,
            MiniBarOffsetX = float.NaN,
            GuideMode = (GuideMode)99,
        };

        config.Sanitize();

        Assert.Equal(3, config.GoldenSpiralOrientation);
        Assert.Equal(0.15f, config.GuideOpacity, precision: 4);
        Assert.Equal(0.85f, config.OverlayVeilOpacity, precision: 4);
        Assert.Equal(0.0f, config.PreviewVeilOpacity, precision: 4);
        Assert.Equal(ToastPosition.TopCenter, config.ToastPosition);
        Assert.Equal(MiniBarDockEdge.Top, config.MiniBarDockEdge);
        Assert.Equal(0f, config.MiniBarOffsetX, precision: 4);
        Assert.Equal(GuideMode.RuleOfThirds, config.GuideMode);

        config.GoldenSpiralOrientation = -4;
        config.GuideOpacity = float.NaN;
        config.OverlayVeilOpacity = float.PositiveInfinity;
        config.PreviewVeilOpacity = float.NegativeInfinity;
        config.Sanitize();

        Assert.Equal(0, config.GoldenSpiralOrientation);
        Assert.Equal(0.75f, config.GuideOpacity, precision: 4);
        Assert.Equal(0.58f, config.OverlayVeilOpacity, precision: 4);
        Assert.Equal(0.30f, config.PreviewVeilOpacity, precision: 4);
    }

    [Fact]
    public void MigrateFromV0JsonPreservesEveryV0FieldVerbatimAndIsIdempotent()
    {
        const string legacyV0Json = """
        {
          "Version": 0,
          "Scale": 1.75,
          "ExtraWaitFrames": 45,
          "WaitPolicy": 2,
          "KeepGameUi": true,
          "RegionEnabled": true,
          "Region": { "X": 120, "Y": 80, "Width": 900, "Height": 700 },
          "AspectLock": true,
          "RegionSnapEnabled": false,
          "SaveDirectory": "D:\\LegacyShots",
          "ImageFormat": 2,
          "JpegQuality": 95,
          "ShareJpgMaxEdge": 4096,
          "AutoCopyFileOnCapture": true,
          "GuideMode": 4,
          "GridRows": 5,
          "GridColumns": 6,
          "GoldenSpiralOrientation": 2,
          "GuideOpacity": 0.6,
          "GuideColorRgba": 286331153,
          "OverlayVeilOpacity": 0.7,
          "PreviewVeilOpacity": 0.4,
          "ShowCaptureProgressHud": false,
          "EnableShutterFlash": false,
          "EnableShutterSound": false,
          "ShowCompletionToast": false,
          "ToastPosition": 2,
          "ShowToastThumbnail": false,
          "MiniBarAutoOpenInGpose": true,
          "MiniBarAutoCloseOnLeaveGpose": false,
          "MiniBarDockEdge": 1,
          "MiniBarOffsetX": 42.5
        }
        """;

        var config = JsonSerializer.Deserialize<Configuration>(legacyV0Json)!;
        Assert.Equal(0, config.Version);

        config.MigrateAndSanitize();

        Assert.Equal(Configuration.CurrentVersion, config.Version);
        Assert.Equal(1.75, config.Scale);
        Assert.Equal(45, config.ExtraWaitFrames);
        Assert.Equal(ReShadeWaitPolicy.Long, config.WaitPolicy);
        Assert.True(config.KeepGameUi);
        Assert.True(config.RegionEnabled);
        Assert.Equal(new CaptureRegion(120, 80, 900, 700), config.Region);
        Assert.True(config.AspectLock);
        Assert.False(config.RegionSnapEnabled);
        Assert.Equal(@"D:\LegacyShots", config.SaveDirectory);
        Assert.Equal(CaptureImageFormat.Jpeg, config.ImageFormat);
        Assert.Equal(95, config.JpegQuality);
        Assert.Equal(4096, config.ShareJpgMaxEdge);
        Assert.True(config.AutoCopyFileOnCapture);
        Assert.Equal(GuideMode.Golden, config.GuideMode);
        Assert.Equal(5, config.GridRows);
        Assert.Equal(6, config.GridColumns);
        Assert.Equal(2, config.GoldenSpiralOrientation);
        Assert.Equal(0.6f, config.GuideOpacity, precision: 4);
        Assert.Equal(286331153u, config.GuideColorRgba);
        Assert.Equal(0.7f, config.OverlayVeilOpacity, precision: 4);
        Assert.Equal(0.4f, config.PreviewVeilOpacity, precision: 4);
        Assert.False(config.ShowCaptureProgressHud);
        Assert.False(config.EnableShutterFlash);
        Assert.False(config.EnableShutterSound);
        Assert.False(config.ShowCompletionToast);
        Assert.Equal(ToastPosition.BottomRight, config.ToastPosition);
        Assert.False(config.ShowToastThumbnail);
        Assert.True(config.MiniBarAutoOpenInGpose);
        Assert.False(config.MiniBarAutoCloseOnLeaveGpose);
        Assert.Equal(MiniBarDockEdge.Bottom, config.MiniBarDockEdge);
        Assert.Equal(42.5f, config.MiniBarOffsetX, precision: 4);

        // V2 defaults initialized cleanly.
        Assert.Equal(CaptureSizeMode.Scale, config.SizeMode);
        Assert.Equal(3840, config.TargetLongEdge);
        Assert.Equal(0, config.CountdownSeconds);
        Assert.Empty(config.Profiles);
        Assert.Null(config.ActiveProfileId);
        Assert.Equal(CapturePathTemplate.DefaultTemplate, config.FileNameTemplate);
        Assert.False(config.UseDateSubfolder);
        Assert.False(config.EmbedMetadata);
        Assert.False(config.SaveRawCopy);

        // Idempotent on repeat migration.
        var snapshotBefore = JsonSerializer.Serialize(config);
        config.MigrateAndSanitize();
        config.Sanitize();
        var snapshotAfter = JsonSerializer.Serialize(config);
        Assert.Equal(snapshotBefore, snapshotAfter);
    }

    [Fact]
    public void SanitizeValidatesPhase4FieldsAndDeduplicatesProfiles()
    {
        var config = new Configuration
        {
            SizeMode = (CaptureSizeMode)42,
            TargetLongEdge = 99999,
            CountdownSeconds = 7,
            FileNameTemplate = "   ",
            ActiveProfileId = "nonexistent",
            Profiles =
            [
                null!,
                new CaptureProfile { Id = "dup", Name = "One", Scale = 99 },
                new CaptureProfile { Id = "dup", Name = "Two", TargetLongEdge = 10 },
            ],
        };

        config.Sanitize();

        Assert.Equal(CaptureSizeMode.Scale, config.SizeMode);
        Assert.Equal(8192, config.TargetLongEdge);
        Assert.Equal(5, config.CountdownSeconds);
        Assert.Equal(CapturePathTemplate.DefaultTemplate, config.FileNameTemplate);
        Assert.Null(config.ActiveProfileId);
        Assert.Equal(2, config.Profiles.Count);
        Assert.NotEqual(config.Profiles[0].Id, config.Profiles[1].Id);
        Assert.Equal(CaptureScalePolicy.DefaultScale, config.Profiles[0].Scale);
        Assert.Equal(TargetResolutionSolver.MinTargetLongEdge, config.Profiles[1].TargetLongEdge);

        config.TargetLongEdge = 50;
        config.ActiveProfileId = config.Profiles[0].Id;
        config.Sanitize();
        Assert.Equal(256, config.TargetLongEdge);
        Assert.Equal(config.Profiles[0].Id, config.ActiveProfileId);
    }

    [Fact]
    public void ConfigurationRoundTripsPhase4FieldsAndProfiles()
    {
        var profile = new CaptureProfile
        {
            Id = "portrait-id",
            Name = "Portrait 4:5",
            SizeMode = CaptureSizeMode.TargetLongEdge,
            Scale = 2.5,
            TargetLongEdge = 5120,
            RegionEnabled = true,
            NormalizedRegion = new NormalizedRegion(0.2f, 0.1f, 0.6f, 0.8f),
            AspectLock = true,
            GuideMode = GuideMode.Golden,
            GridRows = 4,
            GridColumns = 4,
            ImageFormat = CaptureImageFormat.Jpeg,
            WaitPolicy = ReShadeWaitPolicy.Fast,
            SaveRawCopy = true,
        };

        var config = new Configuration
        {
            SizeMode = CaptureSizeMode.TargetLongEdge,
            TargetLongEdge = 5120,
            CountdownSeconds = 5,
            Profiles = [profile],
            ActiveProfileId = profile.Id,
            FileNameTemplate = "{date}_{zone}_{w}x{h}",
            UseDateSubfolder = true,
            EmbedMetadata = true,
            SaveRawCopy = true,
        };

        var json = JsonSerializer.Serialize(config);
        var roundTrip = JsonSerializer.Deserialize<Configuration>(json)!;
        roundTrip.Sanitize();

        Assert.Equal(2, roundTrip.Version);
        Assert.Equal(CaptureSizeMode.TargetLongEdge, roundTrip.SizeMode);
        Assert.Equal(5120, roundTrip.TargetLongEdge);
        Assert.Equal(5, roundTrip.CountdownSeconds);
        Assert.Single(roundTrip.Profiles);
        Assert.Equal(profile.Id, roundTrip.ActiveProfileId);
        Assert.Equal(profile.NormalizedRegion, roundTrip.Profiles[0].NormalizedRegion);
        Assert.Equal("{date}_{zone}_{w}x{h}", roundTrip.FileNameTemplate);
        Assert.True(roundTrip.UseDateSubfolder);
        Assert.True(roundTrip.EmbedMetadata);
        Assert.True(roundTrip.SaveRawCopy);
    }
}
