using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

using BazookaLens.Capture;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

namespace BazookaLens.Diagnostics;

internal static class ReShadePostEffectsCaptureRegion
{
    public static CaptureRegion Resolve(CaptureRegion? region, uint textureWidth, uint textureHeight)
    {
        if (textureWidth > int.MaxValue || textureHeight > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(textureWidth), "Post-effects texture dimensions exceed supported capture bounds.");

        var resolved = region ?? CaptureRegion.Full((int)textureWidth, (int)textureHeight);
        _ = resolved.ToUv((int)textureWidth, (int)textureHeight);
        return resolved;
    }
}

internal readonly record struct ReShadePostEffectsCaptureTarget(uint Width, uint Height)
{
    public bool Matches(uint textureWidth, uint textureHeight)
    {
        return textureWidth == this.Width && textureHeight == this.Height;
    }

    public override string ToString()
    {
        return $"{this.Width}x{this.Height}";
    }
}

internal sealed class ReShadePostEffectsTextureSizeMismatchException : Exception
{
    public ReShadePostEffectsTextureSizeMismatchException(
        ReShadePostEffectsCaptureTarget expected,
        uint actualWidth,
        uint actualHeight)
        : base($"Post-effects texture size {actualWidth}x{actualHeight} did not match expected {expected}.")
    {
        this.Expected = expected;
        this.ActualWidth = actualWidth;
        this.ActualHeight = actualHeight;
    }

    public ReShadePostEffectsCaptureTarget Expected { get; }

    public uint ActualWidth { get; }

    public uint ActualHeight { get; }
}

internal sealed record ReShadeCapturedFrames(
    D3D11ShaderResourceTextureWrap PostEffectsTexture,
    D3D11ShaderResourceTextureWrap? PreEffectsRawTexture = null) : IDisposable
{
    public void Dispose()
    {
        this.PostEffectsTexture.Dispose();
        this.PreEffectsRawTexture?.Dispose();
    }
}

internal sealed class ReShadePostEffectsCaptureRequest
{
    private readonly object gate = new();
    private readonly ReShadeCaptureReadiness? readiness;
    private readonly int cleanCaptureFrames;
    private readonly bool capturePreEffectsRaw;
    private readonly Action<ReShadeReadinessSnapshot>? onReadinessUpdated;
    private readonly Action<bool>? onCleanCaptureGateChanged;
    private readonly TaskCompletionSource<ReShadeCapturedFrames> framesCompletion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<D3D11ShaderResourceTextureWrap> postOnlyCompletion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ReShadePostEffectsCaptureTimeoutDiagnostics timeoutDiagnostics = new();

    private D3D11ShaderResourceTextureWrap? candidate;
    private D3D11ShaderResourceTextureWrap? rawCandidate;
    private D3D11ShaderResourceTextureWrap? stagedPreEffectsRaw;
    private nint stagedPreEffectsRuntime;
    private readonly Dictionary<ReShadeDofState, ReShadeFocusReadback> candidateSamples = [];
    private bool inCleanCaptureGate;
    private int cleanFramesObserved;
    private bool waitedOneFrameForPreEffects;
    private bool loggedInitialProfile;
    private TimeSpan lastDiagnosticLogAt = TimeSpan.MinValue;

    public ReShadePostEffectsCaptureRequest(
        CaptureRegion? region,
        ReShadePostEffectsCaptureTarget? expectedTexture,
        bool waitForReadiness = false,
        int extraFrames = 0,
        nint expectedWindow = 0,
        bool unchangedResolution = false,
        int cleanCaptureFrames = 0,
        Action<ReShadeReadinessSnapshot>? onReadinessUpdated = null,
        Action<bool>? onCleanCaptureGateChanged = null,
        ReShadeWaitPolicy waitPolicy = ReShadeWaitPolicy.Auto,
        bool capturePreEffectsRaw = false)
    {
        this.Region = region;
        this.ExpectedTexture = expectedTexture;
        this.ExpectedWindow = expectedWindow;
        this.readiness = waitForReadiness ? new ReShadeCaptureReadiness(extraFrames, unchangedResolution, waitPolicy) : null;
        this.cleanCaptureFrames = Math.Max(0, cleanCaptureFrames);
        this.capturePreEffectsRaw = capturePreEffectsRaw;
        this.onReadinessUpdated = onReadinessUpdated;
        this.onCleanCaptureGateChanged = onCleanCaptureGateChanged;
    }

    public nint ExpectedWindow { get; }

    public int CleanCaptureFrames => this.cleanCaptureFrames;

    public bool CapturePreEffectsRaw => this.capturePreEffectsRaw;

    public bool ShouldCopyPreEffectsFrame
    {
        get
        {
            lock (this.gate)
            {
                if (!this.capturePreEffectsRaw || this.Task.IsCompleted || this.candidate is not null)
                    return false;

                if (this.readiness is null)
                    return this.cleanCaptureFrames == 0 || (this.inCleanCaptureGate && this.cleanFramesObserved + 1 >= this.cleanCaptureFrames);

                if (this.cleanCaptureFrames > 0)
                    return this.inCleanCaptureGate && this.readiness.IsDelayMet && this.cleanFramesObserved + 1 >= this.cleanCaptureFrames;

                return this.readiness.IsDelayMet;
            }
        }
    }

    public void StagePreEffectsCandidate(nint runtime, D3D11ShaderResourceTextureWrap? rawTexture)
    {
        D3D11ShaderResourceTextureWrap? toDispose = null;
        lock (this.gate)
        {
            if (!this.capturePreEffectsRaw ||
                this.Task.IsCompleted ||
                this.candidate is not null ||
                (this.readiness is { Runtime: not 0 } && this.readiness.Runtime != runtime))
            {
                toDispose = rawTexture;
            }
            else
            {
                toDispose = this.stagedPreEffectsRaw;
                this.stagedPreEffectsRaw = rawTexture;
                this.stagedPreEffectsRuntime = rawTexture is not null ? runtime : 0;
            }
        }

        toDispose?.Dispose();
    }

    internal bool InCleanCaptureGate
    {
        get
        {
            lock (this.gate)
                return this.inCleanCaptureGate;
        }
    }

    internal ReShadeReadinessSnapshot? LastReadinessSnapshot
    {
        get
        {
            lock (this.gate)
                return this.readiness?.Snapshot;
        }
    }

    internal bool TryMarkInitialProfileLogged()
    {
        lock (this.gate)
        {
            if (this.loggedInitialProfile)
                return false;
            this.loggedInitialProfile = true;
            return true;
        }
    }

    internal bool TryMarkPeriodicDiagnosticLog(TimeSpan now, TimeSpan interval)
    {
        lock (this.gate)
        {
            if (this.lastDiagnosticLogAt != TimeSpan.MinValue && now - this.lastDiagnosticLogAt < interval)
                return false;
            this.lastDiagnosticLogAt = now;
            return true;
        }
    }

    public void Invalidate(nint runtime, TimeSpan now)
    {
        bool resetGate;
        lock (this.gate)
        {
            if (this.readiness is { Runtime: not 0 } && this.readiness.Runtime != runtime)
                return;
            this.InvalidateLocked(runtime, now, out resetGate);
        }

        if (resetGate)
            this.onCleanCaptureGateChanged?.Invoke(false);
    }

    private void InvalidateLocked(nint runtime, TimeSpan now, out bool resetGate)
    {
        this.DiscardCandidate();
        this.readiness?.Invalidate(runtime, now);
        resetGate = this.inCleanCaptureGate;
        this.inCleanCaptureGate = false;
        this.cleanFramesObserved = 0;
        this.waitedOneFrameForPreEffects = false;
    }

    // The copy and all final focus samples are submitted from one FinishEffects
    // callback. Later callbacks can publish only that retained copy.
    public bool ObserveFrame(nint runtime, TimeSpan now, Func<ReShadeDofProfile> readProfile,
        Func<D3D11ShaderResourceTextureWrap?> copyFrame) =>
        this.ObserveFrame(runtime, now, readProfile, copyFrame, sampleFocus: null);

    internal bool ObserveFrame(nint runtime, TimeSpan now, Func<ReShadeDofProfile> readProfile,
        Func<D3D11ShaderResourceTextureWrap?> copyFrame, Func<ReShadeDofState, float?>? sampleFocus)
    {
        ReShadeReadinessSnapshot? readinessSnapshot = null;
        bool? cleanGateChange = null;
        try
        {
            lock (this.gate)
            {
                if (this.Task.IsCompleted || (this.readiness is { Runtime: not 0 } && this.readiness.Runtime != runtime))
                    return false;
                var profile = readProfile();
                if (this.candidate is not null)
                {
                    if (this.readiness!.MatchesProfile(runtime, profile))
                        return this.PollCandidateLocked(runtime, now, out cleanGateChange);
                    this.InvalidateLocked(runtime, now, out var resetGate);
                    if (resetGate)
                        cleanGateChange = false;
                }
                if (this.readiness is not null)
                {
                    var sample = sampleFocus ?? this.readiness.SampleFocus;
                    var ready = this.readiness.Observe(runtime, now, profile, sample);
                    readinessSnapshot = this.readiness.Snapshot;
                    if (this.cleanCaptureFrames > 0)
                    {
                        if (!this.inCleanCaptureGate)
                        {
                            this.DiscardStagedPreEffectsLocked();
                            if (!ready)
                                return false;

                            this.inCleanCaptureGate = true;
                            this.cleanFramesObserved = 0;
                            cleanGateChange = true;
                            return false;
                        }

                        if (!this.readiness.IsDelayMet)
                        {
                            this.DiscardStagedPreEffectsLocked();
                            this.inCleanCaptureGate = false;
                            this.cleanFramesObserved = 0;
                            cleanGateChange = false;
                            return false;
                        }

                        this.cleanFramesObserved++;
                        if (this.cleanFramesObserved < this.cleanCaptureFrames)
                        {
                            this.DiscardStagedPreEffectsLocked();
                            return false;
                        }
                    }
                    else if (!ready)
                    {
                        this.DiscardStagedPreEffectsLocked();
                        this.waitedOneFrameForPreEffects = false;
                        return false;
                    }
                    else if (this.capturePreEffectsRaw && this.stagedPreEffectsRaw is null && !this.waitedOneFrameForPreEffects)
                    {
                        // Readiness just transitioned to ready in finish_effects; wait one frame so
                        // the next frame's begin_effects sees ShouldCopyPreEffectsFrame == true.
                        this.waitedOneFrameForPreEffects = true;
                        return false;
                    }
                }
                else if (this.cleanCaptureFrames > 0)
                {
                    if (!this.inCleanCaptureGate)
                    {
                        this.DiscardStagedPreEffectsLocked();
                        this.inCleanCaptureGate = true;
                        this.cleanFramesObserved = 0;
                        cleanGateChange = true;
                        return false;
                    }
                    this.cleanFramesObserved++;
                    if (this.cleanFramesObserved < this.cleanCaptureFrames)
                    {
                        this.DiscardStagedPreEffectsLocked();
                        return false;
                    }
                }
                this.candidate = copyFrame();
                if (this.candidate is null)
                {
                    this.InvalidateLocked(runtime, now, out var resetGate);
                    if (resetGate)
                        cleanGateChange = false;
                    return false;
                }

                if (this.capturePreEffectsRaw && this.stagedPreEffectsRaw is not null)
                {
                    if (this.stagedPreEffectsRuntime == runtime)
                    {
                        this.rawCandidate = this.stagedPreEffectsRaw;
                        this.stagedPreEffectsRaw = null;
                        this.stagedPreEffectsRuntime = 0;
                    }
                    else
                    {
                        this.DiscardStagedPreEffectsLocked();
                    }
                }
                else
                {
                    this.DiscardStagedPreEffectsLocked();
                }

                if (this.readiness is not null)
                {
                    foreach (var effect in profile.Effects)
                    {
                        var readback = new ReShadeFocusReadback();
                        this.candidateSamples.Add(effect, readback);
                        readback.Queue(effect.FocusView);
                    }
                    if (this.candidateSamples.Count > 0)
                        return false; // Poll this frame's samples on subsequent callbacks.
                }
                return this.PollCandidateLocked(runtime, now, out cleanGateChange);
            }
        }
        finally
        {
            if (readinessSnapshot is { } snap)
                this.onReadinessUpdated?.Invoke(snap);
            if (cleanGateChange is { } hide)
                this.onCleanCaptureGateChanged?.Invoke(hide);
        }
    }

    private bool PollCandidateLocked(nint runtime, TimeSpan now, out bool? cleanGateChange)
    {
        cleanGateChange = null;
        foreach (var (effect, readback) in this.candidateSamples.ToArray())
        {
            if (readback.Poll() is not { } focus)
                continue;
            if (!this.readiness!.AcceptsCapturedFocus(effect, focus))
            {
                this.InvalidateLocked(runtime, now, out var resetGate);
                if (resetGate)
                    cleanGateChange = false;
                return false;
            }
            this.candidateSamples.Remove(effect);
            readback.Dispose();
        }
        if (this.candidateSamples.Count != 0)
            return false;
        var frames = new ReShadeCapturedFrames(this.candidate!, this.rawCandidate);
        if (!this.framesCompletion.TrySetResult(frames))
        {
            this.DiscardCandidate();
            return false;
        }
        this.postOnlyCompletion.TrySetResult(frames.PostEffectsTexture);
        this.candidate = null; // Ownership transferred to the waiter.
        this.rawCandidate = null;
        this.DiscardStagedPreEffectsLocked();
        return true;
    }

    private void DiscardStagedPreEffectsLocked()
    {
        this.stagedPreEffectsRaw?.Dispose();
        this.stagedPreEffectsRaw = null;
        this.stagedPreEffectsRuntime = 0;
    }

    private void DiscardCandidate()
    {
        this.candidate?.Dispose();
        this.candidate = null;
        this.rawCandidate?.Dispose();
        this.rawCandidate = null;
        this.DiscardStagedPreEffectsLocked();
        foreach (var readback in this.candidateSamples.Values)
            readback.Dispose();
        this.candidateSamples.Clear();
    }

    public CaptureRegion? Region { get; }

    public ReShadePostEffectsCaptureTarget? ExpectedTexture { get; }

    public Task<D3D11ShaderResourceTextureWrap> Task => this.postOnlyCompletion.Task;

    public Task<ReShadeCapturedFrames> FramesTask => this.framesCompletion.Task;

    public long RecordTextureSizeMismatch(uint actualWidth, uint actualHeight)
    {
        return this.timeoutDiagnostics.RecordTextureSizeMismatch(actualWidth, actualHeight);
    }

    public bool TrySetException(Exception exception)
    {
        lock (this.gate)
        {
            var set = this.framesCompletion.TrySetException(exception);
            this.postOnlyCompletion.TrySetException(exception);
            if (set)
                this.DiscardCandidate();
            return set;
        }
    }

    public bool TryCancel()
    {
        lock (this.gate)
        {
            var canceled = this.framesCompletion.TrySetCanceled();
            this.postOnlyCompletion.TrySetCanceled();
            if (canceled)
                this.DiscardCandidate();
            return canceled;
        }
    }

    public async Task<D3D11ShaderResourceTextureWrap> WaitAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken,
        Action clearPending)
    {
        var frames = await this.WaitFramesAsync(timeout, cancellationToken, clearPending).ConfigureAwait(false);
        frames.PreEffectsRawTexture?.Dispose();
        return frames.PostEffectsTexture;
    }

    public async Task<ReShadeCapturedFrames> WaitFramesAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken,
        Action clearPending)
    {
        try
        {
            var started = Stopwatch.GetElapsedTime(0);
            while (true)
            {
                TimeSpan remaining;
                lock (this.gate)
                {
                    var progress = this.readiness?.LastProgress ?? TimeSpan.Zero;
                    var lastActivity = progress > started ? progress : started;
                    remaining = timeout - (Stopwatch.GetElapsedTime(0) - lastActivity);
                    if (remaining <= TimeSpan.Zero && !this.FramesTask.IsCompleted)
                    {
                        this.TryCancel();
                        break;
                    }
                }
                try
                {
                    return await this.FramesTask.WaitAsync(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    if (this.FramesTask.IsCompleted)
                        return await this.FramesTask.ConfigureAwait(false);
                    // Recompute the remaining inactivity allowance at the new frame rate.
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    if (!this.TryCancel() && this.FramesTask.IsCompletedSuccessfully)
                        return await this.FramesTask.ConfigureAwait(false);
                    throw;
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException(this.BuildTimeoutMessage(timeout));
        }
        finally
        {
            clearPending();
            lock (this.gate)
            {
                this.inCleanCaptureGate = false;
                this.cleanFramesObserved = 0;
                this.waitedOneFrameForPreEffects = false;
                this.DiscardCandidate();
                this.readiness?.Dispose();
            }
            this.onCleanCaptureGateChanged?.Invoke(false);
        }
    }

    private string BuildTimeoutMessage(TimeSpan timeout)
    {
        lock (this.gate)
            return this.timeoutDiagnostics.BuildTimeoutMessage(timeout, this.ExpectedTexture) +
                (this.readiness is null ? string.Empty : $" {this.readiness.Reason}. No image was saved.");
    }
}

internal sealed class ReShadePostEffectsCaptureTimeoutDiagnostics
{
    private long textureSizeMismatchCount;
    private long lastTextureSizeMismatchWidth;
    private long lastTextureSizeMismatchHeight;

    public long RecordTextureSizeMismatch(uint actualWidth, uint actualHeight)
    {
        Interlocked.Exchange(ref this.lastTextureSizeMismatchWidth, actualWidth);
        Interlocked.Exchange(ref this.lastTextureSizeMismatchHeight, actualHeight);
        return Interlocked.Increment(ref this.textureSizeMismatchCount);
    }

    public string BuildTimeoutMessage(TimeSpan timeout, ReShadePostEffectsCaptureTarget? expectedTexture)
    {
        var message = $"Timed out waiting for ReShadeFinishEffects post-effects capture after {timeout.TotalMilliseconds:0} ms without progress.";
        var skippedCount = Interlocked.Read(ref this.textureSizeMismatchCount);
        if (skippedCount <= 0)
            return message;

        var lastWidth = Interlocked.Read(ref this.lastTextureSizeMismatchWidth);
        var lastHeight = Interlocked.Read(ref this.lastTextureSizeMismatchHeight);
        var frameLabel = skippedCount == 1 ? "frame" : "frames";
        return $"{message} Post-effects capture skipped {skippedCount} post-effects {frameLabel}; last mismatch={lastWidth}x{lastHeight}, expected={expectedTexture?.ToString() ?? "<any>"}.";
    }
}

internal readonly record struct ReShadePostEffectsCaptureSkip(
    uint ActualWidth,
    uint ActualHeight,
    string Reason);

internal static unsafe class ReShadePostEffectsTextureCopier
{
    public static (uint Width, uint Height) GetDimensions(ulong renderTargetViewHandle)
    {
        if (renderTargetViewHandle == 0)
            throw new InvalidOperationException("ReShade finish-effects render target view handle was zero.");
        using var resource = default(ComPtr<ID3D11Resource>);
        ((ID3D11RenderTargetView*)renderTargetViewHandle)->GetResource(resource.GetAddressOf());
        using var texture = default(ComPtr<ID3D11Texture2D>);
        if (resource.Get() is null || resource.As(&texture).FAILED)
            throw new InvalidOperationException("ReShade output is not a D3D11 texture.");
        D3D11_TEXTURE2D_DESC desc;
        texture.Get()->GetDesc(&desc);
        return (desc.Width, desc.Height);
    }

    public static ReShadePostEffectsTextureCopyResult CopyToShaderResourceTexture(
        ulong renderTargetViewHandle,
        CaptureRegion? requestedRegion,
        ReShadePostEffectsCaptureTarget? expectedTexture)
    {
        if (renderTargetViewHandle == 0)
            throw new InvalidOperationException("ReShade finish-effects render target view handle was zero.");

        var renderTargetView = (ID3D11RenderTargetView*)renderTargetViewHandle;
        D3D11_RENDER_TARGET_VIEW_DESC renderTargetViewDesc;
        renderTargetView->GetDesc(&renderTargetViewDesc);

        using var sourceResource = default(ComPtr<ID3D11Resource>);
        renderTargetView->GetResource(sourceResource.GetAddressOf());
        if (sourceResource.Get() is null)
            throw new InvalidOperationException("ReShade finish-effects render target view did not expose a resource.");

        using var sourceTexture = default(ComPtr<ID3D11Texture2D>);
        var hr = sourceResource.As(&sourceTexture);
        ThrowIfFailed(hr, "ReShade finish-effects resource is not an ID3D11Texture2D.");
        if (sourceTexture.Get() is null)
            throw new InvalidOperationException("ReShade finish-effects resource resolved to a null ID3D11Texture2D.");

        D3D11_TEXTURE2D_DESC sourceDesc;
        sourceTexture.Get()->GetDesc(&sourceDesc);
        if (expectedTexture is { } expected && !expected.Matches(sourceDesc.Width, sourceDesc.Height))
            throw new ReShadePostEffectsTextureSizeMismatchException(expected, sourceDesc.Width, sourceDesc.Height);

        if (sourceDesc.SampleDesc.Count > 1)
            throw new NotSupportedException($"Post-effects capture does not yet support multisampled render targets: SampleCount={sourceDesc.SampleDesc.Count}.");

        var region = ReShadePostEffectsCaptureRegion.Resolve(requestedRegion, sourceDesc.Width, sourceDesc.Height);
        var targetDesc = sourceDesc;
        targetDesc.Width = (uint)region.Width;
        targetDesc.Height = (uint)region.Height;
        if (renderTargetViewDesc.Format != DXGI_FORMAT.DXGI_FORMAT_UNKNOWN)
            targetDesc.Format = renderTargetViewDesc.Format;

        targetDesc.MipLevels = 1;
        targetDesc.ArraySize = 1;
        targetDesc.SampleDesc = new(1, 0);
        targetDesc.Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT;
        targetDesc.BindFlags = (uint)(D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET);
        targetDesc.CPUAccessFlags = 0;
        targetDesc.MiscFlags = 0;

        using var device = default(ComPtr<ID3D11Device>);
        sourceTexture.Get()->GetDevice(device.GetAddressOf());
        if (device.Get() is null)
            throw new InvalidOperationException("Could not resolve D3D11 device from post-effects render target.");

        using var context = default(ComPtr<ID3D11DeviceContext>);
        device.Get()->GetImmediateContext(context.GetAddressOf());
        if (context.Get() is null)
            throw new InvalidOperationException("Could not resolve D3D11 immediate context from post-effects render target.");

        using var targetTexture = default(ComPtr<ID3D11Texture2D>);
        ThrowIfFailed(device.Get()->CreateTexture2D(&targetDesc, null, targetTexture.GetAddressOf()), "Failed to create post-effects capture texture.");

        var box = new D3D11_BOX
        {
            left = (uint)region.X,
            top = (uint)region.Y,
            front = 0,
            right = (uint)(region.X + region.Width),
            bottom = (uint)(region.Y + region.Height),
            back = 1,
        };

        context.Get()->CopySubresourceRegion(
            (ID3D11Resource*)targetTexture.Get(),
            0,
            0,
            0,
            0,
            (ID3D11Resource*)sourceTexture.Get(),
            0,
            &box);

        var srvDesc = new D3D11_SHADER_RESOURCE_VIEW_DESC(
            targetTexture,
            D3D_SRV_DIMENSION.D3D11_SRV_DIMENSION_TEXTURE2D);
        using var shaderResourceView = default(ComPtr<ID3D11ShaderResourceView>);
        ThrowIfFailed(
            device.Get()->CreateShaderResourceView(
                (ID3D11Resource*)targetTexture.Get(),
                &srvDesc,
                shaderResourceView.GetAddressOf()),
            "Failed to create post-effects capture shader resource view.");

        var texture = new D3D11ShaderResourceTextureWrap(
            shaderResourceView.Get(),
            checked((int)targetDesc.Width),
            checked((int)targetDesc.Height),
            addRef: true);
        var inspection = ReShadeResourceViewInspection.Success(
            renderTargetViewHandle,
            (nint)sourceResource.Get(),
            (nint)sourceTexture.Get(),
            targetDesc.Format.ToString(),
            sourceDesc.Width,
            sourceDesc.Height,
            sourceDesc.SampleDesc.Count,
            sourceDesc.SampleDesc.Quality);
        return new ReShadePostEffectsTextureCopyResult(texture, inspection);
    }

    private static void ThrowIfFailed(HRESULT hr, string message)
    {
        if (hr.FAILED)
            throw new InvalidOperationException($"{message} HRESULT=0x{hr.Value:X8}");
    }
}

internal readonly record struct ReShadePostEffectsTextureCopyResult(
    D3D11ShaderResourceTextureWrap Texture,
    ReShadeResourceViewInspection Inspection);
