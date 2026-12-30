using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BazookaLens.Capture;

/// <summary>
/// Privacy-preserving opt-in screenshot metadata payload.
/// Strictly excludes character names, world names, OS usernames, and filesystem directory paths.
/// </summary>
internal sealed record CaptureMetadataPayload(
    double Scale,
    int SourceWidth,
    int SourceHeight,
    int OutputWidth,
    int OutputHeight,
    string? PresetName,
    string? ZoneName,
    string CaptureSource,
    DateTimeOffset CapturedAtUtc)
{
    public IReadOnlyDictionary<string, string> ToPngTextEntries()
    {
        var entries = new Dictionary<string, string>(8, StringComparer.Ordinal)
        {
            ["Software"] = "Bazooka Lens",
            ["Scale"] = FormatScale(this.Scale),
            ["SourceResolution"] = FormatResolution(this.SourceWidth, this.SourceHeight),
            ["OutputResolution"] = FormatResolution(this.OutputWidth, this.OutputHeight),
            ["CaptureSource"] = SanitizeTextValue(this.CaptureSource) ?? "Unknown",
            ["CapturedAtUtc"] = FormatUtcTimestamp(this.CapturedAtUtc),
        };

        var safePreset = SanitizePresetFileName(this.PresetName);
        if (safePreset is not null)
            entries["ReShadePreset"] = safePreset;

        var safeZone = SanitizeTextValue(this.ZoneName);
        if (safeZone is not null)
            entries["Zone"] = safeZone;

        return entries;
    }

    public string ToJpegComment()
    {
        var parts = new List<string>(8)
        {
            "Bazooka Lens",
            $"Scale: {FormatScale(this.Scale)}",
            $"Source: {FormatResolution(this.SourceWidth, this.SourceHeight)}",
            $"Output: {FormatResolution(this.OutputWidth, this.OutputHeight)}",
            $"CaptureSource: {SanitizeTextValue(this.CaptureSource) ?? "Unknown"}",
        };

        var safePreset = SanitizePresetFileName(this.PresetName);
        if (safePreset is not null)
            parts.Add($"Preset: {safePreset}");

        var safeZone = SanitizeTextValue(this.ZoneName);
        if (safeZone is not null)
            parts.Add($"Zone: {safeZone}");

        parts.Add($"UTC: {FormatUtcTimestamp(this.CapturedAtUtc)}");
        return string.Join(" | ", parts);
    }

    internal static string? SanitizePresetFileName(string? presetPathOrName)
    {
        if (string.IsNullOrWhiteSpace(presetPathOrName))
            return null;

        var trimmed = presetPathOrName.Trim();
        var lastSlash = trimmed.LastIndexOfAny(['\\', '/']);
        var fileName = lastSlash >= 0 ? trimmed[(lastSlash + 1)..] : trimmed;
        return SanitizeTextValue(fileName);
    }

    private static string? SanitizeTextValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Trim())
        {
            if (ch == '\r' || ch == '\n' || ch == '\t')
                sb.Append(' ');
            else if (ch >= 0x20)
                sb.Append(ch);
        }

        var cleaned = sb.ToString().Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }

    private static string FormatScale(double scale)
    {
        var safe = double.IsNaN(scale) || double.IsInfinity(scale) || scale <= 0
            ? 1.0
            : scale;
        return string.Create(CultureInfo.InvariantCulture, $"{safe:0.##}x");
    }

    private static string FormatResolution(int width, int height)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{Math.Max(0, width)}x{Math.Max(0, height)}");
    }

    private static string FormatUtcTimestamp(DateTimeOffset timestamp)
    {
        return timestamp.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
    }
}
