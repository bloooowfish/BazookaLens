namespace BazookaLens.Diagnostics;

internal enum ReShadeUiMode
{
    ViewportOnly,
    DetectedIdle,
    PostEffectsAutoDof,
    PostEffectsFallback,
}

internal sealed record ReShadeUiStatus(
    ReShadeUiMode Mode,
    string ShortLabel,
    string DetailTooltip);
