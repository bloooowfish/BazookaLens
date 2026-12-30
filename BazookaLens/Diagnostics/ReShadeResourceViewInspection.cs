using System;

namespace BazookaLens.Diagnostics;

internal readonly record struct ReShadeResourceViewInspection(
    ulong ViewHandle,
    bool Succeeded,
    nint ResourcePointer,
    nint TexturePointer,
    string? Format,
    uint Width,
    uint Height,
    uint SampleCount,
    uint SampleQuality,
    string? Error)
{
    public static ReShadeResourceViewInspection Success(
        ulong viewHandle,
        nint resourcePointer,
        nint texturePointer,
        string format,
        uint width,
        uint height,
        uint sampleCount,
        uint sampleQuality)
    {
        return new ReShadeResourceViewInspection(
            viewHandle,
            Succeeded: true,
            resourcePointer,
            texturePointer,
            format,
            width,
            height,
            sampleCount,
            sampleQuality,
            Error: null);
    }

    public static ReShadeResourceViewInspection Failure(ulong viewHandle, string error)
    {
        return new ReShadeResourceViewInspection(
            viewHandle,
            Succeeded: false,
            ResourcePointer: nint.Zero,
            TexturePointer: nint.Zero,
            Format: null,
            Width: 0,
            Height: 0,
            SampleCount: 0,
            SampleQuality: 0,
            Error: error);
    }

    public override string ToString()
    {
        if (!this.Succeeded)
            return $"View={FormatPointer(this.ViewHandle)}, Error={this.Error ?? "<unknown>"}";

        return
            $"View={FormatPointer(this.ViewHandle)}, Resource={FormatPointer(this.ResourcePointer)}, Texture={FormatPointer(this.TexturePointer)}, " +
            $"Texture={this.Width}x{this.Height}, Format={this.Format ?? "<unknown>"}, SampleCount={this.SampleCount}, SampleQuality={this.SampleQuality}";
    }

    private static string FormatPointer(ulong pointer)
    {
        return $"0x{pointer:X}";
    }

    private static string FormatPointer(nint pointer)
    {
        return $"0x{pointer.ToInt64():X}";
    }
}
