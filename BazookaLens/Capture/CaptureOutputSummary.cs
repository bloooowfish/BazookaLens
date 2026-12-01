using System.Globalization;
using BazookaLens.Diagnostics;
using BazookaLens.UI;

namespace BazookaLens.Capture;

internal sealed record CaptureOutputSummary(
    int ViewportWidth,
    int ViewportHeight,
    bool RegionEnabled,
    CaptureRegion EffectiveSourceRegion,
    bool IsRegionOutOfBounds,
    double Scale,
    int OutputWidth,
    int OutputHeight,
    CaptureImageFormat ImageFormat,
    long EstimatedBmpBytes,
    string AspectRatioText,
    string? SizeWarning)
{
    private const long LargeBmpThresholdBytes = 100L * 1024 * 1024;
    private const int EightKWidth = 7680;
    private const int EightKHeight = 4320;

    public static CaptureOutputSummary Compute(
        int viewportWidth,
        int viewportHeight,
        bool regionEnabled,
        CaptureRegion? configuredRegion,
        double scale,
        CaptureImageFormat format)
    {
        var vw = Math.Max(1, viewportWidth);
        var vh = Math.Max(1, viewportHeight);
        var effectiveScale = NormalizeScaleSafe(scale);

        CaptureRegion effectiveSourceRegion;
        bool isRegionOutOfBounds;
        int outputWidth;
        int outputHeight;

        if (regionEnabled && configuredRegion is { } r)
        {
            isRegionOutOfBounds = r.X < 0
                || r.Y < 0
                || r.Width <= 0
                || r.Height <= 0
                || (long)r.X + r.Width > vw
                || (long)r.Y + r.Height > vh;

            var positiveRegion = new CaptureRegion(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height));
            effectiveSourceRegion = RegionSelectionDefaults.ClampRegion(positiveRegion, vw, vh);
            var scaledRegion = effectiveSourceRegion.Scale(effectiveScale);
            outputWidth = Math.Max(1, scaledRegion.Width);
            outputHeight = Math.Max(1, scaledRegion.Height);
        }
        else
        {
            isRegionOutOfBounds = false;
            effectiveSourceRegion = CaptureRegion.Full(vw, vh);
            var target = ResizeProbeTarget.FromScale((uint)vw, (uint)vh, effectiveScale);
            outputWidth = checked((int)target.Width);
            outputHeight = checked((int)target.Height);
        }

        var estimatedBmpBytes = (long)outputWidth * outputHeight * 4L;
        var aspectRatioText = RegionAspectPreset.FormatAspectRatio(outputWidth, outputHeight);
        var sizeWarning = BuildSizeWarning(format, estimatedBmpBytes, outputWidth, outputHeight);

        return new CaptureOutputSummary(
            vw,
            vh,
            regionEnabled,
            effectiveSourceRegion,
            isRegionOutOfBounds,
            effectiveScale,
            outputWidth,
            outputHeight,
            format,
            estimatedBmpBytes,
            aspectRatioText,
            sizeWarning);
    }

    private static double NormalizeScaleSafe(double scale)
    {
        if (double.IsNaN(scale) || double.IsInfinity(scale) || scale <= 0)
            return CaptureScalePolicy.DefaultScale;

        var normalized = CaptureScalePolicy.Normalize(scale);
        if (double.IsNaN(normalized) || double.IsInfinity(normalized) || normalized <= 0)
            return CaptureScalePolicy.DefaultScale;

        return normalized;
    }

    private static string? BuildSizeWarning(
        CaptureImageFormat format,
        long estimatedBmpBytes,
        int outputWidth,
        int outputHeight)
    {
        if (format == CaptureImageFormat.Bmp && estimatedBmpBytes >= LargeBmpThresholdBytes)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Large BMP (~{estimatedBmpBytes / (1024.0 * 1024.0):0.#} MB); PNG is much smaller.");
        }

        if (outputWidth > EightKWidth || outputHeight > EightKHeight)
            return "Very high resolution (>8K) may use heavy VRAM.";

        return null;
    }
}
