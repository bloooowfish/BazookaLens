using BazookaLens.Localization;
using BazookaLens.UI;

namespace BazookaLens.Tests;

public sealed class HudFontGlyphRangeBuilderTests
{
    [Fact]
    public void BuildSupportedGlyphSetCoversAllHudAndFeedbackStringsInEnglishAndKorean()
    {
        var glyphs = HudFontGlyphRangeBuilder.SupportedGlyphs;
        Assert.True(glyphs.Count > 100 && glyphs.Count < 400, $"Unexpected HUD glyph subset size: {glyphs.Count}");

        foreach (var ch in new[] { 'A', 'z', '0', '9', '+', '-', '.', '(', ')', '\u00D7', '\u00B7', '\u203A', '\u2026', '\u2192' })
            Assert.Contains(ch, glyphs);

        foreach (var lang in new[] { "en", "ko" })
        {
            foreach (var (key, value) in Loc.GetTable(lang))
            {
                if (!key.StartsWith("hud.", StringComparison.Ordinal) &&
                    !key.StartsWith("feedback.", StringComparison.Ordinal))
                {
                    continue;
                }

                Assert.True(
                    HudFontGlyphRangeBuilder.SupportsText(value, glyphs),
                    $"HUD glyph subset is missing character(s) for {lang}:{key} = '{value}'.");
            }
        }
    }

    [Fact]
    public void BuildImGuiGlyphRangesProducesSortedNullTerminatedContiguousPairs()
    {
        var ranges = HudFontGlyphRangeBuilder.BuildImGuiGlyphRanges();

        Assert.True(ranges.Length >= 3);
        Assert.Equal(1, ranges.Length % 2);
        Assert.Equal((ushort)0, ranges[^1]);

        var covered = new HashSet<char>();
        var prevEnd = -1;
        for (var i = 0; i < ranges.Length - 1; i += 2)
        {
            var start = ranges[i];
            var end = ranges[i + 1];
            Assert.True(start <= end);
            Assert.True(start > prevEnd + 1, $"Expected merged non-adjacent range at index {i}: [{start}, {end}] after {prevEnd}.");
            prevEnd = end;

            for (var cp = start; cp <= end; cp++)
                covered.Add((char)cp);
        }

        Assert.Equal(HudFontGlyphRangeBuilder.SupportedGlyphs.Count, covered.Count);
        foreach (var ch in HudFontGlyphRangeBuilder.SupportedGlyphs)
            Assert.Contains(ch, covered);
    }

    [Fact]
    public void SupportsTextRejectsCharactersOutsideHudSubsetForSafeFallback()
    {
        Assert.True(HudFontGlyphRangeBuilder.SupportsText("3840\u00D72160 해상도로 변경 중... (1.2초)"));
        Assert.True(HudFontGlyphRangeBuilder.SupportsText("Ctrl+Shift+F10 키를 다시 누르면 취소"));
        Assert.True(HudFontGlyphRangeBuilder.SupportsText(string.Empty));
        Assert.True(HudFontGlyphRangeBuilder.SupportsText(null));

        Assert.False(HudFontGlyphRangeBuilder.SupportsText("日本語.ini"));
        Assert.False(HudFontGlyphRangeBuilder.SupportsText("뷁.ini"));
    }

    [Fact]
    public void ComputeBakedFontSizePxAndRenderScaleHandleCommonCaptureScales()
    {
        Assert.Equal(51f, HudFontGlyphRangeBuilder.ComputeBakedFontSizePx(17f), precision: 4);
        Assert.Equal(51f, HudFontGlyphRangeBuilder.ComputeBakedFontSizePx(float.NaN), precision: 4);
        Assert.Equal(30f, HudFontGlyphRangeBuilder.ComputeBakedFontSizePx(4f), precision: 4);
        Assert.Equal(96f, HudFontGlyphRangeBuilder.ComputeBakedFontSizePx(60f), precision: 4);

        Assert.Equal(0.5f, HudFontGlyphRangeBuilder.ComputeRenderWindowFontScale(25.5f, 51f), precision: 4);
        Assert.Equal(2f / 3f, HudFontGlyphRangeBuilder.ComputeRenderWindowFontScale(34f, 51f), precision: 4);
        Assert.Equal(1.0f, HudFontGlyphRangeBuilder.ComputeRenderWindowFontScale(51f, 51f), precision: 4);
        Assert.Equal(1.0f, HudFontGlyphRangeBuilder.ComputeRenderWindowFontScale(20f, 0f), precision: 4);
        Assert.Equal(1.0f, HudFontGlyphRangeBuilder.ComputeRenderWindowFontScale(float.NaN, 51f), precision: 4);

        Assert.Equal(17f, HudFontGlyphRangeBuilder.ComputeEffectiveHudFontSize(17f, 1.0f), precision: 4);
        Assert.Equal(17f * 1.5f * 1.15f, HudFontGlyphRangeBuilder.ComputeEffectiveHudFontSize(17f, 1.5f), precision: 4);
        Assert.Equal(17f * 2.0f * 1.15f, HudFontGlyphRangeBuilder.ComputeEffectiveHudFontSize(17f, 2.0f), precision: 4);
    }
}
