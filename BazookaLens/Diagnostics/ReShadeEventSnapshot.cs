namespace BazookaLens.Diagnostics;

internal readonly record struct ReShadeEventSnapshot(
    long InitEffectRuntime,
    long ReloadedEffects,
    long FinishEffects,
    long SetCurrentPresetPath,
    long LastInitEffectRuntimeSequence,
    long LastReloadedEffectsSequence,
    long LastFinishEffectsSequence,
    long LastSetCurrentPresetPathSequence);
