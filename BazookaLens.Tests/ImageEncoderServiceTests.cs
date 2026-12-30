using System;

using BazookaLens.Capture;

namespace BazookaLens.Tests;

public sealed class ImageEncoderServiceTests
{
    [Theory]
    [InlineData(CaptureImageFormat.Png, ".png", "PNG", "1b7cfaf4-713f-473c-bbcd-6137425faeaf")]
    [InlineData(CaptureImageFormat.Bmp, ".bmp", "BMP", "0af1d87e-fcfe-4188-bdeb-a7906471cbe3")]
    [InlineData(CaptureImageFormat.Jpeg, ".jpg", "JPEG", "19e4a5aa-5662-4fc5-a0c0-1758028e1057")]
    internal void GetsEncoderForSupportedFormat(
        CaptureImageFormat format,
        string extension,
        string displayName,
        string containerGuid)
    {
        var encoder = ImageEncoderService.GetEncoder(format);

        Assert.Equal(format, encoder.Format);
        Assert.Equal(extension, encoder.FileExtension);
        Assert.Equal(displayName, encoder.DisplayName);
        Assert.Equal(Guid.Parse(containerGuid), encoder.ContainerGuid);
    }

    [Fact]
    public void UnknownFormatFallsBackToPng()
    {
        var encoder = ImageEncoderService.GetEncoder((CaptureImageFormat)999);

        Assert.Equal(CaptureImageFormat.Png, encoder.Format);
        Assert.Equal(".png", encoder.FileExtension);
        Assert.Equal("PNG", encoder.DisplayName);
    }

    [Theory]
    [InlineData(CaptureImageFormat.Png, ".png")]
    [InlineData(CaptureImageFormat.Bmp, ".bmp")]
    [InlineData(CaptureImageFormat.Jpeg, ".jpg")]
    internal void GetCurrentEncoderUsesFormatProvider(CaptureImageFormat format, string expectedExtension)
    {
        var service = new ImageEncoderService(() => format);

        var encoder = service.GetCurrentEncoder();

        Assert.Equal(format, encoder.Format);
        Assert.Equal(expectedExtension, encoder.FileExtension);
    }
}
