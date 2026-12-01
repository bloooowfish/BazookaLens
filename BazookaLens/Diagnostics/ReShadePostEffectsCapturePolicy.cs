using System;

using BazookaLens.Capture;

namespace BazookaLens.Diagnostics;

internal static class ReShadePostEffectsCapturePolicy
{
    public static TimeSpan CaptureTimeout { get; } = TimeSpan.FromMinutes(3);

    public static bool ShouldTryPostEffectsCaptureWithoutResize(CaptureTiming timing, bool bridgeActive)
    {
        return timing == CaptureTiming.AfterImGui && bridgeActive;
    }

    public static bool ShouldArmPostEffectsCaptureAfterSettle(
        CaptureTiming timing,
        bool bridgeActive,
        ReShadeEventCounts beforeSettle,
        ReShadeEventCounts afterSettle)
    {
        return timing == CaptureTiming.AfterImGui &&
               bridgeActive;
    }
}
