using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

using BazookaLens.Interop;

namespace BazookaLens.Capture;

internal static class ClipboardService
{
    private const int DropFilesHeaderSize = 20;
    private const int BitmapInfoHeaderSize = 40;
    private const int OpenClipboardMaxAttempts = 10;
    private const int OpenClipboardRetryDelayMs = 15;

    public static byte[] BuildDropFilesPayload(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (filePath.IndexOf('\0') >= 0)
            throw new ArgumentException("File path must not contain null characters.", nameof(filePath));

        var fullPath = Path.GetFullPath(filePath);
        var pathBytes = Encoding.Unicode.GetBytes(fullPath);

        // DROPFILES header (20 bytes) + UTF-16LE path + double UTF-16 null terminator (4 bytes).
        var payload = new byte[checked(DropFilesHeaderSize + pathBytes.Length + 4)];
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), DropFilesHeaderSize); // pFiles
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4, 4), 0); // pt.x
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(8, 4), 0); // pt.y
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(12, 4), 0); // fNC = FALSE
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(16, 4), 1); // fWide = TRUE
        pathBytes.CopyTo(payload.AsSpan(DropFilesHeaderSize));

        return payload;
    }

    internal static byte[] BuildDib24Payload(int width, int height, int sourceStride, ReadOnlySpan<byte> topDownBgr24)
    {
        if (width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive.");
        if (height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive.");

        var rowBytes = checked(width * 3);
        if (sourceStride < rowBytes)
            throw new ArgumentOutOfRangeException(nameof(sourceStride), sourceStride, $"Source stride must be at least {rowBytes}.");

        var requiredSourceBytes = checked((long)(height - 1) * sourceStride + rowBytes);
        if (topDownBgr24.Length < requiredSourceBytes)
            throw new ArgumentException($"Pixel buffer length {topDownBgr24.Length} is smaller than required {requiredSourceBytes} bytes.", nameof(topDownBgr24));

        var dibStride = checked((rowBytes + 3) & ~3);
        var imageByteCount = checked(dibStride * height);
        var payload = new byte[checked(BitmapInfoHeaderSize + imageByteCount)];

        // BITMAPINFOHEADER (40 bytes), positive biHeight => standard bottom-up 24bpp BGR DIB.
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), BitmapInfoHeaderSize); // biSize
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4, 4), width); // biWidth
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(8, 4), height); // biHeight (bottom-up)
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(12, 2), 1); // biPlanes
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(14, 2), 24); // biBitCount
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(16, 4), 0); // biCompression = BI_RGB
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20, 4), (uint)imageByteCount); // biSizeImage

        for (var y = 0; y < height; y++)
        {
            var srcRow = topDownBgr24.Slice(checked((height - 1 - y) * sourceStride), rowBytes);
            var dstRow = payload.AsSpan(checked(BitmapInfoHeaderSize + (y * dibStride)), rowBytes);
            srcRow.CopyTo(dstRow);
        }

        return payload;
    }

    public static bool TryCopyFileToClipboard(string filePath, out string? error)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            error = "File path is empty.";
            return false;
        }

        if (!File.Exists(filePath))
        {
            error = $"File not found: {filePath}";
            return false;
        }

        byte[] payload;
        try
        {
            payload = BuildDropFilesPayload(filePath);
        }
        catch (Exception ex)
        {
            error = $"Could not prepare clipboard file payload: {ex.Message}";
            return false;
        }

        return TrySetClipboardDataOnStaThread([(NativeMethods.CfHDrop, payload)], out error);
    }

    public static bool TryCopyImageFileToClipboard(string imagePath, out string? error)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            error = "Image path is empty.";
            return false;
        }

        if (!File.Exists(imagePath))
        {
            error = $"Image file not found: {imagePath}";
            return false;
        }

        byte[] dibPayload;
        byte[] pngPayload;
        try
        {
            var (width, height, stride, bgr24) = WicImageWriter.DecodeToBgr24(imagePath);
            dibPayload = BuildDib24Payload(width, height, stride, bgr24);
            pngPayload = WicImageWriter.EncodeBgr24ToPngBytes(width, height, stride, bgr24);
        }
        catch (Exception ex)
        {
            error = $"Could not decode image for clipboard: {ex.Message}";
            return false;
        }

        var formats = new List<(uint Format, byte[] Payload)>(2);
        var pngFormat = NativeMethods.RegisterClipboardFormat("PNG");
        if (pngFormat != 0)
            formats.Add((pngFormat, pngPayload));
        formats.Add((NativeMethods.CfDib, dibPayload));

        return TrySetClipboardDataOnStaThread(formats, out error);
    }

    private static bool TrySetClipboardDataOnStaThread(
        IReadOnlyList<(uint Format, byte[] Payload)> items,
        out string? error)
    {
        var succeeded = false;
        string? staError = null;

        var thread = new Thread(() =>
        {
            succeeded = TrySetClipboardDataCore(items, out staError);
        })
        {
            IsBackground = true,
            Name = "BazookaLens.Clipboard",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        error = staError;
        return succeeded;
    }

    private static bool TrySetClipboardDataCore(
        IReadOnlyList<(uint Format, byte[] Payload)> items,
        out string? error)
    {
        var opened = false;
        var lastWin32Error = 0;

        for (var attempt = 0; attempt < OpenClipboardMaxAttempts; attempt++)
        {
            if (NativeMethods.OpenClipboard(0))
            {
                opened = true;
                break;
            }

            lastWin32Error = Marshal.GetLastWin32Error();
            Thread.Sleep(OpenClipboardRetryDelayMs);
        }

        if (!opened)
        {
            error = $"Could not open clipboard (Win32 error {lastWin32Error}).";
            return false;
        }

        try
        {
            if (!NativeMethods.EmptyClipboard())
            {
                error = $"Could not clear clipboard (Win32 error {Marshal.GetLastWin32Error()}).";
                return false;
            }

            foreach (var (format, payload) in items)
            {
                var hGlobal = NativeMethods.GlobalAlloc(NativeMethods.GmemMoveable, (nuint)payload.Length);
                if (hGlobal == 0)
                {
                    error = $"Could not allocate clipboard memory ({payload.Length} bytes, Win32 error {Marshal.GetLastWin32Error()}).";
                    return false;
                }

                var lockedPtr = NativeMethods.GlobalLock(hGlobal);
                if (lockedPtr == 0)
                {
                    var lockErr = Marshal.GetLastWin32Error();
                    _ = NativeMethods.GlobalFree(hGlobal);
                    error = $"Could not lock clipboard memory (Win32 error {lockErr}).";
                    return false;
                }

                try
                {
                    Marshal.Copy(payload, 0, lockedPtr, payload.Length);
                }
                finally
                {
                    _ = NativeMethods.GlobalUnlock(hGlobal);
                }

                if (NativeMethods.SetClipboardData(format, hGlobal) == 0)
                {
                    var setErr = Marshal.GetLastWin32Error();
                    _ = NativeMethods.GlobalFree(hGlobal);
                    error = $"SetClipboardData failed for format {format} (Win32 error {setErr}).";
                    return false;
                }

                // Clipboard now owns hGlobal; do not free it.
            }

            error = null;
            return true;
        }
        finally
        {
            _ = NativeMethods.CloseClipboard();
        }
    }
}
