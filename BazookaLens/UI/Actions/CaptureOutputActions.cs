using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using BazookaLens.Capture;
using BazookaLens.Localization;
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
            this.SetFeedback(Loc.Tf("action.open_file_failed", ex.Message), isError: true);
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
            this.SetFeedback(Loc.Tf("action.open_folder_failed", ex.Message), isError: true);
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
                ok ? Loc.T("action.copied_file") : Loc.Tf("action.copy_failed", error ?? Loc.T("action.clipboard_unavailable")),
                isError: !ok);
            return;
        }

        ImGui.SetClipboardText(outputPath);
        this.SetFeedback(Loc.T("action.copied_path"), isError: false);
    }

    public void StartShareJpgExport(string outputPath)
    {
        if (this.exportShareJpgAsync is null || this.isExportingShareJpg)
            return;

        this.isExportingShareJpg = true;
        this.SetFeedback(Loc.T("action.exporting_share"), isError: false);
        _ = Task.Run(async () =>
        {
            try
            {
                var (ok, sharePath, error) = await this.exportShareJpgAsync(outputPath).ConfigureAwait(false);
                if (ok && string.IsNullOrEmpty(error))
                    this.SetFeedback(Loc.Tf("action.share_saved_copied", Path.GetFileName(sharePath) ?? string.Empty), isError: false);
                else if (ok)
                    this.SetFeedback(error!, isError: false);
                else
                    this.SetFeedback(Loc.Tf("action.share_failed", error ?? Loc.T("action.unknown_error")), isError: true);
            }
            catch (Exception ex)
            {
                this.SetFeedback(Loc.Tf("action.share_failed", ex.Message), isError: true);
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
