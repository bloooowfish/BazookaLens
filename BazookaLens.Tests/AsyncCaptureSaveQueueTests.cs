using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using BazookaLens.Capture;

namespace BazookaLens.Tests;

public sealed class AsyncCaptureSaveQueueTests : IDisposable
{
    private readonly string tempDir;

    public AsyncCaptureSaveQueueTests()
    {
        this.tempDir = Path.Combine(Path.GetTempPath(), $"bazooka-lens-queue-{Guid.NewGuid():N}");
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
    public async Task TryEnqueue_ProcessesFifoRespectsCapacityAndTracksState()
    {
        var job1Started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseJob1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var processedOrder = new List<string>();
        var completedOrder = new List<string>();

        using var queue = new AsyncCaptureSaveQueue(
            async (job, ct) =>
            {
                var name = Path.GetFileName(job.PreparedSave.OutputPath);
                processedOrder.Add(name);
                if (name == "shot1.png")
                {
                    job1Started.TrySetResult();
                    await releaseJob1.Task.WaitAsync(ct);
                }

                return job.PreparedSave.OutputPath;
            },
            () => Path.Combine(this.tempDir, "fallback"),
            completion => completedOrder.Add(Path.GetFileName(completion.OutputPath)));

        var job1 = CreateJob(Path.Combine(this.tempDir, "shot1.png"));
        var job2 = CreateJob(Path.Combine(this.tempDir, "shot2.png"));
        var job3 = CreateJob(Path.Combine(this.tempDir, "shot3.png"));

        Assert.True(queue.TryEnqueue(job1, out var task1));
        await job1Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, queue.PendingCount);
        Assert.False(queue.IsFull);
        Assert.Equal("shot1.png", queue.CurrentSavingFileName);

        Assert.True(queue.TryEnqueue(job2, out var task2));
        Assert.Equal(AsyncCaptureSaveQueue.MaxPendingJobs, queue.PendingCount);
        Assert.True(queue.IsFull);

        // Queue is full (2/2): 3rd job is rejected cleanly.
        Assert.False(queue.TryEnqueue(job3, out var task3));
        Assert.Null(task3);

        releaseJob1.TrySetResult();

        var c1 = await task1!.WaitAsync(TimeSpan.FromSeconds(5));
        var c2 = await task2!.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(c1.Succeeded);
        Assert.True(c2.Succeeded);
        Assert.False(c1.UsedFallbackDirectory);
        Assert.False(c2.UsedFallbackDirectory);
        Assert.Equal(new[] { "shot1.png", "shot2.png" }, processedOrder);
        Assert.Equal(new[] { "shot1.png", "shot2.png" }, completedOrder);
        Assert.Equal(0, queue.PendingCount);
        Assert.False(queue.IsFull);
        Assert.Null(queue.CurrentSavingFileName);

        // Capacity is freed for new jobs.
        Assert.True(queue.TryEnqueue(job3, out var task3Retry));
        var c3 = await task3Retry!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(c3.Succeeded);
        Assert.Equal("shot3.png", Path.GetFileName(c3.OutputPath));
    }

    [Fact]
    public async Task WhenPrimarySaveFails_RetriesOnceToFallbackDirectory()
    {
        var primaryDir = Path.Combine(this.tempDir, "missing-drive");
        var fallbackDir = Path.Combine(this.tempDir, "fallback-shots");
        var attemptedPaths = new List<string>();

        using var queue = new AsyncCaptureSaveQueue(
            (job, _) =>
            {
                attemptedPaths.Add(job.PreparedSave.OutputPath);
                if (attemptedPaths.Count == 1)
                    throw new IOException("Primary directory unavailable.");

                Assert.True(Directory.Exists(fallbackDir));
                return Task.FromResult(job.PreparedSave.OutputPath);
            },
            () => fallbackDir);

        var job = CreateJob(Path.Combine(primaryDir, "hero.png"));
        Assert.True(queue.TryEnqueue(job, out var task));

        var completion = await task!.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(completion.Succeeded);
        Assert.True(completion.UsedFallbackDirectory);
        Assert.Null(completion.ErrorMessage);
        Assert.Equal(Path.Combine(fallbackDir, "hero.png"), completion.OutputPath);
        Assert.Equal(2, attemptedPaths.Count);
        Assert.Equal(Path.Combine(primaryDir, "hero.png"), attemptedPaths[0]);
        Assert.Equal(Path.Combine(fallbackDir, "hero.png"), attemptedPaths[1]);
    }

    [Fact]
    public async Task WhenPrimaryAndFallbackFail_ReportsErrorAndContinuesNextJobs()
    {
        var callCount = 0;
        using var queue = new AsyncCaptureSaveQueue(
            (job, _) =>
            {
                callCount++;
                if (Path.GetFileName(job.PreparedSave.OutputPath) == "broken.png")
                    throw new IOException("Disk full");

                return Task.FromResult(job.PreparedSave.OutputPath);
            },
            () => Path.Combine(this.tempDir, "fallback"));

        Assert.True(queue.TryEnqueue(CreateJob(Path.Combine(this.tempDir, "broken.png")), out var failedTask));
        var failed = await failedTask!.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(failed.Succeeded);
        Assert.False(failed.UsedFallbackDirectory);
        Assert.Contains("Disk full", failed.ErrorMessage);
        Assert.Equal(2, callCount); // primary + single fallback retry

        Assert.True(queue.TryEnqueue(CreateJob(Path.Combine(this.tempDir, "next.png")), out var nextTask));
        var next = await nextTask!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(next.Succeeded);
    }

    [Fact]
    public async Task DrainOnUnload_BlocksNewJobsAndWaitsForQueuedJobsToComplete()
    {
        var job1Started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseJob1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var queue = new AsyncCaptureSaveQueue(
            async (job, ct) =>
            {
                if (Path.GetFileName(job.PreparedSave.OutputPath) == "j1.png")
                {
                    job1Started.TrySetResult();
                    await releaseJob1.Task.WaitAsync(ct);
                }

                return job.PreparedSave.OutputPath;
            },
            () => Path.Combine(this.tempDir, "fallback"));

        Assert.True(queue.TryEnqueue(CreateJob(Path.Combine(this.tempDir, "j1.png")), out var t1));
        await job1Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(queue.TryEnqueue(CreateJob(Path.Combine(this.tempDir, "j2.png")), out var t2));

        var drainTask = Task.Run(() => queue.DrainOnUnload(TimeSpan.FromSeconds(5)));

        // Spin briefly until DrainOnUnload sets acceptingNewJobs=false.
        var rejected = false;
        for (var i = 0; i < 50; i++)
        {
            if (!queue.TryEnqueue(CreateJob(Path.Combine(this.tempDir, "j3.png")), out _))
            {
                rejected = true;
                break;
            }

            await Task.Delay(5);
        }

        Assert.True(rejected);
        Assert.False(drainTask.IsCompleted);

        releaseJob1.TrySetResult();

        await drainTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True((await t1!).Succeeded);
        Assert.True((await t2!).Succeeded);
        Assert.Equal(0, queue.PendingCount);
    }

    [Fact]
    public async Task DrainOnUnload_WhenTimedOut_CancelsInFlightAndResolvesPendingTasks()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var queue = new AsyncCaptureSaveQueue(
            async (_, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return string.Empty;
            },
            () => Path.Combine(this.tempDir, "fallback"));

        Assert.True(queue.TryEnqueue(CreateJob(Path.Combine(this.tempDir, "hung1.png")), out var t1));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(queue.TryEnqueue(CreateJob(Path.Combine(this.tempDir, "hung2.png")), out var t2));

        queue.DrainOnUnload(TimeSpan.FromMilliseconds(50));

        var c1 = await t1!.WaitAsync(TimeSpan.FromSeconds(5));
        var c2 = await t2!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(c1.Succeeded);
        Assert.False(c2.Succeeded);
        Assert.Equal(0, queue.PendingCount);
    }

    [Fact]
    public async Task WhenOnCompletedCallbackThrows_QueueContinuesProcessing()
    {
        var callbackCalls = 0;
        using var queue = new AsyncCaptureSaveQueue(
            (job, _) => Task.FromResult(job.PreparedSave.OutputPath),
            () => Path.Combine(this.tempDir, "fallback"),
            _ =>
            {
                if (++callbackCalls == 1)
                    throw new InvalidOperationException("Callback boom");
            });

        Assert.True(queue.TryEnqueue(CreateJob(Path.Combine(this.tempDir, "a.png")), out var t1));
        var c1 = await t1!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(c1.Succeeded);

        Assert.True(queue.TryEnqueue(CreateJob(Path.Combine(this.tempDir, "b.png")), out var t2));
        var c2 = await t2!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(c2.Succeeded);
        Assert.Equal(2, callbackCalls);
    }

    [Fact]
    public async Task RawCompanionJob_FallbackMovesBothPrimaryAndRawAndReportsOutcomeFields()
    {
        var primaryDir = Path.Combine(this.tempDir, "primary-missing");
        var fallbackDir = Path.Combine(this.tempDir, "fallback-raw");
        var seenJobs = new List<CaptureSaveJob>();

        using var queue = new AsyncCaptureSaveQueue(
            (CaptureSaveJob job, CancellationToken _) =>
            {
                seenJobs.Add(job);
                if (seenJobs.Count == 1)
                    throw new IOException("Primary path unavailable");

                var thumb = new ThumbnailImage(320, 180, new byte[320 * 180 * 4]);
                return Task.FromResult(new CaptureSaveOutcome(
                    job.PreparedSave.OutputPath,
                    job.RawOutputPath,
                    FileSizeBytes: 123456,
                    Thumbnail: thumb));
            },
            () => fallbackDir);

        var rawFrame = new RawImageFrame(2, 2, 8, 87, new byte[16]);
        var primaryPath = Path.Combine(primaryDir, "scene.png");
        var job = CreateJob(primaryPath) with
        {
            RawFrame = rawFrame,
            RawOutputPath = CapturePathService.CreateRawCompanionPath(primaryPath),
            PresetName = "Studio.ini",
        };

        Assert.True(queue.TryEnqueue(job, out var task));
        var completion = await task!.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(completion.Succeeded);
        Assert.True(completion.UsedFallbackDirectory);
        Assert.Equal(Path.Combine(fallbackDir, "scene.png"), completion.OutputPath);
        Assert.Equal(Path.Combine(fallbackDir, "scene_raw.png"), completion.RawOutputPath);
        Assert.Equal(CaptureImageFormat.Png, completion.Format);
        Assert.Equal(123456, completion.FileSizeBytes);
        Assert.Equal("Studio.ini", completion.PresetName);
        Assert.NotNull(completion.Thumbnail);
        Assert.Equal(320, completion.Thumbnail!.Width);
        Assert.Equal(2, seenJobs.Count);
        Assert.Equal(Path.Combine(fallbackDir, "scene_raw.png"), seenJobs[1].RawOutputPath);
    }

    private static CaptureSaveJob CreateJob(string outputPath)
    {
        var frame = new RawImageFrame(2, 2, 8, 87, new byte[16]);
        var prepared = new PreparedCaptureSave(outputPath, ImageEncoderService.GetEncoder(CaptureImageFormat.Png));
        var recovery = new CaptureRecovery(DisplayRestoreAttempted: false, Warnings: Array.Empty<string>());
        return new CaptureSaveJob(frame, prepared, recovery, "Viewport", 2, 2);
    }
}
