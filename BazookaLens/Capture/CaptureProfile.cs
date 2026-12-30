using System;
using System.Collections.Generic;
using System.Linq;
using BazookaLens.Diagnostics;
using BazookaLens.UI;

namespace BazookaLens.Capture;

internal readonly record struct NormalizedRegion(float X, float Y, float Width, float Height)
{
    public const float MinNormalizedExtent = 0.001f;

    public static NormalizedRegion DefaultCentered => new(0.125f, 0.125f, 0.75f, 0.75f);

    public static NormalizedRegion FromCaptureRegion(CaptureRegion region, int viewportWidth, int viewportHeight)
    {
        var vw = Math.Max(1, viewportWidth);
        var vh = Math.Max(1, viewportHeight);
        var clamped = RegionSelectionDefaults.ClampRegion(
            new CaptureRegion(region.X, region.Y, Math.Max(1, region.Width), Math.Max(1, region.Height)),
            vw,
            vh);

        var x = Math.Clamp((float)clamped.X / vw, 0f, 1f);
        var y = Math.Clamp((float)clamped.Y / vh, 0f, 1f);
        var w = Math.Clamp((float)clamped.Width / vw, MinNormalizedExtent, Math.Max(MinNormalizedExtent, 1f - x));
        var h = Math.Clamp((float)clamped.Height / vh, MinNormalizedExtent, Math.Max(MinNormalizedExtent, 1f - y));
        return new NormalizedRegion(x, y, w, h);
    }

    public CaptureRegion ToCaptureRegion(int viewportWidth, int viewportHeight)
    {
        var vw = Math.Max(1, viewportWidth);
        var vh = Math.Max(1, viewportHeight);
        var sanitized = this.Sanitize();

        var left = (int)Math.Round(sanitized.X * vw, MidpointRounding.AwayFromZero);
        var top = (int)Math.Round(sanitized.Y * vh, MidpointRounding.AwayFromZero);
        var right = (int)Math.Round(Math.Clamp(sanitized.X + sanitized.Width, 0f, 1f) * vw, MidpointRounding.AwayFromZero);
        var bottom = (int)Math.Round(Math.Clamp(sanitized.Y + sanitized.Height, 0f, 1f) * vh, MidpointRounding.AwayFromZero);

        var width = Math.Max(1, right - left);
        var height = Math.Max(1, bottom - top);
        return RegionSelectionDefaults.ClampRegion(new CaptureRegion(left, top, width, height), vw, vh);
    }

    public NormalizedRegion Sanitize()
    {
        if (IsInvalid(this.X) || IsInvalid(this.Y) || IsInvalid(this.Width) || IsInvalid(this.Height))
            return DefaultCentered;

        var x = Math.Clamp(this.X, 0f, 1f - MinNormalizedExtent);
        var y = Math.Clamp(this.Y, 0f, 1f - MinNormalizedExtent);
        var maxW = Math.Max(MinNormalizedExtent, 1f - x);
        var maxH = Math.Max(MinNormalizedExtent, 1f - y);
        var w = Math.Clamp(this.Width, MinNormalizedExtent, maxW);
        var h = Math.Clamp(this.Height, MinNormalizedExtent, maxH);
        return new NormalizedRegion(x, y, w, h);
    }

    private static bool IsInvalid(float value) => float.IsNaN(value) || float.IsInfinity(value);
}

[Serializable]
internal sealed class CaptureProfile
{
    public const int MaxNameLength = 64;
    public const string DefaultName = "Profile";

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = DefaultName;

    public CaptureSizeMode SizeMode { get; set; } = CaptureSizeMode.Scale;

    public double Scale { get; set; } = CaptureScalePolicy.DefaultScale;

    public int TargetLongEdge { get; set; } = TargetResolutionSolver.DefaultTargetLongEdge;

    public bool RegionEnabled { get; set; }

    public NormalizedRegion? NormalizedRegion { get; set; }

    public bool AspectLock { get; set; }

    public GuideMode GuideMode { get; set; } = GuideMode.RuleOfThirds;

    public int GridRows { get; set; } = GuideLayout.DefaultGridRows;

    public int GridColumns { get; set; } = GuideLayout.DefaultGridColumns;

    public CaptureImageFormat ImageFormat { get; set; } = CaptureImageFormat.Png;

    public ReShadeWaitPolicy WaitPolicy { get; set; } = ReShadeWaitPolicy.Auto;

    public bool SaveRawCopy { get; set; }

    public void Sanitize()
    {
        if (string.IsNullOrWhiteSpace(this.Id))
            this.Id = Guid.NewGuid().ToString("N");
        else
            this.Id = this.Id.Trim();

        this.Name = NormalizeProfileName(this.Name);

        if (!Enum.IsDefined(this.SizeMode))
            this.SizeMode = CaptureSizeMode.Scale;

        this.Scale = CaptureScalePolicy.Normalize(this.Scale);
        if (!CaptureScalePolicy.IsValid(this.Scale, out _))
            this.Scale = CaptureScalePolicy.DefaultScale;

        this.TargetLongEdge = TargetResolutionSolver.ClampTargetLongEdge(this.TargetLongEdge);

        if (this.NormalizedRegion is { } normalized)
            this.NormalizedRegion = normalized.Sanitize();

        if (!Enum.IsDefined(this.GuideMode))
            this.GuideMode = GuideMode.RuleOfThirds;

        this.GridRows = GuideLayout.ClampGridDivision(this.GridRows);
        this.GridColumns = GuideLayout.ClampGridDivision(this.GridColumns);

        if (!Enum.IsDefined(this.ImageFormat))
            this.ImageFormat = CaptureImageFormat.Png;

        if (!Enum.IsDefined(this.WaitPolicy))
            this.WaitPolicy = ReShadeWaitPolicy.Auto;
    }

    public CaptureRegion? ResolveRegionForViewport(int viewportWidth, int viewportHeight)
    {
        if (!this.RegionEnabled)
            return null;

        return this.NormalizedRegion is { } normalized
            ? normalized.ToCaptureRegion(viewportWidth, viewportHeight)
            : RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight);
    }

    public static CaptureProfile CreateFromConfiguration(
        Configuration configuration,
        string name,
        int viewportWidth,
        int viewportHeight,
        string? id = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var profile = new CaptureProfile
        {
            Id = string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString("N") : id.Trim(),
            Name = NormalizeProfileName(name),
        };
        profile.UpdateFromConfiguration(configuration, viewportWidth, viewportHeight);
        return profile;
    }

    public void UpdateFromConfiguration(Configuration configuration, int viewportWidth, int viewportHeight)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        this.SizeMode = configuration.SizeMode;
        this.Scale = configuration.Scale;
        this.TargetLongEdge = configuration.TargetLongEdge;
        this.RegionEnabled = configuration.RegionEnabled;
        this.NormalizedRegion = configuration.Region is { } region
            ? global::BazookaLens.Capture.NormalizedRegion.FromCaptureRegion(region, viewportWidth, viewportHeight)
            : null;
        this.AspectLock = configuration.AspectLock;
        this.GuideMode = configuration.GuideMode;
        this.GridRows = configuration.GridRows;
        this.GridColumns = configuration.GridColumns;
        this.ImageFormat = configuration.ImageFormat;
        this.WaitPolicy = configuration.WaitPolicy;
        this.SaveRawCopy = configuration.SaveRawCopy;
        this.Sanitize();
    }

    public void ApplyToConfiguration(Configuration configuration, int viewportWidth, int viewportHeight)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        this.Sanitize();

        configuration.SizeMode = this.SizeMode;
        configuration.Scale = this.Scale;
        configuration.TargetLongEdge = this.TargetLongEdge;
        configuration.RegionEnabled = this.RegionEnabled;

        if (this.NormalizedRegion is { } normalized)
            configuration.Region = normalized.ToCaptureRegion(viewportWidth, viewportHeight);
        else if (this.RegionEnabled)
            configuration.Region = RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight);

        configuration.AspectLock = this.AspectLock;
        configuration.GuideMode = this.GuideMode;
        configuration.GridRows = this.GridRows;
        configuration.GridColumns = this.GridColumns;
        configuration.ImageFormat = this.ImageFormat;
        configuration.WaitPolicy = this.WaitPolicy;
        configuration.SaveRawCopy = this.SaveRawCopy;
        configuration.ActiveProfileId = this.Id;
    }

    public CaptureProfile Clone(string? newId = null, string? newName = null)
    {
        var copy = new CaptureProfile
        {
            Id = string.IsNullOrWhiteSpace(newId) ? Guid.NewGuid().ToString("N") : newId.Trim(),
            Name = newName is null ? this.Name : NormalizeProfileName(newName),
            SizeMode = this.SizeMode,
            Scale = this.Scale,
            TargetLongEdge = this.TargetLongEdge,
            RegionEnabled = this.RegionEnabled,
            NormalizedRegion = this.NormalizedRegion,
            AspectLock = this.AspectLock,
            GuideMode = this.GuideMode,
            GridRows = this.GridRows,
            GridColumns = this.GridColumns,
            ImageFormat = this.ImageFormat,
            WaitPolicy = this.WaitPolicy,
            SaveRawCopy = this.SaveRawCopy,
        };
        copy.Sanitize();
        return copy;
    }

    public static CaptureProfile? FindById(IEnumerable<CaptureProfile>? profiles, string? id)
    {
        if (profiles is null || string.IsNullOrWhiteSpace(id))
            return null;

        var trimmed = id.Trim();
        return profiles.FirstOrDefault(p => p is not null && string.Equals(p.Id, trimmed, StringComparison.Ordinal));
    }

    public static CaptureProfile? FindByName(IEnumerable<CaptureProfile>? profiles, string? name)
    {
        if (profiles is null || string.IsNullOrWhiteSpace(name))
            return null;

        var query = name.Trim();
        if (query.StartsWith('@'))
            query = query[1..].Trim();

        if (query.Length == 0)
            return null;

        return profiles.FirstOrDefault(p =>
            p is not null && string.Equals(p.Name.Trim(), query, StringComparison.OrdinalIgnoreCase));
    }

    public static string GenerateUniqueName(IEnumerable<CaptureProfile>? profiles, string? baseName = null)
    {
        var existing = new HashSet<string>(
            (profiles ?? []).Where(p => p is not null).Select(p => p.Name.Trim()),
            StringComparer.OrdinalIgnoreCase);

        var trimmedBase = string.IsNullOrWhiteSpace(baseName) ? DefaultName : NormalizeProfileName(baseName);
        if (!existing.Contains(trimmedBase))
            return trimmedBase;

        for (var i = 2; i < 10_000; i++)
        {
            var suffix = $" {i}";
            var maxBaseLen = Math.Max(1, MaxNameLength - suffix.Length);
            var prefix = trimmedBase.Length > maxBaseLen ? trimmedBase[..maxBaseLen].TrimEnd() : trimmedBase;
            var candidate = prefix + suffix;
            if (!existing.Contains(candidate))
                return candidate;
        }

        return NormalizeProfileName($"{trimmedBase} {Guid.NewGuid().ToString("N")[..6]}");
    }

    public static string NormalizeProfileName(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return DefaultName;

        var cleaned = rawName.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (cleaned.StartsWith('@'))
            cleaned = cleaned.TrimStart('@').Trim();

        if (cleaned.Length == 0)
            return DefaultName;

        if (cleaned.Length > MaxNameLength)
            cleaned = cleaned[..MaxNameLength].Trim();

        return cleaned.Length == 0 ? DefaultName : cleaned;
    }
}
