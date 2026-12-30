using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace BazookaLens.Capture;

internal sealed record CaptureSaveJob(
    RawImageFrame Frame,
    PreparedCaptureSave PreparedSave,
    CaptureRecovery Recovery,
    string CaptureSource,
    int OutputWidth,
    int OutputHeight,
    int JpegQuality = 92,
    bool AutoCopyFile = false,
    RawImageFrame? RawFrame = null,
    string? RawOutputPath = null,
    CaptureMetadataPayload? Metadata = null,
    string? PresetName = null);

internal sealed record CaptureSaveOutcome(
    string OutputPath,
    string? RawOutputPath = null,
    long FileSizeBytes = 0,
    ThumbnailImage? Thumbnail = null);

internal sealed record CaptureSaveCompletion(
    bool Succeeded,
    string OutputPath,
    bool UsedFallbackDirectory,
    CaptureRecovery Recovery,
    string CaptureSource,
    int OutputWidth,
    int OutputHeight,
    string? ErrorMessage = null,
    string? RawOutputPath = null,
    CaptureImageFormat Format = CaptureImageFormat.Png,
    long FileSizeBytes = 0,
    string? PresetName = null,
    DateTimeOffset? CapturedAtUtc = null,
    ThumbnailImage? Thumbnail = null);

internal sealed class AsyncCaptureSaveQueue : IDisposable
{
    public const int MaxPendingJobs = 2;

    private sealed record QueuedJob(CaptureSaveJob Job, TaskCompletionSource<CaptureSaveCompletion> Completion);

    private readonly Func<CaptureSaveJob, CancellationToken, Task<CaptureSaveOutcome>> saveFunc;
    private readonly Func<string> fallbackDirectoryProvider;
    private readonly Action<CaptureSaveCompletion>? onCompleted;
    private readonly object stateLock = new();
    private readonly Queue<QueuedJob> pendingQueue = new();
    private readonly SemaphoreSlim itemSignal = new(0);
    private readonly CancellationTokenSource shutdownCts = new();
    private readonly Task consumerTask;

    private int activeAndQueuedCount;
    private string? currentSavingFileName;
    private bool acceptingNewJobs = true;
    private bool drained;
    private bool disposed;

    public AsyncCaptureSaveQueue(
        Func<CaptureSaveJob, CancellationToken, Task<string>> saveFunc,
        Func<string> fallbackDirectoryProvider,
        Action<CaptureSaveCompletion>? onCompleted = null)
        : this(
            WrapSimpleSaveFunc(saveFunc),
            fallbackDirectoryProvider,
            onCompleted)
    {
    }

    public AsyncCaptureSaveQueue(
        Func<CaptureSaveJob, CancellationToken, Task<CaptureSaveOutcome>> saveOutcomeFunc,
        Func<string> fallbackDirectoryProvider,
        Action<CaptureSaveCompletion>? onCompleted = null)
    {
        this.saveFunc = saveOutcomeFunc ?? throw new ArgumentNullException(nameof(saveOutcomeFunc));
        this.fallbackDirectoryProvider = fallbackDirectoryProvider ?? throw new ArgumentNullException(nameof(fallbackDirectoryProvider));
        this.onCompleted = onCompleted;
        this.consumerTask = Task.Factory.StartNew(
            this.ConsumeLoopAsync,
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap();
    }

    private static Func<CaptureSaveJob, CancellationToken, Task<CaptureSaveOutcome>> WrapSimpleSaveFunc(
        Func<CaptureSaveJob, CancellationToken, Task<string>> saveFunc)
    {
        ArgumentNullException.ThrowIfNull(saveFunc);
        return async (job, ct) =>
        {
            var outputPath = await saveFunc(job, ct).ConfigureAwait(false);
            var rawPath = job.RawFrame is not null ? job.RawOutputPath : null;
            return new CaptureSaveOutcome(outputPath, rawPath, TryGetFileSize(outputPath), Thumbnail: null);
        };
    }

    public int PendingCount
    {
        get
        {
            lock (this.stateLock)
                return this.activeAndQueuedCount;
        }
    }

    public bool IsFull
    {
        get
        {
            lock (this.stateLock)
                return this.activeAndQueuedCount >= MaxPendingJobs;
        }
    }

    public string? CurrentSavingFileName
    {
        get
        {
            lock (this.stateLock)
                return this.currentSavingFileName;
        }
    }

    public bool TryEnqueue(
        CaptureSaveJob job,
        [NotNullWhen(true)] out Task<CaptureSaveCompletion>? completionTask)
    {
        ArgumentNullException.ThrowIfNull(job);

        lock (this.stateLock)
        {
            if (this.disposed || !this.acceptingNewJobs || this.activeAndQueuedCount >= MaxPendingJobs)
            {
                completionTask = null;
                return false;
            }

            var tcs = new TaskCompletionSource<CaptureSaveCompletion>(TaskCreationOptions.RunContinuationsAsynchronously);
            this.pendingQueue.Enqueue(new QueuedJob(job, tcs));
            this.activeAndQueuedCount++;
            this.itemSignal.Release();
            completionTask = tcs.Task;
            return true;
        }
    }

    public void DrainOnUnload(TimeSpan timeout)
    {
        var waitTimeout = timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout;

        lock (this.stateLock)
        {
            if (this.drained && this.consumerTask.IsCompleted)
                return;

            this.acceptingNewJobs = false;
            this.drained = true;
            if (!this.disposed)
                this.itemSignal.Release();
        }

        try
        {
            if (!this.consumerTask.Wait(waitTimeout))
            {
                try
                {
                    this.shutdownCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }

                try
                {
                    this.consumerTask.Wait(TimeSpan.FromSeconds(1));
                }
                catch (AggregateException)
                {
                }
            }
        }
        catch (AggregateException)
        {
        }
    }

    public void Dispose()
    {
        lock (this.stateLock)
        {
            if (this.disposed)
                return;
        }

        this.DrainOnUnload(TimeSpan.FromSeconds(10));

        var consumerCompleted = this.consumerTask.IsCompleted;
        lock (this.stateLock)
        {
            if (this.disposed)
                return;

            this.disposed = true;
            this.acceptingNewJobs = false;
        }

        if (consumerCompleted)
        {
            this.shutdownCts.Dispose();
            this.itemSignal.Dispose();
        }
    }

    private async Task ConsumeLoopAsync()
    {
        while (true)
        {
            QueuedJob? nextJob = null;
            var shouldExit = false;

            lock (this.stateLock)
            {
                if (this.pendingQueue.Count > 0)
                {
                    nextJob = this.pendingQueue.Dequeue();
                    this.currentSavingFileName = Path.GetFileName(nextJob.Job.PreparedSave.OutputPath);
                }
                else if (!this.acceptingNewJobs || this.shutdownCts.IsCancellationRequested)
                {
                    shouldExit = true;
                }
            }

            if (shouldExit)
                return;

            if (nextJob is null)
            {
                try
                {
                    await this.itemSignal.WaitAsync(this.shutdownCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    this.AbortRemainingJobs("Capture save queue canceled during shutdown.");
                    return;
                }

                continue;
            }

            if (this.shutdownCts.IsCancellationRequested)
            {
                this.CompleteJob(
                    nextJob,
                    CreateFailureCompletion(nextJob.Job, "Capture save queue canceled during shutdown."));
                this.AbortRemainingJobs("Capture save queue canceled during shutdown.");
                return;
            }

            var completion = await this.ProcessJobAsync(nextJob.Job, this.shutdownCts.Token).ConfigureAwait(false);
            this.CompleteJob(nextJob, completion);
        }
    }

    private async Task<CaptureSaveCompletion> ProcessJobAsync(CaptureSaveJob job, CancellationToken cancellationToken)
    {
        Exception primaryException;
        try
        {
            var outcome = await this.saveFunc(job, cancellationToken).ConfigureAwait(false);
            return CreateSuccessCompletion(job, outcome, usedFallbackDirectory: false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CreateFailureCompletion(job, "Capture save canceled during shutdown.");
        }
        catch (Exception ex)
        {
            primaryException = ex;
        }

        // Primary save failed: retry once into the fallback directory (including companion raw if present).
        try
        {
            var fallbackDirectory = this.fallbackDirectoryProvider();
            if (string.IsNullOrWhiteSpace(fallbackDirectory))
                return CreateFailureCompletion(job, $"Save failed: {primaryException.Message} (fallback directory unavailable).");

            Directory.CreateDirectory(fallbackDirectory);
            var fileName = Path.GetFileName(job.PreparedSave.OutputPath);
            if (string.IsNullOrWhiteSpace(fileName))
                return CreateFailureCompletion(job, $"Save failed: {primaryException.Message} (invalid output file name).");

            var fallbackPath = Path.Combine(fallbackDirectory, fileName);
            var fallbackRawPath = job.RawFrame is not null
                ? CapturePathService.CreateRawCompanionPath(fallbackPath)
                : null;
            var fallbackJob = job with
            {
                PreparedSave = job.PreparedSave with { OutputPath = fallbackPath },
                RawOutputPath = fallbackRawPath,
            };

            lock (this.stateLock)
                this.currentSavingFileName = fileName;

            var fallbackOutcome = await this.saveFunc(fallbackJob, cancellationToken).ConfigureAwait(false);
            return CreateSuccessCompletion(fallbackJob, fallbackOutcome, usedFallbackDirectory: true);
        }
        catch (Exception fallbackException)
        {
            return CreateFailureCompletion(
                job,
                $"Save failed: {primaryException.Message} Fallback retry failed: {fallbackException.Message}");
        }
    }

    private static CaptureSaveCompletion CreateSuccessCompletion(
        CaptureSaveJob job,
        CaptureSaveOutcome outcome,
        bool usedFallbackDirectory)
    {
        var fileSize = outcome.FileSizeBytes > 0 ? outcome.FileSizeBytes : TryGetFileSize(outcome.OutputPath);
        return new CaptureSaveCompletion(
            Succeeded: true,
            OutputPath: outcome.OutputPath,
            UsedFallbackDirectory: usedFallbackDirectory,
            Recovery: job.Recovery,
            CaptureSource: job.CaptureSource,
            OutputWidth: job.OutputWidth,
            OutputHeight: job.OutputHeight,
            ErrorMessage: null,
            RawOutputPath: outcome.RawOutputPath,
            Format: job.PreparedSave.Encoder.Format,
            FileSizeBytes: fileSize,
            PresetName: job.PresetName ?? job.Metadata?.PresetName,
            CapturedAtUtc: job.Metadata?.CapturedAtUtc ?? DateTimeOffset.UtcNow,
            Thumbnail: outcome.Thumbnail);
    }

    private static long TryGetFileSize(string? path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                return new FileInfo(path).Length;
        }
        catch
        {
        }

        return 0L;
    }

    private void CompleteJob(QueuedJob entry, CaptureSaveCompletion completion)
    {
        lock (this.stateLock)
        {
            this.currentSavingFileName = null;
            if (this.activeAndQueuedCount > 0)
                this.activeAndQueuedCount--;
        }

        try
        {
            this.onCompleted?.Invoke(completion);
        }
        catch (Exception ex)
        {
            PluginServices.Log?.Warning(ex, "AsyncCaptureSaveQueue completion callback threw an exception.");
        }

        entry.Completion.TrySetResult(completion);
    }

    private void AbortRemainingJobs(string reason)
    {
        List<QueuedJob>? abandoned = null;
        lock (this.stateLock)
        {
            if (this.pendingQueue.Count > 0)
            {
                abandoned = new List<QueuedJob>(this.pendingQueue.Count);
                while (this.pendingQueue.Count > 0)
                    abandoned.Add(this.pendingQueue.Dequeue());
            }

            this.currentSavingFileName = null;
        }

        if (abandoned is null)
            return;

        foreach (var entry in abandoned)
            this.CompleteJob(entry, CreateFailureCompletion(entry.Job, reason));
    }

    private static CaptureSaveCompletion CreateFailureCompletion(CaptureSaveJob job, string errorMessage)
    {
        return new CaptureSaveCompletion(
            Succeeded: false,
            OutputPath: job.PreparedSave.OutputPath,
            UsedFallbackDirectory: false,
            Recovery: job.Recovery,
            CaptureSource: job.CaptureSource,
            OutputWidth: job.OutputWidth,
            OutputHeight: job.OutputHeight,
            ErrorMessage: errorMessage,
            RawOutputPath: null,
            Format: job.PreparedSave.Encoder.Format,
            FileSizeBytes: 0,
            PresetName: job.PresetName ?? job.Metadata?.PresetName,
            CapturedAtUtc: job.Metadata?.CapturedAtUtc ?? DateTimeOffset.UtcNow,
            Thumbnail: null);
    }
}
