using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using BazookaLens.Capture;
using BazookaLens.Diagnostics;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

namespace BazookaLens.Tests;

public sealed class ReShadeBeforeAfterCaptureTests
{
    private static readonly ReShadeDofProfile StatelessProfile = new(true, false, [], ["Levels", "CAS"]);

    private static TimeSpan FrameTime(int frame) => TimeSpan.FromMilliseconds(frame * 16);

    [Fact]
    public async Task ShouldCopyPreEffectsFrame_IsFalseDuringWarmupAndPairsOnlyFinalCleanFrame()
    {
        var request = new ReShadePostEffectsCaptureRequest(
            region: null,
            expectedTexture: new ReShadePostEffectsCaptureTarget(1920, 1080),
            waitForReadiness: true,
            extraFrames: 0,
            expectedWindow: 0,
            unchangedResolution: true,
            cleanCaptureFrames: 3,
            waitPolicy: ReShadeWaitPolicy.Auto,
            capturePreEffectsRaw: true);

        using var rawCom = new FakeComSrv();
        using var postCom = new FakeComSrv();
        var beginCopies = 0;

        // Stateless 1x Auto warmup is 3 frames, then 3 clean frames (frames 4, 5, 6).
        for (var frame = 1; frame <= 6; frame++)
        {
            // Simulate begin_effects before finish_effects on each frame.
            if (request.ShouldCopyPreEffectsFrame)
            {
                Assert.Equal(6, frame); // ONLY the exact final clean frame!
                beginCopies++;
                request.StagePreEffectsCandidate(runtime: 1, rawCom.CreateWrap(1920, 1080));
            }
            else
            {
                Assert.True(frame < 6, $"Expected ShouldCopyPreEffectsFrame == true on final clean frame {frame}.");
            }

            var completed = request.ObserveFrame(
                runtime: 1,
                now: FrameTime(frame),
                readProfile: () => StatelessProfile,
                copyFrame: () => postCom.CreateWrap(1920, 1080));

            Assert.Equal(frame == 6, completed);
        }

        Assert.Equal(1, beginCopies);
        Assert.False(request.ShouldCopyPreEffectsFrame);

        using (var captured = await request.FramesTask)
        {
            Assert.NotNull(captured.PostEffectsTexture);
            Assert.NotNull(captured.PreEffectsRawTexture);
            Assert.Equal(1, postCom.RefCount);
            Assert.Equal(1, rawCom.RefCount);
        }

        // Disposing ReShadeCapturedFrames releases BOTH COM resources.
        Assert.Equal(0, postCom.RefCount);
        Assert.Equal(0, rawCom.RefCount);
    }

    [Fact]
    public async Task ZeroCleanFramesWithRawCopy_WaitsOneFrameAfterReadinessToCaptureSameFramePair()
    {
        var request = new ReShadePostEffectsCaptureRequest(
            region: null,
            expectedTexture: null,
            waitForReadiness: true,
            extraFrames: 0,
            unchangedResolution: true,
            cleanCaptureFrames: 0,
            waitPolicy: ReShadeWaitPolicy.Auto,
            capturePreEffectsRaw: true);

        using var rawCom = new FakeComSrv();
        using var postCom = new FakeComSrv();
        var beginCopies = 0;

        // Warmup frames 1..3: ShouldCopyPreEffectsFrame stays false; frame 3 transitions readiness to ready and waits 1 frame.
        for (var frame = 1; frame <= 3; frame++)
        {
            Assert.False(request.ShouldCopyPreEffectsFrame);
            Assert.False(request.ObserveFrame(1, FrameTime(frame), () => StatelessProfile, () => postCom.CreateWrap(1920, 1080)));
        }

        // Frame 4: begin_effects sees ShouldCopyPreEffectsFrame == true, finish_effects pairs both!
        Assert.True(request.ShouldCopyPreEffectsFrame);
        beginCopies++;
        request.StagePreEffectsCandidate(1, rawCom.CreateWrap(1920, 1080));

        Assert.True(request.ObserveFrame(1, FrameTime(4), () => StatelessProfile, () => postCom.CreateWrap(1920, 1080)));
        Assert.Equal(1, beginCopies);

        using var frames = await request.FramesTask;
        Assert.NotNull(frames.PostEffectsTexture);
        Assert.NotNull(frames.PreEffectsRawTexture);
    }

    [Fact]
    public void CapturePreEffectsRawDisabled_NeverRequestsCopyAndDisposesAccidentalStagedTexture()
    {
        var request = new ReShadePostEffectsCaptureRequest(
            region: null,
            expectedTexture: null,
            waitForReadiness: false,
            cleanCaptureFrames: 0,
            capturePreEffectsRaw: false);

        Assert.False(request.ShouldCopyPreEffectsFrame);

        using var accidentalRaw = new FakeComSrv();
        request.StagePreEffectsCandidate(1, accidentalRaw.CreateWrap(640, 480));
        Assert.Equal(0, accidentalRaw.RefCount);
    }

    [Fact]
    public async Task StagePreEffectsCandidate_ReplacesAndDisposesPreviousUnconsumedRawTexture()
    {
        var request = new ReShadePostEffectsCaptureRequest(
            region: null,
            expectedTexture: null,
            waitForReadiness: false,
            cleanCaptureFrames: 0,
            capturePreEffectsRaw: true);

        Assert.True(request.ShouldCopyPreEffectsFrame);

        using var firstRaw = new FakeComSrv();
        using var secondRaw = new FakeComSrv();
        using var postCom = new FakeComSrv();

        request.StagePreEffectsCandidate(1, firstRaw.CreateWrap(800, 600));
        Assert.Equal(1, firstRaw.RefCount);

        request.StagePreEffectsCandidate(1, secondRaw.CreateWrap(800, 600));
        Assert.Equal(0, firstRaw.RefCount); // Previous unconsumed raw texture disposed immediately!
        Assert.Equal(1, secondRaw.RefCount);

        Assert.True(request.ObserveFrame(1, FrameTime(1), () => StatelessProfile, () => postCom.CreateWrap(800, 600)));

        using var captured = await request.FramesTask;
        Assert.NotNull(captured.PreEffectsRawTexture);
        Assert.Equal(secondRaw.Handle, captured.PreEffectsRawTexture!.Handle);
    }

    [Fact]
    public void InvalidateAndFailedCopyAndCancel_DisposeStagedRawTexturesWithZeroVramLeaks()
    {
        // 1. External Invalidate discards staged raw texture.
        var req1 = new ReShadePostEffectsCaptureRequest(null, null, waitForReadiness: false, capturePreEffectsRaw: true);
        using var raw1 = new FakeComSrv();
        req1.StagePreEffectsCandidate(1, raw1.CreateWrap(1920, 1080));
        Assert.Equal(1, raw1.RefCount);

        req1.Invalidate(1, FrameTime(2));
        Assert.Equal(0, raw1.RefCount);

        // 2. copyFrame returning null discards staged raw texture.
        var req2 = new ReShadePostEffectsCaptureRequest(null, null, waitForReadiness: false, capturePreEffectsRaw: true);
        using var raw2 = new FakeComSrv();
        req2.StagePreEffectsCandidate(1, raw2.CreateWrap(1920, 1080));
        Assert.False(req2.ObserveFrame(1, FrameTime(1), () => StatelessProfile, () => null));
        Assert.Equal(0, raw2.RefCount);

        // 3. TryCancel discards staged raw texture.
        var req3 = new ReShadePostEffectsCaptureRequest(null, null, waitForReadiness: false, capturePreEffectsRaw: true);
        using var raw3 = new FakeComSrv();
        req3.StagePreEffectsCandidate(1, raw3.CreateWrap(1920, 1080));
        Assert.True(req3.TryCancel());
        Assert.Equal(0, raw3.RefCount);

        // 4. TrySetException discards staged raw texture.
        var req4 = new ReShadePostEffectsCaptureRequest(null, null, waitForReadiness: false, capturePreEffectsRaw: true);
        using var raw4 = new FakeComSrv();
        req4.StagePreEffectsCandidate(1, raw4.CreateWrap(1920, 1080));
        Assert.True(req4.TrySetException(new InvalidOperationException("simulated")));
        Assert.Equal(0, raw4.RefCount);

        // 5. Staging after completion/cancel immediately disposes incoming texture.
        using var lateRaw = new FakeComSrv();
        req3.StagePreEffectsCandidate(1, lateRaw.CreateWrap(1920, 1080));
        Assert.Equal(0, lateRaw.RefCount);
    }

    [Fact]
    public async Task WaitAsyncCancellation_DisposesStagedRawTextureWithZeroVramLeaks()
    {
        var req = new ReShadePostEffectsCaptureRequest(null, null, waitForReadiness: false, capturePreEffectsRaw: true);
        using var raw = new FakeComSrv();
        req.StagePreEffectsCandidate(1, raw.CreateWrap(1920, 1080));
        Assert.Equal(1, raw.RefCount);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var cleared = false;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            req.WaitFramesAsync(TimeSpan.FromSeconds(5), cts.Token, () => cleared = true));

        Assert.True(cleared);
        Assert.Equal(0, raw.RefCount);
    }

    [Fact]
    public void WrongRuntimeStagedRawTexture_IsDisposedImmediately()
    {
        var req = new ReShadePostEffectsCaptureRequest(
            null,
            null,
            waitForReadiness: true,
            unchangedResolution: true,
            cleanCaptureFrames: 0,
            waitPolicy: ReShadeWaitPolicy.Auto,
            capturePreEffectsRaw: true);

        // Bind readiness to runtime 1.
        Assert.False(req.ObserveFrame(1, FrameTime(1), () => StatelessProfile, () => null));

        // Staging a raw texture from runtime 2 must be rejected and immediately released.
        using var wrongRuntimeRaw = new FakeComSrv();
        req.StagePreEffectsCandidate(2, wrongRuntimeRaw.CreateWrap(1920, 1080));
        Assert.Equal(0, wrongRuntimeRaw.RefCount);
    }

    /// <summary>
    /// Minimal COM IUnknown vtable backing a real <see cref="D3D11ShaderResourceTextureWrap"/>
    /// in unit tests to verify exact AddRef/Release lifecycle with zero VRAM leaks.
    /// </summary>
    private sealed unsafe class FakeComSrv : IDisposable
    {
        private static readonly nint SharedVtbl = AllocateVtable();
        private FakeComObject* nativeObj;

        public FakeComSrv()
        {
            this.nativeObj = (FakeComObject*)Marshal.AllocHGlobal(sizeof(FakeComObject));
            this.nativeObj->Vtbl = SharedVtbl;
            this.nativeObj->RefCount = 0;
        }

        public int RefCount => Volatile.Read(ref this.nativeObj->RefCount);

        public Dalamud.Bindings.ImGui.ImTextureID Handle => new((nint)this.nativeObj);

        public D3D11ShaderResourceTextureWrap CreateWrap(int width, int height)
        {
            return new D3D11ShaderResourceTextureWrap((ID3D11ShaderResourceView*)this.nativeObj, width, height, addRef: true);
        }

        public void Dispose()
        {
            if (this.nativeObj is not null)
            {
                Marshal.FreeHGlobal((nint)this.nativeObj);
                this.nativeObj = null;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FakeComObject
        {
            public nint Vtbl;
            public int RefCount;
        }

        private static nint AllocateVtable()
        {
            var vtbl = (nint*)Marshal.AllocHGlobal(sizeof(nint) * 3);
            vtbl[0] = (nint)(delegate* unmanaged[Stdcall]<FakeComObject*, Guid*, void**, int>)&QueryInterface;
            vtbl[1] = (nint)(delegate* unmanaged[Stdcall]<FakeComObject*, uint>)&AddRef;
            vtbl[2] = (nint)(delegate* unmanaged[Stdcall]<FakeComObject*, uint>)&Release;
            return (nint)vtbl;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int QueryInterface(FakeComObject* self, Guid* riid, void** ppv)
        {
            if (ppv is not null)
                *ppv = null;
            return unchecked((int)0x80004002); // E_NOINTERFACE
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint AddRef(FakeComObject* self)
        {
            return (uint)Interlocked.Increment(ref self->RefCount);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint Release(FakeComObject* self)
        {
            return (uint)Interlocked.Decrement(ref self->RefCount);
        }
    }
}
