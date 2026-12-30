using BazookaLens.Capture;

namespace BazookaLens.Tests;

public sealed class CapturePathTemplateTests
{
    private static readonly DateTimeOffset SampleTime = new(2026, 12, 30, 19, 21, 16, TimeSpan.Zero);

    [Fact]
    public void RenderStemSupportsAllTenTokensCaseInsensitively()
    {
        var context = new CapturePathContext(
            Region: new CaptureRegion(100, 50, 800, 1000),
            OutputWidth: 1600,
            OutputHeight: 2000,
            Scale: 2.0,
            ZoneName: "Limsa Lominsa",
            PresetName: @"C:\Users\SecretUser\ReShade\StudioSoft.ini",
            Timestamp: SampleTime);

        var stem = CapturePathTemplate.RenderStem(
            "{DATE}_{time}_{Zone}_{preset}_{w}x{h}_{scale}_{aspect}_{mode}_{seq}",
            context,
            sequence: 7);

        Assert.Equal("2026-12-30_192116_Limsa Lominsa_StudioSoft_1600x2000_2x_4x5_region_0007", stem);
        Assert.DoesNotContain("SecretUser", stem, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(":", stem, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderStemReplacesIllegalCharsBlocksPathTraversalAndEscapesReservedDeviceNames()
    {
        var context = new CapturePathContext(
            Region: null,
            OutputWidth: 3840,
            OutputHeight: 2160,
            Scale: 2.0,
            ZoneName: "Old Gridania: Carline/Canopy?*<>|\"\\",
            PresetName: null,
            Timestamp: SampleTime);

        var traversalStem = CapturePathTemplate.RenderStem(@"..\..\evil/{zone}", context, sequence: 1);
        Assert.DoesNotContain("\\", traversalStem, StringComparison.Ordinal);
        Assert.DoesNotContain("/", traversalStem, StringComparison.Ordinal);
        Assert.DoesNotContain(":", traversalStem, StringComparison.Ordinal);
        Assert.DoesNotContain("?", traversalStem, StringComparison.Ordinal);
        Assert.DoesNotContain("*", traversalStem, StringComparison.Ordinal);
        Assert.DoesNotContain("<", traversalStem, StringComparison.Ordinal);
        Assert.DoesNotContain(">", traversalStem, StringComparison.Ordinal);
        Assert.DoesNotContain("|", traversalStem, StringComparison.Ordinal);
        Assert.DoesNotContain("\"", traversalStem, StringComparison.Ordinal);

        Assert.Equal("_CON", CapturePathTemplate.RenderStem("CON", context, sequence: 1));
        Assert.Equal("_nul", CapturePathTemplate.RenderStem("nul", context, sequence: 1));
        Assert.Equal("_LPT1", CapturePathTemplate.RenderStem("LPT1", context, sequence: 1));
    }

    [Fact]
    public void RenderStemCollapsesEmptyOptionalTokensAndFallsBackIfBlank()
    {
        var context = new CapturePathContext(
            Region: null,
            OutputWidth: 3840,
            OutputHeight: 2160,
            Scale: 2.0,
            ZoneName: null,
            PresetName: null,
            Timestamp: SampleTime);

        var collapsed = CapturePathTemplate.RenderStem("{date}-{zone}_{preset}-{time}", context, sequence: 1);
        Assert.Equal("2026-12-30-192116", collapsed);

        var fallback = CapturePathTemplate.RenderStem("{zone}", context, sequence: 42);
        Assert.Equal("bazooka-lens-2026-12-30-192116-0042", fallback);
    }

    [Fact]
    public void RenderStemNeverExpandsUnknownPiiTokens()
    {
        var context = new CapturePathContext(
            Region: null,
            OutputWidth: 1920,
            OutputHeight: 1080,
            Scale: 1.0,
            Timestamp: SampleTime);

        var stem = CapturePathTemplate.RenderStem("shot-{character}-{player}-{username}", context, sequence: 1);
        Assert.Equal("shot-{character}-{player}-{username}", stem);
    }

    [Fact]
    public void ResolveUniquePathEnforces240CharLimitAndDeduplicatesCollisions()
    {
        var longDir = @"C:\" + new string('d', 180);
        var longStem = new string('s', 120);
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var first = CapturePathTemplate.ResolveUniquePath(longDir, longStem, ".png", existing.Contains);
        Assert.True(first.Length <= CapturePathTemplate.MaxFullPathLength, $"Path length {first.Length} exceeded 240.");
        Assert.EndsWith(".png", first, StringComparison.Ordinal);

        existing.Add(first);
        var second = CapturePathTemplate.ResolveUniquePath(longDir, longStem, ".png", existing.Contains);
        Assert.True(second.Length <= CapturePathTemplate.MaxFullPathLength, $"Path length {second.Length} exceeded 240.");
        Assert.EndsWith("_01.png", second, StringComparison.Ordinal);

        existing.Add(second);
        var third = CapturePathTemplate.ResolveUniquePath(longDir, longStem, ".png", existing.Contains);
        Assert.True(third.Length <= CapturePathTemplate.MaxFullPathLength, $"Path length {third.Length} exceeded 240.");
        Assert.EndsWith("_02.png", third, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderPreviewIncludesDateSubfolderWhenEnabled()
    {
        var context = new CapturePathContext(
            Region: null,
            OutputWidth: 3840,
            OutputHeight: 2160,
            Scale: 2.0,
            ZoneName: "The Crystarium",
            PresetName: @"C:\Users\PrivateUser\Presets\Warm.ini",
            Timestamp: SampleTime);

        var flat = CapturePathTemplate.RenderPreview("{date}_{preset}_{w}x{h}", useDateSubfolder: false, ".png", context);
        Assert.Equal("2026-12-30_Warm_3840x2160.png", flat);

        var nested = CapturePathTemplate.RenderPreview("{date}_{preset}_{w}x{h}", useDateSubfolder: true, ".jpg", context);
        Assert.Equal(Path.Combine("2026-12-30", "2026-12-30_Warm_3840x2160.jpg"), nested);
    }

    [Fact]
    public void MetadataPayloadExposesTechnicalFieldsOnlyAndStripsPathsAndPii()
    {
        var payload = new CaptureMetadataPayload(
            Scale: 2.5,
            SourceWidth: 1920,
            SourceHeight: 1080,
            OutputWidth: 4800,
            OutputHeight: 2700,
            PresetName: @"C:\Users\PrivateOsUser\Games\FFXIV\reshade-presets\StudioWarm.ini",
            ZoneName: "Limsa Lominsa Lower Decks",
            CaptureSource: "ReShadeFinishEffects",
            CapturedAtUtc: SampleTime);

        var pngEntries = payload.ToPngTextEntries();
        Assert.Equal("Bazooka Lens", pngEntries["Software"]);
        Assert.Equal("2.5x", pngEntries["Scale"]);
        Assert.Equal("1920x1080", pngEntries["SourceResolution"]);
        Assert.Equal("4800x2700", pngEntries["OutputResolution"]);
        Assert.Equal("StudioWarm.ini", pngEntries["ReShadePreset"]);
        Assert.Equal("Limsa Lominsa Lower Decks", pngEntries["Zone"]);
        Assert.Equal("ReShadeFinishEffects", pngEntries["CaptureSource"]);
        Assert.Equal("2026-12-30T19:21:16Z", pngEntries["CapturedAtUtc"]);

        // Strict privacy checks: no character/world/username/directory path keys or values.
        foreach (var (key, value) in pngEntries)
        {
            Assert.DoesNotContain("Character", key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Player", key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("World", key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("User", key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PrivateOsUser", value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\\", value, StringComparison.Ordinal);
        }

        var jpegComment = payload.ToJpegComment();
        Assert.Contains("Bazooka Lens", jpegComment, StringComparison.Ordinal);
        Assert.Contains("Scale: 2.5x", jpegComment, StringComparison.Ordinal);
        Assert.Contains("Source: 1920x1080", jpegComment, StringComparison.Ordinal);
        Assert.Contains("Output: 4800x2700", jpegComment, StringComparison.Ordinal);
        Assert.Contains("Preset: StudioWarm.ini", jpegComment, StringComparison.Ordinal);
        Assert.Contains("Zone: Limsa Lominsa Lower Decks", jpegComment, StringComparison.Ordinal);
        Assert.Contains("UTC: 2026-12-30T19:21:16Z", jpegComment, StringComparison.Ordinal);
        Assert.DoesNotContain("PrivateOsUser", jpegComment, StringComparison.OrdinalIgnoreCase);

        // Optional fields omitted cleanly when null/empty.
        var minimal = new CaptureMetadataPayload(
            Scale: 1.0,
            SourceWidth: 1920,
            SourceHeight: 1080,
            OutputWidth: 1920,
            OutputHeight: 1080,
            PresetName: null,
            ZoneName: "   ",
            CaptureSource: "Viewport",
            CapturedAtUtc: SampleTime);

        var minimalPng = minimal.ToPngTextEntries();
        Assert.False(minimalPng.ContainsKey("ReShadePreset"));
        Assert.False(minimalPng.ContainsKey("Zone"));

        var minimalComment = minimal.ToJpegComment();
        Assert.DoesNotContain("Preset:", minimalComment, StringComparison.Ordinal);
        Assert.DoesNotContain("Zone:", minimalComment, StringComparison.Ordinal);
    }
}
