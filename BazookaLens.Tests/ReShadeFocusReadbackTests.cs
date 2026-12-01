using System.Diagnostics;
using BazookaLens.Diagnostics;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

namespace BazookaLens.Tests;

public sealed class ReShadeFocusReadbackTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public unsafe void ReadsFocusFromRealD3D11StagingTexture(bool halfPrecision)
    {
        using var device = default(ComPtr<ID3D11Device>);
        using var context = default(ComPtr<ID3D11DeviceContext>);
        var result = DirectX.D3D11CreateDevice(null, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_WARP, default, 0,
            null, 0, 7, device.GetAddressOf(), null, context.GetAddressOf());
        Assert.True(result.SUCCEEDED, $"D3D11 WARP device failed: {result.Value:X8}");
        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = 1, Height = 1, MipLevels = 1, ArraySize = 1,
            Format = halfPrecision ? DXGI_FORMAT.DXGI_FORMAT_R16_FLOAT : DXGI_FORMAT.DXGI_FORMAT_R32_FLOAT,
            SampleDesc = new(1, 0), Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT,
            BindFlags = (uint)D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE,
        };
        ushort pixel = BitConverter.HalfToUInt16Bits((Half)0.25f);
        float fullPixel = 0.25f;
        var initial = new D3D11_SUBRESOURCE_DATA { pSysMem = halfPrecision ? &pixel : (void*)&fullPixel, SysMemPitch = halfPrecision ? 2u : 4u };
        using var texture = default(ComPtr<ID3D11Texture2D>);
        Assert.True(device.Get()->CreateTexture2D(&desc, &initial, texture.GetAddressOf()).SUCCEEDED);
        using var view = default(ComPtr<ID3D11ShaderResourceView>);
        Assert.True(device.Get()->CreateShaderResourceView((ID3D11Resource*)texture.Get(), null, view.GetAddressOf()).SUCCEEDED);
        using var readback = new ReShadeFocusReadback();
        Assert.Null(readback.Sample((ulong)view.Get()));
        context.Get()->Flush();
        float? focus = null;
        var timer = Stopwatch.StartNew();
        while (focus is null && timer.Elapsed < TimeSpan.FromSeconds(5))
        {
            focus = readback.Sample((ulong)view.Get());
            Thread.Yield();
        }
        Assert.Equal(0.25f, focus);
    }

    [Fact]
    public async Task RequestDiscardsCandidateWithChangedFocusAndReturnsOnlyTheVerifiedCopy()
    {
        var task = RenderCandidates(out int count);
        using var verified = await task;
        Assert.Equal(2, count);
        AssertSavedFocus(verified);
    }

    [Fact]
    public async Task CancellationDropsPendingVerifiedFrameAndStopsNewCopies()
    {
        using var cts = new CancellationTokenSource();
        var completion = RenderCandidates(out var count, cts);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => completion);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task ReloadDiscardsUnverifiedCandidateEvenIfItsReadbackWouldPass()
    {
        var result = RenderCandidates(out var count, reload: true);
        using var frame = await result;
        Assert.Equal(2, count);
        AssertSavedFocus(frame);
    }

    private static unsafe Task<BazookaLens.Capture.D3D11ShaderResourceTextureWrap> RenderCandidates(
        out int count, CancellationTokenSource? cancel = null, bool reload = false)
    {
        using var device = default(ComPtr<ID3D11Device>);
        using var context = default(ComPtr<ID3D11DeviceContext>);
        Assert.True(DirectX.D3D11CreateDevice(null, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_WARP, default, 0,
            null, 0, 7, device.GetAddressOf(), null, context.GetAddressOf()).SUCCEEDED);
        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = 1, Height = 1, MipLevels = 1, ArraySize = 1, Format = DXGI_FORMAT.DXGI_FORMAT_R32_FLOAT,
            SampleDesc = new(1, 0), Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT,
            BindFlags = (uint)(D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET),
        };
        using var texture = default(ComPtr<ID3D11Texture2D>);
        Assert.True(device.Get()->CreateTexture2D(&desc, null, texture.GetAddressOf()).SUCCEEDED);
        using var srv = default(ComPtr<ID3D11ShaderResourceView>);
        using var rtv = default(ComPtr<ID3D11RenderTargetView>);
        var resource = (ID3D11Resource*)texture.Get();
        Assert.True(device.Get()->CreateShaderResourceView(resource, null, srv.GetAddressOf()).SUCCEEDED);
        Assert.True(device.Get()->CreateRenderTargetView(resource, null, rtv.GetAddressOf()).SUCCEEDED);
        var ctx = context.Get();
        var output = (ulong)rtv.Get();
        var profile = new ReShadeDofProfile(true, false, [new("DOF", 1, (ulong)srv.Get())]);
        var request = new ReShadePostEffectsCaptureRequest(null, new(1, 1), waitForReadiness: true);
        var target = request.WaitAsync(TimeSpan.FromSeconds(10), cancel?.Token ?? CancellationToken.None, () => { });
        int candidates = 0;
        bool invalidated = false;
        for (int i = 1; i < 2000 && !target.IsCompleted; i++)
        {
            float scene = candidates >= 2 ? 0.75f : 0.25f;
            ctx->UpdateSubresource(resource, 0, null, &scene, 4, 0);
            request.ObserveFrame(1, TimeSpan.FromMilliseconds(i * 16), () => profile, () =>
            {
                if (++candidates == 1 && !reload && cancel is null)
                {
                    float changed = 0.5f;
                    ctx->UpdateSubresource(resource, 0, null, &changed, 4, 0);
                }
                return ReShadePostEffectsTextureCopier.CopyToShaderResourceTexture(output, null, new(1, 1)).Texture;
            });
            if (candidates == 1 && !invalidated)
            {
                invalidated = true;
                if (cancel is not null)
                {
                    cancel.Cancel();
                    break;
                }
                if (reload)
                    request.Invalidate(1, TimeSpan.FromMilliseconds(i * 16));
            }
            float nextFrame = 0.75f;
            ctx->UpdateSubresource(resource, 0, null, &nextFrame, 4, 0);
            ctx->Flush();
            Thread.Sleep(1);
        }
        count = candidates;
        return target;
    }

    private static unsafe void AssertSavedFocus(BazookaLens.Capture.D3D11ShaderResourceTextureWrap verified)
    {
        using var device = default(ComPtr<ID3D11Device>);
        ((ID3D11ShaderResourceView*)verified.Handle.Handle)->GetDevice(device.GetAddressOf());
        using var ctx = default(ComPtr<ID3D11DeviceContext>);
        device.Get()->GetImmediateContext(ctx.GetAddressOf());
        using var readback = new ReShadeFocusReadback();
        readback.Queue((ulong)verified.Handle.Handle);
        ctx.Get()->Flush();
        float? saved = null;
        Assert.True(SpinWait.SpinUntil(() => (saved = readback.Poll()).HasValue, 5000));
        Assert.Equal(0.25f, saved);
    }

    [Fact]
    public unsafe void CapturedTextureSurvivesOriginalRenderTargetRelease()
    {
        using var device = default(ComPtr<ID3D11Device>);
        using var context = default(ComPtr<ID3D11DeviceContext>);
        Assert.True(DirectX.D3D11CreateDevice(null, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_WARP, default, 0,
            null, 0, 7, device.GetAddressOf(), null, context.GetAddressOf()).SUCCEEDED);
        using var captured = CaptureAndReleaseSource(device.Get());
        using var resource = default(ComPtr<ID3D11Resource>);
        ((ID3D11ShaderResourceView*)captured.Handle.Handle)->GetResource(resource.GetAddressOf());
        using var texture = default(ComPtr<ID3D11Texture2D>);
        Assert.True(resource.As(&texture).SUCCEEDED);
        D3D11_TEXTURE2D_DESC desc;
        texture.Get()->GetDesc(&desc);
        Assert.Equal(1u, desc.Width);
        Assert.Equal(1u, desc.Height);
        desc.BindFlags = 0;
        desc.Usage = D3D11_USAGE.D3D11_USAGE_STAGING;
        desc.CPUAccessFlags = (uint)D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_READ;
        using var staging = default(ComPtr<ID3D11Texture2D>);
        Assert.True(device.Get()->CreateTexture2D(&desc, null, staging.GetAddressOf()).SUCCEEDED);
        context.Get()->CopyResource((ID3D11Resource*)staging.Get(), resource.Get());
        D3D11_MAPPED_SUBRESOURCE mapped;
        Assert.True(context.Get()->Map((ID3D11Resource*)staging.Get(), 0, D3D11_MAP.D3D11_MAP_READ, 0, &mapped).SUCCEEDED);
        try { Assert.Equal(0xff563412u, *(uint*)mapped.pData); }
        finally { context.Get()->Unmap((ID3D11Resource*)staging.Get(), 0); }
    }

    private static unsafe BazookaLens.Capture.D3D11ShaderResourceTextureWrap CaptureAndReleaseSource(ID3D11Device* device)
    {
        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = 2, Height = 2, MipLevels = 1, ArraySize = 1,
            Format = DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM,
            SampleDesc = new(1, 0), Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT,
            BindFlags = (uint)D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET,
        };
        uint* pixels = stackalloc uint[4] { 1, 2, 3, 0xff563412 };
        var initial = new D3D11_SUBRESOURCE_DATA { pSysMem = pixels, SysMemPitch = 8 };
        using var source = default(ComPtr<ID3D11Texture2D>);
        Assert.True(device->CreateTexture2D(&desc, &initial, source.GetAddressOf()).SUCCEEDED);
        using var view = default(ComPtr<ID3D11RenderTargetView>);
        Assert.True(device->CreateRenderTargetView((ID3D11Resource*)source.Get(), null, view.GetAddressOf()).SUCCEEDED);
        return ReShadePostEffectsTextureCopier.CopyToShaderResourceTexture((ulong)view.Get(), new(1, 1, 1, 1), new(2, 2)).Texture;
    }

    [Fact]
    public async Task CleanCaptureGateCompletesAcrossGpuBusySamplesAndAbortsOnFocusJump()
    {
        RunCleanCaptureGateScenario(out var copyCount, out var abortCopyCount, out var abortInGate, out var gateEvents, out var abortEvents, out var task);

        Assert.Equal(1, copyCount);
        Assert.Equal([true], gateEvents);
        Assert.True(task.IsCompletedSuccessfully);
        using var captured = await task;
        captured.Dispose();

        Assert.False(abortInGate);
        Assert.Equal([true, false], abortEvents);
        Assert.Equal(0, abortCopyCount);
    }

    private static unsafe void RunCleanCaptureGateScenario(
        out int copyCount,
        out int abortCopyCount,
        out bool abortInGate,
        out List<bool> gateEvents,
        out List<bool> abortEvents,
        out Task<BazookaLens.Capture.D3D11ShaderResourceTextureWrap> completedTask)
    {
        using var device = default(ComPtr<ID3D11Device>);
        using var context = default(ComPtr<ID3D11DeviceContext>);
        Assert.True(DirectX.D3D11CreateDevice(null, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_WARP, default, 0,
            null, 0, 7, device.GetAddressOf(), null, context.GetAddressOf()).SUCCEEDED);

        var focusDesc = new D3D11_TEXTURE2D_DESC
        {
            Width = 1, Height = 1, MipLevels = 1, ArraySize = 1, Format = DXGI_FORMAT.DXGI_FORMAT_R16_FLOAT,
            SampleDesc = new(1, 0), Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT,
            BindFlags = (uint)D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE,
        };
        ushort halfFocus = BitConverter.HalfToUInt16Bits((Half)0.25f);
        var focusInit = new D3D11_SUBRESOURCE_DATA { pSysMem = &halfFocus, SysMemPitch = 2 };
        using var focusTex = default(ComPtr<ID3D11Texture2D>);
        Assert.True(device.Get()->CreateTexture2D(&focusDesc, &focusInit, focusTex.GetAddressOf()).SUCCEEDED);
        using var focusSrv = default(ComPtr<ID3D11ShaderResourceView>);
        Assert.True(device.Get()->CreateShaderResourceView((ID3D11Resource*)focusTex.Get(), null, focusSrv.GetAddressOf()).SUCCEEDED);

        var rtDesc = new D3D11_TEXTURE2D_DESC
        {
            Width = 2, Height = 2, MipLevels = 1, ArraySize = 1, Format = DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM,
            SampleDesc = new(1, 0), Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT,
            BindFlags = (uint)(D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET),
        };
        using var rtTex = default(ComPtr<ID3D11Texture2D>);
        Assert.True(device.Get()->CreateTexture2D(&rtDesc, null, rtTex.GetAddressOf()).SUCCEEDED);
        using var rtv = default(ComPtr<ID3D11RenderTargetView>);
        Assert.True(device.Get()->CreateRenderTargetView((ID3D11Resource*)rtTex.Get(), null, rtv.GetAddressOf()).SUCCEEDED);

        var profile = new ReShadeDofProfile(true, false, [new("ADOF", 0.01f, (ulong)focusSrv.Get())]);
        gateEvents = new List<bool>();
        var localCopyCount = 0;
        var rtvPtr = (ulong)rtv.Get();
        var request = new ReShadePostEffectsCaptureRequest(
            null,
            new(2, 2),
            waitForReadiness: true,
            cleanCaptureFrames: 3,
            onCleanCaptureGateChanged: gateEvents.Add);

        int gateEnteredFrame = 0;
        for (int i = 1; i <= 60; i++)
        {
            request.ObserveFrame(1, TimeSpan.FromMilliseconds(i * 16), () => profile, () =>
            {
                localCopyCount++;
                return ReShadePostEffectsTextureCopier.CopyToShaderResourceTexture(rtvPtr, null, new(2, 2)).Texture;
            }, _ => 0.25f);

            if (request.InCleanCaptureGate)
            {
                gateEnteredFrame = i;
                break;
            }
        }

        Assert.True(gateEnteredFrame > 0);
        Assert.Equal([true], gateEvents);
        Assert.Equal(0, localCopyCount);

        // GPU busy (null sample) frames inside cleanCaptureFrames must NOT reset the gate.
        request.ObserveFrame(1, TimeSpan.FromMilliseconds((gateEnteredFrame + 1) * 16), () => profile, () =>
        {
            localCopyCount++;
            return ReShadePostEffectsTextureCopier.CopyToShaderResourceTexture(rtvPtr, null, new(2, 2)).Texture;
        }, _ => null);
        Assert.True(request.InCleanCaptureGate);
        Assert.Equal(0, localCopyCount);

        request.ObserveFrame(1, TimeSpan.FromMilliseconds((gateEnteredFrame + 2) * 16), () => profile, () =>
        {
            localCopyCount++;
            return ReShadePostEffectsTextureCopier.CopyToShaderResourceTexture(rtvPtr, null, new(2, 2)).Texture;
        }, _ => null);
        Assert.True(request.InCleanCaptureGate);
        Assert.Equal(0, localCopyCount);

        // Third clean frame triggers copy; subsequent poll finishes capture.
        context.Get()->Flush();
        bool completed = false;
        for (int step = 3; step <= 10 && !completed; step++)
        {
            completed = request.ObserveFrame(1, TimeSpan.FromMilliseconds((gateEnteredFrame + step) * 16), () => profile, () =>
            {
                localCopyCount++;
                return ReShadePostEffectsTextureCopier.CopyToShaderResourceTexture(rtvPtr, null, new(2, 2)).Texture;
            }, _ => 0.25f);
            context.Get()->Flush();
            Thread.Sleep(1);
        }

        Assert.True(completed);
        copyCount = localCopyCount;
        completedTask = request.Task;

        // Separate request: a genuine focus jump while in clean-capture gate aborts the gate without copying.
        abortEvents = new List<bool>();
        var localAbortCopyCount = 0;
        var abortRequest = new ReShadePostEffectsCaptureRequest(
            null,
            new(2, 2),
            waitForReadiness: true,
            cleanCaptureFrames: 3,
            onCleanCaptureGateChanged: abortEvents.Add);

        int abortGateFrame = 0;
        for (int i = 1; i <= 60; i++)
        {
            abortRequest.ObserveFrame(1, TimeSpan.FromMilliseconds(i * 16), () => profile, () =>
            {
                localAbortCopyCount++;
                return null;
            }, _ => 0.25f);
            if (abortRequest.InCleanCaptureGate)
            {
                abortGateFrame = i;
                break;
            }
        }

        Assert.True(abortGateFrame > 0);
        abortRequest.ObserveFrame(1, TimeSpan.FromMilliseconds((abortGateFrame + 1) * 16), () => profile, () =>
        {
            localAbortCopyCount++;
            return null;
        }, _ => 0.75f);

        abortInGate = abortRequest.InCleanCaptureGate;
        abortCopyCount = localAbortCopyCount;
    }
}
