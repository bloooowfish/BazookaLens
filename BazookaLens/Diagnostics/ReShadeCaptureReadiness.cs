namespace BazookaLens.Diagnostics;

internal readonly record struct ReShadeDofState(string Name, float Blend, ulong FocusView, string EffectFile = "", ulong Technique = 0);

internal sealed record ReShadeDofProfile(
    bool Available,
    bool Loading,
    ReShadeDofState[] Effects,
    string[]? EnabledTechniques = null)
{
    public static readonly ReShadeDofProfile Unsupported = new(false, false, [], []);

    public IReadOnlyList<string> ActiveTechniques => this.EnabledTechniques ?? [];

    public bool AllTechniquesStateless => ReShadeStatelessTechniqueCatalog.AreAllStateless(this.EnabledTechniques);

    public int WarmupFrames => this.GetWarmupFrames(ReShadeWaitPolicy.Auto, unchangedResolution: false);

    public int GetWarmupFrames(ReShadeWaitPolicy waitPolicy, bool unchangedResolution)
    {
        if (!this.Available || this.Effects.Length == 0)
        {
            return ReShadeStatelessTechniqueCatalog.ComputeNonDofWarmupFrames(
                waitPolicy,
                runtimeSupported: this.Available,
                allTechniquesStateless: this.AllTechniquesStateless,
                unchangedResolution: unchangedResolution);
        }

        return Math.Max(60, this.Effects.Select(effect => ReShadeCaptureReadiness.FramesToConverge(effect.Blend)).Max());
    }
}

internal readonly record struct ReShadeReadinessSnapshot(
    bool Loading,
    bool IsFallback,
    bool IsEarlyLocking,
    bool InExtraDelay,
    string? ActiveDofName,
    int CurrentFrames,
    int TargetFrames,
    int StableSamples,
    int RequiredStableSamples,
    float? MeasuredFocus,
    double MeasuredFps,
    string Reason);

// Counts actual matching finish-effects frames, never Framework updates. All access is
// serialized by the owning capture request, including invalidation and GPU readback disposal.
internal sealed class ReShadeCaptureReadiness : IDisposable
{
    public const int MaxExtraFrames = 3600;
    internal const int RequiredStableSamples = 10;
    internal const int EarlyLockMinFrames = 30;
    internal const int EarlyLockRequiredIdenticalSamples = 10;
    internal static readonly TimeSpan EarlyLockMinDuration = TimeSpan.FromMilliseconds(500);
    internal static readonly TimeSpan EarlyLockSettledMinDuration = TimeSpan.FromMilliseconds(250);
    internal const int LongPolicyRequiredStableSamples = 20;
    internal const int LongPolicyEarlyLockMinFrames = 60;
    internal const int LongPolicyEarlyLockRequiredIdenticalSamples = 20;
    internal static readonly TimeSpan LongPolicyEarlyLockMinDuration = TimeSpan.FromMilliseconds(1000);
    private const string DefaultReason = "Waiting for matching ReShade output";
    private readonly int extraFrames;
    private readonly ReShadeWaitPolicy waitPolicy;
    private readonly bool unchangedResolution;
    private readonly Dictionary<ReShadeDofState, ReShadeFocusReadback> readbacks = [];
    private readonly Dictionary<ReShadeDofState, FocusHistory> histories = [];
    private sealed class FocusHistory
    {
        public float Last = float.NaN;
        public int Stable;
        public int IdenticalStreak;
        public int LastFrame;
        public TimeSpan UnchangedSince;
        public readonly Queue<(TimeSpan Time, float Value)> BandWindow = new();
        public float BandAnchorMin = float.NaN;
        public float BandAnchorMax = float.NaN;
        public TimeSpan BandSettledSince;
        public int BandStreak;
    }

    private bool allowShortWait;
    private long epochProgress;
    private long creditedFrames;
    private long maxFrameCredit;
    public TimeSpan LastProgress { get; private set; }
    private ReShadeDofProfile? profile;
    private int? automaticReadyFrame;
    private TimeSpan lastReset;

    public ReShadeCaptureReadiness(
        int extraFrames,
        bool unchangedResolution = false,
        ReShadeWaitPolicy waitPolicy = ReShadeWaitPolicy.Auto)
    {
        this.unchangedResolution = unchangedResolution;
        this.allowShortWait = unchangedResolution;
        this.extraFrames = Math.Clamp(extraFrames, 0, MaxExtraFrames);
        this.waitPolicy = Enum.IsDefined(waitPolicy) ? waitPolicy : ReShadeWaitPolicy.Auto;
        this.Snapshot = CreateDefaultSnapshot(this.Reason);
    }

    public nint Runtime { get; private set; }
    public int Frames { get; private set; }
    public bool IsDelayMet { get; private set; }
    public string Reason { get; private set; } = DefaultReason;
    public ReShadeReadinessSnapshot Snapshot { get; private set; }

    public static int FramesToConverge(float blend)
    {
        if (!float.IsFinite(blend) || blend <= 0 || blend > 1)
            throw new InvalidOperationException("The DOF focus speed is invalid or prevents focus convergence.");
        return blend >= 1 ? 1 : checked((int)Math.Ceiling(Math.Log(0.001) / Math.Log(1.0 - blend)));
    }

    public void Invalidate(nint runtime, TimeSpan now)
    {
        if (this.Runtime != 0 && this.Runtime != runtime)
            return;
        this.allowShortWait = false;
        this.Reset(now);
        this.Runtime = 0;
        this.IsDelayMet = false;
        this.Reason = DefaultReason;
        this.Snapshot = CreateDefaultSnapshot(this.Reason);
    }

    public bool Observe(nint runtime, TimeSpan now, ReShadeDofProfile current, Func<ReShadeDofState, float?> sample)
    {
        if (this.Runtime != 0 && this.Runtime != runtime)
            return false;

        if (this.profile is null || !SameProfile(this.profile, current))
        {
            if (this.profile is not null)
                this.allowShortWait = false;
            this.Reset(now);
            this.profile = current;
        }
        this.Runtime = runtime;
        var activeDofName = FormatActiveDofName(current);
        var isFallback = !current.Available || current.Effects.Length == 0;
        if (current.Loading)
        {
            this.IsDelayMet = false;
            this.Reason = "Waiting for ReShade effects to load";
            this.Snapshot = new ReShadeReadinessSnapshot(
                Loading: true,
                IsFallback: isFallback,
                IsEarlyLocking: false,
                InExtraDelay: false,
                ActiveDofName: activeDofName,
                CurrentFrames: this.Frames,
                TargetFrames: 0,
                StableSamples: 0,
                RequiredStableSamples: 0,
                MeasuredFocus: null,
                MeasuredFps: 0.0,
                Reason: this.Reason);
            return false;
        }

        this.Frames++;
        var warmup = current.GetWarmupFrames(this.waitPolicy, this.unchangedResolution);
        var requiredStableSamplesForPolicy = this.waitPolicy == ReShadeWaitPolicy.Long
            ? LongPolicyRequiredStableSamples
            : RequiredStableSamples;
        var earlyLockMinFramesForPolicy = this.waitPolicy == ReShadeWaitPolicy.Long
            ? LongPolicyEarlyLockMinFrames
            : EarlyLockMinFrames;
        var earlyLockRequiredSamplesForPolicy = this.waitPolicy == ReShadeWaitPolicy.Long
            ? LongPolicyEarlyLockRequiredIdenticalSamples
            : EarlyLockRequiredIdenticalSamples;
        var earlyLockMinDurationForPolicy = this.waitPolicy == ReShadeWaitPolicy.Long
            ? LongPolicyEarlyLockMinDuration
            : EarlyLockMinDuration;

        bool allStable = true;
        bool unchanged = this.allowShortWait && current.Available && current.Effects.Length > 0;
        bool anySample = current.Effects.Length == 0;
        bool hasDofEffects = current.Available && current.Effects.Length > 0;
        bool allBitLocked = hasDofEffects;
        bool allPositiveIdentical = hasDofEffects;
        int minIdenticalStreak = hasDofEffects ? int.MaxValue : 0;
        float? measuredFocus = null;
        foreach (var effect in current.Effects)
        {
            if (!this.histories.TryGetValue(effect, out var history))
                this.histories[effect] = history = new FocusHistory();
            if (sample(effect) is { } focus)
            {
                anySample = true;
                if (focus != history.Last || this.Frames - history.LastFrame > requiredStableSamplesForPolicy)
                    history.UnchangedSince = now;
                UpdateBandHistory(
                    history,
                    focus,
                    now,
                    this.Frames - history.LastFrame > requiredStableSamplesForPolicy,
                    earlyLockRequiredSamplesForPolicy + 1);
                history.IdenticalStreak = history.BandStreak;
                history.Stable = Valid(focus) && Valid(history.Last) &&
                    FocusIsStable(history.Last, focus, effect.Blend)
                    ? history.Stable + 1 : 0;
                history.Last = focus;
                history.LastFrame = this.Frames;
            }
            if (measuredFocus is null && Valid(history.Last))
                measuredFocus = history.Last;
            allStable &= history.Stable >= requiredStableSamplesForPolicy || history.BandStreak >= requiredStableSamplesForPolicy;
            unchanged &= history.Last > 0 && now - history.BandSettledSince >= TimeSpan.FromMilliseconds(250);
            allBitLocked &= history.Last > 0 &&
                history.BandStreak >= earlyLockRequiredSamplesForPolicy &&
                now - history.BandSettledSince >= EarlyLockSettledMinDuration;
            allPositiveIdentical &= Valid(history.Last) && history.Last > 0 && history.BandStreak > 0;
            minIdenticalStreak = Math.Min(minIdenticalStreak, history.BandStreak);
        }
        var minimum = unchanged ? requiredStableSamplesForPolicy : warmup;
        var earlyLocked = hasDofEffects &&
            allBitLocked &&
            this.Frames >= earlyLockMinFramesForPolicy &&
            now - this.lastReset >= earlyLockMinDurationForPolicy;
        var minDurationMet = !hasDofEffects || now - this.lastReset >= TimeSpan.FromMilliseconds(250);
        var eligible = allStable && ((this.Frames >= minimum && minDurationMet) || earlyLocked);
        if (!eligible)
            this.automaticReadyFrame = null;
        else
            this.automaticReadyFrame ??= this.Frames;

        var additional = this.automaticReadyFrame.HasValue ? this.Frames - this.automaticReadyFrame.Value : 0;
        // Renew on actual forward progress. Allow a complete warmup to restart
        // after invalidation, but bound the total credit so reload loops expire.
        long progress = Math.Min(this.Frames, minimum) + (long)Math.Min(additional, this.extraFrames);
        this.maxFrameCredit = Math.Max(this.maxFrameCredit, 3L * (warmup + (long)this.extraFrames));
        if (progress > this.epochProgress && this.creditedFrames < this.maxFrameCredit && anySample)
        {
            this.creditedFrames += progress - this.epochProgress;
            this.epochProgress = progress;
            this.LastProgress = now;
        }

        var elapsedSeconds = (now - this.lastReset).TotalSeconds;
        var measuredFps = elapsedSeconds >= 0.25 ? this.Frames / elapsedSeconds : 0.0;
        var delayMet = eligible && additional >= this.extraFrames;
        this.IsDelayMet = delayMet;
        var ready = eligible && anySample;
        var inExtraDelay = ready && this.extraFrames > 0;

        if (!ready)
            this.Reason = hasDofEffects
                ? $"Waiting for focus stability ({this.Frames}/{minimum} frames)"
                : $"Settling ReShade ({this.Frames}/{minimum} frames)";
        else
            this.Reason = additional < this.extraFrames ? $"Additional capture delay ({additional}/{this.extraFrames} frames)" : "Checking capture frame";

        var isEarlyLocking = hasDofEffects && !inExtraDelay && allPositiveIdentical && (minimum > earlyLockMinFramesForPolicy || earlyLocked);
        var stableSamples = hasDofEffects && !inExtraDelay ? minIdenticalStreak : 0;
        var requiredStableSamples = hasDofEffects && !inExtraDelay
            ? (isEarlyLocking ? earlyLockRequiredSamplesForPolicy : requiredStableSamplesForPolicy)
            : 0;
        var snapshotCurrentFrames = inExtraDelay ? Math.Min(additional, this.extraFrames) : this.Frames;
        var snapshotTargetFrames = inExtraDelay ? this.extraFrames : minimum;

        this.Snapshot = new ReShadeReadinessSnapshot(
            Loading: false,
            IsFallback: isFallback,
            IsEarlyLocking: isEarlyLocking,
            InExtraDelay: inExtraDelay,
            ActiveDofName: activeDofName,
            CurrentFrames: snapshotCurrentFrames,
            TargetFrames: snapshotTargetFrames,
            StableSamples: stableSamples,
            RequiredStableSamples: requiredStableSamples,
            MeasuredFocus: measuredFocus,
            MeasuredFps: measuredFps,
            Reason: this.Reason);

        if (!ready)
            return false;
        return delayMet;
    }

    private static ReShadeReadinessSnapshot CreateDefaultSnapshot(string reason) =>
        new(false, false, false, false, null, 0, 0, 0, 0, null, 0.0, reason);

    private static string? FormatActiveDofName(ReShadeDofProfile profile) =>
        profile.Available && profile.Effects.Length > 0
            ? string.Join(" + ", profile.Effects.Select(e => e.Name).Distinct())
            : null;

    private static bool Valid(float focus) => float.IsFinite(focus) && focus >= 0;

    public bool MatchesProfile(nint runtime, ReShadeDofProfile current) =>
        this.Runtime == runtime && this.profile is not null && SameProfile(this.profile, current);

    public bool AcceptsCapturedFocus(ReShadeDofState effect, float focus)
    {
        if (!Valid(focus) || !this.histories.TryGetValue(effect, out var history))
            return false;

        if (FocusIsStable(history.Last, focus, effect.Blend))
            return true;

        return focus > 0f &&
            history.BandStreak >= RequiredStableSamples &&
            float.IsFinite(history.BandAnchorMin) &&
            float.IsFinite(history.BandAnchorMax) &&
            IsWithinQuantizationBand(MathF.Min(history.BandAnchorMin, focus), MathF.Max(history.BandAnchorMax, focus));
    }

    internal static float HalfUlp(float value)
    {
        var abs = MathF.Abs(value);
        if (!float.IsFinite(abs) || abs == 0f)
            return 0f;

        var half = (Half)abs;
        var bits = BitConverter.HalfToUInt16Bits(half);
        if ((bits & 0x7C00) == 0x7C00)
            return 0f;

        var next = (float)BitConverter.UInt16BitsToHalf((ushort)(bits + 1));
        return MathF.Max(0f, next - (float)half);
    }

    internal static float QuantizationBandTolerance(float maxValue) => 2f * HalfUlp(maxValue);

    private static bool IsWithinQuantizationBand(float minValue, float maxValue) =>
        maxValue - minValue <= QuantizationBandTolerance(maxValue);

    private static void UpdateBandHistory(FocusHistory history, float focus, TimeSpan now, bool sampleGapExceeded, int maxWindowCount)
    {
        if (!Valid(focus) || focus <= 0f || sampleGapExceeded)
        {
            history.BandWindow.Clear();
            if (Valid(focus) && focus > 0f)
            {
                history.BandWindow.Enqueue((now, focus));
                history.BandAnchorMin = focus;
                history.BandAnchorMax = focus;
            }
            else
            {
                history.BandAnchorMin = float.NaN;
                history.BandAnchorMax = float.NaN;
            }

            history.BandSettledSince = now;
            history.BandStreak = 0;
            return;
        }

        if (history.BandWindow.Count == 0)
        {
            history.BandWindow.Enqueue((now, focus));
            history.BandAnchorMin = focus;
            history.BandAnchorMax = focus;
            history.BandSettledSince = now;
            history.BandStreak = 0;
            return;
        }

        var candidateMin = MathF.Min(history.BandAnchorMin, focus);
        var candidateMax = MathF.Max(history.BandAnchorMax, focus);

        history.BandWindow.Enqueue((now, focus));
        while (history.BandWindow.Count > maxWindowCount)
            history.BandWindow.Dequeue();

        if (IsWithinQuantizationBand(candidateMin, candidateMax))
        {
            history.BandAnchorMin = candidateMin;
            history.BandAnchorMax = candidateMax;
            history.BandStreak++;
            return;
        }

        while (history.BandWindow.Count > 1)
        {
            var (minVal, maxVal) = ComputeWindowBounds(history.BandWindow);
            if (IsWithinQuantizationBand(minVal, maxVal))
                break;
            history.BandWindow.Dequeue();
        }

        var (windowMin, windowMax) = ComputeWindowBounds(history.BandWindow);
        history.BandAnchorMin = windowMin;
        history.BandAnchorMax = windowMax;
        history.BandSettledSince = history.BandWindow.Peek().Time;
        history.BandStreak = Math.Max(0, history.BandWindow.Count - 1);
    }

    private static (float Min, float Max) ComputeWindowBounds(Queue<(TimeSpan Time, float Value)> window)
    {
        var min = float.PositiveInfinity;
        var max = float.NegativeInfinity;
        foreach (var (_, value) in window)
        {
            if (value < min)
                min = value;
            if (value > max)
                max = value;
        }

        return (min, max);
    }

    internal static bool FocusIsStable(float previous, float current, float blend)
    {
        // A small per-frame movement is not sufficient for a slow autofocus. For
        // exponential focus movement, estimate remaining error from the movement
        // and blend coefficient. R16F plateaus still count as stable.
        var movement = Math.Abs(current - previous);
        var residual = blend >= 1 ? movement : movement * (1 - blend) / blend;
        return Math.Max(movement, residual) <= Math.Max(1e-8f, Math.Max(Math.Abs(previous), Math.Abs(current)) * 0.001f);
    }

    public float? SampleFocus(ReShadeDofState effect)
    {
        if (!this.readbacks.TryGetValue(effect, out var readback))
            this.readbacks[effect] = readback = new ReShadeFocusReadback();
        return readback.Sample(effect.FocusView);
    }

    private static bool SameProfile(ReShadeDofProfile left, ReShadeDofProfile right) =>
        left.Available == right.Available &&
        left.Loading == right.Loading &&
        left.Effects.SequenceEqual(right.Effects) &&
        left.ActiveTechniques.SequenceEqual(right.ActiveTechniques, StringComparer.Ordinal);

    private void Reset(TimeSpan now)
    {
        this.Dispose();
        this.profile = null;
        this.Frames = 0;
        this.IsDelayMet = false;
        this.epochProgress = 0;
        this.automaticReadyFrame = null;
        this.lastReset = now;
        this.histories.Clear();
    }

    public void Dispose()
    {
        foreach (var readback in this.readbacks.Values)
            readback.Dispose();
        this.readbacks.Clear();
    }
}
