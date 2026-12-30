using System.Numerics;

using BazookaLens.Capture;
using Dalamud.Interface.Textures;

namespace BazookaLens.Tests;

public sealed class ViewportCaptureServiceTests
{
    [Fact]
    public void CreateDirectReadbackArgsUsesExplicitFullUvAndAvoidsDefaultStruct()
    {
        var args = ViewportCaptureService.CreateDirectReadbackArgs();

        Assert.Equal(Vector2.Zero, args.Uv0);
        Assert.Equal(Vector2.One, args.Uv1);
        Assert.Equal(0, args.NewWidth);
        Assert.Equal(0, args.NewHeight);
        Assert.False(args.MakeOpaque);
        Assert.Equal(0, args.DxgiFormat);

        // Guard against Dalamud's IsCompleteSourceCopy trap where default(TextureModificationArgs)
        // leaves Uv1 == Vector2.Zero and triggers alpha-blended SimpleDrawer.Draw over black.
        var defaultArgs = default(TextureModificationArgs);
        Assert.Equal(Vector2.Zero, defaultArgs.Uv1);
        Assert.NotEqual(defaultArgs, args);
    }
}
