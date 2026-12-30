using System;
using System.Globalization;
using System.IO;
using System.Threading;

namespace BazookaLens.Capture;

internal sealed class CapturePathService
{
    private readonly Func<string?> configuredDirectoryProvider;
    private readonly Func<string?>? fileNameTemplateProvider;
    private readonly Func<bool> useDateSubfolderProvider;
    private readonly Func<string, bool> fileExists;
    private long sequence;

    public CapturePathService(
        Func<string?>? configuredDirectoryProvider = null,
        Func<string?>? fileNameTemplateProvider = null,
        Func<bool>? useDateSubfolderProvider = null,
        Func<string, bool>? fileExists = null)
    {
        this.configuredDirectoryProvider = configuredDirectoryProvider ?? (() => null);
        this.fileNameTemplateProvider = fileNameTemplateProvider;
        this.useDateSubfolderProvider = useDateSubfolderProvider ?? (static () => false);
        this.fileExists = fileExists ?? File.Exists;
    }

    public static string ResolveScreenshotDirectory(string defaultDirectory, string? configuredDirectory)
    {
        return string.IsNullOrWhiteSpace(configuredDirectory)
            ? defaultDirectory
            : configuredDirectory;
    }

    public string GetScreenshotDirectory()
    {
        var configured = this.configuredDirectoryProvider();
        var directory = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(PluginServices.PluginInterface.ConfigDirectory.FullName, "Screenshots")
            : configured;
        Directory.CreateDirectory(directory);
        return directory;
    }

    public string CreateOutputPath(CaptureRegion? region, string extension)
    {
        var baseDirectory = this.GetScreenshotDirectory();
        var now = DateTimeOffset.Now;
        var targetDirectory = this.useDateSubfolderProvider()
            ? Path.Combine(baseDirectory, CapturePathTemplate.FormatDateFolder(now))
            : baseDirectory;
        Directory.CreateDirectory(targetDirectory);

        var timestamp = now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var id = Interlocked.Increment(ref this.sequence);
        var normalizedExt = NormalizeExtension(extension);
        var fileName = CreateFileName(timestamp, id, region, normalizedExt);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var path = CapturePathTemplate.ResolveUniquePath(targetDirectory, stem, normalizedExt, this.fileExists);

        PluginServices.Log?.Debug("Capture output path allocated: {Path}", path);
        return path;
    }

    public string CreateOutputPath(CapturePathContext context, string extension)
    {
        ArgumentNullException.ThrowIfNull(context);

        var baseDirectory = this.GetScreenshotDirectory();
        var timestamp = context.Timestamp ?? DateTimeOffset.Now;
        var useDateSubfolder = this.useDateSubfolderProvider();
        var targetDirectory = useDateSubfolder
            ? Path.Combine(baseDirectory, CapturePathTemplate.FormatDateFolder(timestamp))
            : baseDirectory;
        Directory.CreateDirectory(targetDirectory);

        var id = Interlocked.Increment(ref this.sequence);
        var template = this.fileNameTemplateProvider?.Invoke();
        var path = ResolveOutputPath(
            baseDirectory,
            context with { Timestamp = timestamp },
            extension,
            template,
            useDateSubfolder,
            id,
            this.fileExists);

        PluginServices.Log?.Debug("Capture templated output path allocated: {Path}", path);
        return path;
    }

    public static string ResolveOutputPath(
        string baseDirectory,
        CapturePathContext context,
        string extension,
        string? template,
        bool useDateSubfolder,
        long sequence,
        Func<string, bool>? fileExists = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        var timestamp = context.Timestamp ?? DateTimeOffset.Now;
        var targetDirectory = useDateSubfolder && !string.IsNullOrWhiteSpace(baseDirectory)
            ? Path.Combine(baseDirectory, CapturePathTemplate.FormatDateFolder(timestamp))
            : baseDirectory;

        var normalizedExt = NormalizeExtension(extension);
        var stem = CapturePathTemplate.RenderStem(template, context with { Timestamp = timestamp }, sequence);
        return CapturePathTemplate.ResolveUniquePath(targetDirectory, stem, normalizedExt, fileExists);
    }

    public static string CreateRawCompanionPath(string primaryPath)
    {
        return CreateRawCompanionPath(primaryPath, File.Exists);
    }

    internal static string CreateRawCompanionPath(string primaryPath, Func<string, bool> fileExists)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(primaryPath);

        var directory = Path.GetDirectoryName(primaryPath) ?? string.Empty;
        var baseStem = CapturePathTemplate.SanitizeFileNameStem(Path.GetFileNameWithoutExtension(primaryPath));
        if (string.IsNullOrWhiteSpace(baseStem))
            baseStem = "shot";

        var extension = Path.GetExtension(primaryPath);
        if (string.IsNullOrWhiteSpace(extension))
            extension = ".png";

        var normalizedExt = NormalizeExtension(extension);
        var primaryRawStem = CapturePathTemplate.ClampStemToMaxPath(directory, baseStem, normalizedExt, "_raw");
        var firstCandidate = string.IsNullOrEmpty(directory)
            ? primaryRawStem + "_raw" + normalizedExt
            : Path.Combine(directory, primaryRawStem + "_raw" + normalizedExt);
        if (!fileExists(firstCandidate))
            return firstCandidate;

        for (var i = 1; i < 100_000; i++)
        {
            var suffix = string.Create(CultureInfo.InvariantCulture, $"_raw_{i:00}");
            var candidateStem = CapturePathTemplate.ClampStemToMaxPath(directory, baseStem, normalizedExt, suffix);
            var candidatePath = string.IsNullOrEmpty(directory)
                ? candidateStem + suffix + normalizedExt
                : Path.Combine(directory, candidateStem + suffix + normalizedExt);
            if (!fileExists(candidatePath))
                return candidatePath;
        }

        var fallbackSuffix = "_raw_" + Guid.NewGuid().ToString("N")[..6];
        var fallbackStem = CapturePathTemplate.ClampStemToMaxPath(directory, baseStem, normalizedExt, fallbackSuffix);
        return string.IsNullOrEmpty(directory)
            ? fallbackStem + fallbackSuffix + normalizedExt
            : Path.Combine(directory, fallbackStem + fallbackSuffix + normalizedExt);
    }

    public static string CreateFileName(string timestamp, long id, CaptureRegion? region, string extension)
    {
        var regionSuffix = region is { } r
            ? $"-x{r.X}-y{r.Y}-w{r.Width}-h{r.Height}"
            : "-full";
        return $"bazooka-lens-{timestamp}-{id:0000}{regionSuffix}{NormalizeExtension(extension)}";
    }

    internal static long TryGetFileSize(string? path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                return new FileInfo(path).Length;
        }
        catch
        {
        }

        return 0L;
    }

    private static string NormalizeExtension(string extension)
    {
        return CapturePathTemplate.NormalizeExtension(extension);
    }
}
