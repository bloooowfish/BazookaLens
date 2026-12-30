using BazookaLens.Diagnostics;

namespace BazookaLens.Tests;

public sealed class ReShadeCaptureReadinessTests
{
    private static readonly ReShadeDofProfile Adof = new(true, false, [new("ADOF", 0.01f, 1)]);
    private static TimeSpan Time(int frame) => TimeSpan.FromMilliseconds(frame * 16);

    [Fact]
    public void SlowAdofWithZeroFocusCannotPassEarlyAndWaitsFullWarmup()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        var required = Adof.WarmupFrames;
        Assert.InRange(required, 688, 689);
        for (var i = 1; i < required; i++)
            Assert.False(readiness.Observe(1, Time(i), Adof, _ => 0f));
        Assert.False(readiness.Snapshot.IsEarlyLocking);
        Assert.True(readiness.Observe(1, Time(required), Adof, _ => 0f));
    }

    [Fact]
    public void SlowAdofWithBitLockedPositiveFocusPassesAfterGuardWindowAndIdenticalSamples()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        // Frame 1 sets lastReset = 16ms and IdenticalStreak = 0.
        // At frame 30 (480ms), elapsed = 464ms < 500ms; at frame 33 (528ms), elapsed = 512ms >= 500ms and streak = 32 >= 24.
        for (var i = 1; i < ReShadeCaptureReadiness.EarlyLockMinFrames; i++)
            Assert.False(readiness.Observe(1, Time(i), Adof, _ => 0.1f));

        Assert.True(readiness.Snapshot.IsEarlyLocking);
        Assert.Equal(ReShadeCaptureReadiness.EarlyLockRequiredIdenticalSamples, readiness.Snapshot.RequiredStableSamples);
        Assert.InRange(readiness.Snapshot.StableSamples, 1, 29);

        // Even at frame 30, 500ms has not elapsed since frame 1 reset.
        Assert.False(readiness.Observe(1, Time(ReShadeCaptureReadiness.EarlyLockMinFrames), Adof, _ => 0.1f));

        int accepted = 0;
        for (var i = ReShadeCaptureReadiness.EarlyLockMinFrames + 1; i <= 60; i++)
        {
            if (readiness.Observe(1, Time(i), Adof, _ => 0.1f))
            {
                accepted = i;
                break;
            }
        }
        Assert.InRange(accepted, 32, 35);
    }

    [Fact]
    public void SlowAdofAtHighFpsRespectsBothMinDurationAndMinFramesGuardWindow()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        // 120fps (8ms per frame): 40 frames is only 312ms (< 500ms), so still blocked until 500ms elapses.
        for (var i = 1; i <= 40; i++)
            Assert.False(readiness.Observe(1, TimeSpan.FromMilliseconds(i * 8), Adof, _ => 0.1f));
        Assert.False(readiness.Observe(1, TimeSpan.FromMilliseconds(500), Adof, _ => 0.1f));
        Assert.True(readiness.Observe(1, TimeSpan.FromMilliseconds(520), Adof, _ => 0.1f));
    }

    [Fact]
    public void MovingFocusKeepsWaitingAfterTheCalculatedWarmup()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        for (var i = 1; i <= 800; i++)
            Assert.False(readiness.Observe(1, Time(i), Adof, _ => i % 2 == 0 ? 0.1f : 0.2f));
    }

    [Fact]
    public void ReloadDiscardsPreviousWarmupAndFocusHistory()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        for (var i = 1; i <= 60; i++)
            readiness.Observe(1, Time(i), Adof, _ => 0.1f);
        readiness.Invalidate(1, Time(61));
        Assert.Equal(0, readiness.Frames);
        Assert.Equal(0, readiness.Snapshot.CurrentFrames);
        // Zero focus after invalidate cannot reuse previous warmup or early-lock.
        for (var i = 62; i < 62 + Adof.WarmupFrames - 1; i++)
            Assert.False(readiness.Observe(1, Time(i), Adof, _ => 0f));
        // Positive constant focus also resets streak and must wait the early-lock guard window again.
        readiness.Invalidate(1, Time(1000));
        for (var i = 1001; i < 1001 + ReShadeCaptureReadiness.EarlyLockMinFrames; i++)
            Assert.False(readiness.Observe(1, Time(i), Adof, _ => 0.1f));
    }

    [Fact]
    public void UnrelatedRuntimeCannotAdvanceOrResetSelectedRuntime()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        readiness.Observe(1, Time(1), Adof, _ => 0.1f);
        readiness.Invalidate(2, Time(2));
        Assert.False(readiness.Observe(2, Time(3), Adof, _ => throw new Exception("Wrong runtime sampled")));
        Assert.Equal(1, readiness.Frames);
    }

    [Fact]
    public void ExtraDelayStartsOnlyAfterAutomaticReadiness()
    {
        using var readiness = new ReShadeCaptureReadiness(5);
        var profile = new ReShadeDofProfile(true, false, []);
        for (var i = 1; i < profile.WarmupFrames + 5; i++)
            Assert.False(readiness.Observe(1, Time(i), profile, _ => null));
        Assert.True(readiness.Observe(1, Time(profile.WarmupFrames + 5), profile, _ => null));
    }

    [Fact]
    public void GpuBusySamplesDoNotCountAsStableOrEraseValidSampleHistory()
    {
        using var warmupReadiness = new ReShadeCaptureReadiness(0);
        var profile = new ReShadeDofProfile(true, false, [new("CinematicDOF", 1, 1)]);
        for (var i = 1; i <= 80; i++)
        {
            var ready = warmupReadiness.Observe(1, Time(i), profile, _ => i % 2 == 0 ? 0f : null);
            Assert.Equal(i >= 60 && i % 2 == 0, ready);
        }

        using var earlyLockReadiness = new ReShadeCaptureReadiness(0);
        for (var i = 1; i <= 80; i++)
        {
            var ready = earlyLockReadiness.Observe(1, Time(i), profile, _ => i % 2 == 0 ? 0.1f : null);
            Assert.Equal(i >= 34 && i % 2 == 0, ready);
        }
    }

    [Fact]
    public void ChangedFocusSpeedRecalculatesWarmupFromScratch()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        for (var i = 1; i <= 700; i++)
            readiness.Observe(1, Time(i), Adof, _ => 0.1f);
        var slower = new ReShadeDofProfile(true, false, [new("ADOF", 0.0025f, 1)]);
        Assert.False(readiness.Observe(1, Time(701), slower, _ => 0.1f));
        Assert.Equal(1, readiness.Frames);
        Assert.InRange(slower.WarmupFrames, 2759, 2761);
    }

    [Fact]
    public void BothDofsMustHaveValidStableSamples()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        var profile = new ReShadeDofProfile(true, false, [new("ADOF", 1, 1), new("CinematicDOF", 1, 2)]);
        for (var i = 1; i <= 100; i++)
            Assert.False(readiness.Observe(1, Time(i), profile, effect => effect.Name == "ADOF" ? 0.1f : null));
        for (var i = 101; i <= 115; i++)
            readiness.Observe(1, Time(i), profile, _ => 0.1f);
        Assert.True(readiness.Observe(1, Time(116), profile, _ => 0.1f));
    }

    [Fact]
    public void StaggeredSamplesCanApproveCandidateButCannotApproveChangedCandidateFocus()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        var profile = new ReShadeDofProfile(true, false, [new("ADOF", 1, 1, "A.fx"), new("ADOF", 1, 2, "B.fx")]);
        bool ready = false;
        for (int i = 1; i <= 80; i++)
            ready = readiness.Observe(1, Time(i), profile, e => (e.FocusView == 1) == (i % 2 == 0)
                ? e.FocusView * 0.1f : null);
        Assert.True(ready);
        Assert.True(readiness.AcceptsCapturedFocus(profile.Effects[0], 0.1f));
        Assert.True(readiness.AcceptsCapturedFocus(profile.Effects[1], 0.2f));
        Assert.False(readiness.AcceptsCapturedFocus(profile.Effects[0], 0.2f));
    }

    [Fact]
    public void DefaultUnscaledCaptureTakesShortPathOnlyWithFreshSteadyFocus()
    {
        using var moving = new ReShadeCaptureReadiness(0, unchangedResolution: true);
        using var steady = new ReShadeCaptureReadiness(0, unchangedResolution: true);
        int firstReady = 0;
        for (int i = 1; i <= 120; i++)
        {
            Assert.False(moving.Observe(1, Time(i), Adof, _ => i % 2 == 0 ? 0.1f : 0.2f));
            if (steady.Observe(1, Time(i), Adof, _ => 0.1f) && firstReady == 0)
                firstReady = i;
        }
        Assert.Equal(17, firstReady);
    }

    [Fact]
    public void UnscaledStableAdofCanShortenWarmupButStillHonorsExtraDelayAndInvalidation()
    {
        using var readiness = new ReShadeCaptureReadiness(10, unchangedResolution: true);
        int accepted = Enumerable.Range(1, 100).First(i => readiness.Observe(1, Time(i), Adof, _ => 0.1f));
        Assert.InRange(accepted, 27, 30);
        readiness.Invalidate(1, Time(accepted));
        for (int i = 1; i < ReShadeCaptureReadiness.EarlyLockMinFrames; i++)
            Assert.False(readiness.Observe(1, Time(accepted + i), Adof, _ => 0.1f));
        using var zeroFocus = new ReShadeCaptureReadiness(10);
        for (int i = 1; i < Adof.WarmupFrames; i++)
            Assert.False(zeroFocus.Observe(1, Time(i), Adof, _ => 0f));

        // ExtraWaitFrames still applies after early-lock automatic readiness latches.
        using var withExtra = new ReShadeCaptureReadiness(10);
        int readyWithExtra = Enumerable.Range(1, 100).First(i => withExtra.Observe(1, Time(i), Adof, _ => 0.1f));
        Assert.InRange(readyWithExtra, 42, 45);
        Assert.True(withExtra.Snapshot.InExtraDelay);
        Assert.Equal(10, withExtra.Snapshot.CurrentFrames);
        Assert.Equal(10, withExtra.Snapshot.TargetFrames);
    }

    [Fact]
    public void NonDofAndUnsupportedProfilesNeverTriggerEarlyLock()
    {
        using var nonDof = new ReShadeCaptureReadiness(0);
        var noDofProfile = new ReShadeDofProfile(true, false, []);
        for (var i = 1; i < noDofProfile.WarmupFrames; i++)
            Assert.False(nonDof.Observe(1, Time(i), noDofProfile, _ => 0.1f));
        Assert.False(nonDof.Snapshot.IsEarlyLocking);
        Assert.True(nonDof.Snapshot.IsFallback);
        Assert.True(nonDof.Observe(1, Time(noDofProfile.WarmupFrames), noDofProfile, _ => 0.1f));

        using var unsupported = new ReShadeCaptureReadiness(0);
        for (var i = 1; i <= 60; i++)
            Assert.False(unsupported.Observe(1, Time(i), ReShadeDofProfile.Unsupported, _ => 0.1f));
        Assert.False(unsupported.Snapshot.IsEarlyLocking);
        Assert.True(unsupported.Snapshot.IsFallback);
    }

    [Fact]
    public void SnapshotTracksLoadingAndMeasuredFps()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        Assert.False(readiness.Observe(1, Time(1), new ReShadeDofProfile(true, true, []), _ => null));
        Assert.True(readiness.Snapshot.Loading);
        Assert.Equal(0, readiness.Snapshot.CurrentFrames);

        Assert.False(readiness.Observe(1, Time(2), Adof, _ => 0.25f));
        Assert.False(readiness.Snapshot.Loading);
        Assert.Equal("ADOF", readiness.Snapshot.ActiveDofName);
        Assert.Equal(0.25f, readiness.Snapshot.MeasuredFocus);
        Assert.Equal(0.0, readiness.Snapshot.MeasuredFps);

        for (var i = 3; i <= 25; i++)
            readiness.Observe(1, Time(i), Adof, _ => 0.25f);
        Assert.True(readiness.Snapshot.MeasuredFps > 0.0);
    }

    [Fact]
    public void VerySlowCinematicDofKeepsEarningTimeAtThirtyFpsUntilWarmupAndDelayFinish()
    {
        using var readiness = new ReShadeCaptureReadiness(3600);
        var profile = new ReShadeDofProfile(true, false, [new("CinematicDOF", 0.001f, 1)]);
        bool ready = false;
        for (int i = 1; i <= profile.WarmupFrames + 3600; i++)
        {
            var now = TimeSpan.FromSeconds(i / 30d);
            ready = readiness.Observe(1, now, profile, _ => 0.1f);
            Assert.True(now - readiness.LastProgress < TimeSpan.FromMinutes(3));
        }
        Assert.True(ready);
        var last = readiness.LastProgress;
        for (int i = 0; i < 100; i++)
            readiness.Observe(1, last + Time(i + 1), profile, _ => i % 2);
        Assert.Equal(last, readiness.LastProgress);
    }

    [Fact]
    public void SlowWarmupCanRestartWhileRepeatedInvalidationEventuallyRunsOutOfCredit()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        var profile = new ReShadeDofProfile(true, false, [new("CinematicDOF", 0.001f, 1)]);
        int frame = 0;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            var before = readiness.LastProgress;
            readiness.Invalidate(1, Time(frame));
            for (int i = 1; i <= profile.WarmupFrames; i++)
                readiness.Observe(1, Time(++frame), profile, _ => 0.1f);
            Assert.Equal(attempt < 3, readiness.LastProgress > before);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(float.NaN)]
    public void InvalidOrStoppedFocusDoesNotBecomeReady(float blend) =>
        Assert.Throws<InvalidOperationException>(() => ReShadeCaptureReadiness.FramesToConverge(blend));

    [Fact]
    public void LoadingDoesNotCountAsRenderedWarmup()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        for (var i = 0; i < 1000; i++)
            Assert.False(readiness.Observe(1, Time(i), new(true, true, []), _ => null));
        Assert.Equal(0, readiness.Frames);
    }

    [Fact]
    public void SmallFocusMotionIsNotMistakenForConvergenceAtSlowSpeeds()
    {
        Assert.False(ReShadeCaptureReadiness.FocusIsStable(0.1f, 0.10005f, 0.01f));
        Assert.False(ReShadeCaptureReadiness.FocusIsStable(0.1f, 0.2f, 0.99999f));
        Assert.True(ReShadeCaptureReadiness.FocusIsStable(0.1f, 0.1f, 0.01f));
    }

    [Fact]
    public void DestroyedRuntimeCanBeReplacedWithoutReusingItsWarmup()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        readiness.Observe(1, Time(1), Adof, _ => 0.1f);
        readiness.Invalidate(1, Time(2));
        Assert.False(readiness.Observe(2, Time(3), Adof, _ => 0.1f));
        Assert.Equal((nint)2, readiness.Runtime);
        Assert.Equal(1, readiness.Frames);
    }

    [Theory]
    [InlineData(6, 0, true)]
    [InlineData(6, 6, true)]
    [InlineData(6, 7, true)]
    [InlineData(6, 8, true)]
    [InlineData(6, 9, false)]
    [InlineData(5, 9, false)]
    [InlineData(7, 0, false)]
    public void UnknownSdkLayoutsNeverCallNativeRuntimeMethods(int major, int minor, bool expected) =>
        Assert.Equal(expected, ReShadeRuntimeDofReader.Supports(new Version(major, minor)));

    [Fact]
    public void SlowAdofWithOneUlpR16FOscillationTriggersEarlyLockAndAcceptsCapturedFocus()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        float[] oscillating = [0.019989014f, 0.020004272f, 0.020019531f];

        int accepted = 0;
        for (var i = 1; i <= 60; i++)
        {
            var sample = oscillating[(i - 1) % oscillating.Length];
            if (readiness.Observe(1, Time(i), Adof, _ => sample))
            {
                accepted = i;
                break;
            }
        }

        Assert.InRange(accepted, ReShadeCaptureReadiness.EarlyLockMinFrames, 40);
        Assert.True(readiness.IsDelayMet);
        Assert.True(readiness.Snapshot.IsEarlyLocking);
        Assert.True(readiness.AcceptsCapturedFocus(Adof.Effects[0], 0.019989014f));
        Assert.True(readiness.AcceptsCapturedFocus(Adof.Effects[0], 0.020019531f));
        Assert.False(readiness.AcceptsCapturedFocus(Adof.Effects[0], 0.04f));
    }

    [Fact]
    public void SlowMonotonicDriftDoesNotTriggerEarlyLockOrStability()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        for (var i = 1; i <= 100; i++)
        {
            var drifting = 0.1f + (i * 0.0005f);
            Assert.False(readiness.Observe(1, Time(i), Adof, _ => drifting));
        }

        Assert.False(readiness.IsDelayMet);
    }

    [Fact]
    public void PostConvergenceEarlyLockCompletesPromptlyInTenStableSamples()
    {
        using var readiness = new ReShadeCaptureReadiness(0);
        // Simulate 60 frames (~1s) of focus converging before settling.
        for (var i = 1; i <= 60; i++)
        {
            var converging = 0.1f + (i * 0.001f);
            Assert.False(readiness.Observe(1, Time(i), Adof, _ => converging));
        }

        var settledValue = 0.16f;
        int framesAfterSettle = 0;
        for (var i = 61; i <= 90; i++)
        {
            framesAfterSettle++;
            if (readiness.Observe(1, Time(i), Adof, _ => settledValue))
                break;
        }

        Assert.InRange(framesAfterSettle, 11, 18);
        Assert.True(readiness.IsDelayMet);
        Assert.Equal(10, readiness.Snapshot.RequiredStableSamples);
    }

    [Theory]
    [InlineData("Fast", true, new[] { "Levels", "CAS" }, 3)]
    [InlineData("Auto", true, new[] { "Levels", "CAS" }, 3)]
    [InlineData("Long", true, new[] { "Levels", "CAS" }, 10)]
    [InlineData("Fast", false, new[] { "Levels", "CAS" }, 15)]
    [InlineData("Auto", false, new[] { "Levels", "CAS" }, 30)]
    [InlineData("Long", false, new[] { "Levels", "CAS" }, 60)]
    [InlineData("Fast", true, new[] { "Levels", "MXAO" }, 10)]
    [InlineData("Auto", true, new[] { "Levels", "MXAO" }, 15)]
    [InlineData("Long", true, new[] { "Levels", "MXAO" }, 60)]
    [InlineData("Fast", false, new[] { "RTGI" }, 30)]
    [InlineData("Auto", false, new[] { "RTGI" }, 120)]
    [InlineData("Long", false, new[] { "RTGI" }, 240)]
    public void NonDofReadinessUsesWaitPolicyAndTechniqueCatalogBudget(
        string policyName,
        bool unchangedResolution,
        string[] enabledTechniques,
        int expectedFrames)
    {
        var policy = Enum.Parse<ReShadeWaitPolicy>(policyName);
        using var readiness = new ReShadeCaptureReadiness(0, unchangedResolution, policy);
        var profile = new ReShadeDofProfile(true, false, [], enabledTechniques);

        for (var i = 1; i < expectedFrames; i++)
            Assert.False(readiness.Observe(1, Time(i), profile, _ => null));

        Assert.True(readiness.Observe(1, Time(expectedFrames), profile, _ => null));
        Assert.Equal(expectedFrames, readiness.Snapshot.TargetFrames);
    }

    [Theory]
    [InlineData("Fast", 120)]
    [InlineData("Auto", 360)]
    [InlineData("Long", 720)]
    public void UnsupportedRuntimeUsesWaitPolicyBudget(string policyName, int expectedFrames)
    {
        var policy = Enum.Parse<ReShadeWaitPolicy>(policyName);
        using var readiness = new ReShadeCaptureReadiness(0, unchangedResolution: false, policy);

        for (var i = 1; i < expectedFrames; i++)
            Assert.False(readiness.Observe(1, Time(i), ReShadeDofProfile.Unsupported, _ => null));

        Assert.True(readiness.Observe(1, Time(expectedFrames), ReShadeDofProfile.Unsupported, _ => null));
    }

    [Fact]
    public void LongWaitPolicyRequiresExtraStabilityForActiveDofEarlyLock()
    {
        using var autoReadiness = new ReShadeCaptureReadiness(0, unchangedResolution: false, ReShadeWaitPolicy.Auto);
        using var longReadiness = new ReShadeCaptureReadiness(0, unchangedResolution: false, ReShadeWaitPolicy.Long);

        int autoAccepted = 0;
        int longAccepted = 0;
        for (var i = 1; i <= 120; i++)
        {
            if (autoAccepted == 0 && autoReadiness.Observe(1, Time(i), Adof, _ => 0.1f))
                autoAccepted = i;
            if (longAccepted == 0 && longReadiness.Observe(1, Time(i), Adof, _ => 0.1f))
                longAccepted = i;
        }

        Assert.InRange(autoAccepted, 32, 35);
        Assert.InRange(longAccepted, 62, 70);
        Assert.True(longAccepted > autoAccepted);
    }

    [Fact]
    public void EnablingTemporalTechniqueResetsNonDofReadinessAndExtendsWarmup()
    {
        using var readiness = new ReShadeCaptureReadiness(0, unchangedResolution: true, ReShadeWaitPolicy.Auto);
        var stateless = new ReShadeDofProfile(true, false, [], ["Levels"]);
        var temporal = new ReShadeDofProfile(true, false, [], ["Levels", "MXAO"]);

        Assert.False(readiness.Observe(1, Time(1), stateless, _ => null));
        Assert.False(readiness.Observe(1, Time(2), stateless, _ => null));
        // Switching to a temporal technique resets frame count and switches target to 15 frames.
        Assert.False(readiness.Observe(1, Time(3), temporal, _ => null));
        Assert.Equal(1, readiness.Frames);
        Assert.Equal(15, readiness.Snapshot.TargetFrames);
    }
}
