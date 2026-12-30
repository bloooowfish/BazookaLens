namespace BazookaLens.Diagnostics;

internal enum ReShadeUiMode
{
    ViewportOnly,
    DetectedIdle,
    PostEffectsDofActive,
    PostEffectsNoDof,
    PostEffectsDisabled,
    PostEffectsFallback,
}

internal sealed record ReShadeUiStatus(
    ReShadeUiMode Mode,
    string ShortLabel,
    string DetailTooltip);

internal sealed record ReShadeDiagnosticsSnapshot(
    bool BridgeActive,
    bool RuntimeDetected,
    bool DofRuntimeApiSupported,
    string? RuntimeVersion,
    string? PresetPath,
    string? ActiveDofName,
    bool? EffectsEnabled,
    int? EnabledTechniqueCount,
    float? LastMeasuredFocus,
    ReShadeUiStatus UiStatus);
