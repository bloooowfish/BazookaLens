using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;

namespace BazookaLens.Capture;

internal sealed record CaptureHistoryEntry(
    Guid Id,
    string FilePath,
    string? RawFilePath,
    string? ShareFilePath,
    int Width,
    int Height,
    CaptureImageFormat Format,
    long FileSizeBytes,
    string? PresetName,
    DateTimeOffset CapturedAtUtc,
    int ThumbnailWidth = 0,
    int ThumbnailHeight = 0);

internal sealed class CaptureHistoryService : IDisposable
{
    public const int MaxEntries = 8;

    private readonly object gate = new();
    private readonly List<CaptureHistoryEntry> entries = new(MaxEntries);
    private readonly Dictionary<Guid, IDalamudTextureWrap> thumbnailWraps = new(MaxEntries);
    private readonly Func<ThumbnailImage, IDalamudTextureWrap?>? thumbnailTextureFactory;
    private readonly Func<string, bool> fileExists;
    private readonly Action<string> deleteFile;
    private readonly int maxEntries;
    private bool disposed;

    public CaptureHistoryService(
        Func<ThumbnailImage, IDalamudTextureWrap?>? thumbnailTextureFactory = null,
        Func<string, bool>? fileExists = null,
        Action<string>? deleteFile = null,
        int maxEntries = MaxEntries)
    {
        if (maxEntries <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxEntries), maxEntries, "History capacity must be positive.");

        this.thumbnailTextureFactory = thumbnailTextureFactory;
        this.fileExists = fileExists ?? File.Exists;
        this.deleteFile = deleteFile ?? DefaultDeleteFile;
        this.maxEntries = maxEntries;
    }

    public int Count
    {
        get
        {
            lock (this.gate)
                return this.entries.Count;
        }
    }

    public CaptureHistoryEntry? LatestEntry
    {
        get
        {
            lock (this.gate)
                return this.entries.Count > 0 ? this.entries[0] : null;
        }
    }

    public IReadOnlyList<CaptureHistoryEntry> GetEntries()
    {
        lock (this.gate)
            return [.. this.entries];
    }

    public CaptureHistoryEntry? GetEntry(Guid id)
    {
        if (id == Guid.Empty)
            return this.LatestEntry;

        lock (this.gate)
        {
            foreach (var entry in this.entries)
            {
                if (entry.Id == id)
                    return entry;
            }

            return null;
        }
    }

    public CaptureHistoryEntry RecordCapture(
        string filePath,
        int width,
        int height,
        CaptureImageFormat format,
        long fileSizeBytes,
        string? rawFilePath = null,
        string? presetName = null,
        DateTimeOffset? capturedAtUtc = null,
        ThumbnailImage? thumbnail = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        IDalamudTextureWrap? uploadedWrap = null;
        if (thumbnail is not null && this.thumbnailTextureFactory is not null)
        {
            try
            {
                uploadedWrap = this.thumbnailTextureFactory(thumbnail);
            }
            catch (Exception ex)
            {
                PluginServices.Log?.Warning(ex, "Failed to create thumbnail texture for capture history.");
                uploadedWrap = null;
            }
        }

        var normalizedPreset = CaptureMetadataPayload.SanitizePresetFileName(presetName);
        var entry = new CaptureHistoryEntry(
            Id: Guid.NewGuid(),
            FilePath: filePath,
            RawFilePath: string.IsNullOrWhiteSpace(rawFilePath) ? null : rawFilePath,
            ShareFilePath: null,
            Width: Math.Max(0, width),
            Height: Math.Max(0, height),
            Format: format,
            FileSizeBytes: Math.Max(0L, fileSizeBytes),
            PresetName: normalizedPreset,
            CapturedAtUtc: (capturedAtUtc ?? DateTimeOffset.UtcNow).ToUniversalTime(),
            ThumbnailWidth: uploadedWrap?.Width ?? thumbnail?.Width ?? 0,
            ThumbnailHeight: uploadedWrap?.Height ?? thumbnail?.Height ?? 0);

        List<IDalamudTextureWrap>? evictedWraps = null;
        lock (this.gate)
        {
            if (this.disposed)
            {
                uploadedWrap?.Dispose();
                return entry;
            }

            this.entries.Insert(0, entry);
            if (uploadedWrap is not null)
                this.thumbnailWraps[entry.Id] = uploadedWrap;

            while (this.entries.Count > this.maxEntries)
            {
                var lastIndex = this.entries.Count - 1;
                var evicted = this.entries[lastIndex];
                this.entries.RemoveAt(lastIndex);
                if (this.thumbnailWraps.Remove(evicted.Id, out var evictedWrap))
                {
                    evictedWraps ??= [];
                    evictedWraps.Add(evictedWrap);
                }
            }
        }

        if (evictedWraps is not null)
        {
            foreach (var wrap in evictedWraps)
                SafeDisposeWrap(wrap);
        }

        return entry;
    }

    public bool TryGetThumbnailHandle(Guid id, out ImTextureID handle, out Vector2 size)
    {
        lock (this.gate)
        {
            if (this.disposed || this.entries.Count == 0)
            {
                handle = default;
                size = Vector2.Zero;
                return false;
            }

            var targetId = id == Guid.Empty ? this.entries[0].Id : id;
            if (this.thumbnailWraps.TryGetValue(targetId, out var wrap))
            {
                handle = wrap.Handle;
                size = new Vector2(wrap.Width, wrap.Height);
                return true;
            }

            handle = default;
            size = Vector2.Zero;
            return false;
        }
    }

    public bool SetSharePath(Guid id, string sharePath)
    {
        if (string.IsNullOrWhiteSpace(sharePath))
            return false;

        lock (this.gate)
        {
            for (var i = 0; i < this.entries.Count; i++)
            {
                if (this.entries[i].Id == id)
                {
                    this.entries[i] = this.entries[i] with { ShareFilePath = sharePath };
                    return true;
                }
            }

            return false;
        }
    }

    public bool SetSharePathByFilePath(string primaryFilePath, string sharePath)
    {
        if (string.IsNullOrWhiteSpace(primaryFilePath) || string.IsNullOrWhiteSpace(sharePath))
            return false;

        lock (this.gate)
        {
            for (var i = 0; i < this.entries.Count; i++)
            {
                if (string.Equals(this.entries[i].FilePath, primaryFilePath, StringComparison.OrdinalIgnoreCase))
                {
                    this.entries[i] = this.entries[i] with { ShareFilePath = sharePath };
                    return true;
                }
            }

            return false;
        }
    }

    public bool RemoveEntry(Guid id, bool deleteFilesFromDisk)
    {
        CaptureHistoryEntry? removed = null;
        IDalamudTextureWrap? removedWrap = null;

        lock (this.gate)
        {
            for (var i = 0; i < this.entries.Count; i++)
            {
                if (this.entries[i].Id == id)
                {
                    removed = this.entries[i];
                    this.entries.RemoveAt(i);
                    this.thumbnailWraps.Remove(id, out removedWrap);
                    break;
                }
            }
        }

        if (removed is null)
            return false;

        if (removedWrap is not null)
            SafeDisposeWrap(removedWrap);

        if (deleteFilesFromDisk)
        {
            this.TryDeletePath(removed.FilePath);
            if (!string.IsNullOrWhiteSpace(removed.RawFilePath))
                this.TryDeletePath(removed.RawFilePath);
            if (!string.IsNullOrWhiteSpace(removed.ShareFilePath))
                this.TryDeletePath(removed.ShareFilePath);
        }

        return true;
    }

    public bool ExistsOnDisk(Guid id)
    {
        var entry = this.GetEntry(id);
        return entry is not null && this.SafeFileExists(entry.FilePath);
    }

    public bool RawExistsOnDisk(Guid id)
    {
        var entry = this.GetEntry(id);
        return entry is not null &&
            !string.IsNullOrWhiteSpace(entry.RawFilePath) &&
            this.SafeFileExists(entry.RawFilePath);
    }

    public void Dispose()
    {
        List<IDalamudTextureWrap> wrapsToDispose;
        lock (this.gate)
        {
            if (this.disposed)
                return;

            this.disposed = true;
            wrapsToDispose = [.. this.thumbnailWraps.Values];
            this.thumbnailWraps.Clear();
            this.entries.Clear();
        }

        foreach (var wrap in wrapsToDispose)
            SafeDisposeWrap(wrap);
    }

    private bool SafeFileExists(string path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) && this.fileExists(path);
        }
        catch
        {
            return false;
        }
    }

    private void TryDeletePath(string path)
    {
        try
        {
            if (this.SafeFileExists(path))
                this.deleteFile(path);
        }
        catch (Exception ex)
        {
            PluginServices.Log?.Warning(ex, "Failed to delete screenshot file from disk: {Path}", path);
        }
    }

    private static void DefaultDeleteFile(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }

    private static void SafeDisposeWrap(IDalamudTextureWrap wrap)
    {
        try
        {
            wrap.Dispose();
        }
        catch (Exception ex)
        {
            PluginServices.Log?.Warning(ex, "Failed to dispose history thumbnail texture wrap.");
        }
    }
}
