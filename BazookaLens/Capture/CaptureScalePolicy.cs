using System.Globalization;
using BazookaLens.Diagnostics;
using BazookaLens.Localization;

namespace BazookaLens.Capture;

internal static class CaptureScalePolicy
{
    public const double MinScale = 0.01;
    public const double DefaultScale = 2.0;
    public const double MaxScale = 4.0;

    public static string ValidRangeError => FormatRangeError("Scale");

    public static string FormatRangeError(string subject)
    {
        var maxScale = MaxScale.ToString("0.00", CultureInfo.InvariantCulture);
        return string.Equals(subject, "Scale", StringComparison.Ordinal)
            ? Loc.Tf("scale.err.range", maxScale)
            : $"{subject} must be greater than 0 and no more than {maxScale}.";
    }

    public static double Normalize(double scale)
    {
        return Math.Round(scale, 2, MidpointRounding.AwayFromZero);
    }

    public static double ComputeMaxSafeScale(
        int viewportWidth,
        int viewportHeight,
        uint maxDimension = ResizeProbeService.MaxDeviceRouteDimension)
    {
        var vw = Math.Max(1, viewportWidth);
        var vh = Math.Max(1, viewportHeight);
        var largestDimension = (ulong)Math.Max(vw, vh);
        var flooredHundredths = ((ulong)maxDimension * 100UL) / largestDimension;
        var safeScale = flooredHundredths / 100.0;
        return Math.Clamp(safeScale, MinScale, MaxScale);
    }

    public static bool ExceedsSafeScale(double scale, double maxSafeScale)
    {
        return scale > maxSafeScale + 1e-9;
    }

    public static bool IsValid(double scale, out string? error)
    {
        if (double.IsNaN(scale) || double.IsInfinity(scale) || scale <= 0 || scale > MaxScale)
        {
            error = ValidRangeError;
            return false;
        }

        error = null;
        return true;
    }

    public static double NormalizeOrThrow(double scale)
    {
        var normalized = Normalize(scale);
        if (!IsValid(normalized, out var error))
            throw new ArgumentOutOfRangeException(nameof(scale), error);

        return normalized;
    }
}
