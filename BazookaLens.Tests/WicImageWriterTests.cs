using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

using BazookaLens.Capture;

using TerraFX.Interop.DirectX;

namespace BazookaLens.Tests;

public sealed class WicImageWriterTests : IDisposable
{
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private readonly string tempDir;

    public WicImageWriterTests()
    {
        this.tempDir = Path.Combine(Path.GetTempPath(), $"bazooka-lens-wic-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this.tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(this.tempDir))
                Directory.Delete(this.tempDir, recursive: true);
        }
        catch
        {
        }
    }

    [Theory]
    [InlineData((int)DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM)]
    [InlineData((int)DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM_SRGB)]
    [InlineData((int)DXGI_FORMAT.DXGI_FORMAT_B8G8R8X8_UNORM)]
    [InlineData((int)DXGI_FORMAT.DXGI_FORMAT_B8G8R8X8_UNORM_SRGB)]
    public void SaveFrame_BgraOrBgrxWithZeroAndPartialAlpha_WritesTrue24BitPngWithBitExactRgb(int dxgiFormat)
    {
        const int width = 4;
        const int height = 2;
        const int pitch = (width * 4) + 12; // padded stride
        var raw = new byte[pitch * height];

        // (B, G, R, A) pixels including A=0, A=1, A=128, A=255
        var pixels = new (byte B, byte G, byte R, byte A)[]
        {
            (50, 100, 200, 0),
            (180, 240, 12, 1),
            (64, 128, 255, 128),
            (90, 60, 30, 255),
            (255, 0, 127, 0),
            (0, 255, 19, 32),
            (17, 34, 51, 0),
            (220, 210, 200, 254),
        };

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var p = pixels[(y * width) + x];
                var offset = (y * pitch) + (x * 4);
                raw[offset] = p.B;
                raw[offset + 1] = p.G;
                raw[offset + 2] = p.R;
                raw[offset + 3] = p.A;
            }
        }

        var originalSnapshot = (byte[])raw.Clone();
        var frame = new RawImageFrame(width, height, pitch, dxgiFormat, raw);
        var path = Path.Combine(this.tempDir, $"bgra-{dxgiFormat}.png");

        WicImageWriter.SaveFrame(frame, CaptureImageFormat.Png, path);

        Assert.Equal(originalSnapshot, raw); // Source buffer is never mutated.
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));

        var pngBytes = File.ReadAllBytes(path);
        AssertPngHeader(pngBytes, width, height, expectedBitDepth: 8, expectedColorType: 2);

        var (decodedW, decodedH, stride, bgr24) = WicImageWriter.DecodeToBgr24(path);
        Assert.Equal(width, decodedW);
        Assert.Equal(height, decodedH);
        Assert.Equal(width * 3, stride);

        for (var i = 0; i < pixels.Length; i++)
        {
            Assert.Equal(pixels[i].B, bgr24[i * 3]);
            Assert.Equal(pixels[i].G, bgr24[(i * 3) + 1]);
            Assert.Equal(pixels[i].R, bgr24[(i * 3) + 2]);
        }
    }

    [Theory]
    [InlineData((int)DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM)]
    [InlineData((int)DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM_SRGB)]
    public void SaveFrame_Rgba8WithZeroAlpha_WritesBitExact24BitRgbPngWithoutDarkening(int dxgiFormat)
    {
        const int width = 3;
        const int height = 2;
        const int pitch = (width * 4) + 8;
        var raw = new byte[pitch * height];

        // (R, G, B, A) with asymmetric R != B and low/zero alpha
        var pixels = new (byte R, byte G, byte B, byte A)[]
        {
            (250, 120, 10, 0),
            (15, 200, 240, 1),
            (100, 50, 25, 0),
            (255, 255, 0, 64),
            (0, 128, 255, 0),
            (42, 84, 126, 255),
        };

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var p = pixels[(y * width) + x];
                var offset = (y * pitch) + (x * 4);
                raw[offset] = p.R;
                raw[offset + 1] = p.G;
                raw[offset + 2] = p.B;
                raw[offset + 3] = p.A;
            }
        }

        var originalSnapshot = (byte[])raw.Clone();
        var frame = new RawImageFrame(width, height, pitch, dxgiFormat, raw);
        var path = Path.Combine(this.tempDir, $"rgba-{dxgiFormat}.png");

        WicImageWriter.SaveFrame(frame, CaptureImageFormat.Png, path);

        Assert.Equal(originalSnapshot, raw);
        var pngBytes = File.ReadAllBytes(path);
        AssertPngHeader(pngBytes, width, height, expectedBitDepth: 8, expectedColorType: 2);

        var (decodedW, decodedH, _, bgr24) = WicImageWriter.DecodeToBgr24(path);
        Assert.Equal(width, decodedW);
        Assert.Equal(height, decodedH);

        for (var i = 0; i < pixels.Length; i++)
        {
            Assert.Equal(pixels[i].B, bgr24[i * 3]);
            Assert.Equal(pixels[i].G, bgr24[(i * 3) + 1]);
            Assert.Equal(pixels[i].R, bgr24[(i * 3) + 2]);
        }
    }

    [Fact]
    public void SaveFrame_R10G10B10A2WithZeroAlpha_EncodesWithoutDarkening()
    {
        const int width = 2;
        const int height = 1;
        const int pitch = width * 4;
        var raw = new byte[pitch * height];

        // Pixel 0: R=1023 (1.0), G=512 (~0.5), B=0, A=0
        uint p0 = 1023u | (512u << 10) | (0u << 20) | (0u << 30);
        // Pixel 1: R=0, G=1023 (1.0), B=1023 (1.0), A=0
        uint p1 = 0u | (1023u << 10) | (1023u << 20) | (0u << 30);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(0, 4), p0);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(4, 4), p1);

        var originalSnapshot = (byte[])raw.Clone();
        var frame = new RawImageFrame(width, height, pitch, (int)DXGI_FORMAT.DXGI_FORMAT_R10G10B10A2_UNORM, raw);
        var path = Path.Combine(this.tempDir, "r10g10b10a2.png");

        WicImageWriter.SaveFrame(frame, CaptureImageFormat.Png, path);

        Assert.Equal(originalSnapshot, raw);
        AssertPngHeader(File.ReadAllBytes(path), width, height, expectedBitDepth: 8, expectedColorType: 2);

        var (_, _, _, bgr24) = WicImageWriter.DecodeToBgr24(path);
        // Pixel 0: BGR
        Assert.Equal(0, bgr24[0]);
        Assert.InRange(bgr24[1], (byte)126, (byte)130);
        Assert.Equal(255, bgr24[2]);
        // Pixel 1: BGR
        Assert.Equal(255, bgr24[3]);
        Assert.Equal(255, bgr24[4]);
        Assert.Equal(0, bgr24[5]);
    }

    [Fact]
    public void SaveFrame_R16G16B16A16UnormWithZeroAlpha_EncodesWithoutDarkening()
    {
        const int width = 2;
        const int height = 1;
        const int pitch = width * 8;
        var raw = new byte[pitch * height];

        // Pixel 0: R=0xFFFF, G=0x8000, B=0x0000, A=0x0000
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(0, 2), 0xFFFF);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(2, 2), 0x8000);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(4, 2), 0x0000);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(6, 2), 0x0000);
        // Pixel 1: R=0x0000, G=0x0000, B=0xFFFF, A=0x0000
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(8, 2), 0x0000);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(10, 2), 0x0000);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(12, 2), 0xFFFF);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(14, 2), 0x0000);

        var originalSnapshot = (byte[])raw.Clone();
        var frame = new RawImageFrame(width, height, pitch, (int)DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_UNORM, raw);
        var path = Path.Combine(this.tempDir, "rgba16unorm.png");

        WicImageWriter.SaveFrame(frame, CaptureImageFormat.Png, path);

        Assert.Equal(originalSnapshot, raw);
        var (_, _, _, bgr24) = WicImageWriter.DecodeToBgr24(path);
        Assert.Equal(0, bgr24[0]);
        Assert.InRange(bgr24[1], (byte)126, (byte)130);
        Assert.Equal(255, bgr24[2]);
        Assert.Equal(255, bgr24[3]);
        Assert.Equal(0, bgr24[4]);
        Assert.Equal(0, bgr24[5]);
    }

    [Fact]
    public void SaveFrame_R16G16B16A16FloatWithZeroAlpha_EncodesWithoutDarkening()
    {
        const int width = 2;
        const int height = 1;
        const int pitch = width * 8;
        var raw = new byte[pitch * height];

        const ushort halfZero = 0x0000;
        const ushort halfHalf = 0x3800; // 0.5h
        const ushort halfOne = 0x3C00;  // 1.0h

        // Pixel 0: R=1.0h, G=0.5h, B=0.0h, A=0.0h
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(0, 2), halfOne);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(2, 2), halfHalf);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(4, 2), halfZero);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(6, 2), halfZero);
        // Pixel 1: R=0.0h, G=1.0h, B=1.0h, A=0.0h
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(8, 2), halfZero);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(10, 2), halfOne);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(12, 2), halfOne);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(14, 2), halfZero);

        var originalSnapshot = (byte[])raw.Clone();
        var frame = new RawImageFrame(width, height, pitch, (int)DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT, raw);
        var path = Path.Combine(this.tempDir, "rgba16float.png");

        WicImageWriter.SaveFrame(frame, CaptureImageFormat.Png, path);

        Assert.Equal(originalSnapshot, raw);
        var (_, _, _, bgr24) = WicImageWriter.DecodeToBgr24(path);
        Assert.Equal(0, bgr24[0]);
        Assert.True(bgr24[1] >= 120, $"Expected non-darkened green channel, got {bgr24[1]}.");
        Assert.Equal(255, bgr24[2]);
        Assert.Equal(255, bgr24[3]);
        Assert.Equal(255, bgr24[4]);
        Assert.Equal(0, bgr24[5]);
    }

    [Fact]
    public void SaveFrame_Jpeg_UsesQualityAnd444ChromaSubsampling()
    {
        var frame = CreateGradientBgraFrame(width: 64, height: 48);
        var highQualityPath = Path.Combine(this.tempDir, "sample-q96.jpg");
        var lowQualityPath = Path.Combine(this.tempDir, "sample-q40.jpg");

        WicImageWriter.SaveFrame(frame, CaptureImageFormat.Jpeg, highQualityPath, jpegQuality: 96);
        WicImageWriter.SaveFrame(frame, CaptureImageFormat.Jpeg, lowQualityPath, jpegQuality: 40);

        var highBytes = File.ReadAllBytes(highQualityPath);
        var lowBytes = File.ReadAllBytes(lowQualityPath);

        AssertJpegSof0With444Subsampling(highBytes, expectedWidth: 64, expectedHeight: 48);
        Assert.True(highBytes.Length > lowBytes.Length, $"Expected Q96 ({highBytes.Length}B) > Q40 ({lowBytes.Length}B).");
    }

    [Fact]
    public void SaveFrame_Bmp_Writes24BitRgbWithBitExactPixels()
    {
        const int width = 3;
        const int height = 2;
        const int pitch = width * 4;
        var raw = new byte[pitch * height];
        // Pixel (0,0): B=11, G=22, R=33, A=0
        raw[0] = 11;
        raw[1] = 22;
        raw[2] = 33;
        raw[3] = 0;
        // Pixel (2,1): B=201, G=150, R=77, A=0
        var lastOffset = pitch + (2 * 4);
        raw[lastOffset] = 201;
        raw[lastOffset + 1] = 150;
        raw[lastOffset + 2] = 77;
        raw[lastOffset + 3] = 0;

        var frame = new RawImageFrame(width, height, pitch, (int)DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, raw);
        var path = Path.Combine(this.tempDir, "sample.bmp");

        WicImageWriter.SaveFrame(frame, CaptureImageFormat.Bmp, path);

        var bmpBytes = File.ReadAllBytes(path);
        Assert.Equal((byte)'B', bmpBytes[0]);
        Assert.Equal((byte)'M', bmpBytes[1]);
        Assert.Equal((ushort)24, BinaryPrimitives.ReadUInt16LittleEndian(bmpBytes.AsSpan(28, 2)));

        var (w, h, _, bgr24) = WicImageWriter.DecodeToBgr24(path);
        Assert.Equal(width, w);
        Assert.Equal(height, h);
        Assert.Equal(11, bgr24[0]);
        Assert.Equal(22, bgr24[1]);
        Assert.Equal(33, bgr24[2]);
        var lastBgr = ((height * width) - 1) * 3;
        Assert.Equal(201, bgr24[lastBgr]);
        Assert.Equal(150, bgr24[lastBgr + 1]);
        Assert.Equal(77, bgr24[lastBgr + 2]);
    }

    [Fact]
    public void SaveFrame_OverwritesExistingAtomicallyAndCleansUpOnCancel()
    {
        var path = Path.Combine(this.tempDir, "atomic.png");
        WicImageWriter.SaveFrame(CreateGradientBgraFrame(8, 8), CaptureImageFormat.Png, path);
        WicImageWriter.SaveFrame(CreateGradientBgraFrame(16, 12), CaptureImageFormat.Png, path);

        Assert.False(File.Exists(path + ".tmp"));
        var (w, h, _, _) = WicImageWriter.DecodeToBgr24(path);
        Assert.Equal(16, w);
        Assert.Equal(12, h);

        var canceledPath = Path.Combine(this.tempDir, "canceled.png");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            WicImageWriter.SaveFrame(CreateGradientBgraFrame(8, 8), CaptureImageFormat.Png, canceledPath, cancellationToken: cts.Token));
        Assert.False(File.Exists(canceledPath));
        Assert.False(File.Exists(canceledPath + ".tmp"));
    }

    [Fact]
    public void ExportResizedJpeg_DownscalesLongEdgeWithoutUpscalingSmallImages()
    {
        var landscapeSrc = Path.Combine(this.tempDir, "landscape.png");
        WicImageWriter.SaveFrame(CreateGradientBgraFrame(300, 150), CaptureImageFormat.Png, landscapeSrc);

        var landscapeDst = Path.Combine(this.tempDir, "landscape_share.jpg");
        var exportedLandscape = WicImageWriter.ExportResizedJpeg(landscapeSrc, landscapeDst, maxLongEdge: 100, jpegQuality: 92);
        Assert.Equal(landscapeDst, exportedLandscape);
        AssertJpegSof0With444Subsampling(File.ReadAllBytes(landscapeDst), expectedWidth: 100, expectedHeight: 50);

        var portraitSrc = Path.Combine(this.tempDir, "portrait.png");
        WicImageWriter.SaveFrame(CreateGradientBgraFrame(150, 300), CaptureImageFormat.Png, portraitSrc);

        var portraitDst = Path.Combine(this.tempDir, "portrait_share.jpg");
        WicImageWriter.ExportResizedJpeg(portraitSrc, portraitDst, maxLongEdge: 100, jpegQuality: 92);
        AssertJpegSof0With444Subsampling(File.ReadAllBytes(portraitDst), expectedWidth: 50, expectedHeight: 100);

        var smallSrc = Path.Combine(this.tempDir, "small.png");
        WicImageWriter.SaveFrame(CreateGradientBgraFrame(80, 60), CaptureImageFormat.Png, smallSrc);

        var smallDst = Path.Combine(this.tempDir, "small_share.jpg");
        WicImageWriter.ExportResizedJpeg(smallSrc, smallDst, maxLongEdge: 2048, jpegQuality: 92);
        AssertJpegSof0With444Subsampling(File.ReadAllBytes(smallDst), expectedWidth: 80, expectedHeight: 60);
    }

    [Fact]
    public void EncodeResizedPngBytes_DownscalesToValid24BitPng()
    {
        var sourcePath = Path.Combine(this.tempDir, "resize-src.png");
        WicImageWriter.SaveFrame(CreateGradientBgraFrame(200, 100), CaptureImageFormat.Png, sourcePath);

        var resizedPng = WicImageWriter.EncodeResizedPngBytes(sourcePath, maxLongEdge: 64);

        AssertPngHeader(resizedPng, expectedWidth: 64, expectedHeight: 32, expectedBitDepth: 8, expectedColorType: 2);
        var (w, h, _, _) = WicImageWriter.DecodeBytesToBgr24(resizedPng);
        Assert.Equal(64, w);
        Assert.Equal(32, h);
    }

    [Theory]
    [InlineData(3840, 2160, 2048, 2048, 1152)]
    [InlineData(2160, 3840, 2048, 1152, 2048)]
    [InlineData(5120, 2880, 2048, 2048, 1152)]
    [InlineData(5120, 2880, 4096, 4096, 2304)]
    [InlineData(1920, 1080, 2048, 1920, 1080)]
    public void ComputeScaledDimensions_PreservesAspectRatioWithoutUpscaling(
        int srcW,
        int srcH,
        int maxLongEdge,
        int expectedW,
        int expectedH)
    {
        var (w, h) = WicImageWriter.ComputeScaledDimensions(srcW, srcH, maxLongEdge);
        Assert.Equal(expectedW, w);
        Assert.Equal(expectedH, h);
    }

    [Fact]
    public void CreateShareJpgPath_AppendsShareSuffixInSameDirectory()
    {
        var sharePath = ViewportCaptureService.CreateShareJpgPath(@"C:\Shots\bazooka-lens-0001.png");
        Assert.Equal(@"C:\Shots\bazooka-lens-0001_share.jpg", sharePath);
    }

    [Fact]
    public void SaveFrame_PngWithMetadata_WritesReadableItxtChunksWithUnicodeAndPreservesPixels()
    {
        var frame = CreateGradientBgraFrame(width: 16, height: 12);
        var path = Path.Combine(this.tempDir, "with-metadata.png");
        var metadata = new CaptureMetadataPayload(
            Scale: 2.5,
            SourceWidth: 1920,
            SourceHeight: 1080,
            OutputWidth: 4800,
            OutputHeight: 2700,
            PresetName: @"C:\Users\SecretOwner\ReShade\StudioSoft.ini",
            ZoneName: "그리다니아 신시가지 / グリダニア",
            CaptureSource: "ReShadeFinishEffects",
            CapturedAtUtc: new DateTimeOffset(2026, 12, 30, 12, 34, 56, TimeSpan.Zero));

        WicImageWriter.SaveFrame(frame, CaptureImageFormat.Png, path, metadata: metadata);

        var pngBytes = File.ReadAllBytes(path);
        AssertPngHeader(pngBytes, 16, 12, expectedBitDepth: 8, expectedColorType: 2);

        var chunkTypes = ReadPngChunkTypes(pngBytes);
        Assert.Contains("iTXt", chunkTypes);
        Assert.DoesNotContain("SecretOwner", Encoding.UTF8.GetString(pngBytes), StringComparison.Ordinal);

        var readBack = WicImageWriter.ReadPngTextMetadata(path);
        Assert.Equal("Bazooka Lens", readBack["Software"]);
        Assert.Equal("2.5x", readBack["Scale"]);
        Assert.Equal("1920x1080", readBack["SourceResolution"]);
        Assert.Equal("4800x2700", readBack["OutputResolution"]);
        Assert.Equal("ReShadeFinishEffects", readBack["CaptureSource"]);
        Assert.Equal("2026-12-30T12:34:56Z", readBack["CapturedAtUtc"]);
        Assert.Equal("StudioSoft.ini", readBack["ReShadePreset"]);
        Assert.Equal("그리다니아 신시가지 / グリダニア", readBack["Zone"]);

        var (decodedW, decodedH, _, bgr24) = WicImageWriter.DecodeToBgr24(path);
        Assert.Equal(16, decodedW);
        Assert.Equal(12, decodedH);
        Assert.Equal(frame.Bytes[0], bgr24[0]);
        Assert.Equal(frame.Bytes[1], bgr24[1]);
        Assert.Equal(frame.Bytes[2], bgr24[2]);
    }

    [Fact]
    public void SaveFrame_PngWithNullMetadata_WritesZeroTextChunks()
    {
        var frame = CreateGradientBgraFrame(width: 8, height: 8);
        var path = Path.Combine(this.tempDir, "no-metadata.png");

        WicImageWriter.SaveFrame(frame, CaptureImageFormat.Png, path, metadata: null);

        var chunkTypes = ReadPngChunkTypes(File.ReadAllBytes(path));
        Assert.DoesNotContain("iTXt", chunkTypes);
        Assert.DoesNotContain("tEXt", chunkTypes);
        Assert.Empty(WicImageWriter.ReadPngTextMetadata(path));
    }

    [Fact]
    public void SaveFrame_JpegWithMetadata_WritesReadableCommentAndNullMetadataWritesNoComment()
    {
        var frame = CreateGradientBgraFrame(width: 32, height: 24);
        var withMetaPath = Path.Combine(this.tempDir, "with-metadata.jpg");
        var noMetaPath = Path.Combine(this.tempDir, "no-metadata.jpg");
        var metadata = new CaptureMetadataPayload(
            Scale: 2.0,
            SourceWidth: 2560,
            SourceHeight: 1440,
            OutputWidth: 5120,
            OutputHeight: 2880,
            PresetName: @"D:\SecretFolder\WarmFilm.ini",
            ZoneName: "Limsa Lominsa",
            CaptureSource: "ReShadeFinishEffects",
            CapturedAtUtc: new DateTimeOffset(2026, 12, 30, 8, 15, 0, TimeSpan.Zero));

        WicImageWriter.SaveFrame(frame, CaptureImageFormat.Jpeg, withMetaPath, jpegQuality: 92, metadata: metadata);
        WicImageWriter.SaveFrame(frame, CaptureImageFormat.Jpeg, noMetaPath, jpegQuality: 92, metadata: null);

        var withMetaBytes = File.ReadAllBytes(withMetaPath);
        var noMetaBytes = File.ReadAllBytes(noMetaPath);

        AssertJpegSof0With444Subsampling(withMetaBytes, 32, 24);
        Assert.True(HasJpegCommentMarker(withMetaBytes));
        Assert.False(HasJpegCommentMarker(noMetaBytes));

        var comment = WicImageWriter.ReadJpegComment(withMetaPath);
        Assert.Equal(metadata.ToJpegComment(), comment);
        Assert.DoesNotContain("SecretFolder", comment!, StringComparison.Ordinal);
        Assert.Null(WicImageWriter.ReadJpegComment(noMetaPath));
    }

    [Fact]
    public void SaveFrame_BmpWithMetadata_SucceedsWithoutError()
    {
        var frame = CreateGradientBgraFrame(width: 8, height: 6);
        var path = Path.Combine(this.tempDir, "with-metadata.bmp");
        var metadata = new CaptureMetadataPayload(
            1.0, 8, 6, 8, 6, null, "Gridania", "Viewport", DateTimeOffset.UtcNow);

        WicImageWriter.SaveFrame(frame, CaptureImageFormat.Bmp, path, metadata: metadata);

        var (w, h, _, _) = WicImageWriter.DecodeToBgr24(path);
        Assert.Equal(8, w);
        Assert.Equal(6, h);
    }

    [Fact]
    public void CreateThumbnailRgba_DownscalesPreservingAspectWithoutUpscalingOrAlphaDarkening()
    {
        // Landscape 1280x720 -> 320x180
        var landscape = CreateSolidFrame(1280, 720, (int)DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, r: 220, g: 140, b: 40, a: 0);
        var thumbLandscape = WicImageWriter.CreateThumbnailRgba(landscape, maxWidth: 320);
        Assert.Equal(320, thumbLandscape.Width);
        Assert.Equal(180, thumbLandscape.Height);
        Assert.Equal(320 * 180 * 4, thumbLandscape.RgbaBytes.Length);
        // Center pixel must remain bright (not darkened by A=0) with exact RGBA byte order and A=255.
        var centerOffset = ((90 * 320) + 160) * 4;
        Assert.InRange(thumbLandscape.RgbaBytes[centerOffset], (byte)218, (byte)222);     // R
        Assert.InRange(thumbLandscape.RgbaBytes[centerOffset + 1], (byte)138, (byte)142); // G
        Assert.InRange(thumbLandscape.RgbaBytes[centerOffset + 2], (byte)38, (byte)42);   // B
        Assert.Equal(255, thumbLandscape.RgbaBytes[centerOffset + 3]);                    // A

        // Portrait 720x1280 -> 180x320 (RGBA8 with A=0)
        var portrait = CreateSolidFrame(720, 1280, (int)DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM, r: 30, g: 210, b: 245, a: 0);
        var thumbPortrait = WicImageWriter.CreateThumbnailRgba(portrait, maxWidth: 320);
        Assert.Equal(180, thumbPortrait.Width);
        Assert.Equal(320, thumbPortrait.Height);
        var portraitCenter = ((160 * 180) + 90) * 4;
        Assert.InRange(thumbPortrait.RgbaBytes[portraitCenter], (byte)28, (byte)32);
        Assert.InRange(thumbPortrait.RgbaBytes[portraitCenter + 1], (byte)208, (byte)212);
        Assert.InRange(thumbPortrait.RgbaBytes[portraitCenter + 2], (byte)243, (byte)247);
        Assert.Equal(255, thumbPortrait.RgbaBytes[portraitCenter + 3]);

        // Small image 200x100 -> 200x100 (no upscaling)
        var small = CreateSolidFrame(200, 100, (int)DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, r: 100, g: 150, b: 200, a: 0);
        var thumbSmall = WicImageWriter.CreateThumbnailRgba(small, maxWidth: 320);
        Assert.Equal(200, thumbSmall.Width);
        Assert.Equal(100, thumbSmall.Height);
        Assert.Equal(100, thumbSmall.RgbaBytes[0]);
        Assert.Equal(150, thumbSmall.RgbaBytes[1]);
        Assert.Equal(200, thumbSmall.RgbaBytes[2]);
        Assert.Equal(255, thumbSmall.RgbaBytes[3]);
    }

    [Fact]
    public void DecodeToRgba_DecodesPngJpegAndBmpToOpaqueRgba()
    {
        var solid = CreateSolidFrame(12, 8, (int)DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, r: 240, g: 80, b: 30, a: 0);
        var pngPath = Path.Combine(this.tempDir, "loupe.png");
        var jpgPath = Path.Combine(this.tempDir, "loupe.jpg");
        var bmpPath = Path.Combine(this.tempDir, "loupe.bmp");

        WicImageWriter.SaveFrame(solid, CaptureImageFormat.Png, pngPath);
        WicImageWriter.SaveFrame(solid, CaptureImageFormat.Jpeg, jpgPath, jpegQuality: 98);
        WicImageWriter.SaveFrame(solid, CaptureImageFormat.Bmp, bmpPath);

        foreach (var file in new[] { pngPath, jpgPath, bmpPath })
        {
            var decoded = WicImageWriter.DecodeToRgba(file);
            Assert.Equal(12, decoded.Width);
            Assert.Equal(8, decoded.Height);
            Assert.Equal(12 * 8 * 4, decoded.RgbaBytes.Length);
            Assert.InRange(decoded.RgbaBytes[0], (byte)235, (byte)245);
            Assert.InRange(decoded.RgbaBytes[1], (byte)75, (byte)85);
            Assert.InRange(decoded.RgbaBytes[2], (byte)25, (byte)35);
            Assert.Equal(255, decoded.RgbaBytes[3]);
        }
    }

    private static RawImageFrame CreateSolidFrame(int width, int height, int dxgiFormat, byte r, byte g, byte b, byte a)
    {
        var pitch = width * 4;
        var bytes = new byte[pitch * height];
        var isRgba = dxgiFormat is (int)DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM or (int)DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM_SRGB;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = (y * pitch) + (x * 4);
                if (isRgba)
                {
                    bytes[offset] = r;
                    bytes[offset + 1] = g;
                    bytes[offset + 2] = b;
                    bytes[offset + 3] = a;
                }
                else
                {
                    bytes[offset] = b;
                    bytes[offset + 1] = g;
                    bytes[offset + 2] = r;
                    bytes[offset + 3] = a;
                }
            }
        }

        return new RawImageFrame(width, height, pitch, dxgiFormat, bytes);
    }

    private static List<string> ReadPngChunkTypes(byte[] png)
    {
        var types = new List<string>();
        var offset = 8; // skip PNG signature
        while (offset + 12 <= png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset, 4));
            var type = Encoding.ASCII.GetString(png, offset + 4, 4);
            types.Add(type);
            offset += 12 + length;
            if (type == "IEND")
                break;
        }

        return types;
    }

    private static bool HasJpegCommentMarker(byte[] jpeg)
    {
        var index = 2;
        while (index + 4 < jpeg.Length)
        {
            while (index < jpeg.Length && jpeg[index] == 0xFF)
                index++;
            if (index >= jpeg.Length)
                break;

            var marker = jpeg[index++];
            if (marker is 0xD9 or 0xDA)
                break;
            if (marker is >= 0xD0 and <= 0xD7 or 0x01)
                continue;
            if (marker == 0xFE) // COM marker
                return true;

            var segmentLength = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(index, 2));
            index += segmentLength;
        }

        return false;
    }

    private static RawImageFrame CreateGradientBgraFrame(int width, int height)
    {
        var pitch = width * 4;
        var bytes = new byte[pitch * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = (y * pitch) + (x * 4);
                bytes[offset] = (byte)((x * 255) / Math.Max(1, width - 1));
                bytes[offset + 1] = (byte)((y * 255) / Math.Max(1, height - 1));
                bytes[offset + 2] = (byte)(((x + y) * 127) / Math.Max(1, width + height - 2));
                bytes[offset + 3] = 0;
            }
        }

        return new RawImageFrame(width, height, pitch, (int)DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, bytes);
    }

    private static void AssertPngHeader(
        byte[] png,
        int expectedWidth,
        int expectedHeight,
        byte expectedBitDepth,
        byte expectedColorType)
    {
        Assert.True(png.Length >= 33);
        Assert.Equal(PngSignature, png[..8]);
        Assert.Equal((byte)'I', png[12]);
        Assert.Equal((byte)'H', png[13]);
        Assert.Equal((byte)'D', png[14]);
        Assert.Equal((byte)'R', png[15]);

        var width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4));
        var height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4));
        var bitDepth = png[24];
        var colorType = png[25];

        Assert.Equal(expectedWidth, width);
        Assert.Equal(expectedHeight, height);
        Assert.Equal(expectedBitDepth, bitDepth);
        Assert.Equal(expectedColorType, colorType);
    }

    private static void AssertJpegSof0With444Subsampling(byte[] jpeg, int expectedWidth, int expectedHeight)
    {
        Assert.True(jpeg.Length > 16);
        Assert.Equal(0xFF, jpeg[0]);
        Assert.Equal(0xD8, jpeg[1]); // SOI

        var index = 2;
        while (index + 4 < jpeg.Length)
        {
            while (index < jpeg.Length && jpeg[index] == 0xFF)
                index++;
            if (index >= jpeg.Length)
                break;

            var marker = jpeg[index++];
            if (marker is 0xD9 or 0xDA) // EOI or SOS
                break;
            if (marker is >= 0xD0 and <= 0xD7 or 0x01)
                continue;

            var segmentLength = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(index, 2));
            if (marker == 0xC0) // SOF0 Baseline DCT
            {
                var height = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(index + 3, 2));
                var width = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(index + 5, 2));
                var componentCount = jpeg[index + 7];

                Assert.Equal(expectedWidth, width);
                Assert.Equal(expectedHeight, height);
                Assert.Equal(3, componentCount);

                // Component sampling factors (H << 4 | V): 0x11 for Y, Cb, Cr => 4:4:4
                Assert.Equal(0x11, jpeg[index + 9]);
                Assert.Equal(0x11, jpeg[index + 12]);
                Assert.Equal(0x11, jpeg[index + 15]);
                return;
            }

            index += segmentLength;
        }

        Assert.Fail("JPEG SOF0 marker was not found.");
    }
}
