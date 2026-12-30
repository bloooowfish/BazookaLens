using System;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;

namespace BazookaLens.Capture;

internal sealed record PreparedCaptureSave(string OutputPath, ImageEncoderInfo Encoder);

internal sealed class ViewportCaptureService
{
    public const string ReShadeFinishEffectsSource = "ReShadeFinishEffects";

    private sealed record PreparedViewportCapture(
        ImGuiViewportTextureArgs Args,
        int ViewportWidth,
        int ViewportHeight,
        CaptureRegion Region);

    private readonly ImageEncoderService encoderService;
    private readonly CapturePathService pathService;

    public ViewportCaptureService(ImageEncoderService encoderService, CapturePathService pathService)
    {
        this.encoderService = encoderService;
        this.pathService = pathService;
    }

    public PreparedCaptureSave PrepareSave(CaptureOptions options)
    {
        var encoder = this.encoderService.GetCurrentEncoder();
        if (options.Region is { } region)
        {
            var context = new CapturePathContext(
                region,
                region.Width,
                region.Height,
                options.Scale,
                options.ZoneName,
                options.PresetName);
            return new(this.pathService.CreateOutputPath(context, encoder.FileExtension), encoder);
        }

        return new(this.pathService.CreateOutputPath(options.Region, encoder.FileExtension), encoder);
    }

    public PreparedCaptureSave PrepareSave(
        CaptureOptions options,
        int outputWidth,
        int outputHeight,
        CaptureImageFormat? formatOverride = null)
    {
        var encoder = formatOverride is { } fmt
            ? ImageEncoderService.GetEncoder(fmt)
            : this.encoderService.GetCurrentEncoder();
        var context = new CapturePathContext(
            options.Region,
            outputWidth,
            outputHeight,
            options.Scale,
            options.ZoneName,
            options.PresetName);
        return new(this.pathService.CreateOutputPath(context, encoder.FileExtension), encoder);
    }

    public async Task ValidateOptionsAsync(CaptureOptions options, CancellationToken cancellationToken = default)
    {
        if (options.Region is null)
            return;

        cancellationToken.ThrowIfCancellationRequested();
        await PluginServices.Framework
            .RunOnFrameworkThread(
                () =>
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var viewport = ImGui.GetMainViewport();
                    var viewportWidth = checked((int)MathF.Round(viewport.Size.X));
                    var viewportHeight = checked((int)MathF.Round(viewport.Size.Y));
                    _ = options.Region.Value.ToUv(viewportWidth, viewportHeight);

                    PluginServices.Log.Information(
                        "Capture region preflight validated: Viewport={ViewportWidth}x{ViewportHeight}, Region={Region}",
                        viewportWidth,
                        viewportHeight,
                        options.Region.Value);
                })
            .ConfigureAwait(false);
    }

    public async Task<IDalamudTextureWrap> CaptureTextureAsync(CaptureOptions options, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        PluginServices.Log.Information(
            "Viewport capture requested: Timing={Timing}, HideGameUi={HideGameUi}, Region={Region}",
            options.Timing,
            options.HideGameUi,
            options.Region?.ToString() ?? "<full>");

        var prepared = await PluginServices.Framework
            .RunOnFrameworkThread(() => this.PrepareCapture(options))
            .ConfigureAwait(false);

        PluginServices.Log.Information(
            "Viewport capture prepared: ViewportId=0x{ViewportId:X}, Viewport={ViewportWidth}x{ViewportHeight}, Region={Region}, Uv0={Uv0}, Uv1={Uv1}",
            prepared.Args.ViewportId,
            prepared.ViewportWidth,
            prepared.ViewportHeight,
            prepared.Region,
            prepared.Args.Uv0,
            prepared.Args.Uv1);

        var textureTask = await PluginServices.Framework
            .RunOnFrameworkThread<Task<IDalamudTextureWrap>>(
                () => PluginServices.TextureProvider.CreateFromImGuiViewportAsync(
                    prepared.Args,
                    "Bazooka Lens capture",
                    cancellationToken))
            .ConfigureAwait(false);

        var texture = await textureTask.ConfigureAwait(false);
        PluginServices.Log.Information(
            "Viewport texture captured: Texture={Width}x{Height}",
            texture.Width,
            texture.Height);

        return texture;
    }

    /// <summary>
    /// Creates explicit full-texture readback arguments for <c>GetRawImageAsync</c>.
    /// Never pass <c>default(TextureModificationArgs)</c>: Dalamud's <c>IsCompleteSourceCopy</c>
    /// checks <c>Uv1 == Vector2.One</c> instead of <c>Uv1Effective</c>, so <c>default</c>
    /// (which leaves <c>Uv1 = Vector2.Zero</c>) falls back to alpha-blended <c>SimpleDrawer.Draw</c>
    /// over a black render target and wipes out <c>A = 0</c> FFXIV backbuffer pixels.
    /// </summary>
    internal static TextureModificationArgs CreateDirectReadbackArgs()
        => new()
        {
            MakeOpaque = false,
            DxgiFormat = 0,
            NewWidth = 0,
            NewHeight = 0,
            Uv0 = Vector2.Zero,
            Uv1 = Vector2.One,
        };

    public async Task<RawImageFrame> ReadbackRawFrameAsync(
        IDalamudTextureWrap texture,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(texture);
        cancellationToken.ThrowIfCancellationRequested();

        var (spec, bytes) = await PluginServices.TextureReadbackProvider
            .GetRawImageAsync(texture, CreateDirectReadbackArgs(), leaveWrapOpen: true, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return new RawImageFrame(spec.Width, spec.Height, spec.Pitch, spec.DxgiFormat, bytes);
    }

    public Task<string> SaveRawFrameAsync(
        RawImageFrame frame,
        PreparedCaptureSave prepared,
        int jpegQuality = 92,
        CancellationToken cancellationToken = default,
        CaptureMetadataPayload? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(prepared);
        cancellationToken.ThrowIfCancellationRequested();

        return Task.Run(
            () =>
            {
                WicImageWriter.SaveFrame(
                    frame,
                    prepared.Encoder.Format,
                    prepared.OutputPath,
                    jpegQuality,
                    metadata,
                    cancellationToken);

                PluginServices.Log?.Information(
                    "Raw capture frame saved: Format={Format}, Dimensions={Width}x{Height}, Metadata={HasMetadata}, OutputPath={OutputPath}",
                    prepared.Encoder.DisplayName,
                    frame.Width,
                    frame.Height,
                    metadata is not null,
                    prepared.OutputPath);

                return prepared.OutputPath;
            },
            cancellationToken);
    }

    public Task<string> ExportShareJpgAsync(
        string sourceImagePath,
        int maxLongEdge = 2048,
        int jpegQuality = 92,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceImagePath);
        cancellationToken.ThrowIfCancellationRequested();

        var destinationPath = CreateShareJpgPath(sourceImagePath);
        return Task.Run(
            () =>
            {
                var exported = WicImageWriter.ExportResizedJpeg(
                    sourceImagePath,
                    destinationPath,
                    maxLongEdge,
                    jpegQuality,
                    cancellationToken);

                PluginServices.Log?.Information(
                    "Share JPG exported: SourcePath={SourcePath}, DestinationPath={DestinationPath}, MaxLongEdge={MaxLongEdge}, Quality={Quality}",
                    sourceImagePath,
                    exported,
                    maxLongEdge,
                    jpegQuality);

                return exported;
            },
            cancellationToken);
    }

    public static string CreateShareJpgPath(string sourceImagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceImagePath);

        var directory = Path.GetDirectoryName(sourceImagePath);
        var stem = Path.GetFileNameWithoutExtension(sourceImagePath);
        var fileName = $"{stem}_share.jpg";
        return string.IsNullOrEmpty(directory)
            ? fileName
            : Path.Combine(directory, fileName);
    }

    public async Task<string> SaveTextureAsync(
        IDalamudTextureWrap texture,
        PreparedCaptureSave prepared,
        string captureSource,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(texture);
        ArgumentNullException.ThrowIfNull(prepared);
        cancellationToken.ThrowIfCancellationRequested();

        PluginServices.Log?.Information(
            "Texture capture save requested: Source={CaptureSource}, Texture={Width}x{Height}, Format={Format}, OutputPath={OutputPath}",
            captureSource,
            texture.Width,
            texture.Height,
            prepared.Encoder.DisplayName,
            prepared.OutputPath);

        var rawFrame = await this.ReadbackRawFrameAsync(texture, cancellationToken).ConfigureAwait(false);
        var outputPath = await this.SaveRawFrameAsync(rawFrame, prepared, cancellationToken: cancellationToken).ConfigureAwait(false);

        PluginServices.Log?.Information("Texture capture saved: Source={CaptureSource}, OutputPath={OutputPath}", captureSource, outputPath);
        return outputPath;
    }

    private PreparedViewportCapture PrepareCapture(CaptureOptions options)
    {
        var viewport = ImGui.GetMainViewport();
        var viewportWidth = checked((int)MathF.Round(viewport.Size.X));
        var viewportHeight = checked((int)MathF.Round(viewport.Size.Y));
        var region = options.Region ?? CaptureRegion.Full(viewportWidth, viewportHeight);
        var (uv0, uv1) = region.ToUv(viewportWidth, viewportHeight);

        var args = new ImGuiViewportTextureArgs
        {
            ViewportId = viewport.ID,
            AutoUpdate = false,
            TakeBeforeImGuiRender = options.Timing == CaptureTiming.BeforeImGui,
            Uv0 = uv0,
            Uv1 = uv1,
        };

        return new PreparedViewportCapture(args, viewportWidth, viewportHeight, region);
    }
}
