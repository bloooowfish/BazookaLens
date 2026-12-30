namespace BazookaLens.Capture;

internal sealed record RawImageFrame(int Width, int Height, int Pitch, int DxgiFormat, byte[] Bytes);
