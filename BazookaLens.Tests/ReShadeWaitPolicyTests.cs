using BazookaLens.Capture;
using BazookaLens.Diagnostics;

namespace BazookaLens.Tests;

public sealed class ReShadeWaitPolicyTests
{
    [Theory]
    [InlineData("Fast", false, true, true, 120)]
    [InlineData("Auto", false, true, true, 360)]
    [InlineData("Long", false, true, true, 720)]
    [InlineData("Fast", false, false, false, 120)]
    [InlineData("Auto", false, false, false, 360)]
    [InlineData("Long", false, false, false, 720)]
    [InlineData("Fast", true, true, true, 3)]
    [InlineData("Auto", true, true, true, 3)]
    [InlineData("Long", true, true, true, 10)]
    [InlineData("Fast", true, true, false, 5)]
    [InlineData("Auto", true, true, false, 15)]
    [InlineData("Long", true, true, false, 60)]
    [InlineData("Fast", true, false, true, 10)]
    [InlineData("Auto", true, false, true, 15)]
    [InlineData("Long", true, false, true, 60)]
    [InlineData("Fast", true, false, false, 30)]
    [InlineData("Auto", true, false, false, 60)]
    [InlineData("Long", true, false, false, 180)]
    public void ComputeNonDofWarmupFramesMatchesSpecTable(
        string policyName,
        bool runtimeSupported,
        bool allTechniquesStateless,
        bool unchangedResolution,
        int expectedFrames)
    {
        var policy = Enum.Parse<ReShadeWaitPolicy>(policyName);
        var actual = ReShadeStatelessTechniqueCatalog.ComputeNonDofWarmupFrames(
            policy,
            runtimeSupported,
            allTechniquesStateless,
            unchangedResolution);

        Assert.Equal(expectedFrames, actual);
    }

    [Fact]
    public void ComputeNonDofWarmupFramesDefaultsUnknownEnumValueToAuto()
    {
        var frames = ReShadeStatelessTechniqueCatalog.ComputeNonDofWarmupFrames(
            (ReShadeWaitPolicy)99,
            runtimeSupported: true,
            allTechniquesStateless: false,
            unchangedResolution: false);

        Assert.Equal(60, frames);
    }

    [Theory]
    [InlineData("Color")]
    [InlineData("Levels")]
    [InlineData("curves")]
    [InlineData("LUT")]
    [InlineData("LiftGammaGain")]
    [InlineData("Vibrance")]
    [InlineData("Clarity")]
    [InlineData("Technicolor")]
    [InlineData("Technicolor2")]
    [InlineData("Tonemap")]
    [InlineData("LumaSharpen")]
    [InlineData("CAS")]
    [InlineData("AdaptiveSharpen")]
    [InlineData("Vignette")]
    [InlineData("Border")]
    [InlineData("Tint")]
    [InlineData("DPX")]
    [InlineData("Sepia")]
    [InlineData("Monochrome")]
    [InlineData("Daltonize")]
    [InlineData("FakeHDR")]
    [InlineData("HDR")]
    [InlineData("ColorMatrix")]
    [InlineData("FilmicPass")]
    [InlineData("FilmicAnamorphSharpen")]
    [InlineData("Deband")]
    [InlineData("CA")]
    [InlineData("ChromaticAberration")]
    [InlineData("Prism")]
    [InlineData("Smart_Sharp")]
    [InlineData("SurfaceSharpen")]
    [InlineData("  Levels  ")]
    public void StatelessCatalogIncludesKnownStatelessTechniques(string techniqueName)
    {
        Assert.True(ReShadeStatelessTechniqueCatalog.IsStateless(techniqueName));
    }

    [Theory]
    [InlineData("PPFX_SSDO")]
    [InlineData("RTGI")]
    [InlineData("qUINT_rtgi")]
    [InlineData("MXAO")]
    [InlineData("ADOF")]
    [InlineData("CinematicDOF")]
    [InlineData("EyeAdaptation")]
    [InlineData("Bloom")]
    [InlineData("Bloom_Temporal")]
    [InlineData("LongExposure")]
    [InlineData("UnknownCustomShader")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void StatelessCatalogExcludesTemporalDepthDofAndUnknownTechniques(string? techniqueName)
    {
        Assert.False(ReShadeStatelessTechniqueCatalog.IsStateless(techniqueName));
    }

    [Fact]
    public void AreAllStatelessTreatsEmptyOrNullAsStatelessAndRejectsMixedLists()
    {
        Assert.True(ReShadeStatelessTechniqueCatalog.AreAllStateless(null));
        Assert.True(ReShadeStatelessTechniqueCatalog.AreAllStateless([]));
        Assert.True(ReShadeStatelessTechniqueCatalog.AreAllStateless(["Levels", "CAS", "Vignette"]));
        Assert.False(ReShadeStatelessTechniqueCatalog.AreAllStateless(["Levels", "MXAO"]));
        Assert.False(ReShadeStatelessTechniqueCatalog.AreAllStateless(["PPFX_SSDO"]));
    }

    [Fact]
    public void ScaledCaptureTimingPolicyRestoresSettleFloorForReShadeAndViewportCaptures()
    {
        Assert.Equal(120, ScaledCaptureTimingPolicy.PresentationSettleTicks);
        Assert.Equal(5, ScaledCaptureTimingPolicy.PresentationStableTicks);
        Assert.Equal(120, ScaledCaptureTimingPolicy.ReShadePresentationSettleTicks);
        Assert.Equal(5, ScaledCaptureTimingPolicy.ReShadePresentationStableTicks);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), ScaledCaptureTimingPolicy.MinimumResizeSettleDuration);

        Assert.Equal((120, 5), ScaledCaptureTimingPolicy.GetSettleTicks(useReShadePostEffects: true));
        Assert.Equal((120, 5), ScaledCaptureTimingPolicy.GetSettleTicks(useReShadePostEffects: false));
    }

    [Fact]
    public void ResizeProbeSettlePolicyEnforcesBothTickAndWallClockDurationFloors()
    {
        var minDuration = TimeSpan.FromMilliseconds(1500);

        // 120 ticks reached early (~800ms on 144Hz): must keep waiting for wall-clock floor.
        var tooEarly = ResizeProbeSettlePolicy.Decide(
            elapsedTicks: 120,
            consecutiveStableTicks: 10,
            minimumSettleTicks: 120,
            requiredStableTicks: 5,
            elapsedDuration: TimeSpan.FromMilliseconds(800),
            minimumSettleDuration: minDuration);
        Assert.False(tooEarly.Ready);
        Assert.Equal(ResizeProbeSettleWaitReason.WaitingForMinimumTicks, tooEarly.Reason);

        // Duration reached, but tick floor not yet met (low FPS): must keep waiting.
        var tooFewTicks = ResizeProbeSettlePolicy.Decide(
            elapsedTicks: 60,
            consecutiveStableTicks: 10,
            minimumSettleTicks: 120,
            requiredStableTicks: 5,
            elapsedDuration: TimeSpan.FromMilliseconds(2000),
            minimumSettleDuration: minDuration);
        Assert.False(tooFewTicks.Ready);
        Assert.Equal(ResizeProbeSettleWaitReason.WaitingForMinimumTicks, tooFewTicks.Reason);

        // Both floors met and stable ticks met: Ready.
        var ready = ResizeProbeSettlePolicy.Decide(
            elapsedTicks: 120,
            consecutiveStableTicks: 5,
            minimumSettleTicks: 120,
            requiredStableTicks: 5,
            elapsedDuration: TimeSpan.FromMilliseconds(1500),
            minimumSettleDuration: minDuration);
        Assert.True(ready.Ready);
        Assert.Equal(ResizeProbeSettleWaitReason.Ready, ready.Reason);
    }
}
