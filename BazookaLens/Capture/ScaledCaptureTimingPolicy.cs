using System;

namespace BazookaLens.Capture;

internal static class ScaledCaptureTimingPolicy
{
    public const int PresentationSettleTicks = 120;
    public const int PresentationStableTicks = 5;
    public const int ReShadePresentationSettleTicks = PresentationSettleTicks;
    public const int ReShadePresentationStableTicks = PresentationStableTicks;
    public static readonly TimeSpan MinimumResizeSettleDuration = TimeSpan.FromMilliseconds(1500);

    public static (int MinimumSettleTicks, int RequiredStableTicks) GetSettleTicks(bool useReShadePostEffects)
        => useReShadePostEffects
            ? (ReShadePresentationSettleTicks, ReShadePresentationStableTicks)
            : (PresentationSettleTicks, PresentationStableTicks);
}
