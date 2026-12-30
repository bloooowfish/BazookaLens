using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using BazookaLens.Capture;
using Dalamud.Bindings.ImGui;

namespace BazookaLens.UI.Actions;

internal readonly record struct TransientActionFeedback(string Message, bool IsError);

internal sealed class CaptureOutputActions
{
    private static readonly TimeSpan DefaultFeedbackDuration = TimeSpan.FromSeconds(4);

    private readonly CapturePathService pathService;
    private readonly Func<string, (bool Ok, string? Error)>? copyFileToClipboard;
    private readonly Func<string, Task<(bool Ok, string? SharePath, string? Error)>>? exportShareJpgAsync;
    private readonly object feedbackLock = new();

    private volatile bool isExportingShareJpg;
    private string? feedbackMessage;
    private bool feedbackIsError;
    private DateTimeOffset feedbackExpiresUtc;

    public CaptureOutputActions(
        CapturePathService pathService,
        Func<string, (bool Ok, string? Error)>? copyFileToClipboard = null,
        Func<string, Task<(bool Ok, string? SharePath, string? Error)>>? exportShareJpgAsync = null)
    {
        this.pathService = pathService ?? throw new ArgumentNullException(nameof(pathService));
        this.copyFileToClipboard = copyFileToClipboard;
        this.exportShareJpgAsync = exportShareJpgAsync;
    }

    public bool IsExportingShareJpg => this.isExportingShareJpg;

    public bool CanExportShareJpg => this.exportShareJpgAsync is not null;

    public static string BuildExplorerSelectArguments(string filePath)
    {
        return $"/select,\"{filePath}\"";
    }

    public void OpenFile(string outputPath)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = outputPath,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            this.SetFeedback($"Failed to open file: {ex.Message}", isError: true);
            PluginServices.Log?.Warning(ex, "Failed to open captured screenshot file: {Path}", outputPath);
        }
    }

    public void OpenFolderSelectingFile(string outputPath)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(outputPath) && File.Exists(outputPath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = BuildExplorerSelectArguments(outputPath),
                    UseShellExecute = true,
                });
                return;
            }

            var folder = Path.GetDirectoryName(outputPath);
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                folder = this.pathService.GetScreenshotDirectory();

            Process.Start(new ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            this.SetFeedback($"Failed to open folder: {ex.Message}", isError: true);
            PluginServices.Log?.Warning(ex, "Failed to open captured screenshot folder for: {Path}", outputPath);
        }
    }

    public bool TryOpenScreenshotDirectory(out string? error)
    {
        error = null;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = this.pathService.GetScreenshotDirectory(),
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            PluginServices.Log?.Warning(ex, "Failed to open screenshot directory.");
            return false;
        }
    }

    public void CopyFile(string outputPath)
    {
        if (this.copyFileToClipboard is not null)
        {
            var (ok, error) = this.copyFileToClipboard(outputPath);
            this.SetFeedback(
                ok ? "Copied file to clipboard." : $"Copy failed: {error ?? "Clipboard unavailable."}",
                isError: !ok);
            return;
        }

        ImGui.SetClipboardText(outputPath);
        this.SetFeedback("Copied file path to clipboard.", isError: false);
    }

    public void StartShareJpgExport(string outputPath)
    {
        if (this.exportShareJpgAsync is null || this.isExportingShareJpg)
            return;

        this.isExportingShareJpg = true;
        this.SetFeedback("Exporting Share JPG...", isError: false);
        _ = Task.Run(async () =>
        {
            try
            {
                var (ok, sharePath, error) = await this.exportShareJpgAsync(outputPath).ConfigureAwait(false);
                if (ok && string.IsNullOrEmpty(error))
                    this.SetFeedback($"Share JPG saved & copied ({Path.GetFileName(sharePath)}).", isError: false);
                else if (ok)
                    this.SetFeedback(error!, isError: false);
                else
                    this.SetFeedback($"Share JPG failed: {error ?? "Unknown error."}", isError: true);
            }
            catch (Exception ex)
            {
                this.SetFeedback($"Share JPG failed: {ex.Message}", isError: true);
            }
            finally
            {
                this.isExportingShareJpg = false;
            }
        });
    }

    public void SetFeedback(string message, bool isError, DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (this.feedbackLock)
        {
            this.feedbackMessage = message;
            this.feedbackIsError = isError;
            this.feedbackExpiresUtc = now + DefaultFeedbackDuration;
        }
    }

    public TransientActionFeedback? GetActiveFeedback(DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (this.feedbackLock)
        {
            if (this.feedbackMessage is null || now > this.feedbackExpiresUtc)
            {
                this.feedbackMessage = null;
                return null;
            }

            return new TransientActionFeedback(this.feedbackMessage, this.feedbackIsError);
        }
    }
}
