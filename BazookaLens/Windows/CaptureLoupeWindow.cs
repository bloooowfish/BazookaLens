using System;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using BazookaLens.Capture;
using BazookaLens.Localization;
using BazookaLens.UI;
using BazookaLens.UI.Actions;
using BazookaLens.UI.Theme;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Windowing;

namespace BazookaLens.Windows;

internal enum LoupeZoomMode
{
    Fit,
    Actual100,
    Zoom200,
}

internal static class CaptureLoupeMath
{
    public static Vector2 ComputeDisplaySize(
        LoupeZoomMode zoomMode,
        Vector2 canvasSize,
        int imageWidth,
        int imageHeight)
    {
        if (canvasSize.X <= 0f || canvasSize.Y <= 0f || imageWidth <= 0 || imageHeight <= 0)
            return Vector2.Zero;

        return zoomMode switch
        {
            LoupeZoomMode.Actual100 => new Vector2(imageWidth, imageHeight),
            LoupeZoomMode.Zoom200 => new Vector2(imageWidth * 2f, imageHeight * 2f),
            _ => ComputeFitSize(canvasSize, imageWidth, imageHeight),
        };
    }

    public static Vector2 ClampPanOffset(Vector2 panOffset, Vector2 canvasSize, Vector2 displaySize)
    {
        var maxPanX = MathF.Max(0f, (displaySize.X - canvasSize.X) * 0.5f);
        var maxPanY = MathF.Max(0f, (displaySize.Y - canvasSize.Y) * 0.5f);
        return new Vector2(
            Math.Clamp(panOffset.X, -maxPanX, maxPanX),
            Math.Clamp(panOffset.Y, -maxPanY, maxPanY));
    }

    public static Vector2 ComputeImageTopLeft(
        Vector2 canvasPos,
        Vector2 canvasSize,
        Vector2 displaySize,
        Vector2 clampedPanOffset)
    {
        return canvasPos + ((canvasSize - displaySize) * 0.5f) + clampedPanOffset;
    }

    private static Vector2 ComputeFitSize(Vector2 canvasSize, int imageWidth, int imageHeight)
    {
        var scale = MathF.Min(canvasSize.X / imageWidth, canvasSize.Y / imageHeight);
        return new Vector2(MathF.Max(1f, imageWidth * scale), MathF.Max(1f, imageHeight * scale));
    }
}

internal sealed class CaptureLoupeWindow : Window, IDisposable
{
    private static readonly Vector2 InitialWindowSize = new(960f, 640f);
    private static readonly Vector2 MinWindowSize = new(480f, 360f);
    private static readonly Vector2 MaxWindowSize = new(3840f, 2160f);

    private readonly object loadLock = new();
    private readonly Configuration configuration;
    private readonly OwnUiSuppressionController ownUiSuppressionController;
    private readonly CaptureHistoryService historyService;
    private readonly CaptureOutputActions outputActions;
    private readonly Func<string, CancellationToken, Task<IDalamudTextureWrap>> imageLoader;

    private long loadGeneration;
    private CancellationTokenSource? activeLoadCts;
    private IDalamudTextureWrap? loadedTexture;
    private bool isLoading;
    private string? loadError;
    private Guid? activeEntryId;
    private string? activeImagePath;
    private bool viewingRaw;
    private LoupeZoomMode zoomMode = LoupeZoomMode.Actual100;
    private Vector2 panOffset = Vector2.Zero;
    private bool isDraggingCanvas;
    private Vector2 lastDragMousePos;
    private bool disposed;
    private bool pushedWindowChrome;

    public CaptureLoupeWindow(
        Configuration configuration,
        OwnUiSuppressionController ownUiSuppressionController,
        CaptureHistoryService historyService,
        CaptureOutputActions outputActions,
        Func<string, CancellationToken, Task<IDalamudTextureWrap>>? imageLoader = null)
        : base("Focus Loupe###BazookaLensFocusLoupe", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse, forceMainWindow: true)
    {
        this.configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        this.ownUiSuppressionController = ownUiSuppressionController ?? throw new ArgumentNullException(nameof(ownUiSuppressionController));
        this.historyService = historyService ?? throw new ArgumentNullException(nameof(historyService));
        this.outputActions = outputActions ?? throw new ArgumentNullException(nameof(outputActions));
        this.imageLoader = imageLoader ?? DefaultLoadFullResTextureAsync;

        this.Size = InitialWindowSize;
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = MinWindowSize,
            MaximumSize = MaxWindowSize,
        };
    }

    internal bool HasLoadedTexture
    {
        get
        {
            lock (this.loadLock)
                return this.loadedTexture is not null;
        }
    }

    internal bool IsLoadingTexture
    {
        get
        {
            lock (this.loadLock)
                return this.isLoading;
        }
    }

    internal LoupeZoomMode ZoomMode => this.zoomMode;

    public void OpenEntry(Guid entryId, bool preferRaw = false)
    {
        var entry = this.historyService.GetEntry(entryId);
        if (entry is null)
        {
            this.ReleaseLoadedTexture();
            this.IsOpen = false;
            return;
        }

        var useRaw = preferRaw &&
            !string.IsNullOrWhiteSpace(entry.RawFilePath) &&
            this.historyService.RawExistsOnDisk(entry.Id);
        var path = useRaw ? entry.RawFilePath! : entry.FilePath;

        this.activeEntryId = entry.Id;
        this.viewingRaw = useRaw;
        this.zoomMode = LoupeZoomMode.Actual100;
        this.panOffset = Vector2.Zero;
        this.isDraggingCanvas = false;
        this.IsOpen = true;
        this.StartLoad(path);
    }

    /// <summary>
    /// Synchronously closes the Loupe window and immediately disposes any loaded full-res texture
    /// BEFORE a new capture begins so VRAM is never pressured during high-resolution captures.
    /// </summary>
    public void CloseAndDisposeForCapture()
    {
        this.IsOpen = false;
        this.isDraggingCanvas = false;
        this.ReleaseLoadedTexture();
    }

    public override void OnClose()
    {
        this.isDraggingCanvas = false;
        this.ReleaseLoadedTexture();
    }

    public override bool DrawConditions()
    {
        return !this.ownUiSuppressionController.IsSuppressed;
    }

    public override void PreDraw()
    {
        this.WindowName = $"{Loc.T("window.loupe")}###BazookaLensFocusLoupe";
        BazookaLensTheme.PushWindowChrome(BazookaLensTheme.UiScale);
        this.pushedWindowChrome = true;
    }

    public override void PostDraw()
    {
        if (!this.pushedWindowChrome)
            return;

        BazookaLensTheme.PopWindowChrome();
        this.pushedWindowChrome = false;
    }

    public override void Draw()
    {
        var uiScale = BazookaLensTheme.UiScale;
        var entry = this.activeEntryId is { } id ? this.historyService.GetEntry(id) : null;
        if (entry is null)
        {
            if (this.HasLoadedTexture || this.IsLoadingTexture)
                this.ReleaseLoadedTexture();
            ImGui.TextColored(BazookaLensTheme.MutedText, Loc.T("loupe.empty"));
            return;
        }

        this.DrawToolbar(entry, uiScale);
        ImGui.Separator();
        this.DrawCanvas(uiScale);
    }

    public void Dispose()
    {
        lock (this.loadLock)
            this.disposed = true;

        this.IsOpen = false;
        this.ReleaseLoadedTexture();
    }

    private void DrawToolbar(CaptureHistoryEntry entry, float uiScale)
    {
        var rowStart = ImGui.GetCursorScreenPos();
        var availRight = rowStart.X + ImGui.GetContentRegionAvail().X;

        // Zoom toggles: Fit / 100% / 200%
        this.DrawZoomToggleButton($"{Loc.T("loupe.fit")}##LoupeZoomFit", LoupeZoomMode.Fit);
        ImGui.SameLine();
        this.DrawZoomToggleButton("100%##LoupeZoom100", LoupeZoomMode.Actual100);
        ImGui.SameLine();
        this.DrawZoomToggleButton("200%##LoupeZoom200", LoupeZoomMode.Zoom200);

        // Optional Before (RAW) / After toggle when companion raw file exists.
        if (!string.IsNullOrWhiteSpace(entry.RawFilePath) && this.historyService.RawExistsOnDisk(entry.Id))
        {
            ImGui.SameLine();
            BazookaLensTheme.DrawVerticalDivider(uiScale);
            ImGui.SameLine();
            if (this.DrawModeToggleButton($"{Loc.T("loupe.after")}##LoupeAfter", !this.viewingRaw))
            {
                this.viewingRaw = false;
                this.StartLoad(entry.FilePath);
            }

            ImGui.SameLine();
            if (this.DrawModeToggleButton($"{Loc.T("loupe.before_raw")}##LoupeBefore", this.viewingRaw))
            {
                this.viewingRaw = true;
                this.StartLoad(entry.RawFilePath);
            }
        }

        var currentPath = this.viewingRaw && !string.IsNullOrWhiteSpace(entry.RawFilePath)
            ? entry.RawFilePath
            : entry.FilePath;

        // Right-aligned uniform-height action buttons: Copy, Share JPG, Folder.
        var style = ImGui.GetStyle();
        var copyLabel = Loc.T("common.copy");
        var shareBusy = this.outputActions.IsExportingShareJpg || !this.outputActions.CanExportShareJpg;
        var shareIcon = this.outputActions.IsExportingShareJpg ? FontAwesomeIcon.Spinner : FontAwesomeIcon.ShareAlt;
        var shareLabel = this.outputActions.IsExportingShareJpg ? Loc.T("common.sharing") : Loc.T("common.share_jpg");
        var folderLabel = Loc.T("common.folder");

        var copyW = BazookaLensTheme.MeasureIconTextButtonWidth(FontAwesomeIcon.Copy, copyLabel, uiScale, 8f, 5f);
        var shareW = BazookaLensTheme.MeasureIconTextButtonWidth(shareIcon, shareLabel, uiScale, 8f, 5f);
        var folderW = BazookaLensTheme.MeasureIconTextButtonWidth(FontAwesomeIcon.FolderOpen, folderLabel, uiScale, 8f, 5f);
        var actionsWidth = copyW + style.ItemSpacing.X + shareW + style.ItemSpacing.X + folderW;

        var leftEndX = ImGui.GetItemRectMax().X;
        if (leftEndX + style.ItemSpacing.X + BazookaLensTheme.Scaled(12f, uiScale) + actionsWidth <= availRight)
        {
            ImGui.SetCursorScreenPos(new Vector2(availRight - actionsWidth, rowStart.Y));
        }
        else
        {
            ImGui.SameLine();
            BazookaLensTheme.DrawVerticalDivider(uiScale);
            ImGui.SameLine();
        }

        var existsOnDisk = File.Exists(currentPath);
        ImGui.BeginDisabled(!existsOnDisk);
        if (BazookaLensTheme.DrawIconTextButton("LoupeCopy", FontAwesomeIcon.Copy, copyLabel, uiScale, size: new Vector2(copyW, 0f), padXLogical: 8f, gapLogical: 5f))
            this.outputActions.CopyFile(currentPath);
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(Loc.T("footer.tooltip.copy"));

        ImGui.SameLine();
        if (shareBusy && existsOnDisk)
            ImGui.BeginDisabled();
        if (BazookaLensTheme.DrawIconTextButton("LoupeShare", shareIcon, shareLabel, uiScale, size: new Vector2(shareW, 0f), padXLogical: 8f, gapLogical: 5f))
            this.outputActions.StartShareJpgExport(currentPath);

        if (shareBusy && existsOnDisk)
            ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(Loc.Tf("footer.tooltip.share", this.configuration.ShareJpgMaxEdge));
        ImGui.EndDisabled();

        ImGui.SameLine();
        if (BazookaLensTheme.DrawIconTextButton("LoupeFolder", FontAwesomeIcon.FolderOpen, folderLabel, uiScale, size: new Vector2(folderW, 0f), padXLogical: 8f, gapLogical: 5f))
            this.outputActions.OpenFolderSelectingFile(currentPath);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("footer.tooltip.folder"));

        // Two-tone metadata line: bright resolution + muted file metadata (+ info RAW badge).
        var formatLabel = entry.Format switch
        {
            CaptureImageFormat.Jpeg => "JPEG",
            CaptureImageFormat.Bmp => "BMP",
            _ => "PNG",
        };
        var presetSuffix = string.IsNullOrWhiteSpace(entry.PresetName) ? string.Empty : $" \u00B7 {entry.PresetName}";
        ImGui.TextColored(
            BazookaLensTheme.PrimaryText,
            string.Create(CultureInfo.InvariantCulture, $"{entry.Width}\u00D7{entry.Height}"));
        ImGui.SameLine(0f, BazookaLensTheme.Scaled(4f, uiScale));
        ImGui.TextColored(
            BazookaLensTheme.MutedText,
            $"\u00B7 {formatLabel} \u00B7 {RecentCapturesWindow.FormatFileSize(entry.FileSizeBytes)}{presetSuffix} \u00B7 {Path.GetFileName(currentPath)}");
        if (this.viewingRaw)
        {
            ImGui.SameLine(0f, BazookaLensTheme.Scaled(6f, uiScale));
            ImGui.TextColored(BazookaLensTheme.InfoText, Loc.T("loupe.raw_tag"));
        }
    }

    private void DrawZoomToggleButton(string label, LoupeZoomMode mode)
    {
        if (this.DrawModeToggleButton(label, this.zoomMode == mode))
        {
            this.zoomMode = mode;
            if (mode == LoupeZoomMode.Fit)
                this.panOffset = Vector2.Zero;
        }
    }

    private bool DrawModeToggleButton(string label, bool active)
    {
        if (active)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.AccentPrimary);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.AccentHovered);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.AccentActive);
        }

        var clicked = ImGui.Button(label);
        if (active)
            ImGui.PopStyleColor(3);
        return clicked;
    }

    private void DrawCanvas(float uiScale)
    {
        var canvasFlags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        ImGui.PushStyleColor(ImGuiCol.ChildBg, BazookaLensTheme.PanelFill);
        if (!ImGui.BeginChild("##LoupeCanvas", Vector2.Zero, true, canvasFlags))
        {
            ImGui.EndChild();
            ImGui.PopStyleColor();
            return;
        }

        var canvasPos = ImGui.GetCursorScreenPos();
        var canvasSize = ImGui.GetContentRegionAvail();
        if (canvasSize.X <= 1f || canvasSize.Y <= 1f)
        {
            ImGui.EndChild();
            ImGui.PopStyleColor();
            return;
        }

        ImTextureID? handle = null;
        var imageWidth = 0;
        var imageHeight = 0;
        bool loading;
        string? error;
        lock (this.loadLock)
        {
            if (this.loadedTexture is { } wrap)
            {
                handle = wrap.Handle;
                imageWidth = wrap.Width;
                imageHeight = wrap.Height;
            }

            loading = this.isLoading;
            error = this.loadError;
        }

        var drawList = ImGui.GetWindowDrawList();
        if (handle is { } texHandle && imageWidth > 0 && imageHeight > 0)
        {
            ImGui.InvisibleButton("##LoupePanSurface", canvasSize);
            var hovered = ImGui.IsItemHovered();

            if (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                this.zoomMode = this.zoomMode == LoupeZoomMode.Fit ? LoupeZoomMode.Actual100 : LoupeZoomMode.Fit;
                if (this.zoomMode == LoupeZoomMode.Fit)
                    this.panOffset = Vector2.Zero;
            }

            if (ImGui.IsItemActive() && ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                var mousePos = ImGui.GetMousePos();
                if (!this.isDraggingCanvas)
                {
                    this.isDraggingCanvas = true;
                    this.lastDragMousePos = mousePos;
                }
                else
                {
                    this.panOffset += mousePos - this.lastDragMousePos;
                    this.lastDragMousePos = mousePos;
                }
            }
            else
            {
                this.isDraggingCanvas = false;
            }

            var displaySize = CaptureLoupeMath.ComputeDisplaySize(this.zoomMode, canvasSize, imageWidth, imageHeight);
            this.panOffset = CaptureLoupeMath.ClampPanOffset(this.panOffset, canvasSize, displaySize);
            var imgMin = CaptureLoupeMath.ComputeImageTopLeft(canvasPos, canvasSize, displaySize, this.panOffset);
            var imgMax = imgMin + displaySize;

            drawList.PushClipRect(canvasPos, canvasPos + canvasSize, true);
            drawList.AddImage(texHandle, imgMin, imgMax);
            drawList.PopClipRect();

            // Subtle zoom/pan hint pill in bottom-right of canvas.
            var zoomLabel = this.zoomMode switch
            {
                LoupeZoomMode.Actual100 => Loc.T("loupe.hint_100"),
                LoupeZoomMode.Zoom200 => Loc.T("loupe.hint_200"),
                _ => Loc.T("loupe.hint_fit"),
            };
            var pad = BazookaLensTheme.Scaled(new Vector2(8f, 4f), uiScale);
            var textSize = ImGui.CalcTextSize(zoomLabel);
            var pillSize = textSize + (pad * 2f);
            var margin = BazookaLensTheme.Scaled(8f, uiScale);
            var pillMin = canvasPos + canvasSize - pillSize - new Vector2(margin, margin);
            var pillMax = pillMin + pillSize;
            var pillRounding = BazookaLensTheme.Scaled(BazookaLensTheme.ButtonRounding, uiScale);
            drawList.AddRectFilled(pillMin, pillMax, ImGui.GetColorU32(BazookaLensTheme.PillFill), pillRounding);
            drawList.AddRect(pillMin, pillMax, ImGui.GetColorU32(BazookaLensTheme.PillBorder), pillRounding, ImDrawFlags.None, 1f);
            drawList.AddText(pillMin + pad, ImGui.GetColorU32(BazookaLensTheme.MutedText), zoomLabel);
        }
        else if (loading)
        {
            var loadingText = Loc.T("loupe.loading");
            var textSize = ImGui.CalcTextSize(loadingText);
            var pos = canvasPos + ((canvasSize - textSize) * 0.5f);
            drawList.AddText(pos, ImGui.GetColorU32(BazookaLensTheme.InfoText), loadingText);
        }
        else if (!string.IsNullOrWhiteSpace(error))
        {
            var msg = Loc.Tf("loupe.load_error", error);
            ImGui.SetCursorScreenPos(canvasPos + BazookaLensTheme.Scaled(new Vector2(12f, 12f), uiScale));
            ImGui.TextColored(BazookaLensTheme.ErrorText, msg);
        }

        ImGui.EndChild();
        ImGui.PopStyleColor();
    }

    private void StartLoad(string imagePath)
    {
        CancellationTokenSource? oldCts;
        IDalamudTextureWrap? oldTexture;
        CancellationTokenSource newCts;
        long generation;

        lock (this.loadLock)
        {
            if (this.disposed)
                return;

            generation = ++this.loadGeneration;
            oldCts = this.activeLoadCts;
            oldTexture = this.loadedTexture;
            this.loadedTexture = null;
            this.isLoading = true;
            this.loadError = null;
            this.activeImagePath = imagePath;

            newCts = new CancellationTokenSource();
            this.activeLoadCts = newCts;
        }

        CancelAndDisposeCts(oldCts);
        SafeDisposeWrap(oldTexture);

        _ = this.LoadTextureCoreAsync(imagePath, generation, newCts.Token);
    }

    private async Task LoadTextureCoreAsync(string imagePath, long generation, CancellationToken ct)
    {
        try
        {
            var wrap = await this.imageLoader(imagePath, ct).ConfigureAwait(false);
            var keepWrap = false;
            lock (this.loadLock)
            {
                if (!this.disposed && this.IsOpen && this.loadGeneration == generation && !ct.IsCancellationRequested)
                {
                    this.loadedTexture = wrap;
                    this.isLoading = false;
                    this.loadError = null;
                    keepWrap = true;
                }
            }

            if (!keepWrap)
                SafeDisposeWrap(wrap);
        }
        catch (OperationCanceledException)
        {
            lock (this.loadLock)
            {
                if (this.loadGeneration == generation)
                    this.isLoading = false;
            }
        }
        catch (Exception ex)
        {
            lock (this.loadLock)
            {
                if (this.loadGeneration == generation)
                {
                    this.isLoading = false;
                    this.loadError = ex.Message;
                }
            }

            PluginServices.Log?.Warning(ex, "Focus Loupe failed to load image: {Path}", imagePath);
        }
    }

    private void ReleaseLoadedTexture()
    {
        CancellationTokenSource? oldCts;
        IDalamudTextureWrap? oldTexture;

        lock (this.loadLock)
        {
            this.loadGeneration++;
            oldCts = this.activeLoadCts;
            this.activeLoadCts = null;
            oldTexture = this.loadedTexture;
            this.loadedTexture = null;
            this.isLoading = false;
        }

        CancelAndDisposeCts(oldCts);
        SafeDisposeWrap(oldTexture);
    }

    private static async Task<IDalamudTextureWrap> DefaultLoadFullResTextureAsync(string imagePath, CancellationToken ct)
    {
        var decoded = await Task.Run(() => WicImageWriter.DecodeToRgba(imagePath, ct), ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return await PluginServices.TextureProvider
            .CreateFromRawAsync(
                RawImageSpecification.Rgba32(decoded.Width, decoded.Height),
                decoded.RgbaBytes,
                "BazookaLens loupe",
                ct)
            .ConfigureAwait(false);
    }

    private static void CancelAndDisposeCts(CancellationTokenSource? cts)
    {
        if (cts is null)
            return;

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            cts.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static void SafeDisposeWrap(IDalamudTextureWrap? wrap)
    {
        if (wrap is null)
            return;

        try
        {
            wrap.Dispose();
        }
        catch (Exception ex)
        {
            PluginServices.Log?.Warning(ex, "Failed to dispose Focus Loupe full-res texture.");
        }
    }
}
