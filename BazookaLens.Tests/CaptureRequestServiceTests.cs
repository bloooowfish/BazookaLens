using BazookaLens.Capture;
using BazookaLens.UI;
using Dalamud.Interface.Windowing;

namespace BazookaLens.Tests;

public sealed class CaptureRequestServiceTests
{
    [Fact]
    public async Task InteractiveCaptureIsBlockedByInvalidScaleDraft()
    {
        var uiState = new CaptureUiState { HasInvalidScaleDraft = true };
        var service = CreateService(uiState, (_, _) => Task.FromResult("unused"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CaptureFromConfiguredSettingsAsync(null, requireInteractiveAvailability: true, CancellationToken.None));
    }

    [Fact]
    public async Task CommandCaptureIgnoresInteractiveEditState()
    {
        var captured = false;
        var uiState = new CaptureUiState { HasInvalidScaleDraft = true, IsTextInputActive = true };
        var service = CreateService(
            uiState,
            (options, _) =>
            {
                captured = true;
                Assert.Equal(2.0, options.Scale);
                return Task.FromResult(@"C:\shot.png");
            });

        var output = await service.CaptureFromConfiguredSettingsAsync(null, requireInteractiveAvailability: false, CancellationToken.None);

        Assert.True(captured);
        Assert.Equal(@"C:\shot.png", output.OutputPath);
    }

    [Fact]
    public async Task CaptureScopeAndOwnUiSuppressionRestoreAfterCaptureFailure()
    {
        var controller = new OwnUiSuppressionController();
        var uiState = new CaptureUiState();
        var service = CreateService(
            uiState,
            (_, _) =>
            {
                Assert.True(controller.IsSuppressed);
                Assert.True(uiState.IsCapturing);
                throw new InvalidOperationException("boom");
            },
            controller);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CaptureFromConfiguredSettingsAsync(null, requireInteractiveAvailability: false, CancellationToken.None));

        Assert.False(controller.IsSuppressed);
        Assert.False(uiState.IsCapturing);
    }

    [Fact]
    public async Task CanceledCaptureDoesNotMutateCaptureOrUiState()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var controller = new OwnUiSuppressionController();
        var uiState = new CaptureUiState();
        var captured = false;
        var closed = false;
        var service = CreateService(
            uiState,
            (_, token) =>
            {
                captured = true;
                return Task.FromResult(@"C:\shot.png");
            },
            controller,
            () => closed = true);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.CaptureFromConfiguredSettingsAsync(null, requireInteractiveAvailability: true, cts.Token));

        Assert.False(captured);
        Assert.False(closed);
        Assert.False(uiState.IsCapturing);
        Assert.False(controller.IsSuppressed);
    }

    [Fact]
    public async Task CaptureClosesRegionEditorBeforeSuppressionSnapshot()
    {
        var controller = new OwnUiSuppressionController();
        var overlayWindow = new TestWindow { IsOpen = true };
        controller.Register(overlayWindow);
        var uiState = new CaptureUiState();
        var service = CreateService(
            uiState,
            (_, _) =>
            {
                Assert.True(controller.IsSuppressed);
                Assert.False(overlayWindow.IsOpen);
                return Task.FromResult(@"C:\shot.png");
            },
            controller,
            closeRegionEditorForCapture: () => overlayWindow.IsOpen = false);

        await service.CaptureFromConfiguredSettingsAsync(null, requireInteractiveAvailability: true, CancellationToken.None);

        Assert.False(overlayWindow.IsOpen);
    }

    [Fact]
    public async Task FailedCaptureSetsLastErrorAndClearsLastResult()
    {
        var uiState = new CaptureUiState
        {
            LastResult = new CaptureResult(@"C:\previous.png", new CaptureRecovery(false, [])),
        };
        var service = CreateService(
            uiState,
            (_, _) => throw new InvalidOperationException("Capture failed due to timeout."));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CaptureFromConfiguredSettingsAsync(null, requireInteractiveAvailability: false, CancellationToken.None));

        Assert.Null(uiState.LastResult);
        Assert.Equal("Capture failed due to timeout.", uiState.LastError);
    }

    [Fact]
    public async Task SuccessfulCaptureRecordsResultAndClearsLastError()
    {
        var uiState = new CaptureUiState();
        uiState.RecordFailure("Previous error");
        var service = CreateService(uiState, (_, _) => Task.FromResult(@"C:\shot.png"));

        var result = await service.CaptureFromConfiguredSettingsAsync(null, requireInteractiveAvailability: false, CancellationToken.None);

        Assert.Same(result, uiState.LastResult);
        Assert.Null(uiState.LastError);
    }

    [Fact]
    public async Task CanceledCaptureDuringExecutionLeavesLastResultAndLastErrorUntouched()
    {
        var previousResult = new CaptureResult(@"C:\previous.png", new CaptureRecovery(false, []));
        var uiState = new CaptureUiState { LastResult = previousResult };
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var service = CreateService(
            uiState,
            (_, token) =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult(@"C:\unused.png");
            });

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.CaptureFromConfiguredSettingsAsync(null, requireInteractiveAvailability: true, cts.Token));

        Assert.Same(previousResult, uiState.LastResult);
        Assert.Null(uiState.LastError);
    }

    [Fact]
    public void CanTriggerButtonCaptureIgnoresTextInputActive()
    {
        var uiState = new CaptureUiState { IsTextInputActive = true };

        Assert.False(uiState.CanTriggerInteractiveCapture);
        Assert.True(uiState.CanTriggerButtonCapture);

        uiState.HasInvalidScaleDraft = true;
        Assert.False(uiState.CanTriggerButtonCapture);

        uiState.HasInvalidScaleDraft = false;
        uiState.IsShortcutRecording = true;
        Assert.False(uiState.CanTriggerButtonCapture);
    }

    private static CaptureRequestService CreateService(
        CaptureUiState uiState,
        Func<CaptureOptions, CancellationToken, Task<string>> captureAsync,
        OwnUiSuppressionController? controller = null,
        Action? closeRegionEditorForCapture = null)
    {
        var configuration = new Configuration();
        var provider = new CaptureSettingsProvider(configuration);
        return new CaptureRequestService(
            provider,
            async (options, token) => new CaptureResult(await captureAsync(options, token), new CaptureRecovery(false, [])),
            controller ?? new OwnUiSuppressionController(),
            uiState,
            closeRegionEditorForCapture);
    }

    [Fact]
    public async Task FeedbackVisibilityScopeIsEnteredAfterSuppressionAndDisposedOnSuccessAndFailure()
    {
        var controller = new OwnUiSuppressionController();
        var window = new TestWindow { IsOpen = true };
        controller.Register(window);
        var uiState = new CaptureUiState();
        var scopeActive = false;
        var events = new List<string>();
        var shouldThrow = false;

        var configuration = new Configuration();
        var provider = new CaptureSettingsProvider(configuration);
        var service = new CaptureRequestService(
            provider,
            (_, _) =>
            {
                events.Add($"capture:suppressed={controller.IsSuppressed}:scope={scopeActive}:windowOpen={window.IsOpen}");
                Assert.True(controller.IsSuppressed);
                Assert.False(window.IsOpen);
                Assert.True(scopeActive);
                if (shouldThrow)
                    throw new InvalidOperationException("boom");
                return Task.FromResult(new CaptureResult(@"C:\shot.png", new CaptureRecovery(false, [])));
            },
            controller,
            uiState,
            enterFeedbackVisibilityScope: () =>
            {
                events.Add($"enter:suppressed={controller.IsSuppressed}:windowOpen={window.IsOpen}");
                Assert.True(controller.IsSuppressed);
                Assert.False(window.IsOpen);
                scopeActive = true;
                return new ActionDisposable(() =>
                {
                    events.Add($"exit:suppressed={controller.IsSuppressed}:windowOpen={window.IsOpen}");
                    Assert.True(controller.IsSuppressed);
                    Assert.False(window.IsOpen);
                    scopeActive = false;
                });
            });

        await service.CaptureFromConfiguredSettingsAsync(null, requireInteractiveAvailability: false, CancellationToken.None);
        Assert.False(scopeActive);
        Assert.False(controller.IsSuppressed);
        Assert.True(window.IsOpen);
        Assert.Equal(3, events.Count);

        events.Clear();
        shouldThrow = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CaptureFromConfiguredSettingsAsync(null, requireInteractiveAvailability: false, CancellationToken.None));
        Assert.False(scopeActive);
        Assert.False(controller.IsSuppressed);
        Assert.True(window.IsOpen);
        Assert.Equal(3, events.Count);
    }

    private sealed class ActionDisposable(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    private sealed class TestWindow : Window
    {
        public TestWindow()
            : base("Test###CaptureRequestServiceTests")
        {
        }

        public override void Draw()
        {
        }
    }
}
