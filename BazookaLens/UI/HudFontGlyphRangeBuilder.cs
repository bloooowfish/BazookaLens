using System;
using System.Collections.Generic;
using System.Linq;
using BazookaLens.Localization;

namespace BazookaLens.UI;

internal static class HudFontGlyphRangeBuilder
{
    public const float BakedScaleMultiplier = 3f;
    public const float MinViewportScaleForHighRes = 1.05f;
    public const float UpscaledHudTextBoost = 1.15f;

    private static readonly char[] ExtraHudSymbols =
    [
        '\u00D7', // ×
        '\u00B7', // ·
        '\u203A', // ›
        '\u2026', // …
        '\u2192', // →
    ];

    private static readonly Lazy<HashSet<char>> CachedGlyphSet = new(BuildSupportedGlyphSetCore);

    public static IReadOnlySet<char> SupportedGlyphs => CachedGlyphSet.Value;

    public static ushort[] BuildImGuiGlyphRanges(IReadOnlySet<char>? glyphs = null)
    {
        var source = glyphs ?? SupportedGlyphs;
        var sorted = source
            .Where(static ch => ch >= 0x20 && ch <= 0xFFFF)
            .Distinct()
            .OrderBy(static ch => ch)
            .ToArray();

        if (sorted.Length == 0)
            return [0];

        var ranges = new List<ushort>(sorted.Length);
        var start = sorted[0];
        var end = sorted[0];

        for (var i = 1; i < sorted.Length; i++)
        {
            var ch = sorted[i];
            if (ch == end + 1)
            {
                end = ch;
            }
            else
            {
                ranges.Add(start);
                ranges.Add(end);
                start = ch;
                end = ch;
            }
        }

        ranges.Add(start);
        ranges.Add(end);
        ranges.Add(0);
        return ranges.ToArray();
    }

    public static bool SupportsText(string? text, IReadOnlySet<char>? glyphs = null)
    {
        if (string.IsNullOrEmpty(text))
            return true;

        var set = glyphs ?? SupportedGlyphs;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch <= ' ' || char.IsControl(ch))
                continue;

            if (!set.Contains(ch))
                return false;
        }

        return true;
    }

    public static float ComputeBakedFontSizePx(float defaultFontSizePx)
    {
        var safeBase = float.IsNaN(defaultFontSizePx) || float.IsInfinity(defaultFontSizePx)
            ? 17f
            : defaultFontSizePx;
        return Math.Clamp(safeBase, 10f, 32f) * BakedScaleMultiplier;
    }

    public static float ComputeEffectiveHudFontSize(float defaultFontSize, float fontWindowScale)
    {
        var safeBase = float.IsNaN(defaultFontSize) || float.IsInfinity(defaultFontSize) || defaultFontSize <= 0f
            ? 17f
            : defaultFontSize;
        var safeScale = float.IsNaN(fontWindowScale) || float.IsInfinity(fontWindowScale) || fontWindowScale <= 0f
            ? 1f
            : fontWindowScale;
        var boost = safeScale >= MinViewportScaleForHighRes ? UpscaledHudTextBoost : 1f;
        return safeBase * safeScale * boost;
    }

    public static float ComputeRenderWindowFontScale(float targetFontSize, float activeFontNativeSize)
    {
        if (activeFontNativeSize <= 0.01f || float.IsNaN(activeFontNativeSize) || float.IsInfinity(activeFontNativeSize))
            return 1f;
        if (targetFontSize <= 0.01f || float.IsNaN(targetFontSize) || float.IsInfinity(targetFontSize))
            return 1f;

        return Math.Clamp(targetFontSize / activeFontNativeSize, 0.25f, 4f);
    }

    private static HashSet<char> BuildSupportedGlyphSetCore()
    {
        var set = new HashSet<char>();

        for (var ch = 0x0020; ch <= 0x007E; ch++)
            set.Add((char)ch);

        foreach (var symbol in ExtraHudSymbols)
            set.Add(symbol);

        AddTablePrefixGlyphs(set, Loc.GetTable("en"));
        AddTablePrefixGlyphs(set, Loc.GetTable("ko"));

        return set;
    }

    private static void AddTablePrefixGlyphs(HashSet<char> set, IReadOnlyDictionary<string, string> table)
    {
        foreach (var (key, value) in table)
        {
            if (!key.StartsWith("hud.", StringComparison.Ordinal) &&
                !key.StartsWith("feedback.", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.IsNullOrEmpty(value))
                continue;

            for (var i = 0; i < value.Length; i++)
            {
                var ch = value[i];
                if (ch >= 0x20 && !char.IsControl(ch))
                    set.Add(ch);
            }
        }
    }
}
