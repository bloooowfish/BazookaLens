using BazookaLens.Diagnostics;

namespace BazookaLens.Tests;

public sealed class ReShadeEventBridgeTests
{
    [Theory]
    [InlineData(1, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(599, false)]
    [InlineData(600, true)]
    [InlineData(601, false)]
    [InlineData(1200, true)]
    public void ShouldLogModuleResolverHitThrottlesFrameRateCalls(long hitCount, bool expected)
    {
        Assert.Equal(expected, ReShadeEventBridgeLogPolicy.ShouldLogModuleResolverHit(hitCount));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(120, false)]
    [InlineData(599, false)]
    [InlineData(600, true)]
    [InlineData(601, false)]
    [InlineData(1200, true)]
    public void ShouldLogHighFrequencyEventThrottlesFrameRateEvents(long eventCount, bool expected)
    {
        Assert.Equal(expected, ReShadeEventBridgeLogPolicy.ShouldLogHighFrequencyEvent(eventCount));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(119, false)]
    [InlineData(120, true)]
    [InlineData(121, false)]
    public void ShouldLogLowFrequencyEventKeepsReloadDiagnosticsVisible(long eventCount, bool expected)
    {
        Assert.Equal(expected, ReShadeEventBridgeLogPolicy.ShouldLogLowFrequencyEvent(eventCount));
    }

    [Fact]
    public void ShouldResolveAddonModuleHandleAsOwnModule()
    {
        var addonModuleHandle = new IntPtr(0x2000);
        var callbackPointers = new[] { new IntPtr(0x3000) };

        Assert.True(ReShadeEventBridgeModuleResolver.ShouldResolve(addonModuleHandle, addonModuleHandle, callbackPointers));
    }

    [Fact]
    public void ShouldResolveCallbackPointersAsAddonModule()
    {
        var addonModuleHandle = new IntPtr(0x2000);
        var callbackPointers = new[] { new IntPtr(0x3000) };

        Assert.True(ReShadeEventBridgeModuleResolver.ShouldResolve(new IntPtr(0x3000), addonModuleHandle, callbackPointers));
    }

    [Fact]
    public void ShouldNotResolveUnrelatedPointers()
    {
        var addonModuleHandle = new IntPtr(0x2000);
        var callbackPointers = new[] { new IntPtr(0x3000) };

        Assert.False(ReShadeEventBridgeModuleResolver.ShouldResolve(new IntPtr(0x4000), addonModuleHandle, callbackPointers));
    }

    [Fact]
    public void AppendStoppedFooterPreservesPreStopSnapshotAndShowsAfterStopState()
    {
        const string preStopSummary = "ReShade event bridge stopping snapshot before unregister.\r\nActive=True\r\nTotalEventCount=1150\r\n";

        var result = ReShadeEventBridgeStatusFormatter.AppendStoppedFooter(preStopSummary, activeAfterStop: false);

        Assert.Contains("Active=True", result);
        Assert.Contains("TotalEventCount=1150", result);
        Assert.Contains("Stopped=True", result);
        Assert.Contains("ActiveAfterStop=False", result);
    }

    [Fact]
    public void ResourceViewInspectionFormatsSuccessfulTextureDescriptor()
    {
        var descriptor = ReShadeResourceViewInspection.Success(
            0x1111,
            0x2222,
            0x3333,
            "DXGI_FORMAT_R8G8B8A8_UNORM",
            width: 5120,
            height: 2880,
            sampleCount: 1,
            sampleQuality: 0);

        var result = descriptor.ToString();

        Assert.Equal(
            "View=0x1111, Resource=0x2222, Texture=0x3333, Texture=5120x2880, Format=DXGI_FORMAT_R8G8B8A8_UNORM, SampleCount=1, SampleQuality=0",
            result);
    }

    [Fact]
    public void ResourceViewInspectionFormatsFailedInspection()
    {
        var descriptor = ReShadeResourceViewInspection.Failure(0x1111, "QueryInterface failed");

        var result = descriptor.ToString();

        Assert.Equal("View=0x1111, Error=QueryInterface failed", result);
    }

    [Fact]
    public void GetUiStatusDoesNotRunSynchronousProbeAndDefaultsToViewportOnly()
    {
        var probeCount = 0;
        var probe = new ReShadeExportProbe(
            () =>
            {
                Interlocked.Increment(ref probeCount);
                return [CreateReShadeCandidate()];
            },
            (_, exportName) => IsRequiredExport(exportName) ? (nint)0x2000 : nint.Zero,
            (_, _) => { });

        using var bridge = new ReShadeEventBridge(probe);

        for (var i = 0; i < 10; i++)
        {
            var status = bridge.GetUiStatus();
            Assert.Equal(ReShadeUiMode.ViewportOnly, status.Mode);
            Assert.Equal("Capture: Viewport", status.ShortLabel);
        }

        Assert.Equal(0, Volatile.Read(ref probeCount));
    }

    [Fact]
    public async Task TriggerBackgroundProbeCachesResultAtDebugLevelAndRefreshesOnlyWhenForced()
    {
        var probeCount = 0;
        var detected = false;
        var informationLogCount = 0;
        var probe = new ReShadeExportProbe(
            () =>
            {
                Interlocked.Increment(ref probeCount);
                return Volatile.Read(ref detected) ? [CreateReShadeCandidate()] : [];
            },
            (_, exportName) => IsRequiredExport(exportName) ? (nint)0x2000 : nint.Zero,
            (isInfo, _) =>
            {
                if (isInfo)
                    Interlocked.Increment(ref informationLogCount);
            });

        using var bridge = new ReShadeEventBridge(probe);

        await bridge.TriggerBackgroundProbe();

        Assert.Equal(1, Volatile.Read(ref probeCount));
        Assert.Equal(ReShadeUiMode.ViewportOnly, bridge.GetUiStatus().Mode);
        Assert.Equal(0, Volatile.Read(ref informationLogCount));

        // Subsequent non-forced triggers and repeated GetUiStatus reads do not re-probe.
        Volatile.Write(ref detected, true);
        await bridge.TriggerBackgroundProbe();
        _ = bridge.GetUiStatus();
        _ = bridge.GetUiStatus();

        Assert.Equal(1, Volatile.Read(ref probeCount));
        Assert.Equal(ReShadeUiMode.ViewportOnly, bridge.GetUiStatus().Mode);

        // Explicit forceRefresh updates the cached status at Debug log level.
        await bridge.TriggerBackgroundProbe(forceRefresh: true);

        Assert.Equal(2, Volatile.Read(ref probeCount));
        var refreshedStatus = bridge.GetUiStatus();
        Assert.Equal(ReShadeUiMode.DetectedIdle, refreshedStatus.Mode);
        Assert.Equal("ReShade: Ready", refreshedStatus.ShortLabel);
        Assert.Equal(0, Volatile.Read(ref informationLogCount));
    }

    [Fact]
    public async Task TriggerBackgroundProbeSingleFlightsConcurrentCallsAndIgnoresLateResultAfterDispose()
    {
        var probeCount = 0;
        using var probeStarted = new ManualResetEventSlim(false);
        using var releaseProbe = new ManualResetEventSlim(false);

        var probe = new ReShadeExportProbe(
            () =>
            {
                Interlocked.Increment(ref probeCount);
                probeStarted.Set();
                Assert.True(releaseProbe.Wait(TimeSpan.FromSeconds(5)));
                return [CreateReShadeCandidate()];
            },
            (_, exportName) => IsRequiredExport(exportName) ? (nint)0x2000 : nint.Zero,
            (_, _) => { });

        var bridge = new ReShadeEventBridge(probe);
        try
        {
            var firstTask = bridge.TriggerBackgroundProbe();
            Assert.True(probeStarted.Wait(TimeSpan.FromSeconds(5)));

            // Non-blocking status check and deduplicated in-flight triggers.
            Assert.Equal(ReShadeUiMode.ViewportOnly, bridge.GetUiStatus().Mode);
            var secondTask = bridge.TriggerBackgroundProbe();
            var forcedTask = bridge.TriggerBackgroundProbe(forceRefresh: true);

            Assert.Same(firstTask, secondTask);
            Assert.Same(firstTask, forcedTask);
            Assert.Equal(1, Volatile.Read(ref probeCount));

            bridge.Dispose();
            releaseProbe.Set();
            await firstTask;

            // Late probe result after disposal must not update cached status or start new probes.
            Assert.Equal(ReShadeUiMode.ViewportOnly, bridge.GetUiStatus().Mode);
            await bridge.TriggerBackgroundProbe(forceRefresh: true);
            Assert.Equal(1, Volatile.Read(ref probeCount));
        }
        finally
        {
            releaseProbe.Set();
            bridge.Dispose();
        }
    }

    [Fact]
    public async Task TriggerBackgroundProbeHandlesErrorsGracefullyAndAllowsRetry()
    {
        var attempt = 0;
        var probe = new ReShadeExportProbe(
            () =>
            {
                if (Interlocked.Increment(ref attempt) == 1)
                    throw new InvalidOperationException("Simulated module scan failure.");

                return [CreateReShadeCandidate()];
            },
            (_, exportName) => IsRequiredExport(exportName) ? (nint)0x2000 : nint.Zero,
            (_, _) => { });

        using var bridge = new ReShadeEventBridge(probe);

        await bridge.TriggerBackgroundProbe();

        Assert.Equal(1, Volatile.Read(ref attempt));
        Assert.Equal(ReShadeUiMode.ViewportOnly, bridge.GetUiStatus().Mode);

        await bridge.TriggerBackgroundProbe();

        Assert.Equal(2, Volatile.Read(ref attempt));
        Assert.Equal(ReShadeUiMode.DetectedIdle, bridge.GetUiStatus().Mode);
    }

    [Fact]
    public void ResolveUiStatusCoversAllSixReShadeUiModesAccurately()
    {
        var viewportOnly = ReShadeEventBridge.ResolveUiStatus(false, false, false, null, null, null);
        Assert.Equal(ReShadeUiMode.ViewportOnly, viewportOnly.Mode);
        Assert.Equal("Capture: Viewport", viewportOnly.ShortLabel);

        var detectedIdle = ReShadeEventBridge.ResolveUiStatus(false, true, false, null, null, null);
        Assert.Equal(ReShadeUiMode.DetectedIdle, detectedIdle.Mode);
        Assert.Equal("ReShade: Ready", detectedIdle.ShortLabel);

        var dofActive = ReShadeEventBridge.ResolveUiStatus(true, true, true, true, "ADOF", 4);
        Assert.Equal(ReShadeUiMode.PostEffectsDofActive, dofActive.Mode);
        Assert.Equal("ReShade: ADOF", dofActive.ShortLabel);
        Assert.Contains("4 active technique", dofActive.DetailTooltip, StringComparison.Ordinal);

        var cinematicDof = ReShadeEventBridge.ResolveUiStatus(true, true, true, true, "CinematicDOF", 2);
        Assert.Equal(ReShadeUiMode.PostEffectsDofActive, cinematicDof.Mode);
        Assert.Equal("ReShade: CinematicDOF", cinematicDof.ShortLabel);

        var noDof = ReShadeEventBridge.ResolveUiStatus(true, true, true, true, null, 3);
        Assert.Equal(ReShadeUiMode.PostEffectsNoDof, noDof.Mode);
        Assert.Equal("ReShade: Active (No DOF)", noDof.ShortLabel);

        var disabled = ReShadeEventBridge.ResolveUiStatus(true, true, true, false, "ADOF", 4);
        Assert.Equal(ReShadeUiMode.PostEffectsDisabled, disabled.Mode);
        Assert.Equal("ReShade: Effects Off", disabled.ShortLabel);

        var fallback = ReShadeEventBridge.ResolveUiStatus(true, true, false, null, null, null);
        Assert.Equal(ReShadeUiMode.PostEffectsFallback, fallback.Mode);
        Assert.Equal("ReShade: Fallback", fallback.ShortLabel);
    }

    [Fact]
    public async Task RefreshDiagnosticsUpdatesSnapshotForInactiveBridge()
    {
        var detected = false;
        var probe = new ReShadeExportProbe(
            () => Volatile.Read(ref detected) ? [CreateReShadeCandidate()] : [],
            (_, exportName) => IsRequiredExport(exportName) ? (nint)0x2000 : nint.Zero,
            (_, _) => { });

        using var bridge = new ReShadeEventBridge(probe);

        var before = bridge.GetDiagnosticsSnapshot();
        Assert.False(before.BridgeActive);
        Assert.False(before.RuntimeDetected);
        Assert.Equal(ReShadeUiMode.ViewportOnly, before.UiStatus.Mode);

        Volatile.Write(ref detected, true);
        await bridge.RefreshDiagnosticsAsync();

        var after = bridge.GetDiagnosticsSnapshot();
        Assert.False(after.BridgeActive);
        Assert.True(after.RuntimeDetected);
        Assert.Equal(ReShadeUiMode.DetectedIdle, after.UiStatus.Mode);
    }

    private static ReShadeModuleCandidate CreateReShadeCandidate()
        => new(
            "dxgi.dll",
            @"C:\Game\dxgi.dll",
            (nint)0x1000,
            "ReShade",
            "ReShade",
            "crosire",
            "dxgi.dll");

    private static bool IsRequiredExport(string exportName)
        => exportName is "ReShadeRegisterAddon"
            or "ReShadeUnregisterAddon"
            or "ReShadeRegisterEvent"
            or "ReShadeUnregisterEvent";
}
