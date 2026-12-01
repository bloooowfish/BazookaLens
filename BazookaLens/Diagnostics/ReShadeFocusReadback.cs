using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

namespace BazookaLens.Diagnostics;

// One 1x1 staging texture per active DOF. Map never waits for the GPU; pending
// samples are polled on later finish-effects callbacks on the same render thread.
internal sealed unsafe class ReShadeFocusReadback : IDisposable
{
    private ComPtr<ID3D11Texture2D> staging;
    private ComPtr<ID3D11DeviceContext> context;
    private bool pending;
    private DXGI_FORMAT format;

    public float? Sample(ulong focusView)
    {
        if (focusView == 0)
            return null;

        var value = this.Poll();
        if (!this.pending)
            this.Queue(focusView);
        return value;
    }

    public float? Poll()
    {
        float? value = null;
        if (this.pending)
        {
            D3D11_MAPPED_SUBRESOURCE mapped;
            var hr = this.context.Get()->Map((ID3D11Resource*)this.staging.Get(), 0, D3D11_MAP.D3D11_MAP_READ,
                (uint)D3D11_MAP_FLAG.D3D11_MAP_FLAG_DO_NOT_WAIT, &mapped);
            if (hr == DXGI.DXGI_ERROR_WAS_STILL_DRAWING)
                return null;
            if (hr.FAILED)
                throw new InvalidOperationException($"Could not read DOF focus (HRESULT=0x{hr.Value:X8}).");
            try
            {
                value = this.format == DXGI_FORMAT.DXGI_FORMAT_R16_FLOAT
                    ? (float)BitConverter.UInt16BitsToHalf(*(ushort*)mapped.pData)
                    : *(float*)mapped.pData;
            }
            finally { this.context.Get()->Unmap((ID3D11Resource*)this.staging.Get(), 0); }
            this.pending = false;
        }

        return value;
    }

    public void Queue(ulong focusView)
    {
        if (this.pending || focusView == 0)
            throw new InvalidOperationException("Cannot queue DOF readback.");
        using var resource = default(ComPtr<ID3D11Resource>);
        ((ID3D11ShaderResourceView*)focusView)->GetResource(resource.GetAddressOf());
        using var texture = default(ComPtr<ID3D11Texture2D>);
        if (resource.Get() is null || resource.As(&texture).FAILED)
            throw new InvalidOperationException("DOF focus is not a D3D11 texture.");
        D3D11_TEXTURE2D_DESC desc;
        texture.Get()->GetDesc(&desc);
        if (desc.Width != 1 || desc.Height != 1 || desc.SampleDesc.Count != 1 ||
            desc.Format is not (DXGI_FORMAT.DXGI_FORMAT_R16_FLOAT or DXGI_FORMAT.DXGI_FORMAT_R32_FLOAT))
            throw new InvalidOperationException("The DOF focus texture has an unsupported layout.");

        if (this.staging.Get() is null)
        {
            using var device = default(ComPtr<ID3D11Device>);
            texture.Get()->GetDevice(device.GetAddressOf());
            device.Get()->GetImmediateContext(this.context.ReleaseAndGetAddressOf());
            this.format = desc.Format;
            desc.Usage = D3D11_USAGE.D3D11_USAGE_STAGING;
            desc.BindFlags = 0;
            desc.CPUAccessFlags = (uint)D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_READ;
            desc.MiscFlags = 0;
            if (device.Get()->CreateTexture2D(&desc, null, this.staging.ReleaseAndGetAddressOf()).FAILED)
                throw new InvalidOperationException("Could not create DOF focus readback texture.");
        }
        this.context.Get()->CopyResource((ID3D11Resource*)this.staging.Get(), resource.Get());
        this.pending = true;
    }

    public void Dispose()
    {
        this.staging.Dispose();
        this.context.Dispose();
        this.pending = false;
    }
}
