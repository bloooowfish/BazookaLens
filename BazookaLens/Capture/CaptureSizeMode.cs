using System;
using System.Globalization;
using BazookaLens.Diagnostics;
using BazookaLens.UI;

namespace BazookaLens.Capture;

internal enum CaptureSizeMode
{
    Scale = 0,
    TargetLongEdge = 1,
}

internal sealed record TargetResolutionResult(
    int TargetLongEdge,
    int SourceLongEdge,
    double RequestedScale,
    double EffectiveScale,
    double MaxSafeScale,
    bool IsCapped,
    int AchievedLongEdge,
    string? CapNotice);

internal static class TargetResolutionSolver
{
    public const int MinTargetLongEdge = 256;
    public const int MaxTargetLongEdge = 8192;
    public const int DefaultTargetLongEdge = 3840;

    public static readonly (string Label, int LongEdge)[] Presets =
    [
        ("3840", 3840),
        ("5120", 5120),
        ("7680", 7680),
    ];

    public static int ClampTargetLongEdge(int value)
    {
        return Math.Clamp(value, MinTargetLongEdge, MaxTargetLongEdge);
    }

    public static TargetResolutionResult Solve(
        int viewportWidth,
        int viewportHeight,
        bool regionEnabled,
        CaptureRegion? configuredRegion,
        int targetLongEdge,
        uint maxDeviceDimension = ResizeProbeService.MaxDeviceRouteDimension)
    {
        var vw = Math.Max(1, viewportWidth);
        var vh = Math.Max(1, viewportHeight);
        var clampedTarget = ClampTargetLongEdge(targetLongEdge);

        CaptureRegion effectiveSourceRegion;
        if (regionEnabled && configuredRegion is { } r)
        {
            var positiveRegion = new CaptureRegion(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height));
            effectiveSourceRegion = RegionSelectionDefaults.ClampRegion(positiveRegion, vw, vh);
        }
        else
        {
            effectiveSourceRegion = CaptureRegion.Full(vw, vh);
        }

        var sourceLongEdge = Math.Max(1, Math.Max(effectiveSourceRegion.Width, effectiveSourceRegion.Height));
        var rawScale = (double)clampedTarget / sourceLongEdge;
        var requestedScale = Math.Max(CaptureScalePolicy.MinScale, CaptureScalePolicy.Normalize(rawScale));
        var maxSafeScale = CaptureScalePolicy.ComputeMaxSafeScale(vw, vh, maxDeviceDimension);
        var isCapped = CaptureScalePolicy.ExceedsSafeScale(requestedScale, maxSafeScale);
        var effectiveScale = isCapped ? maxSafeScale : requestedScale;

        var deviceTarget = ResizeProbeTarget.FromScale((uint)vw, (uint)vh, effectiveScale);
        var targetWidth = Math.Max(1, checked((int)deviceTarget.Width));
        var targetHeight = Math.Max(1, checked((int)deviceTarget.Height));

        int achievedLongEdge;
        if (regionEnabled && configuredRegion is not null)
        {
            var scaledRegion = effectiveSourceRegion.ScaleWithin(effectiveScale, targetWidth, targetHeight);
            achievedLongEdge = Math.Max(scaledRegion.Width, scaledRegion.Height);
        }
        else
        {
            achievedLongEdge = Math.Max(targetWidth, targetHeight);
        }

        string? capNotice = null;
        if (isCapped)
        {
            var limitReason = maxSafeScale < CaptureScalePolicy.MaxScale - 1e-9
                ? string.Create(CultureInfo.InvariantCulture, $"{maxDeviceDimension}px device limit on {vw}x{vh}")
                : string.Create(CultureInfo.InvariantCulture, $"{CaptureScalePolicy.MaxScale:0.00}x max scale");
            capNotice = string.Create(
                CultureInfo.InvariantCulture,
                $"Target {clampedTarget}px requires {requestedScale:0.00}x; capped at {effectiveScale:0.00}x ({limitReason}, output long edge {achievedLongEdge}px).");
        }

        return new TargetResolutionResult(
            clampedTarget,
            sourceLongEdge,
            requestedScale,
            effectiveScale,
            maxSafeScale,
            isCapped,
            achievedLongEdge,
            capNotice);
    }
}
