using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using BazookaLens.Capture;
using BazookaLens.Interop;
using BazookaLens.Localization;
using Dalamud.Hooking;

namespace BazookaLens.Diagnostics;

internal sealed unsafe class ReShadeEventBridge : IDisposable
{
    private const uint ReShadeApiVersion = 1;
    private const uint GetModuleHandleExFlagUnchangedRefcount = 0x00000002;
    private const uint GetModuleHandleExFlagFromAddress = 0x00000004;

    private readonly object gate = new();
    private readonly ReShadeExportProbe exportProbe;
    private readonly List<RegisteredReShadeEvent> registeredEvents = [];

    private ReShadeExports exports;
    private Hook<GetModuleHandleExWDelegate>? moduleResolverHook;
    private Hook<GetModuleFileNameWDelegate>? modulePathHook;
    private GetModuleHandleExWDelegate? moduleResolverDetour;
    private GetModuleFileNameWDelegate? modulePathDetour;
    private EffectRuntimeCallback? initEffectRuntimeCallback;
    private EffectRuntimeCallback? reloadedEffectsCallback;
    private EffectsCallback? beginEffectsCallback;
    private EffectsCallback? finishEffectsCallback;
    private PresetPathCallback? setCurrentPresetPathCallback;
    private EffectRuntimeCallback? presentCallback;
    private EffectRuntimeCallback? destroyEffectRuntimeCallback;
    private nint[] callbackPointers = [];
    private bool active;
    private bool addonRegistered;
    private nint addonModuleHandle;
    private string? addonModulePath;
    private string? reShadeModuleName;
    private string? reShadeModulePath;
    private nint reShadeModuleBase;
    private DateTimeOffset? startedAtUtc;
    private string? lastEventName;
    private long totalEventCount;
    private long initEffectRuntimeCount;
    private long reloadedEffectsCount;
    private long beginEffectsCount;
    private long finishEffectsCount;
    private long setCurrentPresetPathCount;
    private long lastEventUnixMs;
    private long lastInitEffectRuntimeSequence;
    private long lastReloadedEffectsSequence;
    private long lastFinishEffectsSequence;
    private long lastSetCurrentPresetPathSequence;
    private long moduleResolverHitCount;
    private long resourceViewInspectionFailureCount;
    private string? lastFinishEffectsRtvDescription;
    private string? lastFinishEffectsRtvSrgbDescription;
    private ReShadePostEffectsCaptureRequest? pendingPostEffectsCaptureRequest;
    private long postEffectsCaptureCompletedCount;
    private string? lastPostEffectsCaptureError;
    private bool dofRuntimeApiSupported;
    private ReShadeRecoveryRequest? pendingRecovery;
    private bool disposed;
    private bool? cachedRuntimeDetected;
    private Task? activeBackgroundProbeTask;
    private string? lastPresetPath;
    private Action<string?>? activePresetPathCallback;
    private string? lastActiveDofName;
    private bool? lastEffectsEnabled;
    private int? lastEnabledTechniqueCount;
    private string? lastRuntimeVersion;
    private float? lastMeasuredFocus;
    private int runtimeInspectionDirty;
    private long lastRuntimePollTickMs;

    public ReShadeEventBridge(ReShadeExportProbe exportProbe)
    {
        this.exportProbe = exportProbe;
    }

    public string Start()
    {
        lock (this.gate)
        {
            if (this.active)
            {
                PluginServices.Log.Information("ReShade event bridge start requested while already active.");
                return this.BuildStatusTextUnsafe("ReShade event bridge is already active.");
            }

            PluginServices.Log.Information("ReShade event bridge start requested.");
            this.ResetCountersUnsafe();

            try
            {
                var probeResult = this.exportProbe.Probe();
                var detectedModule = FindDetectedModule(probeResult);
                if (detectedModule is null)
                    throw new ReShadeUnavailableException(probeResult.CandidateModules.Any(candidate => candidate.LooksLikeReShade));

                var processModule = FindProcessModule(detectedModule.BaseAddress)
                    ?? throw new InvalidOperationException($"Detected ReShade module could not be resolved by base address: {FormatPointer(detectedModule.BaseAddress)}.");

                this.exports = LoadExports(detectedModule.BaseAddress);
                this.addonModuleHandle = Marshal.GetHINSTANCE(typeof(ReShadeEventBridge).Assembly.ManifestModule);
                if (this.addonModuleHandle == nint.Zero || this.addonModuleHandle == -1)
                    throw new InvalidOperationException($"Could not get a valid managed assembly module handle for ReShade addon registration: {FormatPointer(this.addonModuleHandle)}.");

                this.addonModulePath = PluginServices.PluginInterface.AssemblyLocation.FullName;
                this.reShadeModuleName = detectedModule.ModuleName;
                this.reShadeModulePath = detectedModule.ModulePath;
                this.reShadeModuleBase = detectedModule.BaseAddress;
                var version = processModule.FileVersionInfo;
                this.lastRuntimeVersion = string.IsNullOrWhiteSpace(version.FileVersion) ? null : version.FileVersion;
                this.dofRuntimeApiSupported = string.Equals(version.ProductName, "ReShade", StringComparison.OrdinalIgnoreCase) &&
                    ReShadeRuntimeDofReader.Supports(new Version(version.FileMajorPart, version.FileMinorPart));
                Interlocked.Exchange(ref this.runtimeInspectionDirty, 1);
                Interlocked.Exchange(ref this.lastRuntimePollTickMs, 0);
                PluginServices.Log.Information("ReShade automatic DOF inspection: Supported={Supported}, RuntimeVersion={Version}",
                    this.dofRuntimeApiSupported, version.FileVersion ?? "<unknown>");
                this.InstallModulePathHookUnsafe(processModule);

                PluginServices.Log.Information(
                    "Calling ReShadeRegisterAddon: ReShadeModule={ModuleName}, ReShadePath={ModulePath}, ReShadeBase={ReShadeBase}, AddonModuleHandle={AddonModuleHandle}, AddonModulePath={AddonModulePath}, ApiVersion={ApiVersion}",
                    this.reShadeModuleName,
                    this.reShadeModulePath ?? "<module-path-null>",
                    FormatPointer(this.reShadeModuleBase),
                    FormatPointer(this.addonModuleHandle),
                    this.addonModulePath,
                    ReShadeApiVersion);

                if (!this.exports.RegisterAddon(this.addonModuleHandle, ReShadeApiVersion))
                    throw new InvalidOperationException("ReShadeRegisterAddon returned false.");

                this.addonRegistered = true;
                PluginServices.Log.Information("ReShadeRegisterAddon succeeded.");

                this.CreateCallbacksUnsafe();
                this.InstallModuleResolverHookUnsafe(processModule);
                this.RegisterEventsUnsafe();

                this.active = true;
                this.cachedRuntimeDetected = true;
                this.startedAtUtc = DateTimeOffset.UtcNow;
                PluginServices.Log.Information("ReShade event bridge started.");
                return this.BuildStatusTextUnsafe("ReShade event bridge started.");
            }
            catch
            {
                this.StopUnsafe();
                throw;
            }
        }
    }

    public string Stop()
    {
        lock (this.gate)
        {
            if (!this.active && !this.addonRegistered)
            {
                PluginServices.Log.Information("ReShade event bridge stop requested while inactive.");
                return this.BuildStatusTextUnsafe("ReShade event bridge is not active.");
            }

            PluginServices.Log.Information("ReShade event bridge stop requested.");
            var summary = this.BuildStatusTextUnsafe("ReShade event bridge stopping snapshot before unregister.");
            this.StopUnsafe();
            return ReShadeEventBridgeStatusFormatter.AppendStoppedFooter(summary, this.active || this.addonRegistered);
        }
    }

    public string BuildStatusText()
    {
        lock (this.gate)
        {
            return this.BuildStatusTextUnsafe("ReShade event bridge status.");
        }
    }

    public ReShadeEventCounts GetEventCounts()
    {
        return new ReShadeEventCounts(
            Interlocked.Read(ref this.initEffectRuntimeCount),
            Interlocked.Read(ref this.reloadedEffectsCount),
            Interlocked.Read(ref this.beginEffectsCount),
            Interlocked.Read(ref this.finishEffectsCount));
    }

    public ReShadeEventSnapshot GetEventSnapshot()
    {
        return new ReShadeEventSnapshot(
            Interlocked.Read(ref this.initEffectRuntimeCount),
            Interlocked.Read(ref this.reloadedEffectsCount),
            Interlocked.Read(ref this.finishEffectsCount),
            Interlocked.Read(ref this.setCurrentPresetPathCount),
            Interlocked.Read(ref this.lastInitEffectRuntimeSequence),
            Interlocked.Read(ref this.lastReloadedEffectsSequence),
            Interlocked.Read(ref this.lastFinishEffectsSequence),
            Interlocked.Read(ref this.lastSetCurrentPresetPathSequence));
    }

    public bool IsActive
    {
        get
        {
            lock (this.gate)
            {
                return this.active;
            }
        }
    }

    public Task TriggerBackgroundProbe(bool forceRefresh = false)
    {
        lock (this.gate)
        {
            if (this.disposed || this.active)
                return Task.CompletedTask;

            if (this.activeBackgroundProbeTask is { IsCompleted: false } inFlight)
                return inFlight;

            if (!forceRefresh && this.cachedRuntimeDetected.HasValue)
                return Task.CompletedTask;

            Task? probeTask = null;
            probeTask = Task.Run(() =>
            {
                try
                {
                    var probeResult = this.exportProbe.Probe(logAtInformation: false);
                    lock (this.gate)
                    {
                        if (!this.disposed && !this.active)
                            this.cachedRuntimeDetected = probeResult.Detected;
                    }
                }
                catch (Exception ex)
                {
                    bool isDisposed;
                    lock (this.gate)
                    {
                        isDisposed = this.disposed;
                    }

                    if (!isDisposed)
                        PluginServices.Log?.Warning(ex, "Background ReShade export probe failed.");
                }
                finally
                {
                    lock (this.gate)
                    {
                        if (ReferenceEquals(this.activeBackgroundProbeTask, probeTask))
                            this.activeBackgroundProbeTask = null;
                    }
                }
            });

            this.activeBackgroundProbeTask = probeTask;
            return probeTask;
        }
    }

    public ReShadeUiStatus GetUiStatus()
    {
        lock (this.gate)
        {
            return ResolveUiStatus(
                this.active,
                this.cachedRuntimeDetected,
                this.dofRuntimeApiSupported,
                this.lastEffectsEnabled,
                this.lastActiveDofName,
                this.lastEnabledTechniqueCount);
        }
    }

    internal static ReShadeUiStatus CreateDefaultViewportUiStatus()
        => new(
            ReShadeUiMode.ViewportOnly,
            Loc.T("reshade.status.viewport_short"),
            Loc.T("reshade.status.viewport_detail"));

    internal static ReShadeUiStatus ResolveUiStatus(
        bool active,
        bool? runtimeDetected,
        bool dofRuntimeApiSupported,
        bool? effectsEnabled,
        string? activeDofName,
        int? enabledTechniqueCount)
    {
        if (!active)
        {
            return runtimeDetected == true
                ? new ReShadeUiStatus(
                    ReShadeUiMode.DetectedIdle,
                    Loc.T("reshade.status.ready_short"),
                    Loc.T("reshade.status.ready_detail"))
                : CreateDefaultViewportUiStatus();
        }

        if (!dofRuntimeApiSupported)
        {
            return new ReShadeUiStatus(
                ReShadeUiMode.PostEffectsFallback,
                Loc.T("reshade.status.fallback_short"),
                Loc.T("reshade.status.fallback_detail"));
        }

        if (effectsEnabled == false)
        {
            return new ReShadeUiStatus(
                ReShadeUiMode.PostEffectsDisabled,
                Loc.T("reshade.status.disabled_short"),
                Loc.T("reshade.status.disabled_detail"));
        }

        if (!string.IsNullOrWhiteSpace(activeDofName))
        {
            var techSuffix = enabledTechniqueCount is int count ? Loc.Tf("reshade.status.dof_tech_suffix", count) : string.Empty;
            return new ReShadeUiStatus(
                ReShadeUiMode.PostEffectsDofActive,
                Loc.Tf("reshade.status.dof_short", activeDofName),
                Loc.Tf("reshade.status.dof_detail", activeDofName, techSuffix));
        }

        var techniqueDetail = enabledTechniqueCount is int enabledCount
            ? Loc.Tf("reshade.status.nodof_tech_suffix", enabledCount)
            : string.Empty;
        return new ReShadeUiStatus(
            ReShadeUiMode.PostEffectsNoDof,
            Loc.T("reshade.status.nodof_short"),
            Loc.Tf("reshade.status.nodof_detail", techniqueDetail));
    }

    public ReShadeDiagnosticsSnapshot GetDiagnosticsSnapshot()
    {
        lock (this.gate)
        {
            var uiStatus = ResolveUiStatus(
                this.active,
                this.cachedRuntimeDetected,
                this.dofRuntimeApiSupported,
                this.lastEffectsEnabled,
                this.lastActiveDofName,
                this.lastEnabledTechniqueCount);
            return new ReShadeDiagnosticsSnapshot(
                this.active,
                this.active || this.cachedRuntimeDetected == true,
                this.dofRuntimeApiSupported,
                this.lastRuntimeVersion,
                Volatile.Read(ref this.lastPresetPath),
                this.lastActiveDofName,
                this.lastEffectsEnabled,
                this.lastEnabledTechniqueCount,
                this.lastMeasuredFocus,
                uiStatus);
        }
    }

    public Task RefreshDiagnosticsAsync()
    {
        lock (this.gate)
        {
            if (this.disposed)
                return Task.CompletedTask;

            if (this.active)
            {
                Interlocked.Exchange(ref this.runtimeInspectionDirty, 1);
                Interlocked.Exchange(ref this.lastRuntimePollTickMs, 0);
                return Task.CompletedTask;
            }
        }

        return this.TriggerBackgroundProbe(forceRefresh: true);
    }

    public string? LastPresetPath => Volatile.Read(ref this.lastPresetPath);

    public string? LastActiveDofName
    {
        get
        {
            lock (this.gate)
                return this.lastActiveDofName;
        }
    }

    public bool? LastEffectsEnabled
    {
        get
        {
            lock (this.gate)
                return this.lastEffectsEnabled;
        }
    }

    public int? LastEnabledTechniqueCount
    {
        get
        {
            lock (this.gate)
                return this.lastEnabledTechniqueCount;
        }
    }

    public string? LastRuntimeVersion
    {
        get
        {
            lock (this.gate)
                return this.lastRuntimeVersion;
        }
    }

    public float? LastMeasuredFocus
    {
        get
        {
            lock (this.gate)
                return this.lastMeasuredFocus;
        }
    }

    public ReShadePostEffectsCaptureRequest ArmNextPostEffectsCapture(
        CaptureRegion? region,
        ReShadePostEffectsCaptureTarget? expectedTexture,
        int extraFrames = 0,
        nint expectedWindow = 0,
        bool unchangedResolution = false,
        int cleanCaptureFrames = 0,
        Action<ReShadeReadinessSnapshot>? onReadinessUpdated = null,
        Action<bool>? onCleanCaptureGateChanged = null,
        Action<string?>? onPresetPathChanged = null,
        ReShadeWaitPolicy waitPolicy = ReShadeWaitPolicy.Auto,
        bool capturePreEffectsRaw = false)
    {
        var request = new ReShadePostEffectsCaptureRequest(
            region,
            expectedTexture,
            waitForReadiness: true,
            extraFrames,
            expectedWindow,
            unchangedResolution,
            cleanCaptureFrames,
            onReadinessUpdated,
            onCleanCaptureGateChanged,
            waitPolicy,
            capturePreEffectsRaw);
        lock (this.gate)
        {
            if (!this.active)
                throw new InvalidOperationException("ReShade event bridge is not active.");
            this.lastPostEffectsCaptureError = null;
            if (Interlocked.CompareExchange(ref this.pendingPostEffectsCaptureRequest, request, null) is not null)
                throw new InvalidOperationException("A post-ReShade capture request is already pending.");
            Volatile.Write(ref this.activePresetPathCallback, onPresetPathChanged);
        }

        PluginServices.Log.Information(
            "ReShade post-effects capture request armed: Region={Region}, ExpectedTexture={ExpectedTexture}, SaveRawCopy={SaveRawCopy}",
            region?.ToString() ?? "<full>",
            expectedTexture?.ToString() ?? "<any>",
            capturePreEffectsRaw);

        return request;
    }

    public Task<ReShadeCapturedFrames> WaitForPostEffectsCaptureAsync(
        ReShadePostEffectsCaptureRequest request,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        PluginServices.Log.Information(
            "ReShade post-effects capture request wait started: Region={Region}, ExpectedTexture={ExpectedTexture}, TimeoutMs={TimeoutMs}",
            request.Region?.ToString() ?? "<full>",
            request.ExpectedTexture?.ToString() ?? "<any>",
            timeout.TotalMilliseconds);

        return request.WaitFramesAsync(timeout, cancellationToken, () => this.ClearPendingPostEffectsCaptureRequest(request));
    }

    public void CancelPostEffectsCapture(ReShadePostEffectsCaptureRequest request)
    {
        this.ClearPendingPostEffectsCaptureRequest(request);
        request.TryCancel();
    }

    public Task<bool> WaitForRestoredOutputAsync(
        ReShadePostEffectsCaptureTarget target,
        nint window,
        TimeSpan? timeout = null,
        Action<string?>? onPresetPathChanged = null)
    {
        var request = new ReShadeRecoveryRequest(target, window);
        lock (this.gate)
        {
            if (!this.active)
                return Task.FromResult(false);
            if (Interlocked.CompareExchange(ref this.pendingRecovery, request, null) is not null)
                throw new InvalidOperationException("A ReShade recovery wait is already pending.");
            Volatile.Write(ref this.activePresetPathCallback, onPresetPathChanged);
        }
        return request.WaitAsync(
            () =>
            {
                if (ReferenceEquals(Interlocked.CompareExchange(ref this.pendingRecovery, null, request), request))
                    Volatile.Write(ref this.activePresetPathCallback, null);
            },
            timeout);
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            this.disposed = true;
            this.activeBackgroundProbeTask = null;
            this.StopUnsafe();
        }
    }

    private static ReShadeModuleScanResult? FindDetectedModule(ReShadeExportProbeResult probeResult)
    {
        if (!probeResult.Detected)
            return null;

        return probeResult.CandidateModules.FirstOrDefault(candidate =>
            probeResult.RequiredExports.All(required => candidate.FoundExports.Contains(required, StringComparer.Ordinal)));
    }

    private static ProcessModule? FindProcessModule(nint baseAddress)
    {
        foreach (ProcessModule module in Process.GetCurrentProcess().Modules)
        {
            if (module.BaseAddress == baseAddress)
                return module;
        }

        return null;
    }

    private void ClearPendingPostEffectsCaptureRequest(ReShadePostEffectsCaptureRequest request)
    {
        if (ReferenceEquals(Interlocked.CompareExchange(ref this.pendingPostEffectsCaptureRequest, null, request), request))
            Volatile.Write(ref this.activePresetPathCallback, null);
    }

    private static ReShadeExports LoadExports(nint moduleBase)
    {
        var registerAddon = GetRequiredExport(moduleBase, "ReShadeRegisterAddon");
        var unregisterAddon = GetRequiredExport(moduleBase, "ReShadeUnregisterAddon");
        var registerEvent = GetRequiredExport(moduleBase, "ReShadeRegisterEvent");
        var unregisterEvent = GetRequiredExport(moduleBase, "ReShadeUnregisterEvent");

        return new ReShadeExports(
            (delegate* unmanaged<nint, uint, bool>)registerAddon,
            (delegate* unmanaged<nint, void>)unregisterAddon,
            (delegate* unmanaged<ReShadeAddonEvent, nint, void>)registerEvent,
            (delegate* unmanaged<ReShadeAddonEvent, nint, void>)unregisterEvent);
    }

    private static nint GetRequiredExport(nint moduleBase, string exportName)
    {
        var address = NativeMethods.GetProcAddress(moduleBase, exportName);
        if (address == nint.Zero)
            throw new MissingMethodException($"Required ReShade export was not found: {exportName}");

        return address;
    }

    private void CreateCallbacksUnsafe()
    {
        this.initEffectRuntimeCallback = runtime => this.RecordEvent(ReShadeObservedEvent.InitEffectRuntime, runtime);
        this.reloadedEffectsCallback = runtime => this.RecordEvent(ReShadeObservedEvent.ReShadeReloadedEffects, runtime);
        this.beginEffectsCallback = (runtime, commandList, rtv, rtvSrgb) =>
            this.RecordBeginEffectsEvent(runtime, commandList, rtv, rtvSrgb);
        this.finishEffectsCallback = (runtime, commandList, rtv, rtvSrgb) =>
            this.RecordFinishEffectsEvent(runtime, commandList, rtv, rtvSrgb);
        this.setCurrentPresetPathCallback = this.OnSetCurrentPresetPath;
        this.presentCallback = this.OnPresent;
        this.destroyEffectRuntimeCallback = runtime => this.RecordEvent(ReShadeObservedEvent.DestroyEffectRuntime, runtime);

        this.callbackPointers =
        [
            Marshal.GetFunctionPointerForDelegate(this.initEffectRuntimeCallback),
            Marshal.GetFunctionPointerForDelegate(this.reloadedEffectsCallback),
            Marshal.GetFunctionPointerForDelegate(this.beginEffectsCallback),
            Marshal.GetFunctionPointerForDelegate(this.finishEffectsCallback),
            Marshal.GetFunctionPointerForDelegate(this.setCurrentPresetPathCallback),
            Marshal.GetFunctionPointerForDelegate(this.presentCallback),
            Marshal.GetFunctionPointerForDelegate(this.destroyEffectRuntimeCallback),
        ];

        PluginServices.Log.Information(
            "ReShade event bridge callbacks allocated: InitEffectRuntime={InitEffectRuntime}, ReloadedEffects={ReloadedEffects}, BeginEffects={BeginEffects}, FinishEffects={FinishEffects}, SetCurrentPresetPath={SetCurrentPresetPath}",
            FormatPointer(this.callbackPointers[0]),
            FormatPointer(this.callbackPointers[1]),
            FormatPointer(this.callbackPointers[2]),
            FormatPointer(this.callbackPointers[3]),
            FormatPointer(this.callbackPointers[4]));
    }

    private void InstallModuleResolverHookUnsafe(ProcessModule reShadeModule)
    {
        this.moduleResolverDetour = this.GetModuleHandleExWDetour;
        this.moduleResolverHook = PluginServices.GameInteropProvider.HookFromImport(
            reShadeModule,
            "kernel32.dll",
            "GetModuleHandleExW",
            0,
            this.moduleResolverDetour);
        this.moduleResolverHook.Enable();

        PluginServices.Log.Information(
            "ReShade GetModuleHandleExW import hook enabled: Address={Address}, Backend={Backend}",
            FormatPointer(this.moduleResolverHook.Address),
            this.moduleResolverHook.BackendName);
    }

    private void InstallModulePathHookUnsafe(ProcessModule reShadeModule)
    {
        this.modulePathDetour = this.GetModuleFileNameWDetour;
        this.modulePathHook = PluginServices.GameInteropProvider.HookFromImport(
            reShadeModule,
            "kernel32.dll",
            "GetModuleFileNameW",
            0,
            this.modulePathDetour);
        this.modulePathHook.Enable();

        PluginServices.Log.Information(
            "ReShade GetModuleFileNameW import hook enabled: Address={Address}, Backend={Backend}, AddonModulePath={AddonModulePath}",
            FormatPointer(this.modulePathHook.Address),
            this.modulePathHook.BackendName,
            this.addonModulePath ?? "<addon-module-path-null>");
    }

    private void RegisterEventsUnsafe()
    {
        this.RegisterEventUnsafe(ReShadeAddonEvent.InitEffectRuntime, this.callbackPointers[0], nameof(ReShadeAddonEvent.InitEffectRuntime));
        this.RegisterEventUnsafe(ReShadeAddonEvent.ReShadeReloadedEffects, this.callbackPointers[1], nameof(ReShadeAddonEvent.ReShadeReloadedEffects));
        this.RegisterEventUnsafe(ReShadeAddonEvent.ReShadeBeginEffects, this.callbackPointers[2], nameof(ReShadeAddonEvent.ReShadeBeginEffects));
        this.RegisterEventUnsafe(ReShadeAddonEvent.ReShadeFinishEffects, this.callbackPointers[3], nameof(ReShadeAddonEvent.ReShadeFinishEffects));
        this.RegisterEventUnsafe(ReShadeAddonEvent.ReShadeSetCurrentPresetPath, this.callbackPointers[4], nameof(ReShadeAddonEvent.ReShadeSetCurrentPresetPath));
        this.RegisterEventUnsafe(ReShadeAddonEvent.ReShadePresent, this.callbackPointers[5], nameof(ReShadeAddonEvent.ReShadePresent));
        this.RegisterEventUnsafe(ReShadeAddonEvent.DestroyEffectRuntime, this.callbackPointers[6], nameof(ReShadeAddonEvent.DestroyEffectRuntime));
    }

    private void RegisterEventUnsafe(ReShadeAddonEvent eventId, nint callbackPointer, string eventName)
    {
        this.exports.RegisterEvent(eventId, callbackPointer);
        this.registeredEvents.Add(new RegisteredReShadeEvent(eventId, callbackPointer, eventName));
        PluginServices.Log.Information(
            "ReShadeRegisterEvent completed: Event={EventName}, EventId={EventId}, Callback={Callback}",
            eventName,
            (uint)eventId,
            FormatPointer(callbackPointer));
    }

    private void StopUnsafe()
    {
        Volatile.Write(ref this.activePresetPathCallback, null);
        Volatile.Write(ref this.lastPresetPath, null);
        var pendingRequest = Interlocked.Exchange(ref this.pendingPostEffectsCaptureRequest, null);
        pendingRequest?.TryCancel();
        Interlocked.Exchange(ref this.pendingRecovery, null)?.Completion.TrySetCanceled();

        foreach (var registeredEvent in this.registeredEvents.AsEnumerable().Reverse())
        {
            try
            {
                if (this.exports.UnregisterEvent is not null)
                {
                    this.exports.UnregisterEvent(registeredEvent.EventId, registeredEvent.CallbackPointer);
                    PluginServices.Log.Information(
                        "ReShadeUnregisterEvent completed: Event={EventName}, EventId={EventId}, Callback={Callback}",
                        registeredEvent.EventName,
                        (uint)registeredEvent.EventId,
                        FormatPointer(registeredEvent.CallbackPointer));
                }
            }
            catch (Exception ex)
            {
                PluginServices.Log.Warning(ex, "ReShadeUnregisterEvent failed: Event={EventName}", registeredEvent.EventName);
            }
        }

        this.registeredEvents.Clear();

        if (this.addonRegistered)
        {
            try
            {
                this.exports.UnregisterAddon(this.addonModuleHandle);
                PluginServices.Log.Information("ReShadeUnregisterAddon completed: AddonModuleHandle={AddonModuleHandle}", FormatPointer(this.addonModuleHandle));
            }
            catch (Exception ex)
            {
                PluginServices.Log.Warning(ex, "ReShadeUnregisterAddon failed.");
            }
        }

        this.addonRegistered = false;

        this.DisposeModuleResolverHookUnsafe();
        this.DisposeModulePathHookUnsafe();

        this.moduleResolverHook = null;
        this.modulePathHook = null;
        this.moduleResolverDetour = null;
        this.modulePathDetour = null;
        this.initEffectRuntimeCallback = null;
        this.reloadedEffectsCallback = null;
        this.beginEffectsCallback = null;
        this.finishEffectsCallback = null;
        this.setCurrentPresetPathCallback = null;
        this.presentCallback = null;
        this.destroyEffectRuntimeCallback = null;
        this.callbackPointers = [];
        this.exports = default;
        this.active = false;
        this.addonModuleHandle = nint.Zero;
        this.addonModulePath = null;
        this.reShadeModuleName = null;
        this.reShadeModulePath = null;
        this.reShadeModuleBase = nint.Zero;
        this.startedAtUtc = null;
        this.lastActiveDofName = null;
        this.lastEffectsEnabled = null;
        this.lastEnabledTechniqueCount = null;
        this.lastRuntimeVersion = null;
        this.lastMeasuredFocus = null;
        Interlocked.Exchange(ref this.runtimeInspectionDirty, 0);
        Interlocked.Exchange(ref this.lastRuntimePollTickMs, 0);
    }

    private int GetModuleHandleExWDetour(uint dwFlags, ushort* lpModuleName, nint* phModule)
    {
        try
        {
            var requestedAddress = (nint)lpModuleName;
            if ((dwFlags & GetModuleHandleExFlagFromAddress) != 0 &&
                (dwFlags & GetModuleHandleExFlagUnchangedRefcount) != 0 &&
                ReShadeEventBridgeModuleResolver.ShouldResolve(requestedAddress, this.addonModuleHandle, this.callbackPointers))
            {
                *phModule = this.addonModuleHandle;
                var hitCount = Interlocked.Increment(ref this.moduleResolverHitCount);
                if (ReShadeEventBridgeLogPolicy.ShouldLogModuleResolverHit(hitCount))
                {
                    PluginServices.Log.Debug(
                        "ReShade GetModuleHandleExW addon module resolved: HitCount={HitCount}, RequestedAddress={RequestedAddress}, AddonModuleHandle={AddonModuleHandle}",
                        hitCount,
                        FormatPointer(requestedAddress),
                        FormatPointer(this.addonModuleHandle));
                }

                return 1;
            }
        }
        catch (Exception ex)
        {
            PluginServices.Log.Warning(ex, "ReShade GetModuleHandleExW detour failed before calling original.");
        }

        return this.moduleResolverHook?.Original(dwFlags, lpModuleName, phModule) ?? 0;
    }

    private uint GetModuleFileNameWDetour(nint hModule, char* lpFilename, uint nSize)
    {
        try
        {
            if (hModule == this.addonModuleHandle && !string.IsNullOrEmpty(this.addonModulePath))
            {
                var copied = CopyStringToBuffer(this.addonModulePath, lpFilename, nSize);
                PluginServices.Log.Debug(
                    "ReShade GetModuleFileNameW addon module path resolved: AddonModuleHandle={AddonModuleHandle}, AddonModulePath={AddonModulePath}, CopiedLength={CopiedLength}",
                    FormatPointer(this.addonModuleHandle),
                    this.addonModulePath,
                    copied);
                return copied;
            }
        }
        catch (Exception ex)
        {
            PluginServices.Log.Warning(ex, "ReShade GetModuleFileNameW detour failed before calling original.");
        }

        return this.modulePathHook?.Original(hModule, lpFilename, nSize) ?? 0;
    }

    private void OnSetCurrentPresetPath(nint runtime, byte* path)
    {
        string? rawPresetPath = null;
        string? logPresetPath;
        try
        {
            rawPresetPath = path is null ? null : Marshal.PtrToStringUTF8((nint)path);
            logPresetPath = rawPresetPath ?? "<null>";
        }
        catch (Exception ex)
        {
            logPresetPath = $"<preset-path-error:{ex.GetType().Name}>";
        }

        Volatile.Write(ref this.lastPresetPath, rawPresetPath);
        var callback = Volatile.Read(ref this.activePresetPathCallback);
        try
        {
            callback?.Invoke(rawPresetPath);
        }
        catch (Exception ex)
        {
            PluginServices.Log.Warning(ex, "ReShade preset path callback failed.");
        }

        this.RecordEvent(ReShadeObservedEvent.ReShadeSetCurrentPresetPath, runtime, $"PresetPath={logPresetPath}");
    }

    private void RecordBeginEffectsEvent(nint runtime, nint commandList, ulong rtv, ulong rtvSrgb)
    {
        this.RecordEvent(
            ReShadeObservedEvent.ReShadeBeginEffects,
            runtime,
            $"CommandList={FormatPointer(commandList)}, Rtv=0x{rtv:X}, RtvSrgb=0x{rtvSrgb:X}");

        this.TryStagePreEffectsRawCapture(runtime, rtv, rtvSrgb);
    }

    private void TryStagePreEffectsRawCapture(nint runtime, ulong rtv, ulong rtvSrgb)
    {
        try
        {
            var request = Volatile.Read(ref this.pendingPostEffectsCaptureRequest);
            if (request is null || !request.ShouldCopyPreEffectsFrame)
                return;

            if (rtv == 0 && rtvSrgb == 0)
                return;

            if (this.dofRuntimeApiSupported && !ReShadeRuntimeDofReader.MatchesWindow(runtime, request.ExpectedWindow))
                return;

            var primaryRtv = rtv != 0 ? rtv : rtvSrgb;
            var fallbackRtv = rtv != 0 ? rtvSrgb : 0UL;
            var dimensions = ReShadePostEffectsTextureCopier.GetDimensions(primaryRtv);
            if (request.ExpectedTexture is { } expected && !expected.Matches(dimensions.Width, dimensions.Height))
                return;

            var copied = this.CopyPostEffectsTexture(primaryRtv, fallbackRtv, request.Region, request.ExpectedTexture, out _);
            if (copied is null)
                return;

            D3D11ShaderResourceTextureWrap? rawTexture = copied.Value.Texture;
            try
            {
                request.StagePreEffectsCandidate(runtime, rawTexture);
                rawTexture = null; // Ownership transferred to request (or disposed by request).
            }
            finally
            {
                rawTexture?.Dispose();
            }
        }
        catch (Exception ex)
        {
            // Never allow an exception to escape a native ReShade callback.
            PluginServices.Log?.Warning(ex, "ReShade begin_effects raw copy staging failed.");
        }
    }

    private void RecordFinishEffectsEvent(nint runtime, nint commandList, ulong rtv, ulong rtvSrgb)
    {
        this.lastFinishEffectsRtvDescription = $"View={FormatPointer(rtv)}";
        this.lastFinishEffectsRtvSrgbDescription = $"View={FormatPointer(rtvSrgb)}";

        this.RecordEvent(
            ReShadeObservedEvent.ReShadeFinishEffects,
            runtime,
            $"CommandList={FormatPointer(commandList)}, Rtv=0x{rtv:X}, RtvSrgb=0x{rtvSrgb:X}");

        this.TryCompletePostEffectsCapture(runtime, rtv, rtvSrgb);
        var recovery = Volatile.Read(ref this.pendingRecovery);
        if (recovery is not null && (rtv != 0 || rtvSrgb != 0))
        {
            try
            {
                if (this.dofRuntimeApiSupported && !ReShadeRuntimeDofReader.MatchesWindow(runtime, recovery.Window))
                    return;
                var size = ReShadePostEffectsTextureCopier.GetDimensions(rtv != 0 ? rtv : rtvSrgb);
                recovery.Observe(runtime, size.Width, size.Height, Stopwatch.GetElapsedTime(0));
            }
            catch (Exception ex) { recovery.Completion.TrySetException(ex); }
        }
    }

    private void OnPresent(nint runtime)
    {
        try
        {
            if (!this.dofRuntimeApiSupported)
                return;

            var request = Volatile.Read(ref this.pendingPostEffectsCaptureRequest);
            if (request is not null && ReShadeRuntimeDofReader.MatchesWindow(runtime, request.ExpectedWindow))
            {
                if (!ReShadeRuntimeDofReader.EffectsEnabled(runtime))
                {
                    lock (this.gate)
                        this.lastEffectsEnabled = false;
                    if (ReferenceEquals(Interlocked.CompareExchange(ref this.pendingPostEffectsCaptureRequest, null, request), request))
                    {
                        Volatile.Write(ref this.activePresetPathCallback, null);
                        request.TrySetException(new ReShadeEffectsDisabledException());
                    }
                }

                return;
            }

            var recovery = Volatile.Read(ref this.pendingRecovery);
            if (recovery is not null && ReShadeRuntimeDofReader.MatchesWindow(runtime, recovery.Window))
            {
                if (!ReShadeRuntimeDofReader.EffectsEnabled(runtime))
                {
                    lock (this.gate)
                        this.lastEffectsEnabled = false;
                    if (ReferenceEquals(Interlocked.CompareExchange(ref this.pendingRecovery, null, recovery), recovery))
                        Volatile.Write(ref this.activePresetPathCallback, null);
                    recovery.CompleteEffectsDisabled();
                }

                return;
            }

            var nowMs = (long)Stopwatch.GetElapsedTime(0).TotalMilliseconds;
            var dirty = Volatile.Read(ref this.runtimeInspectionDirty) != 0;
            var lastPollMs = Interlocked.Read(ref this.lastRuntimePollTickMs);
            if (!dirty && nowMs - lastPollMs < 500)
                return;

            Interlocked.Exchange(ref this.lastRuntimePollTickMs, nowMs);
            var effectsEnabled = ReShadeRuntimeDofReader.EffectsEnabled(runtime);
            if (!effectsEnabled)
            {
                lock (this.gate)
                    this.lastEffectsEnabled = false;
                Interlocked.Exchange(ref this.runtimeInspectionDirty, 0);
                return;
            }

            bool needsProfileRead;
            lock (this.gate)
                needsProfileRead = dirty || this.lastEffectsEnabled != true || this.lastEnabledTechniqueCount is null;

            if (!needsProfileRead)
                return;

            var profile = ReShadeRuntimeDofReader.Read(runtime);
            if (profile.Loading)
            {
                Interlocked.Exchange(ref this.runtimeInspectionDirty, 1);
                return;
            }

            this.UpdateRuntimeProfileObservation(profile, effectsEnabled: true);
            Interlocked.Exchange(ref this.runtimeInspectionDirty, 0);
        }
        catch (Exception ex)
        {
            PluginServices.Log.Warning(ex, "Could not inspect ReShade effects state.");
        }
    }

    private void UpdateRuntimeProfileObservation(ReShadeDofProfile profile, bool effectsEnabled)
    {
        lock (this.gate)
        {
            this.lastEffectsEnabled = effectsEnabled;
            if (!profile.Loading && profile.Available)
            {
                this.lastActiveDofName = profile.Effects.Length > 0
                    ? string.Join(" + ", profile.Effects.Select(e => e.Name).Distinct())
                    : null;
                this.lastEnabledTechniqueCount = profile.ActiveTechniques.Count;
            }
        }
    }

    private void RecordMeasuredFocus(float? measuredFocus)
    {
        if (measuredFocus is not { } focus || !float.IsFinite(focus))
            return;

        lock (this.gate)
            this.lastMeasuredFocus = focus;
    }

    private void TryCompletePostEffectsCapture(nint runtime, ulong rtv, ulong rtvSrgb)
    {
        var request = Volatile.Read(ref this.pendingPostEffectsCaptureRequest);
        if (request is null)
            return;
        if (rtv == 0 && rtvSrgb == 0)
            return;

        try
        {
            var now = Stopwatch.GetElapsedTime(0);
            if (this.dofRuntimeApiSupported && !ReShadeRuntimeDofReader.MatchesWindow(runtime, request.ExpectedWindow))
                return;
            var dimensions = ReShadePostEffectsTextureCopier.GetDimensions(rtv != 0 ? rtv : rtvSrgb);
            if (request.ExpectedTexture is { } expected && !expected.Matches(dimensions.Width, dimensions.Height))
            {
                request.RecordTextureSizeMismatch(dimensions.Width, dimensions.Height);
                request.Invalidate(runtime, now);
                return;
            }
            if (request.ObserveFrame(runtime, now,
                () =>
                {
                    if (!this.dofRuntimeApiSupported)
                        return ReShadeDofProfile.Unsupported;
                    var profile = ReShadeRuntimeDofReader.Read(runtime);
                    this.UpdateRuntimeProfileObservation(profile, effectsEnabled: true);
                    return profile;
                },
                () => this.CopyCaptureFrame(request, rtv, rtvSrgb)))
            {
                this.ClearPendingPostEffectsCaptureRequest(request);
                Interlocked.Increment(ref this.postEffectsCaptureCompletedCount);
                var snapshot = request.LastReadinessSnapshot;
                this.RecordMeasuredFocus(snapshot?.MeasuredFocus);
                PluginServices.Log.Information(
                    "Verified ReShade post-effects capture completed: Frames={Frames}, ActiveDof={ActiveDof}, MeasuredFocus={MeasuredFocus}, EarlyLocking={EarlyLocking}.",
                    snapshot?.CurrentFrames ?? 0,
                    snapshot?.ActiveDofName ?? "<none/fallback>",
                    snapshot?.MeasuredFocus?.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture) ?? "<none>",
                    snapshot?.IsEarlyLocking ?? false);
            }
            else if (!request.Task.IsCompleted && request.LastReadinessSnapshot is { } snap)
            {
                this.RecordMeasuredFocus(snap.MeasuredFocus);
                if (!snap.Loading && request.TryMarkInitialProfileLogged())
                {
                    PluginServices.Log.Information(
                        "ReShade capture readiness initialized: ActiveDof={ActiveDof}, TargetFrames={TargetFrames}, CleanCaptureFrames={CleanCaptureFrames}.",
                        snap.ActiveDofName ?? "<none/fallback>",
                        snap.TargetFrames,
                        request.CleanCaptureFrames);
                }
                else if (request.TryMarkPeriodicDiagnosticLog(now, TimeSpan.FromSeconds(5)))
                {
                    PluginServices.Log.Debug(
                        "ReShade capture wait status: Frames={CurrentFrames}/{TargetFrames}, Stable={StableSamples}/{RequiredStableSamples}, Focus={MeasuredFocus}, CleanGate={CleanGate}, Reason={Reason}",
                        snap.CurrentFrames,
                        snap.TargetFrames,
                        snap.StableSamples,
                        snap.RequiredStableSamples,
                        snap.MeasuredFocus?.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture) ?? "<none>",
                        request.InCleanCaptureGate,
                        snap.Reason);
                }
            }
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(Interlocked.CompareExchange(ref this.pendingPostEffectsCaptureRequest, null, request), request))
                return;

            Volatile.Write(ref this.activePresetPathCallback, null);
            this.lastPostEffectsCaptureError = $"{ex.GetType().Name}: {ex.Message}";
            request.TrySetException(ex);
            PluginServices.Log.Warning(ex, "ReShade post-effects capture request failed.");
        }
    }

    private D3D11ShaderResourceTextureWrap? CopyCaptureFrame(ReShadePostEffectsCaptureRequest request, ulong rtv, ulong rtvSrgb)
    {
        var result = this.CopyPostEffectsTexture(rtv, rtvSrgb, request.Region, request.ExpectedTexture, out var skipped);
        if (result is null)
        {
            if (skipped is { } mismatch)
                request.RecordTextureSizeMismatch(mismatch.ActualWidth, mismatch.ActualHeight);
            return null;
        }
        this.lastFinishEffectsRtvDescription = result.Value.PrimaryInspection?.ToString() ?? this.lastFinishEffectsRtvDescription;
        this.lastFinishEffectsRtvSrgbDescription = result.Value.SrgbInspection?.ToString() ?? this.lastFinishEffectsRtvSrgbDescription;
        return result.Value.Texture;
    }

    private PostEffectsCopyResult? CopyPostEffectsTexture(
        ulong rtv,
        ulong rtvSrgb,
        CaptureRegion? region,
        ReShadePostEffectsCaptureTarget? expectedTexture,
        out ReShadePostEffectsCaptureSkip? skipped)
    {
        skipped = null;
        ReShadeResourceViewInspection? primaryInspection = null;
        try
        {
            var result = ReShadePostEffectsTextureCopier.CopyToShaderResourceTexture(rtv, region, expectedTexture);
            return new PostEffectsCopyResult(result.Texture, result.Inspection, SrgbInspection: null);
        }
        catch (ReShadePostEffectsTextureSizeMismatchException ex) when (rtvSrgb != 0 && rtvSrgb != rtv)
        {
            try
            {
                var result = ReShadePostEffectsTextureCopier.CopyToShaderResourceTexture(rtvSrgb, region, expectedTexture);
                return new PostEffectsCopyResult(result.Texture, PrimaryInspection: null, result.Inspection);
            }
            catch (ReShadePostEffectsTextureSizeMismatchException srgbEx)
            {
                skipped = new ReShadePostEffectsCaptureSkip(
                    srgbEx.ActualWidth,
                    srgbEx.ActualHeight,
                    $"{ex.Message}; {srgbEx.Message}");
                return null;
            }
        }
        catch (ReShadePostEffectsTextureSizeMismatchException ex)
        {
            skipped = new ReShadePostEffectsCaptureSkip(ex.ActualWidth, ex.ActualHeight, ex.Message);
            return null;
        }
        catch (Exception ex) when (rtvSrgb != 0 && rtvSrgb != rtv)
        {
            primaryInspection = ReShadeResourceViewInspection.Failure(rtv, $"{ex.GetType().Name}: {ex.Message}");
            Interlocked.Increment(ref this.resourceViewInspectionFailureCount);
            try
            {
                var result = ReShadePostEffectsTextureCopier.CopyToShaderResourceTexture(rtvSrgb, region, expectedTexture);
                return new PostEffectsCopyResult(result.Texture, primaryInspection, result.Inspection);
            }
            catch (ReShadePostEffectsTextureSizeMismatchException srgbEx)
            {
                skipped = new ReShadePostEffectsCaptureSkip(srgbEx.ActualWidth, srgbEx.ActualHeight, srgbEx.Message);
                return null;
            }
        }
    }

    private void RecordEvent(ReShadeObservedEvent eventType, nint runtime, string? detail = null)
    {
        try
        {
            if (eventType is ReShadeObservedEvent.InitEffectRuntime or ReShadeObservedEvent.DestroyEffectRuntime or ReShadeObservedEvent.ReShadeReloadedEffects or ReShadeObservedEvent.ReShadeSetCurrentPresetPath)
            {
                Volatile.Read(ref this.pendingPostEffectsCaptureRequest)?.Invalidate(runtime, Stopwatch.GetElapsedTime(0));
                Volatile.Read(ref this.pendingRecovery)?.Invalidate(runtime);
                Interlocked.Exchange(ref this.runtimeInspectionDirty, 1);
            }
            var total = Interlocked.Increment(ref this.totalEventCount);
            switch (eventType)
            {
                case ReShadeObservedEvent.InitEffectRuntime:
                    Interlocked.Exchange(ref this.lastInitEffectRuntimeSequence, total);
                    break;
                case ReShadeObservedEvent.ReShadeReloadedEffects:
                    Interlocked.Exchange(ref this.lastReloadedEffectsSequence, total);
                    break;
                case ReShadeObservedEvent.ReShadeFinishEffects:
                    Interlocked.Exchange(ref this.lastFinishEffectsSequence, total);
                    break;
                case ReShadeObservedEvent.ReShadeSetCurrentPresetPath:
                    Interlocked.Exchange(ref this.lastSetCurrentPresetPathSequence, total);
                    break;
            }

            var eventCount = eventType switch
            {
                ReShadeObservedEvent.InitEffectRuntime => Interlocked.Increment(ref this.initEffectRuntimeCount),
                ReShadeObservedEvent.ReShadeReloadedEffects => Interlocked.Increment(ref this.reloadedEffectsCount),
                ReShadeObservedEvent.ReShadeBeginEffects => Interlocked.Increment(ref this.beginEffectsCount),
                ReShadeObservedEvent.ReShadeFinishEffects => Interlocked.Increment(ref this.finishEffectsCount),
                ReShadeObservedEvent.ReShadeSetCurrentPresetPath => Interlocked.Increment(ref this.setCurrentPresetPathCount),
                _ => 0,
            };
            var now = DateTimeOffset.UtcNow;
            Interlocked.Exchange(ref this.lastEventUnixMs, now.ToUnixTimeMilliseconds());
            this.lastEventName = eventType.ToString();

            if (ShouldLogObservedEvent(eventType, eventCount))
            {
                PluginServices.Log.Information(
                    "ReShade event received: Event={EventName}, EventCount={EventCount}, TotalEventCount={TotalEventCount}, Runtime={Runtime}, Detail={Detail}",
                    eventType,
                    eventCount,
                    total,
                    FormatPointer(runtime),
                    detail ?? "<none>");
            }
        }
        catch (Exception ex)
        {
            PluginServices.Log.Warning(ex, "ReShade event callback failed: Event={EventName}", eventType);
        }
    }

    private static bool ShouldLogObservedEvent(ReShadeObservedEvent eventType, long eventCount)
    {
        return eventType is ReShadeObservedEvent.ReShadeBeginEffects or ReShadeObservedEvent.ReShadeFinishEffects
            ? ReShadeEventBridgeLogPolicy.ShouldLogHighFrequencyEvent(eventCount)
            : ReShadeEventBridgeLogPolicy.ShouldLogLowFrequencyEvent(eventCount);
    }

    private void ResetCountersUnsafe()
    {
        this.lastEventName = null;
        Interlocked.Exchange(ref this.totalEventCount, 0);
        Interlocked.Exchange(ref this.initEffectRuntimeCount, 0);
        Interlocked.Exchange(ref this.reloadedEffectsCount, 0);
        Interlocked.Exchange(ref this.beginEffectsCount, 0);
        Interlocked.Exchange(ref this.finishEffectsCount, 0);
        Interlocked.Exchange(ref this.setCurrentPresetPathCount, 0);
        Interlocked.Exchange(ref this.lastEventUnixMs, 0);
        Interlocked.Exchange(ref this.lastInitEffectRuntimeSequence, 0);
        Interlocked.Exchange(ref this.lastReloadedEffectsSequence, 0);
        Interlocked.Exchange(ref this.lastFinishEffectsSequence, 0);
        Interlocked.Exchange(ref this.lastSetCurrentPresetPathSequence, 0);
        Interlocked.Exchange(ref this.moduleResolverHitCount, 0);
        Interlocked.Exchange(ref this.resourceViewInspectionFailureCount, 0);
        Interlocked.Exchange(ref this.postEffectsCaptureCompletedCount, 0);
        this.lastFinishEffectsRtvDescription = null;
        this.lastFinishEffectsRtvSrgbDescription = null;
        this.lastPostEffectsCaptureError = null;
    }

    private string BuildStatusTextUnsafe(string header)
    {
        var lastEventMs = Interlocked.Read(ref this.lastEventUnixMs);
        var sb = new StringBuilder();
        sb.AppendLine(header);
        sb.AppendLine($"Active={this.active}");
        sb.AppendLine($"AddonRegistered={this.addonRegistered}");
        sb.AppendLine($"StartedUtc={this.startedAtUtc?.ToString("O") ?? "<none>"}");
        sb.AppendLine($"ReShadeModule={this.reShadeModuleName ?? "<none>"}");
        sb.AppendLine($"ReShadeModulePath={this.reShadeModulePath ?? "<none>"}");
        sb.AppendLine($"ReShadeModuleBase={FormatPointer(this.reShadeModuleBase)}");
        sb.AppendLine($"AddonModuleHandle={FormatPointer(this.addonModuleHandle)}");
        sb.AppendLine($"AddonModulePath={this.addonModulePath ?? "<none>"}");
        sb.AppendLine($"ModulePathHook={(this.modulePathHook is null ? "<none>" : $"{this.modulePathHook.BackendName}, Enabled={this.modulePathHook.IsEnabled}")}");
        sb.AppendLine($"ModuleResolverHook={(this.moduleResolverHook is null ? "<none>" : $"{this.moduleResolverHook.BackendName}, Enabled={this.moduleResolverHook.IsEnabled}")}");
        sb.AppendLine($"ModuleResolverHitCount={Interlocked.Read(ref this.moduleResolverHitCount)}");
        sb.AppendLine($"RegisteredEvents={string.Join(",", this.registeredEvents.Select(item => item.EventName))}");
        sb.AppendLine($"TotalEventCount={Interlocked.Read(ref this.totalEventCount)}");
        sb.AppendLine($"InitEffectRuntimeCount={Interlocked.Read(ref this.initEffectRuntimeCount)}");
        sb.AppendLine($"ReShadeReloadedEffectsCount={Interlocked.Read(ref this.reloadedEffectsCount)}");
        sb.AppendLine($"ReShadeBeginEffectsCount={Interlocked.Read(ref this.beginEffectsCount)}");
        sb.AppendLine($"ReShadeFinishEffectsCount={Interlocked.Read(ref this.finishEffectsCount)}");
        sb.AppendLine($"ReShadeSetCurrentPresetPathCount={Interlocked.Read(ref this.setCurrentPresetPathCount)}");
        sb.AppendLine($"ResourceViewInspectionFailureCount={Interlocked.Read(ref this.resourceViewInspectionFailureCount)}");
        sb.AppendLine($"LastFinishEffectsRtv={this.lastFinishEffectsRtvDescription ?? "<none>"}");
        sb.AppendLine($"LastFinishEffectsRtvSrgb={this.lastFinishEffectsRtvSrgbDescription ?? "<none>"}");
        sb.AppendLine($"PostEffectsCapturePending={this.pendingPostEffectsCaptureRequest is not null}");
        sb.AppendLine($"PostEffectsCaptureCompletedCount={Interlocked.Read(ref this.postEffectsCaptureCompletedCount)}");
        sb.AppendLine($"LastPostEffectsCaptureError={this.lastPostEffectsCaptureError ?? "<none>"}");
        sb.AppendLine($"LastEventName={this.lastEventName ?? "<none>"}");
        sb.AppendLine($"LastEventUtc={(lastEventMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(lastEventMs).ToString("O") : "<none>")}");
        return sb.ToString();
    }

    private static string FormatPointer(nint pointer)
    {
        return $"0x{pointer.ToInt64():X}";
    }

    private static string FormatPointer(ulong pointer)
    {
        return $"0x{pointer:X}";
    }

    private static uint CopyStringToBuffer(string value, char* destination, uint destinationLength)
    {
        if (destination is null || destinationLength == 0)
            return 0;

        var length = Math.Min(value.Length, (int)destinationLength - 1);
        for (var i = 0; i < length; i++)
            destination[i] = value[i];

        destination[length] = '\0';
        return (uint)length;
    }

    private void DisposeModuleResolverHookUnsafe()
    {
        if (this.moduleResolverHook is null)
            return;

        try
        {
            if (this.moduleResolverHook.IsEnabled)
                this.moduleResolverHook.Disable();

            this.moduleResolverHook.Dispose();
            PluginServices.Log.Information("ReShade GetModuleHandleExW import hook disposed.");
        }
        catch (Exception ex)
        {
            PluginServices.Log.Warning(ex, "ReShade GetModuleHandleExW import hook disposal failed.");
        }
    }

    private void DisposeModulePathHookUnsafe()
    {
        if (this.modulePathHook is null)
            return;

        try
        {
            if (this.modulePathHook.IsEnabled)
                this.modulePathHook.Disable();

            this.modulePathHook.Dispose();
            PluginServices.Log.Information("ReShade GetModuleFileNameW import hook disposed.");
        }
        catch (Exception ex)
        {
            PluginServices.Log.Warning(ex, "ReShade GetModuleFileNameW import hook disposal failed.");
        }
    }

    private readonly record struct RegisteredReShadeEvent(ReShadeAddonEvent EventId, nint CallbackPointer, string EventName);

    private readonly struct ReShadeExports(
        delegate* unmanaged<nint, uint, bool> registerAddon,
        delegate* unmanaged<nint, void> unregisterAddon,
        delegate* unmanaged<ReShadeAddonEvent, nint, void> registerEvent,
        delegate* unmanaged<ReShadeAddonEvent, nint, void> unregisterEvent)
    {
        public readonly delegate* unmanaged<nint, uint, bool> RegisterAddon = registerAddon;

        public readonly delegate* unmanaged<nint, void> UnregisterAddon = unregisterAddon;

        public readonly delegate* unmanaged<ReShadeAddonEvent, nint, void> RegisterEvent = registerEvent;

        public readonly delegate* unmanaged<ReShadeAddonEvent, nint, void> UnregisterEvent = unregisterEvent;
    }

    private enum ReShadeAddonEvent : uint
    {
        InitEffectRuntime = 9,
        DestroyEffectRuntime = 10,
        ReShadeBeginEffects = 76,
        ReShadeFinishEffects = 77,
        ReShadeReloadedEffects = 78,
        ReShadeSetCurrentPresetPath = 84,
        ReShadePresent = 75,
    }

    private enum ReShadeObservedEvent
    {
        InitEffectRuntime,
        DestroyEffectRuntime,
        ReShadeBeginEffects,
        ReShadeFinishEffects,
        ReShadeReloadedEffects,
        ReShadeSetCurrentPresetPath,
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void EffectRuntimeCallback(nint runtime);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void EffectsCallback(nint runtime, nint commandList, ulong rtv, ulong rtvSrgb);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PresetPathCallback(nint runtime, byte* path);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int GetModuleHandleExWDelegate(uint dwFlags, ushort* lpModuleName, nint* phModule);

    private delegate uint GetModuleFileNameWDelegate(nint hModule, char* lpFilename, uint nSize);

    private readonly record struct PostEffectsCopyResult(
        D3D11ShaderResourceTextureWrap Texture,
        ReShadeResourceViewInspection? PrimaryInspection,
        ReShadeResourceViewInspection? SrgbInspection);
}
