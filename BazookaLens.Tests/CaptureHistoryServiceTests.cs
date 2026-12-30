using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using BazookaLens.Capture;
using BazookaLens.UI;
using BazookaLens.UI.Actions;
using BazookaLens.Windows;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;

namespace BazookaLens.Tests;

public sealed class CaptureHistoryServiceTests : IDisposable
{
    private readonly string tempDir;

    public CaptureHistoryServiceTests()
    {
        this.tempDir = Path.Combine(Path.GetTempPath(), $"bazooka-lens-history-{Guid.NewGuid():N}");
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

    [Fact]
    public void RecordCapture_EvictsOldestAtEightAndDisposesEvictedTextureWraps()
    {
        var createdWraps = new List<FakeTextureWrap>();
        using var history = new CaptureHistoryService(thumb =>
        {
            var wrap = new FakeTextureWrap(createdWraps.Count + 1, thumb.Width, thumb.Height);
            createdWraps.Add(wrap);
            return wrap;
        });

        var recorded = new List<CaptureHistoryEntry>();
        for (var i = 1; i <= 10; i++)
        {
            var thumb = new ThumbnailImage(320, 180, new byte[320 * 180 * 4]);
            var entry = history.RecordCapture(
                Path.Combine(this.tempDir, $"shot-{i:00}.png"),
                3840,
                2160,
                CaptureImageFormat.Png,
                1024 * i,
                rawFilePath: i % 2 == 0 ? Path.Combine(this.tempDir, $"shot-{i:00}_raw.png") : null,
                presetName: @"C:\Users\Alice\Presets\Bright.ini",
                thumbnail: thumb);
            recorded.Add(entry);
        }

        Assert.Equal(CaptureHistoryService.MaxEntries, history.Count);
        Assert.Equal(10, createdWraps.Count);

        // First 2 entries were evicted and their GPU texture wraps were disposed.
        Assert.Equal(1, createdWraps[0].DisposeCount);
        Assert.Equal(1, createdWraps[1].DisposeCount);
        Assert.False(history.TryGetThumbnailHandle(recorded[0].Id, out _, out _));
        Assert.False(history.TryGetThumbnailHandle(recorded[1].Id, out _, out _));
        Assert.Null(history.GetEntry(recorded[0].Id));

        // Newest 8 entries are retained newest-first and still have live handles.
        var entries = history.GetEntries();
        Assert.Equal(8, entries.Count);
        Assert.Equal(recorded[9].Id, entries[0].Id);
        Assert.Equal(recorded[2].Id, entries[7].Id);
        Assert.Equal("Bright.ini", entries[0].PresetName); // Folder path stripped!

        for (var i = 2; i < 10; i++)
        {
            Assert.Equal(0, createdWraps[i].DisposeCount);
            Assert.True(history.TryGetThumbnailHandle(recorded[i].Id, out var handle, out var size));
            Assert.Equal(new ImTextureID((nint)(i + 1)), handle);
            Assert.Equal(new Vector2(320f, 180f), size);
        }

        // Guid.Empty returns the latest entry's thumbnail handle.
        Assert.True(history.TryGetThumbnailHandle(Guid.Empty, out var latestHandle, out var latestSize));
        Assert.Equal(new ImTextureID((nint)10), latestHandle);
        Assert.Equal(new Vector2(320f, 180f), latestSize);
    }

    [Fact]
    public void SetSharePath_UpdatesEntryByIdAndByFilePath()
    {
        using var history = new CaptureHistoryService();
        var primaryPath = Path.Combine(this.tempDir, "shot.png");
        var entry = history.RecordCapture(primaryPath, 1920, 1080, CaptureImageFormat.Png, 4096);

        Assert.Null(history.GetEntry(entry.Id)!.ShareFilePath);
        Assert.False(history.SetSharePath(Guid.NewGuid(), @"C:\share.jpg"));
        Assert.True(history.SetSharePath(entry.Id, @"C:\shot_share.jpg"));
        Assert.Equal(@"C:\shot_share.jpg", history.GetEntry(entry.Id)!.ShareFilePath);

        Assert.True(history.SetSharePathByFilePath(primaryPath, @"C:\shot_share_2.jpg"));
        Assert.Equal(@"C:\shot_share_2.jpg", history.GetEntry(entry.Id)!.ShareFilePath);
    }

    [Fact]
    public void RemoveEntry_DisposesWrapAndOptionallyDeletesAllAssociatedFiles()
    {
        var primary1 = Path.Combine(this.tempDir, "keep-disk.png");
        var primary2 = Path.Combine(this.tempDir, "delete-disk.png");
        var raw2 = Path.Combine(this.tempDir, "delete-disk_raw.png");
        var share2 = Path.Combine(this.tempDir, "delete-disk_share.jpg");
        File.WriteAllBytes(primary1, [1, 2, 3]);
        File.WriteAllBytes(primary2, [4, 5, 6]);
        File.WriteAllBytes(raw2, [7, 8, 9]);
        File.WriteAllBytes(share2, [10, 11, 12]);

        var wraps = new List<FakeTextureWrap>();
        using var history = new CaptureHistoryService(thumb =>
        {
            var wrap = new FakeTextureWrap(wraps.Count + 1, thumb.Width, thumb.Height);
            wraps.Add(wrap);
            return wrap;
        });

        var e1 = history.RecordCapture(primary1, 100, 100, CaptureImageFormat.Png, 3, thumbnail: new ThumbnailImage(100, 100, new byte[40000]));
        var e2 = history.RecordCapture(primary2, 100, 100, CaptureImageFormat.Png, 3, rawFilePath: raw2, thumbnail: new ThumbnailImage(100, 100, new byte[40000]));
        history.SetSharePath(e2.Id, share2);

        Assert.True(history.ExistsOnDisk(e1.Id));
        Assert.True(history.ExistsOnDisk(e2.Id));
        Assert.True(history.RawExistsOnDisk(e2.Id));

        // Remove e1 without deleting from disk.
        Assert.True(history.RemoveEntry(e1.Id, deleteFilesFromDisk: false));
        Assert.Equal(1, wraps[0].DisposeCount);
        Assert.True(File.Exists(primary1));
        Assert.False(history.TryGetThumbnailHandle(e1.Id, out _, out _));

        // Remove e2 with disk deletion: primary, raw, and share files all deleted cleanly.
        Assert.True(history.RemoveEntry(e2.Id, deleteFilesFromDisk: true));
        Assert.Equal(1, wraps[1].DisposeCount);
        Assert.False(File.Exists(primary2));
        Assert.False(File.Exists(raw2));
        Assert.False(File.Exists(share2));
        Assert.Equal(0, history.Count);
        Assert.False(history.RemoveEntry(e2.Id, deleteFilesFromDisk: true));
    }

    [Fact]
    public void ExistsOnDisk_ReflectsExternalFileDeletion()
    {
        var path = Path.Combine(this.tempDir, "external.png");
        File.WriteAllBytes(path, [1, 2, 3]);

        using var history = new CaptureHistoryService();
        var entry = history.RecordCapture(path, 1920, 1080, CaptureImageFormat.Png, 3);
        Assert.True(history.ExistsOnDisk(entry.Id));

        File.Delete(path);
        Assert.False(history.ExistsOnDisk(entry.Id));
    }

    [Fact]
    public void Dispose_DisposesAllCachedWrapsAndLateRecordImmediatelyDisposesWrap()
    {
        var wraps = new List<FakeTextureWrap>();
        var history = new CaptureHistoryService(thumb =>
        {
            var wrap = new FakeTextureWrap(wraps.Count + 1, thumb.Width, thumb.Height);
            wraps.Add(wrap);
            return wrap;
        });

        var e1 = history.RecordCapture(Path.Combine(this.tempDir, "a.png"), 64, 64, CaptureImageFormat.Png, 10, thumbnail: new ThumbnailImage(64, 64, new byte[64 * 64 * 4]));
        var e2 = history.RecordCapture(Path.Combine(this.tempDir, "b.png"), 64, 64, CaptureImageFormat.Png, 10, thumbnail: new ThumbnailImage(64, 64, new byte[64 * 64 * 4]));

        history.Dispose();

        Assert.Equal(1, wraps[0].DisposeCount);
        Assert.Equal(1, wraps[1].DisposeCount);
        Assert.Equal(0, history.Count);
        Assert.False(history.TryGetThumbnailHandle(e1.Id, out _, out _));
        Assert.False(history.TryGetThumbnailHandle(e2.Id, out _, out _));

        // Recording after Dispose must not leak the created wrap.
        _ = history.RecordCapture(Path.Combine(this.tempDir, "late.png"), 64, 64, CaptureImageFormat.Png, 10, thumbnail: new ThumbnailImage(64, 64, new byte[64 * 64 * 4]));
        Assert.Equal(3, wraps.Count);
        Assert.Equal(1, wraps[2].DisposeCount);
    }

    [Fact]
    public async Task CaptureLoupeWindow_DisposesFullResTextureOnCloseBeforeCaptureAndOnLateLoad()
    {
        var config = new Configuration { SaveDirectory = this.tempDir };
        var suppression = new OwnUiSuppressionController();
        var pathService = new CapturePathService(() => this.tempDir);
        var outputActions = new CaptureOutputActions(pathService);
        using var history = new CaptureHistoryService();
        var file1 = Path.Combine(this.tempDir, "loupe1.png");
        File.WriteAllBytes(file1, [1]);
        var entry = history.RecordCapture(file1, 5120, 2880, CaptureImageFormat.Png, 100);

        var loadedWraps = new List<FakeTextureWrap>();
        TaskCompletionSource<IDalamudTextureWrap>? pendingLoad = null;

        using var loupe = new CaptureLoupeWindow(
            config,
            suppression,
            history,
            outputActions,
            (_, _) =>
            {
                if (pendingLoad is not null)
                    return pendingLoad.Task;

                var wrap = new FakeTextureWrap(loadedWraps.Count + 100, 5120, 2880);
                loadedWraps.Add(wrap);
                return Task.FromResult<IDalamudTextureWrap>(wrap);
            });

        suppression.Register(loupe);
        Assert.True(loupe.ForceMainWindow);

        // 1. Open -> loads full-res texture; OnClose immediately disposes it.
        loupe.OpenEntry(entry.Id);
        await WaitUntilAsync(() => loupe.HasLoadedTexture);
        Assert.Single(loadedWraps);
        Assert.Equal(0, loadedWraps[0].DisposeCount);

        loupe.OnClose();
        Assert.False(loupe.HasLoadedTexture);
        Assert.Equal(1, loadedWraps[0].DisposeCount);

        // 2. Open again -> CloseAndDisposeForCapture closes window and immediately disposes texture.
        loupe.OpenEntry(entry.Id);
        await WaitUntilAsync(() => loupe.HasLoadedTexture);
        Assert.Equal(2, loadedWraps.Count);
        Assert.True(loupe.IsOpen);

        loupe.CloseAndDisposeForCapture();
        Assert.False(loupe.IsOpen);
        Assert.False(loupe.HasLoadedTexture);
        Assert.Equal(1, loadedWraps[1].DisposeCount);

        // 3. In-flight async load completing AFTER CloseAndDisposeForCapture must dispose late wrap immediately!
        pendingLoad = new TaskCompletionSource<IDalamudTextureWrap>(TaskCreationOptions.RunContinuationsAsynchronously);
        loupe.OpenEntry(entry.Id);
        Assert.True(loupe.IsLoadingTexture);

        loupe.CloseAndDisposeForCapture();
        var lateWrap = new FakeTextureWrap(999, 5120, 2880);
        pendingLoad.SetResult(lateWrap);
        await WaitUntilAsync(() => lateWrap.DisposeCount == 1);

        Assert.False(loupe.HasLoadedTexture);
        Assert.Equal(1, lateWrap.DisposeCount);

        // 4. RecentCapturesWindow and CaptureLoupeWindow honor OwnUiSuppressionController.
        using var recentWindow = new RecentCapturesWindow(config, suppression, history, outputActions, _ => { });
        suppression.Register(recentWindow);
        Assert.True(recentWindow.ForceMainWindow);
        Assert.True(recentWindow.DrawConditions());
        Assert.True(loupe.DrawConditions());
        using (suppression.Suppress())
        {
            Assert.False(recentWindow.DrawConditions());
            Assert.False(loupe.DrawConditions());
        }
        Assert.True(recentWindow.DrawConditions());
        Assert.True(loupe.DrawConditions());
    }

    [Fact]
    public void CaptureLoupeMath_ComputesFit100And200SizesAndClampsPan()
    {
        var canvas = new Vector2(1000f, 500f);

        // Fit 2000x1000 inside 1000x500 -> exact 1000x500.
        Assert.Equal(new Vector2(1000f, 500f), CaptureLoupeMath.ComputeDisplaySize(LoupeZoomMode.Fit, canvas, 2000, 1000));
        // Fit 1000x2000 inside 1000x500 -> 250x500.
        Assert.Equal(new Vector2(250f, 500f), CaptureLoupeMath.ComputeDisplaySize(LoupeZoomMode.Fit, canvas, 1000, 2000));
        // 100% is pixel-accurate 1:1.
        Assert.Equal(new Vector2(5120f, 2880f), CaptureLoupeMath.ComputeDisplaySize(LoupeZoomMode.Actual100, canvas, 5120, 2880));
        // 200% is 2:1.
        Assert.Equal(new Vector2(10240f, 5760f), CaptureLoupeMath.ComputeDisplaySize(LoupeZoomMode.Zoom200, canvas, 5120, 2880));

        // Pan clamping: smaller image stays centered (0, 0); larger image clamps to +/- half overflow.
        Assert.Equal(Vector2.Zero, CaptureLoupeMath.ClampPanOffset(new Vector2(300f, -200f), canvas, new Vector2(800f, 400f)));
        Assert.Equal(new Vector2(500f, -250f), CaptureLoupeMath.ClampPanOffset(new Vector2(9999f, -9999f), canvas, new Vector2(2000f, 1000f)));

        Assert.Equal("512 B", RecentCapturesWindow.FormatFileSize(512));
        Assert.Equal("2 KB", RecentCapturesWindow.FormatFileSize(2048));
        Assert.Equal("2.5 MB", RecentCapturesWindow.FormatFileSize((long)(2.5 * 1024 * 1024)));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200; i++)
        {
            if (condition())
                return;
            await Task.Delay(5);
        }

        Assert.True(condition(), "Timed out waiting for condition.");
    }

    private sealed class FakeTextureWrap(int id, int width, int height) : IDalamudTextureWrap
    {
        private int disposeCount;

        public int DisposeCount => Volatile.Read(ref this.disposeCount);

        public ImTextureID Handle => new((nint)id);

        public int Width { get; } = width;

        public int Height { get; } = height;

        public IDalamudTextureWrap CreateWrapSharingLowLevelResource() => new FakeTextureWrap(id, this.Width, this.Height);

        public void Dispose()
        {
            Interlocked.Increment(ref this.disposeCount);
        }
    }
}
