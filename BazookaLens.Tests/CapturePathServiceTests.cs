using BazookaLens.Capture;

namespace BazookaLens.Tests;

public sealed class CapturePathServiceTests
{
    [Fact]
    public void ResolveScreenshotDirectoryUsesConfiguredPathWhenPresent()
    {
        var resolved = CapturePathService.ResolveScreenshotDirectory(
            defaultDirectory: @"C:\default",
            configuredDirectory: @"D:\shots");

        Assert.Equal(@"D:\shots", resolved);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ResolveScreenshotDirectoryFallsBackToDefault(string? configured)
    {
        var resolved = CapturePathService.ResolveScreenshotDirectory(@"C:\default", configured);

        Assert.Equal(@"C:\default", resolved);
    }

    [Theory]
    [InlineData(".png", "bazooka-lens-20260527-010203-456-0007-full.png")]
    [InlineData(".bmp", "bazooka-lens-20260527-010203-456-0007-full.bmp")]
    public void CreateFileNameUsesRequestedExtension(string extension, string expected)
    {
        var fileName = CapturePathService.CreateFileName(
            "20260527-010203-456",
            7,
            region: null,
            extension);

        Assert.Equal(expected, fileName);
    }

    [Fact]
    public void ResolveOutputPathAppliesTemplateDateSubfolderAndCollisionDeduplication()
    {
        var ts = new DateTimeOffset(2026, 12, 30, 14, 5, 9, TimeSpan.Zero);
        var context = new CapturePathContext(
            Region: null,
            OutputWidth: 3840,
            OutputHeight: 2160,
            Scale: 2.0,
            ZoneName: "Gridania",
            PresetName: @"C:\Users\Hidden\MyPreset.ini",
            Timestamp: ts);

        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var first = CapturePathService.ResolveOutputPath(
            @"D:\Shots",
            context,
            ".png",
            "{date}_{zone}_{preset}_{w}x{h}",
            useDateSubfolder: true,
            sequence: 1,
            existing.Contains);

        Assert.Equal(@"D:\Shots\2026-12-30\2026-12-30_Gridania_MyPreset_3840x2160.png", first);

        existing.Add(first);
        var second = CapturePathService.ResolveOutputPath(
            @"D:\Shots",
            context,
            ".png",
            "{date}_{zone}_{preset}_{w}x{h}",
            useDateSubfolder: true,
            sequence: 2,
            existing.Contains);

        Assert.Equal(@"D:\Shots\2026-12-30\2026-12-30_Gridania_MyPreset_3840x2160_01.png", second);
    }

    [Fact]
    public void CreateOutputPathWithContextCreatesDateSubfolderOnDiskAndDeduplicates()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "BazookaLensPathTests_" + Guid.NewGuid().ToString("N"));
        try
        {
            var service = new CapturePathService(
                configuredDirectoryProvider: () => tempRoot,
                fileNameTemplateProvider: () => "{date}_{mode}_{scale}",
                useDateSubfolderProvider: () => true);

            var ts = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
            var context = new CapturePathContext(null, 3840, 2160, 2.0, Timestamp: ts);

            var path1 = service.CreateOutputPath(context, ".png");
            Assert.Equal(Path.Combine(tempRoot, "2026-12-30", "2026-12-30_full_2x.png"), path1);
            Assert.True(Directory.Exists(Path.Combine(tempRoot, "2026-12-30")));

            File.WriteAllBytes(path1, [1, 2, 3]);
            var path2 = service.CreateOutputPath(context, ".png");
            Assert.Equal(Path.Combine(tempRoot, "2026-12-30", "2026-12-30_full_2x_01.png"), path2);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void CreateRawCompanionPathAppendsRawSuffixDeduplicatesAndPreservesRawUnder240Chars()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var raw1 = CapturePathService.CreateRawCompanionPath(@"D:\Shots\photo.png", existing.Contains);
        Assert.Equal(@"D:\Shots\photo_raw.png", raw1);

        existing.Add(raw1);
        var raw2 = CapturePathService.CreateRawCompanionPath(@"D:\Shots\photo.png", existing.Contains);
        Assert.Equal(@"D:\Shots\photo_raw_01.png", raw2);

        // Even when primary path is already near 240 chars, _raw suffix MUST be preserved and path <= 240.
        var longDir = @"C:\" + new string('a', 190);
        var longPrimary = Path.Combine(longDir, new string('b', 42) + ".png");
        var longRaw = CapturePathService.CreateRawCompanionPath(longPrimary, _ => false);
        Assert.True(longRaw.Length <= CapturePathTemplate.MaxFullPathLength, $"Long raw path exceeded 240: {longRaw.Length}");
        Assert.EndsWith("_raw.png", longRaw, StringComparison.Ordinal);
    }
}
