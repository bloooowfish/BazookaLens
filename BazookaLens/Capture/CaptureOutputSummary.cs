using System.Globalization;
using BazookaLens.Diagnostics;
using BazookaLens.Localization;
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
    string? SizeWarning,
    double MaxSafeScale,
    bool ExceedsDeviceLimit,
    string? BlockingError,
    CaptureSizeMode SizeMode = CaptureSizeMode.Scale,
    int? TargetLongEdge = null,
    bool IsTargetCapped = false,
    string? TargetCapNotice = null)
{
    private const long LargeBmpThresholdBytes = 100L * 1024 * 1024;
    private const int EightKWidth = 7680;
    private const int EightKHeight = 4320;

    public static CaptureOutputSummary Compute(
        int viewportWidth,
        int viewportHeight,
        bool regionEnabled,
        CaptureRegion? configuredRegion,
        CaptureSizeMode sizeMode,
        double scale,
        int targetLongEdge,
        CaptureImageFormat format)
    {
        if (sizeMode != CaptureSizeMode.TargetLongEdge)
            return Compute(viewportWidth, viewportHeight, regionEnabled, configuredRegion, scale, format);

        var solved = TargetResolutionSolver.Solve(
            viewportWidth,
            viewportHeight,
            regionEnabled,
            configuredRegion,
            targetLongEdge);

        var baseSummary = Compute(
            viewportWidth,
            viewportHeight,
            regionEnabled,
            configuredRegion,
            solved.EffectiveScale,
            format);

        return baseSummary with
        {
            SizeMode = CaptureSizeMode.TargetLongEdge,
            TargetLongEdge = solved.TargetLongEdge,
            IsTargetCapped = solved.IsCapped,
            TargetCapNotice = solved.CapNotice,
        };
    }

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
        var deviceTarget = ResizeProbeTarget.FromScale((uint)vw, (uint)vh, effectiveScale);
        var targetWidth = Math.Max(1, checked((int)deviceTarget.Width));
        var targetHeight = Math.Max(1, checked((int)deviceTarget.Height));
        var maxSafeScale = CaptureScalePolicy.ComputeMaxSafeScale(vw, vh);
        var requiresDeviceResize = Math.Abs(effectiveScale - 1.0) > double.Epsilon;
        var exceedsDeviceLimit = requiresDeviceResize
            && (deviceTarget.Width > ResizeProbeService.MaxDeviceRouteDimension
                || deviceTarget.Height > ResizeProbeService.MaxDeviceRouteDimension);
        var blockingError = exceedsDeviceLimit
            ? Loc.Tf(
                "summary.err.exceeds_limit",
                deviceTarget.Width,
                deviceTarget.Height,
                ResizeProbeService.MaxDeviceRouteDimension,
                vw,
                vh,
                maxSafeScale.ToString("0.00", CultureInfo.InvariantCulture))
            : null;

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
            var scaledRegion = effectiveSourceRegion.ScaleWithin(effectiveScale, targetWidth, targetHeight);
            outputWidth = Math.Max(1, scaledRegion.Width);
            outputHeight = Math.Max(1, scaledRegion.Height);
        }
        else
        {
            isRegionOutOfBounds = false;
            effectiveSourceRegion = CaptureRegion.Full(vw, vh);
            outputWidth = targetWidth;
            outputHeight = targetHeight;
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
            sizeWarning,
            maxSafeScale,
            exceedsDeviceLimit,
            blockingError);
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
            return Loc.Tf(
                "summary.warn.large_bmp",
                (estimatedBmpBytes / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture));
        }

        if (outputWidth > EightKWidth || outputHeight > EightKHeight)
            return Loc.T("summary.warn.over_8k");

        return null;
    }
}
