using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using BazookaLens.UI;

namespace BazookaLens.Capture;

internal sealed record CapturePathContext(
    CaptureRegion? Region,
    int OutputWidth,
    int OutputHeight,
    double Scale,
    string? ZoneName = null,
    string? PresetName = null,
    DateTimeOffset? Timestamp = null);

internal static partial class CapturePathTemplate
{
    public const string DefaultTemplate = "bazooka-lens-{date}-{time}-{w}x{h}-{mode}";
    public const int MaxFullPathLength = 240;
    public const int MaxTemplateLength = 180;

    private static readonly HashSet<char> IllegalFileNameChars = BuildIllegalFileNameChars();

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static readonly (string Token, string Description)[] SupportedTokens =
    [
        ("{date}", "Local date (yyyy-MM-dd)"),
        ("{time}", "Local time (HHmmss)"),
        ("{zone}", "Current FFXIV zone name"),
        ("{preset}", "Active ReShade preset name (filename only)"),
        ("{w}", "Output width in pixels"),
        ("{h}", "Output height in pixels"),
        ("{scale}", "Effective capture scale (e.g. 2x, 1.5x)"),
        ("{aspect}", "Output aspect ratio (e.g. 16x9, 4x5)"),
        ("{mode}", "Capture frame mode (full or region)"),
        ("{seq}", "4-digit sequence counter (0001)"),
    ];

    public static string FormatDateFolder(DateTimeOffset timestamp)
    {
        return timestamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public static string ExtractSafePresetToken(string? presetPathOrName)
    {
        if (string.IsNullOrWhiteSpace(presetPathOrName))
            return string.Empty;

        var trimmed = presetPathOrName.Trim();
        var lastSlash = trimmed.LastIndexOfAny(['\\', '/']);
        var fileName = lastSlash >= 0 ? trimmed[(lastSlash + 1)..] : trimmed;
        if (string.IsNullOrWhiteSpace(fileName))
            return string.Empty;

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var chosen = string.IsNullOrWhiteSpace(stem) ? fileName : stem;
        return SanitizeSegment(chosen);
    }

    public static string SanitizeSegment(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
            return string.Empty;

        var sb = new StringBuilder(rawValue.Length);
        foreach (var ch in rawValue.Trim())
        {
            if (ch < 0x20 || IllegalFileNameChars.Contains(ch))
                sb.Append('_');
            else
                sb.Append(ch);
        }

        return sb.ToString().Trim(' ', '.');
    }

    public static string RenderStem(string? template, CapturePathContext context, long sequence)
    {
        ArgumentNullException.ThrowIfNull(context);

        var activeTemplate = string.IsNullOrWhiteSpace(template) ? DefaultTemplate : template.Trim();
        var timestamp = context.Timestamp ?? DateTimeOffset.Now;

        var dateToken = timestamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var timeToken = timestamp.ToString("HHmmss", CultureInfo.InvariantCulture);
        var zoneToken = SanitizeSegment(context.ZoneName);
        var presetToken = ExtractSafePresetToken(context.PresetName);
        var widthToken = Math.Max(0, context.OutputWidth).ToString(CultureInfo.InvariantCulture);
        var heightToken = Math.Max(0, context.OutputHeight).ToString(CultureInfo.InvariantCulture);
        var safeScale = double.IsNaN(context.Scale) || double.IsInfinity(context.Scale) || context.Scale <= 0
            ? 1.0
            : context.Scale;
        var scaleToken = string.Create(CultureInfo.InvariantCulture, $"{safeScale:0.##}x");
        var aspectRaw = context.OutputWidth > 0 && context.OutputHeight > 0
            ? RegionAspectPreset.FormatAspectRatio(context.OutputWidth, context.OutputHeight)
            : "0x0";
        var aspectToken = aspectRaw.Replace(':', 'x');
        var modeToken = context.Region is not null ? "region" : "full";
        var seqToken = Math.Max(0, sequence).ToString("0000", CultureInfo.InvariantCulture);

        var hadEmptyOptionalToken = false;
        var replaced = TokenRegex().Replace(activeTemplate, match =>
        {
            var tokenKey = match.Groups[1].Value.ToLowerInvariant();
            switch (tokenKey)
            {
                case "date":
                    return dateToken;
                case "time":
                    return timeToken;
                case "zone":
                    if (zoneToken.Length == 0)
                        hadEmptyOptionalToken = true;
                    return zoneToken;
                case "preset":
                    if (presetToken.Length == 0)
                        hadEmptyOptionalToken = true;
                    return presetToken;
                case "w":
                    return widthToken;
                case "h":
                    return heightToken;
                case "scale":
                    return scaleToken;
                case "aspect":
                    return aspectToken;
                case "mode":
                    return modeToken;
                case "seq":
                    return seqToken;
                default:
                    // Unknown tokens are kept literal (never expanded to PII/character info).
                    return match.Value;
            }
        });

        var sanitized = SanitizeFileNameStem(replaced, collapseSeparators: hadEmptyOptionalToken);
        if (string.IsNullOrWhiteSpace(sanitized))
            sanitized = SanitizeFileNameStem($"bazooka-lens-{dateToken}-{timeToken}-{seqToken}", collapseSeparators: false);

        if (WindowsReservedNames.Contains(sanitized))
            sanitized = "_" + sanitized;

        return sanitized;
    }

    public static string SanitizeFileNameStem(string rawStem, bool collapseSeparators = false)
    {
        if (string.IsNullOrWhiteSpace(rawStem))
            return string.Empty;

        var sb = new StringBuilder(rawStem.Length);
        foreach (var ch in rawStem)
        {
            if (ch < 0x20 || IllegalFileNameChars.Contains(ch))
                sb.Append('_');
            else
                sb.Append(ch);
        }

        var result = sb.ToString();
        if (collapseSeparators)
        {
            result = RepeatedSeparatorRegex().Replace(result, "$1");
            result = result.Trim('-', '_', ' ', '.');
        }
        else
        {
            result = result.Trim(' ', '.');
        }

        if (result.Length > 0 && WindowsReservedNames.Contains(result))
            result = "_" + result;

        return result;
    }

    public static string ClampStemToMaxPath(string directory, string stem, string extension, string suffix = "")
    {
        var normalizedExt = NormalizeExtension(extension);
        var baseDir = directory ?? string.Empty;
        var sepLen = baseDir.Length > 0 && !baseDir.EndsWith(Path.DirectorySeparatorChar) && !baseDir.EndsWith(Path.AltDirectorySeparatorChar)
            ? 1
            : 0;
        var overhead = baseDir.Length + sepLen + suffix.Length + normalizedExt.Length;
        var maxStemLen = Math.Max(1, MaxFullPathLength - overhead);

        var clamped = stem.Length <= maxStemLen ? stem : stem[..maxStemLen];
        clamped = clamped.TrimEnd(' ', '.', '-', '_');
        if (clamped.Length == 0)
            clamped = "shot";

        if (clamped.Length > maxStemLen)
            clamped = clamped[..maxStemLen];

        if (WindowsReservedNames.Contains(clamped + suffix))
        {
            var prefixed = "_" + clamped;
            clamped = prefixed.Length <= maxStemLen ? prefixed : prefixed[..maxStemLen];
        }

        return clamped;
    }

    public static string ResolveUniquePath(
        string directory,
        string stem,
        string extension,
        Func<string, bool>? fileExists = null)
    {
        var exists = fileExists ?? File.Exists;
        var normalizedExt = NormalizeExtension(extension);
        var safeStem = SanitizeFileNameStem(stem);
        if (string.IsNullOrWhiteSpace(safeStem))
            safeStem = "shot";

        var firstStem = ClampStemToMaxPath(directory, safeStem, normalizedExt);
        var firstPath = CombineDirectoryAndFileName(directory, firstStem + normalizedExt);
        if (!exists(firstPath))
            return firstPath;

        for (var i = 1; i < 100_000; i++)
        {
            var suffix = string.Create(CultureInfo.InvariantCulture, $"_{i:00}");
            var candidateStem = ClampStemToMaxPath(directory, safeStem, normalizedExt, suffix);
            var candidatePath = CombineDirectoryAndFileName(directory, candidateStem + suffix + normalizedExt);
            if (!exists(candidatePath))
                return candidatePath;
        }

        var fallbackSuffix = "_" + Guid.NewGuid().ToString("N")[..6];
        var fallbackStem = ClampStemToMaxPath(directory, safeStem, normalizedExt, fallbackSuffix);
        return CombineDirectoryAndFileName(directory, fallbackStem + fallbackSuffix + normalizedExt);
    }

    public static string RenderPreview(
        string? template,
        bool useDateSubfolder,
        string extension,
        CapturePathContext? sampleContext = null,
        long sequence = 1)
    {
        var context = sampleContext ?? new CapturePathContext(
            Region: null,
            OutputWidth: 3840,
            OutputHeight: 2160,
            Scale: 2.0,
            ZoneName: "Limsa Lominsa",
            PresetName: "StudioSoft.ini",
            Timestamp: DateTimeOffset.Now);

        var timestamp = context.Timestamp ?? DateTimeOffset.Now;
        var stem = RenderStem(template, context, sequence);
        var fileName = stem + NormalizeExtension(extension);
        return useDateSubfolder
            ? Path.Combine(FormatDateFolder(timestamp), fileName)
            : fileName;
    }

    internal static string NormalizeExtension(string extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            throw new ArgumentException("File extension must be provided.", nameof(extension));

        var trimmed = extension.Trim();
        return trimmed.StartsWith('.') ? trimmed : $".{trimmed}";
    }

    private static string CombineDirectoryAndFileName(string directory, string fileName)
    {
        return string.IsNullOrEmpty(directory)
            ? fileName
            : Path.Combine(directory, fileName);
    }

    private static HashSet<char> BuildIllegalFileNameChars()
    {
        var set = new HashSet<char>(Path.GetInvalidFileNameChars());
        set.Add('<');
        set.Add('>');
        set.Add(':');
        set.Add('"');
        set.Add('/');
        set.Add('\\');
        set.Add('|');
        set.Add('?');
        set.Add('*');
        return set;
    }

    [GeneratedRegex(@"\{([A-Za-z0-9_]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"([-_ ])[-_ ]+", RegexOptions.CultureInvariant)]
    private static partial Regex RepeatedSeparatorRegex();
}
