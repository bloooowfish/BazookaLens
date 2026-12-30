using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

using BazookaLens.Capture;

namespace BazookaLens.Tests;

public sealed class ClipboardServiceTests : IDisposable
{
    private readonly string tempDir;

    public ClipboardServiceTests()
    {
        this.tempDir = Path.Combine(Path.GetTempPath(), $"bazooka-lens-clip-{Guid.NewGuid():N}");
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
    [InlineData(@"C:\Captures\bazooka-lens-0001.png")]
    [InlineData(@"C:\스크린샷\테스트\shot_share.jpg")]
    public void BuildDropFilesPayload_WritesValidDropFilesHeaderAndDoubleNullTerminatedUtf16Path(string filePath)
    {
        var payload = ClipboardService.BuildDropFilesPayload(filePath);
        var fullPath = Path.GetFullPath(filePath);
        var expectedPathBytes = Encoding.Unicode.GetBytes(fullPath);

        Assert.Equal(20 + expectedPathBytes.Length + 4, payload.Length);

        // DROPFILES header fields
        Assert.Equal(20u, BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(0, 4))); // pFiles
        Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(4, 4)));    // pt.x
        Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(8, 4)));    // pt.y
        Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(12, 4)));   // fNC = FALSE
        Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(16, 4)));   // fWide = TRUE

        // UTF-16LE file path
        var actualPathBytes = payload.AsSpan(20, expectedPathBytes.Length).ToArray();
        Assert.Equal(expectedPathBytes, actualPathBytes);

        // Double UTF-16 null terminator
        Assert.Equal(0, payload[^4]);
        Assert.Equal(0, payload[^3]);
        Assert.Equal(0, payload[^2]);
        Assert.Equal(0, payload[^1]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void BuildDropFilesPayload_ThrowsOnEmptyPath(string filePath)
    {
        Assert.ThrowsAny<ArgumentException>(() => ClipboardService.BuildDropFilesPayload(filePath));
    }

    [Fact]
    public void BuildDropFilesPayload_ThrowsOnNullCharInPath()
    {
        Assert.Throws<ArgumentException>(() => ClipboardService.BuildDropFilesPayload("C:\\test\0shot.png"));
    }

    [Fact]
    public void BuildDib24Payload_WritesBottomUp4ByteAlignedDibHeaderAndPixels()
    {
        // Width 3 => rowBytes = 9, dibStride = 12 (3 bytes zero padding per row), height 2 => imageSize = 24
        const int width = 3;
        const int height = 2;
        const int sourceStride = 9;
        var topDown = new byte[]
        {
            // Top row (y = 0)
            1, 2, 3, 4, 5, 6, 7, 8, 9,
            // Bottom row (y = 1)
            101, 102, 103, 104, 105, 106, 107, 108, 109,
        };

        var dib = ClipboardService.BuildDib24Payload(width, height, sourceStride, topDown);

        Assert.Equal(40 + 24, dib.Length);
        Assert.Equal(40u, BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(0, 4)));  // biSize
        Assert.Equal(width, BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(4, 4))); // biWidth
        Assert.Equal(height, BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(8, 4))); // biHeight (positive = bottom-up)
        Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(12, 2)));  // biPlanes
        Assert.Equal((ushort)24, BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(14, 2))); // biBitCount
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(16, 4))); // biCompression = BI_RGB
        Assert.Equal(24u, BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(20, 4))); // biSizeImage

        // DIB row 0 must contain source bottom row + 3 zero padding bytes
        Assert.Equal(new byte[] { 101, 102, 103, 104, 105, 106, 107, 108, 109, 0, 0, 0 }, dib.AsSpan(40, 12).ToArray());
        // DIB row 1 must contain source top row + 3 zero padding bytes
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 0, 0, 0 }, dib.AsSpan(52, 12).ToArray());
    }

    [Fact]
    public void TryCopyFileToClipboard_MissingOrEmptyPath_ReturnsFalseWithError()
    {
        Assert.False(ClipboardService.TryCopyFileToClipboard(string.Empty, out var emptyError));
        Assert.False(string.IsNullOrWhiteSpace(emptyError));

        var missingPath = Path.Combine(this.tempDir, "does-not-exist.png");
        Assert.False(ClipboardService.TryCopyFileToClipboard(missingPath, out var missingError));
        Assert.Contains("not found", missingError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryCopyImageFileToClipboard_MissingOrCorruptFile_ReturnsFalseWithError()
    {
        Assert.False(ClipboardService.TryCopyImageFileToClipboard(string.Empty, out var emptyError));
        Assert.False(string.IsNullOrWhiteSpace(emptyError));

        var missingPath = Path.Combine(this.tempDir, "missing-share.jpg");
        Assert.False(ClipboardService.TryCopyImageFileToClipboard(missingPath, out var missingError));
        Assert.Contains("not found", missingError, StringComparison.OrdinalIgnoreCase);

        var corruptPath = Path.Combine(this.tempDir, "corrupt.jpg");
        File.WriteAllBytes(corruptPath, new byte[] { 0x01, 0x02, 0x03, 0x04 });
        Assert.False(ClipboardService.TryCopyImageFileToClipboard(corruptPath, out var corruptError));
        Assert.False(string.IsNullOrWhiteSpace(corruptError));
    }
}
