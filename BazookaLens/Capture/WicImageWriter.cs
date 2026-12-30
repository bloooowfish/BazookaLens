using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

using static TerraFX.Interop.Windows.Windows;

namespace BazookaLens.Capture;

internal sealed record ThumbnailImage(int Width, int Height, byte[] RgbaBytes);

internal static unsafe class WicImageWriter
{
    private const uint GenericRead = 0x80000000u;
    private const int ChunkRowCount = 64;
    private const ushort HalfOne = 0x3C00;

    public static void SaveFrame(
        RawImageFrame frame,
        CaptureImageFormat format,
        string outputPath,
        int jpegQuality = 92,
        CaptureMetadataPayload? metadata = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        ValidateFrame(frame, out var bytesPerPixel);
        cancellationToken.ThrowIfCancellationRequested();

        WriteAtomically(
            outputPath,
            tempPath =>
            {
                using var comScope = ComScope.Enter();
                using var factory = CreateFactory();
                using var stream = CreateWriteFileStream(tempPath);

                EncodeRawFrameToStream(
                    factory.Get(),
                    stream.Get(),
                    frame,
                    bytesPerPixel,
                    format,
                    jpegQuality,
                    metadata,
                    cancellationToken);
            },
            cancellationToken);
    }

    public static ThumbnailImage CreateThumbnailRgba(
        RawImageFrame frame,
        int maxWidth = 320,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (maxWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxWidth), maxWidth, "Thumbnail max width must be positive.");

        ValidateFrame(frame, out var bytesPerPixel);
        cancellationToken.ThrowIfCancellationRequested();

        var (targetWidth, targetHeight) = ComputeScaledDimensions(frame.Width, frame.Height, maxWidth);

        using var comScope = ComScope.Enter();
        using var factory = CreateFactory();

        // Pack into opaque 24bpp BGR first so IWICBitmapScaler never blends RGB with zero/partial alpha.
        var bgrStride = checked(frame.Width * 3);
        var bgrBuffer = ArrayPool<byte>.Shared.Rent(checked(bgrStride * frame.Height));
        try
        {
            CopyFrameToOpaqueBgr24Buffer(factory.Get(), frame, bytesPerPixel, bgrBuffer, bgrStride, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            fixed (byte* pBgr = bgrBuffer)
            {
                var srcFormat = GUID.GUID_WICPixelFormat24bppBGR;
                using var sourceBitmap = default(ComPtr<IWICBitmap>);
                ThrowIfFailed(
                    factory.Get()->CreateBitmapFromMemory(
                        (uint)frame.Width,
                        (uint)frame.Height,
                        &srcFormat,
                        (uint)bgrStride,
                        checked((uint)(bgrStride * frame.Height)),
                        pBgr,
                        sourceBitmap.GetAddressOf()),
                    "IWICImagingFactory.CreateBitmapFromMemory");

                using var scaledSource = CreateScaledBgr24Source(
                    factory.Get(),
                    (IWICBitmapSource*)sourceBitmap.Get(),
                    frame.Width,
                    frame.Height,
                    targetWidth,
                    targetHeight,
                    cancellationToken);

                var rgbaBytes = CopyBgr24SourceToOpaqueRgba32(scaledSource.Get(), targetWidth, targetHeight, cancellationToken);
                return new ThumbnailImage(targetWidth, targetHeight, rgbaBytes);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(bgrBuffer);
        }
    }

    public static ThumbnailImage DecodeToRgba(
        string imagePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        if (!File.Exists(imagePath))
            throw new FileNotFoundException("Image file was not found.", imagePath);

        cancellationToken.ThrowIfCancellationRequested();

        using var comScope = ComScope.Enter();
        using var factory = CreateFactory();
        using var source = CreateDecodedBgr24Source(
            factory.Get(),
            imagePath,
            maxLongEdge: null,
            out var width,
            out var height,
            cancellationToken);

        var rgbaBytes = CopyBgr24SourceToOpaqueRgba32(source.Get(), width, height, cancellationToken);
        return new ThumbnailImage(width, height, rgbaBytes);
    }

    internal static IReadOnlyDictionary<string, string> ReadPngTextMetadata(string pngPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pngPath);
        if (!File.Exists(pngPath))
            throw new FileNotFoundException("PNG file was not found.", pngPath);

        var results = new Dictionary<string, string>(StringComparer.Ordinal);
        using var comScope = ComScope.Enter();
        using var factory = CreateFactory();
        using var decoder = default(ComPtr<IWICBitmapDecoder>);
        fixed (char* pPath = pngPath)
        {
            ThrowIfFailed(
                factory.Get()->CreateDecoderFromFilename(
                    pPath,
                    null,
                    GenericRead,
                    WICDecodeOptions.WICDecodeMetadataCacheOnDemand,
                    decoder.GetAddressOf()),
                "IWICImagingFactory.CreateDecoderFromFilename");
        }

        using var frameDecode = default(ComPtr<IWICBitmapFrameDecode>);
        ThrowIfFailed(decoder.Get()->GetFrame(0, frameDecode.GetAddressOf()), "IWICBitmapDecoder.GetFrame");

        using var queryReader = default(ComPtr<IWICMetadataQueryReader>);
        if (frameDecode.Get()->GetMetadataQueryReader(queryReader.GetAddressOf()).FAILED || queryReader.Get() is null)
            return results;

        for (var i = 0; i < 128; i++)
        {
            if (!TryReadMetadataString(queryReader.Get(), $"/[{i}]iTXt/Keyword", out var key) ||
                string.IsNullOrEmpty(key))
            {
                break;
            }

            if (TryReadMetadataString(queryReader.Get(), $"/[{i}]iTXt/TextEntry", out var value) &&
                value is not null)
            {
                results[key] = value;
            }
        }

        return results;
    }

    internal static string? ReadJpegComment(string jpegPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jpegPath);
        if (!File.Exists(jpegPath))
            throw new FileNotFoundException("JPEG file was not found.", jpegPath);

        using var comScope = ComScope.Enter();
        using var factory = CreateFactory();
        using var decoder = default(ComPtr<IWICBitmapDecoder>);
        fixed (char* pPath = jpegPath)
        {
            ThrowIfFailed(
                factory.Get()->CreateDecoderFromFilename(
                    pPath,
                    null,
                    GenericRead,
                    WICDecodeOptions.WICDecodeMetadataCacheOnDemand,
                    decoder.GetAddressOf()),
                "IWICImagingFactory.CreateDecoderFromFilename");
        }

        using var frameDecode = default(ComPtr<IWICBitmapFrameDecode>);
        ThrowIfFailed(decoder.Get()->GetFrame(0, frameDecode.GetAddressOf()), "IWICBitmapDecoder.GetFrame");

        using var queryReader = default(ComPtr<IWICMetadataQueryReader>);
        if (frameDecode.Get()->GetMetadataQueryReader(queryReader.GetAddressOf()).FAILED || queryReader.Get() is null)
            return null;

        return TryReadMetadataString(queryReader.Get(), "/com/TextEntry", out var comment)
            ? comment
            : null;
    }

    public static string ExportResizedJpeg(
        string sourceImagePath,
        string destinationPath,
        int maxLongEdge = 2048,
        int jpegQuality = 92,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceImagePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        if (maxLongEdge <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxLongEdge), maxLongEdge, "Max long edge must be positive.");
        if (!File.Exists(sourceImagePath))
            throw new FileNotFoundException("Source image file was not found.", sourceImagePath);

        cancellationToken.ThrowIfCancellationRequested();

        WriteAtomically(
            destinationPath,
            tempPath =>
            {
                using var comScope = ComScope.Enter();
                using var factory = CreateFactory();
                using var source = CreateDecodedBgr24Source(
                    factory.Get(),
                    sourceImagePath,
                    maxLongEdge,
                    out var width,
                    out var height,
                    cancellationToken);
                using var stream = CreateWriteFileStream(tempPath);

                EncodeBitmapSourceToStream(
                    factory.Get(),
                    stream.Get(),
                    source.Get(),
                    width,
                    height,
                    CaptureImageFormat.Jpeg,
                    jpegQuality,
                    cancellationToken);
            },
            cancellationToken);

        return destinationPath;
    }

    public static byte[] EncodeResizedPngBytes(
        string sourceImagePath,
        int maxLongEdge = 2048,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceImagePath);
        if (maxLongEdge <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxLongEdge), maxLongEdge, "Max long edge must be positive.");
        if (!File.Exists(sourceImagePath))
            throw new FileNotFoundException("Source image file was not found.", sourceImagePath);

        cancellationToken.ThrowIfCancellationRequested();

        using var comScope = ComScope.Enter();
        using var factory = CreateFactory();
        using var source = CreateDecodedBgr24Source(
            factory.Get(),
            sourceImagePath,
            maxLongEdge,
            out var width,
            out var height,
            cancellationToken);
        using var stream = CreateMemoryStream();

        EncodeBitmapSourceToStream(
            factory.Get(),
            stream.Get(),
            source.Get(),
            width,
            height,
            CaptureImageFormat.Png,
            jpegQuality: 92,
            cancellationToken);

        return ReadAllStreamBytes(stream.Get());
    }

    public static (int Width, int Height, int Stride, byte[] Bgr24Pixels) DecodeToBgr24(
        string imagePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        if (!File.Exists(imagePath))
            throw new FileNotFoundException("Image file was not found.", imagePath);

        cancellationToken.ThrowIfCancellationRequested();

        using var comScope = ComScope.Enter();
        using var factory = CreateFactory();
        using var source = CreateDecodedBgr24Source(
            factory.Get(),
            imagePath,
            maxLongEdge: null,
            out var width,
            out var height,
            cancellationToken);

        var stride = checked(width * 3);
        var pixels = new byte[checked(stride * height)];

        fixed (byte* pPixels = pixels)
        {
            ThrowIfFailed(
                source.Get()->CopyPixels(null, (uint)stride, (uint)pixels.Length, pPixels),
                "IWICBitmapSource.CopyPixels");
        }

        return (width, height, stride, pixels);
    }

    internal static (int Width, int Height, int Stride, byte[] Bgr24Pixels) DecodeBytesToBgr24(
        ReadOnlySpan<byte> encodedBytes,
        CancellationToken cancellationToken = default)
    {
        if (encodedBytes.IsEmpty)
            throw new ArgumentException("Encoded image bytes must not be empty.", nameof(encodedBytes));

        cancellationToken.ThrowIfCancellationRequested();

        using var comScope = ComScope.Enter();
        using var factory = CreateFactory();
        using var wicStream = default(ComPtr<IWICStream>);
        ThrowIfFailed(factory.Get()->CreateStream(wicStream.GetAddressOf()), "IWICImagingFactory.CreateStream");

        fixed (byte* pBytes = encodedBytes)
        {
            ThrowIfFailed(
                wicStream.Get()->InitializeFromMemory(pBytes, checked((uint)encodedBytes.Length)),
                "IWICStream.InitializeFromMemory");

            var rawIStream = default(ComPtr<IStream>);
            ThrowIfFailed(wicStream.As(ref rawIStream), "IWICStream.QueryInterface(IStream)");
            using var istream = rawIStream;

            using var decoder = default(ComPtr<IWICBitmapDecoder>);
            ThrowIfFailed(
                factory.Get()->CreateDecoderFromStream(
                    istream.Get(),
                    null,
                    WICDecodeOptions.WICDecodeMetadataCacheOnDemand,
                    decoder.GetAddressOf()),
                "IWICImagingFactory.CreateDecoderFromStream");

            using var source = CreateBgr24SourceFromDecoder(
                factory.Get(),
                decoder.Get(),
                maxLongEdge: null,
                out var width,
                out var height,
                cancellationToken);

            var stride = checked(width * 3);
            var pixels = new byte[checked(stride * height)];

            fixed (byte* pPixels = pixels)
            {
                ThrowIfFailed(
                    source.Get()->CopyPixels(null, (uint)stride, (uint)pixels.Length, pPixels),
                    "IWICBitmapSource.CopyPixels");
            }

            return (width, height, stride, pixels);
        }
    }

    internal static byte[] EncodeBgr24ToPngBytes(
        int width,
        int height,
        int stride,
        ReadOnlySpan<byte> bgr24Pixels,
        CancellationToken cancellationToken = default)
    {
        if (width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive.");
        if (height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive.");

        var minRowBytes = checked(width * 3);
        if (stride < minRowBytes)
            throw new ArgumentOutOfRangeException(nameof(stride), stride, $"Stride must be at least {minRowBytes}.");

        var requiredBytes = checked((long)(height - 1) * stride + minRowBytes);
        if (bgr24Pixels.Length < requiredBytes)
            throw new ArgumentException($"Pixel buffer length {bgr24Pixels.Length} is smaller than required {requiredBytes} bytes.", nameof(bgr24Pixels));

        cancellationToken.ThrowIfCancellationRequested();

        using var comScope = ComScope.Enter();
        using var factory = CreateFactory();
        using var stream = CreateMemoryStream();

        var containerGuid = ImageEncoderService.GetEncoder(CaptureImageFormat.Png).ContainerGuid;
        using var encoder = default(ComPtr<IWICBitmapEncoder>);
        ThrowIfFailed(factory.Get()->CreateEncoder(&containerGuid, null, encoder.GetAddressOf()), "IWICImagingFactory.CreateEncoder");
        ThrowIfFailed(
            encoder.Get()->Initialize(stream.Get(), WICBitmapEncoderCacheOption.WICBitmapEncoderNoCache),
            "IWICBitmapEncoder.Initialize");

        using var frameEncode = default(ComPtr<IWICBitmapFrameEncode>);
        using var propertyBag = default(ComPtr<IPropertyBag2>);
        ThrowIfFailed(
            encoder.Get()->CreateNewFrame(frameEncode.GetAddressOf(), propertyBag.GetAddressOf()),
            "IWICBitmapEncoder.CreateNewFrame");
        ThrowIfFailed(frameEncode.Get()->Initialize(propertyBag.Get()), "IWICBitmapFrameEncode.Initialize");
        ThrowIfFailed(frameEncode.Get()->SetSize((uint)width, (uint)height), "IWICBitmapFrameEncode.SetSize");

        var pixelFormat = GUID.GUID_WICPixelFormat24bppBGR;
        ThrowIfFailed(frameEncode.Get()->SetPixelFormat(&pixelFormat), "IWICBitmapFrameEncode.SetPixelFormat");
        if (pixelFormat != GUID.GUID_WICPixelFormat24bppBGR)
            throw new NotSupportedException("PNG encoder rejected GUID_WICPixelFormat24bppBGR.");

        fixed (byte* pPixels = bgr24Pixels)
        {
            if (stride == minRowBytes)
            {
                var remaining = height;
                var y = 0;
                while (remaining > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var rows = Math.Min(remaining, ChunkRowCount);
                    var offset = checked((long)y * stride);
                    var sliceBytes = checked((uint)(rows * minRowBytes));
                    ThrowIfFailed(
                        frameEncode.Get()->WritePixels((uint)rows, (uint)minRowBytes, sliceBytes, pPixels + offset),
                        "IWICBitmapFrameEncode.WritePixels");
                    y += rows;
                    remaining -= rows;
                }
            }
            else
            {
                var maxChunkRows = Math.Min(height, ChunkRowCount);
                var packedChunk = ArrayPool<byte>.Shared.Rent(checked(minRowBytes * maxChunkRows));
                try
                {
                    fixed (byte* pChunk = packedChunk)
                    {
                        var y = 0;
                        while (y < height)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var rows = Math.Min(maxChunkRows, height - y);
                            for (var row = 0; row < rows; row++)
                            {
                                Buffer.MemoryCopy(
                                    pPixels + checked((long)(y + row) * stride),
                                    pChunk + checked(row * minRowBytes),
                                    minRowBytes,
                                    minRowBytes);
                            }

                            ThrowIfFailed(
                                frameEncode.Get()->WritePixels((uint)rows, (uint)minRowBytes, checked((uint)(rows * minRowBytes)), pChunk),
                                "IWICBitmapFrameEncode.WritePixels");
                            y += rows;
                        }
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(packedChunk);
                }
            }
        }

        ThrowIfFailed(frameEncode.Get()->Commit(), "IWICBitmapFrameEncode.Commit");
        ThrowIfFailed(encoder.Get()->Commit(), "IWICBitmapEncoder.Commit");

        return ReadAllStreamBytes(stream.Get());
    }

    internal static (int Width, int Height) ComputeScaledDimensions(int width, int height, int maxLongEdge)
    {
        if (width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive.");
        if (height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive.");
        if (maxLongEdge <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxLongEdge), maxLongEdge, "Max long edge must be positive.");

        if (Math.Max(width, height) <= maxLongEdge)
            return (width, height);

        if (width >= height)
        {
            var scaledHeight = Math.Max(1, (int)Math.Round(height * ((double)maxLongEdge / width), MidpointRounding.AwayFromZero));
            return (maxLongEdge, scaledHeight);
        }

        var scaledWidth = Math.Max(1, (int)Math.Round(width * ((double)maxLongEdge / height), MidpointRounding.AwayFromZero));
        return (scaledWidth, maxLongEdge);
    }

    private static void ValidateFrame(RawImageFrame frame, out int bytesPerPixel)
    {
        if (frame.Width <= 0)
            throw new ArgumentOutOfRangeException(nameof(frame), frame.Width, "Frame width must be positive.");
        if (frame.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(frame), frame.Height, "Frame height must be positive.");
        if (frame.Bytes is null)
            throw new ArgumentException("Frame pixel buffer must not be null.", nameof(frame));

        bytesPerPixel = GetBytesPerPixel((DXGI_FORMAT)frame.DxgiFormat);
        var minRowBytes = checked(frame.Width * bytesPerPixel);
        if (frame.Pitch < minRowBytes)
            throw new ArgumentOutOfRangeException(nameof(frame), frame.Pitch, $"Frame pitch {frame.Pitch} is smaller than minimum row size {minRowBytes}.");

        var minBufferBytes = checked((long)(frame.Height - 1) * frame.Pitch + minRowBytes);
        if (frame.Bytes.Length < minBufferBytes)
            throw new ArgumentException($"Frame buffer length {frame.Bytes.Length} is smaller than required {minBufferBytes} bytes.", nameof(frame));
    }

    private static int GetBytesPerPixel(DXGI_FORMAT format)
    {
        return format switch
        {
            DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM
                or DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM_SRGB
                or DXGI_FORMAT.DXGI_FORMAT_B8G8R8X8_UNORM
                or DXGI_FORMAT.DXGI_FORMAT_B8G8R8X8_UNORM_SRGB
                or DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM
                or DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM_SRGB
                or DXGI_FORMAT.DXGI_FORMAT_R10G10B10A2_UNORM => 4,
            DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT
                or DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_UNORM => 8,
            DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_FLOAT => 16,
            _ => throw new NotSupportedException($"DXGI format {format} ({(int)format}) is not supported by WicImageWriter."),
        };
    }

    private static void EncodeRawFrameToStream(
        IWICImagingFactory* factory,
        IStream* stream,
        RawImageFrame frame,
        int bytesPerPixel,
        CaptureImageFormat format,
        int jpegQuality,
        CaptureMetadataPayload? metadata,
        CancellationToken cancellationToken)
    {
        var containerGuid = ImageEncoderService.GetEncoder(format).ContainerGuid;

        using var encoder = default(ComPtr<IWICBitmapEncoder>);
        ThrowIfFailed(factory->CreateEncoder(&containerGuid, null, encoder.GetAddressOf()), "IWICImagingFactory.CreateEncoder");
        ThrowIfFailed(
            encoder.Get()->Initialize(stream, WICBitmapEncoderCacheOption.WICBitmapEncoderNoCache),
            "IWICBitmapEncoder.Initialize");

        using var frameEncode = default(ComPtr<IWICBitmapFrameEncode>);
        using var propertyBag = default(ComPtr<IPropertyBag2>);
        ThrowIfFailed(
            encoder.Get()->CreateNewFrame(frameEncode.GetAddressOf(), propertyBag.GetAddressOf()),
            "IWICBitmapEncoder.CreateNewFrame");

        ConfigureEncoderProperties(propertyBag.Get(), format, jpegQuality);
        ThrowIfFailed(frameEncode.Get()->Initialize(propertyBag.Get()), "IWICBitmapFrameEncode.Initialize");
        ThrowIfFailed(frameEncode.Get()->SetSize((uint)frame.Width, (uint)frame.Height), "IWICBitmapFrameEncode.SetSize");

        var outPixelFormat = GUID.GUID_WICPixelFormat24bppBGR;
        ThrowIfFailed(frameEncode.Get()->SetPixelFormat(&outPixelFormat), "IWICBitmapFrameEncode.SetPixelFormat");
        if (outPixelFormat != GUID.GUID_WICPixelFormat24bppBGR)
            throw new NotSupportedException($"WIC encoder for {format} did not accept GUID_WICPixelFormat24bppBGR.");

        if (metadata is not null)
            WriteFrameMetadata(frameEncode.Get(), format, metadata);

        var dxgiFormat = (DXGI_FORMAT)frame.DxgiFormat;
        switch (dxgiFormat)
        {
            case DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM:
            case DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM_SRGB:
            case DXGI_FORMAT.DXGI_FORMAT_B8G8R8X8_UNORM:
            case DXGI_FORMAT.DXGI_FORMAT_B8G8R8X8_UNORM_SRGB:
                WritePacked8BitToBgr24(frameEncode.Get(), frame, swapRedBlue: false, cancellationToken);
                break;

            case DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM:
            case DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM_SRGB:
                WritePacked8BitToBgr24(frameEncode.Get(), frame, swapRedBlue: true, cancellationToken);
                break;

            case DXGI_FORMAT.DXGI_FORMAT_R10G10B10A2_UNORM:
            case DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT:
            case DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_UNORM:
            case DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_FLOAT:
                WriteConvertedHighBitDepthToBgr24(factory, frameEncode.Get(), frame, dxgiFormat, bytesPerPixel, cancellationToken);
                break;

            default:
                throw new NotSupportedException($"DXGI format {dxgiFormat} ({frame.DxgiFormat}) is not supported by WicImageWriter.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfFailed(frameEncode.Get()->Commit(), "IWICBitmapFrameEncode.Commit");
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfFailed(encoder.Get()->Commit(), "IWICBitmapEncoder.Commit");
    }

    private static void WritePacked8BitToBgr24(
        IWICBitmapFrameEncode* frameEncode,
        RawImageFrame frame,
        bool swapRedBlue,
        CancellationToken cancellationToken)
    {
        var width = frame.Width;
        var height = frame.Height;
        var srcPitch = frame.Pitch;
        var dstStride = checked(width * 3);
        var maxChunkRows = Math.Min(height, ChunkRowCount);
        var chunkBuffer = ArrayPool<byte>.Shared.Rent(checked(dstStride * maxChunkRows));

        try
        {
            fixed (byte* pSrcBase = frame.Bytes)
            fixed (byte* pDstBase = chunkBuffer)
            {
                var y = 0;
                while (y < height)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var rows = Math.Min(maxChunkRows, height - y);

                    for (var row = 0; row < rows; row++)
                    {
                        var src = pSrcBase + checked((long)(y + row) * srcPitch);
                        var dst = pDstBase + checked(row * dstStride);

                        if (swapRedBlue)
                        {
                            for (var x = 0; x < width; x++)
                            {
                                dst[0] = src[2]; // B
                                dst[1] = src[1]; // G
                                dst[2] = src[0]; // R
                                src += 4;
                                dst += 3;
                            }
                        }
                        else
                        {
                            for (var x = 0; x < width; x++)
                            {
                                dst[0] = src[0]; // B
                                dst[1] = src[1]; // G
                                dst[2] = src[2]; // R
                                src += 4;
                                dst += 3;
                            }
                        }
                    }

                    var chunkByteCount = checked((uint)(rows * dstStride));
                    ThrowIfFailed(
                        frameEncode->WritePixels((uint)rows, (uint)dstStride, chunkByteCount, pDstBase),
                        "IWICBitmapFrameEncode.WritePixels");
                    y += rows;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunkBuffer);
        }
    }

    private static void WriteConvertedHighBitDepthToBgr24(
        IWICImagingFactory* factory,
        IWICBitmapFrameEncode* frameEncode,
        RawImageFrame frame,
        DXGI_FORMAT dxgiFormat,
        int bytesPerPixel,
        CancellationToken cancellationToken)
    {
        var srcWicFormat = dxgiFormat switch
        {
            DXGI_FORMAT.DXGI_FORMAT_R10G10B10A2_UNORM => GUID.GUID_WICPixelFormat32bppRGBA1010102,
            DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT => GUID.GUID_WICPixelFormat64bppRGBAHalf,
            DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_UNORM => GUID.GUID_WICPixelFormat64bppRGBA,
            DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_FLOAT => GUID.GUID_WICPixelFormat128bppRGBAFloat,
            _ => throw new NotSupportedException($"Unsupported high bit-depth DXGI format {dxgiFormat}."),
        };

        var width = frame.Width;
        var height = frame.Height;
        var srcPitch = frame.Pitch;
        var stripStride = checked(width * bytesPerPixel);
        var bgrStride = checked(width * 3);
        var maxChunkRows = Math.Min(height, ChunkRowCount);

        var opaqueStrip = ArrayPool<byte>.Shared.Rent(checked(stripStride * maxChunkRows));
        var bgrChunk = ArrayPool<byte>.Shared.Rent(checked(bgrStride * maxChunkRows));

        try
        {
            fixed (byte* pSrcBase = frame.Bytes)
            fixed (byte* pStripBase = opaqueStrip)
            fixed (byte* pBgrBase = bgrChunk)
            {
                var y = 0;
                while (y < height)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var rows = Math.Min(maxChunkRows, height - y);

                    CopyRowsWithOpaqueAlpha(
                        pSrcBase + checked((long)y * srcPitch),
                        srcPitch,
                        pStripBase,
                        stripStride,
                        width,
                        rows,
                        dxgiFormat);

                    var stripByteCount = checked((uint)(rows * stripStride));
                    using var stripBitmap = default(ComPtr<IWICBitmap>);
                    ThrowIfFailed(
                        factory->CreateBitmapFromMemory(
                            (uint)width,
                            (uint)rows,
                            &srcWicFormat,
                            (uint)stripStride,
                            stripByteCount,
                            pStripBase,
                            stripBitmap.GetAddressOf()),
                        "IWICImagingFactory.CreateBitmapFromMemory");

                    using var converter = default(ComPtr<IWICFormatConverter>);
                    ThrowIfFailed(
                        factory->CreateFormatConverter(converter.GetAddressOf()),
                        "IWICImagingFactory.CreateFormatConverter");

                    var dstFormat = GUID.GUID_WICPixelFormat24bppBGR;
                    ThrowIfFailed(
                        converter.Get()->Initialize(
                            (IWICBitmapSource*)stripBitmap.Get(),
                            &dstFormat,
                            WICBitmapDitherType.WICBitmapDitherTypeNone,
                            null,
                            0.0,
                            WICBitmapPaletteType.WICBitmapPaletteTypeMedianCut),
                        "IWICFormatConverter.Initialize");

                    var bgrByteCount = checked((uint)(rows * bgrStride));
                    ThrowIfFailed(
                        converter.Get()->CopyPixels(null, (uint)bgrStride, bgrByteCount, pBgrBase),
                        "IWICFormatConverter.CopyPixels");

                    ThrowIfFailed(
                        frameEncode->WritePixels((uint)rows, (uint)bgrStride, bgrByteCount, pBgrBase),
                        "IWICBitmapFrameEncode.WritePixels");

                    y += rows;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(opaqueStrip);
            ArrayPool<byte>.Shared.Return(bgrChunk);
        }
    }

    private static void CopyRowsWithOpaqueAlpha(
        byte* srcBase,
        int srcPitch,
        byte* dstBase,
        int dstStride,
        int width,
        int rows,
        DXGI_FORMAT dxgiFormat)
    {
        for (var row = 0; row < rows; row++)
        {
            var srcRow = srcBase + checked((long)row * srcPitch);
            var dstRow = dstBase + checked(row * dstStride);

            switch (dxgiFormat)
            {
                case DXGI_FORMAT.DXGI_FORMAT_R10G10B10A2_UNORM:
                {
                    var s = (uint*)srcRow;
                    var d = (uint*)dstRow;
                    for (var x = 0; x < width; x++)
                        d[x] = s[x] | 0xC0000000u;
                    break;
                }

                case DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_UNORM:
                {
                    Buffer.MemoryCopy(srcRow, dstRow, dstStride, dstStride);
                    var d = (ushort*)dstRow;
                    for (var x = 0; x < width; x++)
                        d[(x * 4) + 3] = 0xFFFF;
                    break;
                }

                case DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT:
                {
                    Buffer.MemoryCopy(srcRow, dstRow, dstStride, dstStride);
                    var d = (ushort*)dstRow;
                    for (var x = 0; x < width; x++)
                        d[(x * 4) + 3] = HalfOne;
                    break;
                }

                case DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_FLOAT:
                {
                    Buffer.MemoryCopy(srcRow, dstRow, dstStride, dstStride);
                    var d = (float*)dstRow;
                    for (var x = 0; x < width; x++)
                        d[(x * 4) + 3] = 1.0f;
                    break;
                }

                default:
                    throw new NotSupportedException($"Unsupported DXGI format {dxgiFormat}.");
            }
        }
    }

    private static void EncodeBitmapSourceToStream(
        IWICImagingFactory* factory,
        IStream* stream,
        IWICBitmapSource* source,
        int width,
        int height,
        CaptureImageFormat format,
        int jpegQuality,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var containerGuid = ImageEncoderService.GetEncoder(format).ContainerGuid;

        using var encoder = default(ComPtr<IWICBitmapEncoder>);
        ThrowIfFailed(factory->CreateEncoder(&containerGuid, null, encoder.GetAddressOf()), "IWICImagingFactory.CreateEncoder");
        ThrowIfFailed(
            encoder.Get()->Initialize(stream, WICBitmapEncoderCacheOption.WICBitmapEncoderNoCache),
            "IWICBitmapEncoder.Initialize");

        using var frameEncode = default(ComPtr<IWICBitmapFrameEncode>);
        using var propertyBag = default(ComPtr<IPropertyBag2>);
        ThrowIfFailed(
            encoder.Get()->CreateNewFrame(frameEncode.GetAddressOf(), propertyBag.GetAddressOf()),
            "IWICBitmapEncoder.CreateNewFrame");

        ConfigureEncoderProperties(propertyBag.Get(), format, jpegQuality);
        ThrowIfFailed(frameEncode.Get()->Initialize(propertyBag.Get()), "IWICBitmapFrameEncode.Initialize");
        ThrowIfFailed(frameEncode.Get()->SetSize((uint)width, (uint)height), "IWICBitmapFrameEncode.SetSize");

        var outPixelFormat = GUID.GUID_WICPixelFormat24bppBGR;
        ThrowIfFailed(frameEncode.Get()->SetPixelFormat(&outPixelFormat), "IWICBitmapFrameEncode.SetPixelFormat");
        if (outPixelFormat != GUID.GUID_WICPixelFormat24bppBGR)
            throw new NotSupportedException($"WIC encoder for {format} did not accept GUID_WICPixelFormat24bppBGR.");

        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfFailed(frameEncode.Get()->WriteSource(source, null), "IWICBitmapFrameEncode.WriteSource");

        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfFailed(frameEncode.Get()->Commit(), "IWICBitmapFrameEncode.Commit");

        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfFailed(encoder.Get()->Commit(), "IWICBitmapEncoder.Commit");
    }

    private static ComPtr<IWICBitmapSource> CreateDecodedBgr24Source(
        IWICImagingFactory* factory,
        string sourceImagePath,
        int? maxLongEdge,
        out int outputWidth,
        out int outputHeight,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var decoder = default(ComPtr<IWICBitmapDecoder>);
        fixed (char* pPath = sourceImagePath)
        {
            ThrowIfFailed(
                factory->CreateDecoderFromFilename(
                    pPath,
                    null,
                    GenericRead,
                    WICDecodeOptions.WICDecodeMetadataCacheOnDemand,
                    decoder.GetAddressOf()),
                "IWICImagingFactory.CreateDecoderFromFilename");
        }

        return CreateBgr24SourceFromDecoder(
            factory,
            decoder.Get(),
            maxLongEdge,
            out outputWidth,
            out outputHeight,
            cancellationToken);
    }

    private static ComPtr<IWICBitmapSource> CreateBgr24SourceFromDecoder(
        IWICImagingFactory* factory,
        IWICBitmapDecoder* decoder,
        int? maxLongEdge,
        out int outputWidth,
        out int outputHeight,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var frameDecode = default(ComPtr<IWICBitmapFrameDecode>);
        ThrowIfFailed(decoder->GetFrame(0, frameDecode.GetAddressOf()), "IWICBitmapDecoder.GetFrame");

        uint srcWidth = 0;
        uint srcHeight = 0;
        ThrowIfFailed(frameDecode.Get()->GetSize(&srcWidth, &srcHeight), "IWICBitmapFrameDecode.GetSize");

        Guid srcPixelFormat = default;
        ThrowIfFailed(frameDecode.Get()->GetPixelFormat(&srcPixelFormat), "IWICBitmapFrameDecode.GetPixelFormat");

        var rawBgrSource = default(ComPtr<IWICBitmapSource>);
        if (srcPixelFormat == GUID.GUID_WICPixelFormat24bppBGR)
        {
            ThrowIfFailed(frameDecode.As(ref rawBgrSource), "IWICBitmapFrameDecode.QueryInterface(IWICBitmapSource)");
        }
        else
        {
            using var converter = default(ComPtr<IWICFormatConverter>);
            ThrowIfFailed(
                factory->CreateFormatConverter(converter.GetAddressOf()),
                "IWICImagingFactory.CreateFormatConverter");

            var dstFormat = GUID.GUID_WICPixelFormat24bppBGR;
            ThrowIfFailed(
                converter.Get()->Initialize(
                    (IWICBitmapSource*)frameDecode.Get(),
                    &dstFormat,
                    WICBitmapDitherType.WICBitmapDitherTypeNone,
                    null,
                    0.0,
                    WICBitmapPaletteType.WICBitmapPaletteTypeMedianCut),
                "IWICFormatConverter.Initialize");
            ThrowIfFailed(converter.As(ref rawBgrSource), "IWICFormatConverter.QueryInterface(IWICBitmapSource)");
        }

        using var bgrSource = rawBgrSource;

        outputWidth = checked((int)srcWidth);
        outputHeight = checked((int)srcHeight);

        if (maxLongEdge is { } limit)
        {
            var (scaledW, scaledH) = ComputeScaledDimensions(outputWidth, outputHeight, limit);
            if (scaledW != outputWidth || scaledH != outputHeight)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var scaler = default(ComPtr<IWICBitmapScaler>);
                ThrowIfFailed(
                    factory->CreateBitmapScaler(scaler.GetAddressOf()),
                    "IWICImagingFactory.CreateBitmapScaler");
                ThrowIfFailed(
                    scaler.Get()->Initialize(
                        bgrSource.Get(),
                        (uint)scaledW,
                        (uint)scaledH,
                        WICBitmapInterpolationMode.WICBitmapInterpolationModeHighQualityCubic),
                    "IWICBitmapScaler.Initialize");

                outputWidth = scaledW;
                outputHeight = scaledH;

                Guid scaledFormat = default;
                ThrowIfFailed(scaler.Get()->GetPixelFormat(&scaledFormat), "IWICBitmapScaler.GetPixelFormat");
                if (scaledFormat == GUID.GUID_WICPixelFormat24bppBGR)
                {
                    var result = default(ComPtr<IWICBitmapSource>);
                    ThrowIfFailed(scaler.As(ref result), "IWICBitmapScaler.QueryInterface(IWICBitmapSource)");
                    return result;
                }

                using var postConverter = default(ComPtr<IWICFormatConverter>);
                ThrowIfFailed(
                    factory->CreateFormatConverter(postConverter.GetAddressOf()),
                    "IWICImagingFactory.CreateFormatConverter");
                var dstFormat = GUID.GUID_WICPixelFormat24bppBGR;
                ThrowIfFailed(
                    postConverter.Get()->Initialize(
                        (IWICBitmapSource*)scaler.Get(),
                        &dstFormat,
                        WICBitmapDitherType.WICBitmapDitherTypeNone,
                        null,
                        0.0,
                        WICBitmapPaletteType.WICBitmapPaletteTypeMedianCut),
                    "IWICFormatConverter.Initialize");
                var convertedResult = default(ComPtr<IWICBitmapSource>);
                ThrowIfFailed(postConverter.As(ref convertedResult), "IWICFormatConverter.QueryInterface(IWICBitmapSource)");
                return convertedResult;
            }
        }

        var unscaledResult = default(ComPtr<IWICBitmapSource>);
        ThrowIfFailed(bgrSource.CopyTo(unscaledResult.GetAddressOf()), "IWICBitmapSource.CopyTo");
        return unscaledResult;
    }

    private static void WriteFrameMetadata(
        IWICBitmapFrameEncode* frameEncode,
        CaptureImageFormat format,
        CaptureMetadataPayload metadata)
    {
        if (format == CaptureImageFormat.Bmp)
            return;

        using var queryWriter = default(ComPtr<IWICMetadataQueryWriter>);
        ThrowIfFailed(
            frameEncode->GetMetadataQueryWriter(queryWriter.GetAddressOf()),
            "IWICBitmapFrameEncode.GetMetadataQueryWriter");

        if (format == CaptureImageFormat.Png)
        {
            var entries = metadata.ToPngTextEntries();
            var index = 0;
            foreach (var (key, value) in entries)
            {
                if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(value))
                    continue;

                SetMetadataAnsiString(queryWriter.Get(), $"/[{index}]iTXt/Keyword", key, asciiOnly: true);
                SetMetadataWideString(queryWriter.Get(), $"/[{index}]iTXt/TextEntry", value);
                index++;
            }

            return;
        }

        if (format == CaptureImageFormat.Jpeg)
        {
            var comment = metadata.ToJpegComment();
            if (!string.IsNullOrWhiteSpace(comment))
                SetMetadataAnsiString(queryWriter.Get(), "/com/TextEntry", comment, asciiOnly: false);
        }
    }

    private static void SetMetadataAnsiString(
        IWICMetadataQueryWriter* queryWriter,
        string queryPath,
        string value,
        bool asciiOnly)
    {
        var encoding = asciiOnly ? Encoding.ASCII : Encoding.UTF8;
        var byteCount = encoding.GetByteCount(value);
        var buffer = new byte[byteCount + 1];
        encoding.GetBytes(value, 0, value.Length, buffer, 0);
        buffer[byteCount] = 0;

        fixed (char* pPath = queryPath)
        fixed (byte* pBytes = buffer)
        {
            PROPVARIANT pv = default;
            pv.vt = (ushort)VARENUM.VT_LPSTR;
            pv.pszVal = (sbyte*)pBytes;
            ThrowIfFailed(
                queryWriter->SetMetadataByName(pPath, &pv),
                $"IWICMetadataQueryWriter.SetMetadataByName({queryPath})");
        }
    }

    private static void SetMetadataWideString(
        IWICMetadataQueryWriter* queryWriter,
        string queryPath,
        string value)
    {
        fixed (char* pPath = queryPath)
        fixed (char* pValue = value)
        {
            PROPVARIANT pv = default;
            pv.vt = (ushort)VARENUM.VT_LPWSTR;
            pv.pwszVal = pValue;
            ThrowIfFailed(
                queryWriter->SetMetadataByName(pPath, &pv),
                $"IWICMetadataQueryWriter.SetMetadataByName({queryPath})");
        }
    }

    private static bool TryReadMetadataString(
        IWICMetadataQueryReader* queryReader,
        string queryPath,
        out string? value)
    {
        value = null;
        PROPVARIANT pv = default;
        fixed (char* pPath = queryPath)
        {
            if (queryReader->GetMetadataByName(pPath, &pv).FAILED)
                return false;
        }

        try
        {
            if (pv.vt == (ushort)VARENUM.VT_LPWSTR && pv.pwszVal is not null)
            {
                value = Marshal.PtrToStringUni((nint)pv.pwszVal);
                return true;
            }

            if (pv.vt == (ushort)VARENUM.VT_LPSTR && pv.pszVal is not null)
            {
                value = Marshal.PtrToStringUTF8((nint)pv.pszVal);
                return true;
            }

            return false;
        }
        finally
        {
            _ = PropVariantClear(&pv);
        }
    }

    private static void CopyFrameToOpaqueBgr24Buffer(
        IWICImagingFactory* factory,
        RawImageFrame frame,
        int bytesPerPixel,
        byte[] dstBgrBuffer,
        int dstStride,
        CancellationToken cancellationToken)
    {
        var dxgiFormat = (DXGI_FORMAT)frame.DxgiFormat;
        switch (dxgiFormat)
        {
            case DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM:
            case DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM_SRGB:
            case DXGI_FORMAT.DXGI_FORMAT_B8G8R8X8_UNORM:
            case DXGI_FORMAT.DXGI_FORMAT_B8G8R8X8_UNORM_SRGB:
                Pack8BitToBgr24Buffer(frame, dstBgrBuffer, dstStride, swapRedBlue: false, cancellationToken);
                return;

            case DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM:
            case DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM_SRGB:
                Pack8BitToBgr24Buffer(frame, dstBgrBuffer, dstStride, swapRedBlue: true, cancellationToken);
                return;

            case DXGI_FORMAT.DXGI_FORMAT_R10G10B10A2_UNORM:
            case DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT:
            case DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_UNORM:
            case DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_FLOAT:
                ConvertHighBitDepthToBgr24Buffer(factory, frame, dxgiFormat, bytesPerPixel, dstBgrBuffer, dstStride, cancellationToken);
                return;

            default:
                throw new NotSupportedException($"DXGI format {dxgiFormat} ({frame.DxgiFormat}) is not supported by WicImageWriter.");
        }
    }

    private static void Pack8BitToBgr24Buffer(
        RawImageFrame frame,
        byte[] dstBgrBuffer,
        int dstStride,
        bool swapRedBlue,
        CancellationToken cancellationToken)
    {
        var width = frame.Width;
        var height = frame.Height;
        var srcPitch = frame.Pitch;

        fixed (byte* pSrcBase = frame.Bytes)
        fixed (byte* pDstBase = dstBgrBuffer)
        {
            for (var y = 0; y < height; y++)
            {
                if ((y & 63) == 0)
                    cancellationToken.ThrowIfCancellationRequested();

                var src = pSrcBase + checked((long)y * srcPitch);
                var dst = pDstBase + checked((long)y * dstStride);
                if (swapRedBlue)
                {
                    for (var x = 0; x < width; x++)
                    {
                        dst[0] = src[2];
                        dst[1] = src[1];
                        dst[2] = src[0];
                        src += 4;
                        dst += 3;
                    }
                }
                else
                {
                    for (var x = 0; x < width; x++)
                    {
                        dst[0] = src[0];
                        dst[1] = src[1];
                        dst[2] = src[2];
                        src += 4;
                        dst += 3;
                    }
                }
            }
        }
    }

    private static void ConvertHighBitDepthToBgr24Buffer(
        IWICImagingFactory* factory,
        RawImageFrame frame,
        DXGI_FORMAT dxgiFormat,
        int bytesPerPixel,
        byte[] dstBgrBuffer,
        int dstStride,
        CancellationToken cancellationToken)
    {
        var srcWicFormat = dxgiFormat switch
        {
            DXGI_FORMAT.DXGI_FORMAT_R10G10B10A2_UNORM => GUID.GUID_WICPixelFormat32bppRGBA1010102,
            DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT => GUID.GUID_WICPixelFormat64bppRGBAHalf,
            DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_UNORM => GUID.GUID_WICPixelFormat64bppRGBA,
            DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_FLOAT => GUID.GUID_WICPixelFormat128bppRGBAFloat,
            _ => throw new NotSupportedException($"Unsupported high bit-depth DXGI format {dxgiFormat}."),
        };

        var width = frame.Width;
        var height = frame.Height;
        var srcPitch = frame.Pitch;
        var stripStride = checked(width * bytesPerPixel);
        var maxChunkRows = Math.Min(height, ChunkRowCount);
        var opaqueStrip = ArrayPool<byte>.Shared.Rent(checked(stripStride * maxChunkRows));

        try
        {
            fixed (byte* pSrcBase = frame.Bytes)
            fixed (byte* pStripBase = opaqueStrip)
            fixed (byte* pDstBase = dstBgrBuffer)
            {
                var y = 0;
                while (y < height)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var rows = Math.Min(maxChunkRows, height - y);
                    CopyRowsWithOpaqueAlpha(
                        pSrcBase + checked((long)y * srcPitch),
                        srcPitch,
                        pStripBase,
                        stripStride,
                        width,
                        rows,
                        dxgiFormat);

                    using var stripBitmap = default(ComPtr<IWICBitmap>);
                    ThrowIfFailed(
                        factory->CreateBitmapFromMemory(
                            (uint)width,
                            (uint)rows,
                            &srcWicFormat,
                            (uint)stripStride,
                            checked((uint)(rows * stripStride)),
                            pStripBase,
                            stripBitmap.GetAddressOf()),
                        "IWICImagingFactory.CreateBitmapFromMemory");

                    using var converter = default(ComPtr<IWICFormatConverter>);
                    ThrowIfFailed(
                        factory->CreateFormatConverter(converter.GetAddressOf()),
                        "IWICImagingFactory.CreateFormatConverter");

                    var dstFormat = GUID.GUID_WICPixelFormat24bppBGR;
                    ThrowIfFailed(
                        converter.Get()->Initialize(
                            (IWICBitmapSource*)stripBitmap.Get(),
                            &dstFormat,
                            WICBitmapDitherType.WICBitmapDitherTypeNone,
                            null,
                            0.0,
                            WICBitmapPaletteType.WICBitmapPaletteTypeMedianCut),
                        "IWICFormatConverter.Initialize");

                    ThrowIfFailed(
                        converter.Get()->CopyPixels(
                            null,
                            (uint)dstStride,
                            checked((uint)(rows * dstStride)),
                            pDstBase + checked((long)y * dstStride)),
                        "IWICFormatConverter.CopyPixels");

                    y += rows;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(opaqueStrip);
        }
    }

    private static ComPtr<IWICBitmapSource> CreateScaledBgr24Source(
        IWICImagingFactory* factory,
        IWICBitmapSource* source,
        int srcWidth,
        int srcHeight,
        int dstWidth,
        int dstHeight,
        CancellationToken cancellationToken)
    {
        if (srcWidth == dstWidth && srcHeight == dstHeight)
        {
            var copy = default(ComPtr<IWICBitmapSource>);
            ((IUnknown*)source)->AddRef();
            copy.Attach(source);
            return copy;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var scaler = default(ComPtr<IWICBitmapScaler>);
        ThrowIfFailed(
            factory->CreateBitmapScaler(scaler.GetAddressOf()),
            "IWICImagingFactory.CreateBitmapScaler");
        ThrowIfFailed(
            scaler.Get()->Initialize(
                source,
                (uint)dstWidth,
                (uint)dstHeight,
                WICBitmapInterpolationMode.WICBitmapInterpolationModeHighQualityCubic),
            "IWICBitmapScaler.Initialize");

        Guid scaledFormat = default;
        ThrowIfFailed(scaler.Get()->GetPixelFormat(&scaledFormat), "IWICBitmapScaler.GetPixelFormat");
        if (scaledFormat == GUID.GUID_WICPixelFormat24bppBGR)
        {
            var result = default(ComPtr<IWICBitmapSource>);
            ThrowIfFailed(scaler.As(ref result), "IWICBitmapScaler.QueryInterface(IWICBitmapSource)");
            return result;
        }

        using var postConverter = default(ComPtr<IWICFormatConverter>);
        ThrowIfFailed(
            factory->CreateFormatConverter(postConverter.GetAddressOf()),
            "IWICImagingFactory.CreateFormatConverter");
        var dstFormat = GUID.GUID_WICPixelFormat24bppBGR;
        ThrowIfFailed(
            postConverter.Get()->Initialize(
                (IWICBitmapSource*)scaler.Get(),
                &dstFormat,
                WICBitmapDitherType.WICBitmapDitherTypeNone,
                null,
                0.0,
                WICBitmapPaletteType.WICBitmapPaletteTypeMedianCut),
            "IWICFormatConverter.Initialize");

        var convertedResult = default(ComPtr<IWICBitmapSource>);
        ThrowIfFailed(postConverter.As(ref convertedResult), "IWICFormatConverter.QueryInterface(IWICBitmapSource)");
        return convertedResult;
    }

    private static byte[] CopyBgr24SourceToOpaqueRgba32(
        IWICBitmapSource* source,
        int width,
        int height,
        CancellationToken cancellationToken)
    {
        var bgrStride = checked(width * 3);
        var bgrByteCount = checked(bgrStride * height);
        var bgrBuffer = ArrayPool<byte>.Shared.Rent(bgrByteCount);
        try
        {
            fixed (byte* pBgrBase = bgrBuffer)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ThrowIfFailed(
                    source->CopyPixels(null, (uint)bgrStride, (uint)bgrByteCount, pBgrBase),
                    "IWICBitmapSource.CopyPixels");

                var rgba = new byte[checked(width * height * 4)];
                fixed (byte* pRgbaBase = rgba)
                {
                    var pixelCount = checked(width * height);
                    var src = pBgrBase;
                    var dst = pRgbaBase;
                    for (var i = 0; i < pixelCount; i++)
                    {
                        dst[0] = src[2]; // R
                        dst[1] = src[1]; // G
                        dst[2] = src[0]; // B
                        dst[3] = 255;    // A (opaque)
                        src += 3;
                        dst += 4;
                    }
                }

                return rgba;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(bgrBuffer);
        }
    }

    private static void ConfigureEncoderProperties(
        IPropertyBag2* propertyBag,
        CaptureImageFormat format,
        int jpegQuality)
    {
        if (propertyBag is null)
            return;

        if (format == CaptureImageFormat.Jpeg)
        {
            var normalizedQuality = Math.Clamp(jpegQuality, 1, 100) / 100f;
            WriteProperty(propertyBag, "ImageQuality", normalizedQuality);
            WriteProperty(
                propertyBag,
                "JpegYCrCbSubsampling",
                (byte)WICJpegYCrCbSubsamplingOption.WICJpegYCrCbSubsampling444);
        }
    }

    private static void WriteProperty(IPropertyBag2* propertyBag, string name, object value)
    {
        VARIANT variant = default;
        Marshal.GetNativeVariantForObject(value, (nint)(&variant));
        try
        {
            fixed (char* pName = name)
            {
                var option = new PROPBAG2 { pstrName = pName };
                ThrowIfFailed(propertyBag->Write(1, &option, &variant), $"IPropertyBag2.Write({name})");
            }
        }
        finally
        {
            _ = VariantClear(&variant);
        }
    }

    private static void WriteAtomically(
        string outputPath,
        Action<string> writeTempFile,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var tempPath = outputPath + ".tmp";
        try
        {
            writeTempFile(tempPath);
            cancellationToken.ThrowIfCancellationRequested();

            if (File.Exists(outputPath))
            {
                try
                {
                    File.Replace(tempPath, outputPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                }
                catch (IOException)
                {
                    File.Move(tempPath, outputPath, overwrite: true);
                }
            }
            else
            {
                File.Move(tempPath, outputPath, overwrite: true);
            }
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }

    private static ComPtr<IWICImagingFactory> CreateFactory()
    {
        var factory = default(ComPtr<IWICImagingFactory>);
        var clsid2 = CLSID.CLSID_WICImagingFactory2;
        var iid2 = IID.IID_IWICImagingFactory2;

        using var factory2 = default(ComPtr<IWICImagingFactory2>);
        if (CoCreateInstance(
                &clsid2,
                null,
                (uint)CLSCTX.CLSCTX_INPROC_SERVER,
                &iid2,
                (void**)factory2.GetAddressOf()).SUCCEEDED)
        {
            ThrowIfFailed(factory2.As(ref factory), "IWICImagingFactory2.QueryInterface(IWICImagingFactory)");
            return factory;
        }

        var clsid = CLSID.CLSID_WICImagingFactory;
        var iid = IID.IID_IWICImagingFactory;
        ThrowIfFailed(
            CoCreateInstance(
                &clsid,
                null,
                (uint)CLSCTX.CLSCTX_INPROC_SERVER,
                &iid,
                (void**)factory.GetAddressOf()),
            "CoCreateInstance(CLSID_WICImagingFactory)");
        return factory;
    }

    private static ComPtr<IStream> CreateWriteFileStream(string filePath)
    {
        const uint mode = STGM.STGM_CREATE | STGM.STGM_WRITE | STGM.STGM_SHARE_EXCLUSIVE;
        var stream = default(ComPtr<IStream>);
        fixed (char* pPath = filePath)
        {
            ThrowIfFailed(
                SHCreateStreamOnFileEx(
                    pPath,
                    mode,
                    (uint)FileAttributes.Normal,
                    true,
                    null,
                    stream.GetAddressOf()),
                "SHCreateStreamOnFileEx");
        }

        return stream;
    }

    private static ComPtr<IStream> CreateMemoryStream()
    {
        var stream = default(ComPtr<IStream>);
        stream.Attach(SHCreateMemStream(null, 0));
        if (stream.Get() is null)
            throw new OutOfMemoryException("SHCreateMemStream failed to allocate an in-memory stream.");
        return stream;
    }

    private static byte[] ReadAllStreamBytes(IStream* stream)
    {
        STATSTG stat = default;
        ThrowIfFailed(stream->Stat(&stat, (uint)STATFLAG.STATFLAG_NONAME), "IStream.Stat");

        var length = checked((int)stat.cbSize.QuadPart);
        var buffer = new byte[length];
        if (length == 0)
            return buffer;

        var start = new LARGE_INTEGER { QuadPart = 0 };
        ThrowIfFailed(stream->Seek(start, (uint)STREAM_SEEK.STREAM_SEEK_SET, null), "IStream.Seek");

        var offset = 0;
        fixed (byte* pBuffer = buffer)
        {
            while (offset < length)
            {
                uint read = 0;
                ThrowIfFailed(stream->Read(pBuffer + offset, (uint)(length - offset), &read), "IStream.Read");
                if (read == 0)
                    break;
                offset += (int)read;
            }
        }

        if (offset != length)
            Array.Resize(ref buffer, offset);

        return buffer;
    }

    private static void ThrowIfFailed(HRESULT hr, string operation)
    {
        if (hr.FAILED)
        {
            var inner = Marshal.GetExceptionForHR(hr);
            throw new IOException($"WIC operation '{operation}' failed with HRESULT 0x{(uint)hr.Value:X8}.", inner);
        }
    }

    private readonly struct ComScope : IDisposable
    {
        private readonly bool shouldUninitialize;

        private ComScope(bool shouldUninitialize)
        {
            this.shouldUninitialize = shouldUninitialize;
        }

        public static ComScope Enter()
        {
            var hr = CoInitializeEx(null, (uint)COINIT.COINIT_MULTITHREADED);
            if (hr == S.S_OK || hr == S.S_FALSE)
                return new ComScope(true);
            if (hr == RPC.RPC_E_CHANGED_MODE)
                return new ComScope(false);

            ThrowIfFailed(hr, "CoInitializeEx");
            return new ComScope(false);
        }

        public void Dispose()
        {
            if (this.shouldUninitialize)
                CoUninitialize();
        }
    }
}
