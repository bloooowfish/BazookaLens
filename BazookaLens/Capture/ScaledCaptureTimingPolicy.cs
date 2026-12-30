namespace BazookaLens.Capture;

internal static class ScaledCaptureTimingPolicy
{
    public const int PresentationSettleTicks = 120;
    public const int PresentationStableTicks = 5;
    public const int ReShadePresentationSettleTicks = 0;
    public const int ReShadePresentationStableTicks = PresentationStableTicks;

    public static (int MinimumSettleTicks, int RequiredStableTicks) GetSettleTicks(bool useReShadePostEffects)
        => useReShadePostEffects
            ? (ReShadePresentationSettleTicks, ReShadePresentationStableTicks)
            : (PresentationSettleTicks, PresentationStableTicks);
}
