using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BazookaLens.Capture;

namespace BazookaLens.UI;

internal readonly record struct RegionAspectPresetState(
    string DisplayLabel,
    bool IsActive,
    bool IsFlipped,
    double? NextRatio,
    string? NextLabel);

internal readonly record struct RegionAspectDropdownOption(
    string Label,
    double? Ratio);

internal readonly record struct RegionAspectPreset(
    string Label,
    double? Ratio,
    string? FlippedLabel = null,
    double? FlippedRatio = null)
{
    private const double RatioMatchTolerance = 0.015;
    private const int MaxSimplifiedRatioComponent = 32;

    private static readonly (string Label, double Ratio)[] FriendlyRatioLabels =
    [
        ("1:1", 1.0),
        ("5:4", 5.0 / 4.0),
        ("4:5", 4.0 / 5.0),
        ("4:3", 4.0 / 3.0),
        ("3:4", 3.0 / 4.0),
        ("3:2", 3.0 / 2.0),
        ("2:3", 2.0 / 3.0),
        ("16:10", 16.0 / 10.0),
        ("10:16", 10.0 / 16.0),
        ("16:9", 16.0 / 9.0),
        ("9:16", 9.0 / 16.0),
        ("2:1", 2.0),
        ("1:2", 0.5),
        ("21:9", 21.0 / 9.0),
        ("9:21", 9.0 / 21.0),
    ];

    public static IReadOnlyList<RegionAspectPreset> Presets { get; } =
    [
        new("Free", null),
        new("1:1", 1.0),
        new("5:4", 5.0 / 4.0, "4:5", 4.0 / 5.0),
        new("4:3", 4.0 / 3.0, "3:4", 3.0 / 4.0),
        new("3:2", 3.0 / 2.0, "2:3", 2.0 / 3.0),
        new("16:10", 16.0 / 10.0, "10:16", 10.0 / 16.0),
        new("16:9", 16.0 / 9.0, "9:16", 9.0 / 16.0),
        new("2:1", 2.0, "1:2", 0.5),
        new("21:9", 21.0 / 9.0, "9:21", 9.0 / 21.0),
    ];

    public static IReadOnlyList<RegionAspectPreset> RatioPresets { get; } = Presets
        .Where(preset => preset.Ratio is not null)
        .ToArray();

    public static IReadOnlyList<RegionAspectDropdownOption> DropdownOptions { get; } = BuildDropdownOptions();

    public bool CanFlip => this.Ratio is not null && this.FlippedRatio is not null && this.FlippedLabel is not null;

    public RegionAspectPresetState GetDisplayState(CaptureRegion? current)
    {
        if (this.Ratio is null)
            return new RegionAspectPresetState(this.Label, IsActive: false, IsFlipped: false, NextRatio: null, NextLabel: null);

        double? currentRatio = current is { Width: > 0, Height: > 0 } r
            ? r.Width / (double)r.Height
            : null;

        if (currentRatio is { } cr && Math.Abs(cr - this.Ratio.Value) <= RatioMatchTolerance)
        {
            return new RegionAspectPresetState(
                this.Label,
                IsActive: true,
                IsFlipped: false,
                NextRatio: this.CanFlip ? this.FlippedRatio : this.Ratio,
                NextLabel: this.CanFlip ? this.FlippedLabel : this.Label);
        }

        if (this.CanFlip && currentRatio is { } crFlipped && Math.Abs(crFlipped - this.FlippedRatio!.Value) <= RatioMatchTolerance)
        {
            return new RegionAspectPresetState(
                this.FlippedLabel!,
                IsActive: true,
                IsFlipped: true,
                NextRatio: this.Ratio,
                NextLabel: this.Label);
        }

        return new RegionAspectPresetState(
            this.Label,
            IsActive: false,
            IsFlipped: false,
            NextRatio: this.Ratio,
            NextLabel: this.Label);
    }

    public string BuildTooltip(RegionAspectPresetState state)
    {
        if (this.Ratio is null)
            return "Free aspect ratio";

        if (state.IsActive && this.CanFlip)
            return $"Flip to {state.NextLabel}";

        if (this.CanFlip)
            return $"Apply {this.Label} (click again for {this.FlippedLabel})";

        return $"Apply {this.Label}";
    }

    public static CaptureRegion ApplyOrFlip(
        CaptureRegion? current,
        RegionAspectPreset preset,
        int viewportWidth,
        int viewportHeight)
    {
        var state = preset.GetDisplayState(current);
        return ApplyPreset(current, state.NextRatio, viewportWidth, viewportHeight);
    }

    public static CaptureRegion FlipOrientation(
        CaptureRegion current,
        int viewportWidth,
        int viewportHeight)
    {
        if (current.Width <= 0 || current.Height <= 0)
            return RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight);

        var flippedRatio = current.Height / (double)current.Width;
        return ApplyPreset(current, flippedRatio, viewportWidth, viewportHeight);
    }

    public static string FormatDropdownPreview(CaptureRegion region, bool aspectLock)
    {
        if (!aspectLock)
            return "Free";

        return FormatAspectRatio(region.Width, region.Height);
    }

    public static bool IsDropdownOptionSelected(
        RegionAspectDropdownOption option,
        CaptureRegion region,
        bool aspectLock)
    {
        if (option.Ratio is null)
            return !aspectLock;

        if (!aspectLock || region.Width <= 0 || region.Height <= 0)
            return false;

        var currentRatio = region.Width / (double)region.Height;
        return Math.Abs(currentRatio - option.Ratio.Value) <= RatioMatchTolerance;
    }

    public static CaptureRegion ApplyPreset(
        CaptureRegion? current,
        double? aspectRatio,
        int viewportWidth,
        int viewportHeight)
    {
        if (viewportWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(viewportWidth), "Viewport width must be positive.");

        if (viewportHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(viewportHeight), "Viewport height must be positive.");

        if (aspectRatio is null)
            return RegionSelectionDefaults.CreateCenteredOrClampExisting(current, viewportWidth, viewportHeight);

        var ratio = aspectRatio.Value;
        if (double.IsNaN(ratio) || double.IsInfinity(ratio) || ratio <= 0)
            throw new ArgumentOutOfRangeException(nameof(aspectRatio), "Aspect ratio must be positive and finite.");

        double targetArea;
        double centerX;
        double centerY;

        if (current is { } existing)
        {
            var clamped = RegionSelectionDefaults.ClampRegion(existing, viewportWidth, viewportHeight);
            targetArea = (double)clamped.Width * clamped.Height;
            centerX = clamped.X + (clamped.Width / 2.0);
            centerY = clamped.Y + (clamped.Height / 2.0);
        }
        else
        {
            var defaultRegion = RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight);
            targetArea = (double)defaultRegion.Width * defaultRegion.Height;
            centerX = viewportWidth / 2.0;
            centerY = viewportHeight / 2.0;
        }

        var minWidth = Math.Min(RegionSelectionState.MinRegionSizePixels, viewportWidth);
        var minHeight = Math.Min(RegionSelectionState.MinRegionSizePixels, viewportHeight);

        var idealHeight = Math.Sqrt(targetArea / ratio);
        var effectiveMinHeight = Math.Max(minHeight, minWidth / ratio);
        var effectiveMaxHeight = Math.Min(viewportHeight, viewportWidth / ratio);

        var constrainedHeight = effectiveMinHeight <= effectiveMaxHeight
            ? Math.Clamp(idealHeight, effectiveMinHeight, effectiveMaxHeight)
            : Math.Clamp(idealHeight, Math.Min(effectiveMaxHeight, minHeight), effectiveMaxHeight);

        var width = Math.Clamp((int)Math.Round(constrainedHeight * ratio, MidpointRounding.AwayFromZero), minWidth, viewportWidth);
        var height = Math.Clamp((int)Math.Round(constrainedHeight, MidpointRounding.AwayFromZero), minHeight, viewportHeight);

        var x = Math.Clamp((int)Math.Round(centerX - (width / 2.0), MidpointRounding.AwayFromZero), 0, viewportWidth - width);
        var y = Math.Clamp((int)Math.Round(centerY - (height / 2.0), MidpointRounding.AwayFromZero), 0, viewportHeight - height);

        return new CaptureRegion(x, y, width, height);
    }

    public static string FormatAspectRatio(int width, int height)
    {
        if (width <= 0 || height <= 0)
            return "-";

        var ratio = (double)width / height;
        foreach (var (label, candidateRatio) in FriendlyRatioLabels)
        {
            if (Math.Abs(ratio - candidateRatio) <= RatioMatchTolerance)
                return label;
        }

        var divisor = GreatestCommonDivisor(width, height);
        var simplifiedWidth = width / divisor;
        var simplifiedHeight = height / divisor;
        if (simplifiedWidth <= MaxSimplifiedRatioComponent && simplifiedHeight <= MaxSimplifiedRatioComponent)
            return $"{simplifiedWidth}:{simplifiedHeight}";

        return $"{ratio.ToString("0.00", CultureInfo.InvariantCulture)}:1";
    }

    private static RegionAspectDropdownOption[] BuildDropdownOptions()
    {
        var options = new List<RegionAspectDropdownOption>(16);
        foreach (var preset in Presets)
        {
            options.Add(new RegionAspectDropdownOption(preset.Label, preset.Ratio));
            if (preset.CanFlip)
                options.Add(new RegionAspectDropdownOption(preset.FlippedLabel!, preset.FlippedRatio));
        }

        return options.ToArray();
    }

    private static int GreatestCommonDivisor(int a, int b)
    {
        while (b != 0)
        {
            var remainder = a % b;
            a = b;
            b = remainder;
        }

        return Math.Max(1, a);
    }
}
