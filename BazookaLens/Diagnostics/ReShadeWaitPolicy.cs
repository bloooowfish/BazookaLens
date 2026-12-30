using System;
using System.Collections.Generic;

namespace BazookaLens.Diagnostics;

internal enum ReShadeWaitPolicy
{
    Fast = 0,
    Auto = 1,
    Long = 2,
}

internal static class ReShadeStatelessTechniqueCatalog
{
    // Conservative whitelist of single-frame, stateless color/sharpen/tonemap/mask techniques.
    // Temporal, depth-accumulating, bloom, eye-adaptation, AO, RTGI, and DOF shaders are intentionally excluded.
    private static readonly HashSet<string> StatelessTechniques = new(StringComparer.OrdinalIgnoreCase)
    {
        "Color",
        "Levels",
        "LevelsPlus",
        "Curves",
        "LUT",
        "MultiLUT",
        "LiftGammaGain",
        "Vibrance",
        "Clarity",
        "Clarity2",
        "Technicolor",
        "Technicolor2",
        "Tonemap",
        "LumaSharpen",
        "CAS",
        "AMD_FidelityFX_CAS",
        "AdaptiveSharpen",
        "Vignette",
        "Border",
        "Tint",
        "DPX",
        "Sepia",
        "Monochrome",
        "Daltonize",
        "FakeHDR",
        "HDR",
        "ColorMatrix",
        "FilmicPass",
        "FilmicAnamorphSharpen",
        "Deband",
        "CA",
        "ChromaticAberration",
        "Prism",
        "Smart_Sharp",
        "SurfaceSharpen",
        "Colorfulness",
        "Colourfulness",
        "qUINT_sharp",
        "qUINT_lightroom",
        "qUINT_deband",
        "KeepUI",
        "RestoreUI",
        "FFKeepUI",
        "FFRestoreUI",
    };

    public static bool IsStateless(string? techniqueName)
    {
        if (string.IsNullOrWhiteSpace(techniqueName))
            return false;

        return StatelessTechniques.Contains(techniqueName.Trim());
    }

    public static bool AreAllStateless(IReadOnlyList<string>? enabledTechniques)
    {
        if (enabledTechniques is null || enabledTechniques.Count == 0)
            return true;

        for (var i = 0; i < enabledTechniques.Count; i++)
        {
            if (!IsStateless(enabledTechniques[i]))
                return false;
        }

        return true;
    }

    public static int ComputeNonDofWarmupFrames(
        ReShadeWaitPolicy policy,
        bool runtimeSupported,
        bool allTechniquesStateless,
        bool unchangedResolution)
    {
        var normalized = Enum.IsDefined(policy) ? policy : ReShadeWaitPolicy.Auto;

        if (!runtimeSupported)
        {
            return normalized switch
            {
                ReShadeWaitPolicy.Fast => 120,
                ReShadeWaitPolicy.Long => 720,
                _ => 360,
            };
        }

        if (allTechniquesStateless)
        {
            if (unchangedResolution)
            {
                return normalized switch
                {
                    ReShadeWaitPolicy.Fast => 3,
                    ReShadeWaitPolicy.Long => 10,
                    _ => 3,
                };
            }

            return normalized switch
            {
                ReShadeWaitPolicy.Fast => 15,
                ReShadeWaitPolicy.Long => 60,
                _ => 30,
            };
        }

        if (unchangedResolution)
        {
            return normalized switch
            {
                ReShadeWaitPolicy.Fast => 10,
                ReShadeWaitPolicy.Long => 60,
                _ => 15,
            };
        }

        return normalized switch
        {
            ReShadeWaitPolicy.Fast => 30,
            ReShadeWaitPolicy.Long => 240,
            _ => 120,
        };
    }
}
