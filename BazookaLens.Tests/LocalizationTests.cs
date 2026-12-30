using System.Text.RegularExpressions;
using BazookaLens.Capture;
using BazookaLens.Diagnostics;
using BazookaLens.Localization;
using BazookaLens.UI;

namespace BazookaLens.Tests;

public partial class LocalizationTests
{
    [GeneratedRegex(@"\{(\d+)(?::[^}]*)?\}", RegexOptions.Compiled)]
    private static partial Regex PlaceholderRegex();

    [Fact]
    public void LocaleTables_LoadEnglishAndKoreanWithFullKeyAndPlaceholderParity()
    {
        var en = Loc.GetTable("en");
        var ko = Loc.GetTable("ko");

        Assert.True(en.Count > 120, $"Expected > 120 keys in en.json, found {en.Count}");
        Assert.Equal(en.Count, ko.Count);

        var enKeys = en.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        var koKeys = ko.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        Assert.Equal(enKeys, koKeys);

        foreach (var key in enKeys)
        {
            Assert.False(string.IsNullOrWhiteSpace(en[key]), $"Blank value in en.json for '{key}'");
            Assert.False(string.IsNullOrWhiteSpace(ko[key]), $"Blank value in ko.json for '{key}'");

            var enIndices = ExtractPlaceholderIndices(en[key]);
            var koIndices = ExtractPlaceholderIndices(ko[key]);
            Assert.Equal(enIndices, koIndices);

            if (enIndices.Length > 0)
            {
                Assert.Equal(Enumerable.Range(0, enIndices.Length).ToArray(), enIndices);
                var sampleArgs = Enumerable.Range(0, enIndices.Length).Select(i => (object)$"arg{i}").ToArray();
                _ = string.Format(System.Globalization.CultureInfo.InvariantCulture, en[key], sampleArgs);
                _ = string.Format(System.Globalization.CultureInfo.InvariantCulture, ko[key], sampleArgs);
            }
        }
    }

    [Fact]
    public void HudFontGlyphRangeBuilder_CoversAllHudAndFeedbackLocaleStringsAndSymbols()
    {
        var en = Loc.GetTable("en");
        var ko = Loc.GetTable("ko");

        foreach (var (lang, table) in new[] { ("en", en), ("ko", ko) })
        {
            foreach (var (key, value) in table)
            {
                if (!key.StartsWith("hud.", StringComparison.Ordinal) &&
                    !key.StartsWith("feedback.", StringComparison.Ordinal))
                {
                    continue;
                }

                Assert.True(
                    HudFontGlyphRangeBuilder.SupportsText(value),
                    $"HUD font glyph set missing character(s) for {lang}:{key} = \"{value}\"");
            }
        }

        Assert.True(HudFontGlyphRangeBuilder.SupportsText("\u00D7\u00B7\u203A\u2026\u2192"));
    }

    [Fact]
    public void KoreanLocale_PreservesFixedTerminologyAndParticleSafety()
    {
        var ko = Loc.GetTable("ko");
        Assert.Equal("반전", ko["mini.flip"]);
        Assert.Contains("해상도가", ko["summary.err.exceeds_limit"], StringComparison.Ordinal);
        Assert.Contains("캡처 방식", ko["settings.format.embed_metadata_tooltip"], StringComparison.Ordinal);
        Assert.Contains("우선", ko["settings.language_tooltip"], StringComparison.Ordinal);
        Assert.Contains("원본 (RAW)", ko["loupe.before_raw"], StringComparison.Ordinal);
        Assert.Contains("원본 (RAW)", ko["gallery.tooltip.raw_file"], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ko", "English", "ko")]
    [InlineData("ko-KR", "English", "ko")]
    [InlineData("Korean", "English", "ko")]
    [InlineData("en", "Korean", "en")]
    [InlineData("en-US", "Korean", "en")]
    [InlineData("de", "Korean", "ko")]
    [InlineData(null, "Korean", "ko")]
    [InlineData("", "Korean", "ko")]
    [InlineData(null, "English", "en")]
    [InlineData("fr", "French", "en")]
    public void Loc_ResolveAutoLanguageCode_HandlesDalamudAndClientFallbacks(
        string? dalamudUiLang,
        string? clientLangName,
        string expected)
    {
        Assert.Equal(expected, Loc.ResolveAutoLanguageCode(dalamudUiLang, clientLangName));
    }

    [Fact]
    public void Loc_Apply_SwitchesLanguagesAndFallsBackSafely()
    {
        try
        {
            Loc.Apply(UiLanguage.Korean);
            Assert.Equal("ko", Loc.ActiveCode);
            Assert.Equal("촬영", Loc.T("main.shoot"));
            Assert.Equal("최대 3.20x", Loc.Tf("size.max_scale", "3.20"));

            Loc.Apply(UiLanguage.English);
            Assert.Equal("en", Loc.ActiveCode);
            Assert.Equal("Shoot", Loc.T("main.shoot"));
            Assert.Equal("Max = 3.20x", Loc.Tf("size.max_scale", "3.20"));

            Assert.Equal("missing.sample.key", Loc.T("missing.sample.key"));
        }
        finally
        {
            Loc.Apply(UiLanguage.English);
        }
    }

    [Fact]
    public void Configuration_Sanitize_ClampsInvalidLanguageToAuto()
    {
        var cfg = new Configuration
        {
            Language = (UiLanguage)999,
        };

        cfg.Sanitize();

        Assert.Equal(UiLanguage.Auto, cfg.Language);
    }

    [GeneratedRegex(@"Loc\.Tf?\(\s*""([^""]+)""", RegexOptions.Compiled)]
    private static partial Regex LocCallRegex();

    [Fact]
    public void LocaleTables_AllKeysAreReferencedInSourceCode()
    {
        var en = Loc.GetTable("en");
        var sourceDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "BazookaLens"));
        var csFiles = Directory.EnumerateFiles(sourceDir, "*.cs", SearchOption.AllDirectories)
            .Where(path =>
            {
                var rel = Path.GetRelativePath(sourceDir, path);
                return !rel.StartsWith($"obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                    && !rel.StartsWith($"bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
            });

        var allCode = string.Join('\n', csFiles.Select(File.ReadAllText));
        var unusedKeys = en.Keys
            .Where(key => !allCode.Contains($"\"{key}\"", StringComparison.Ordinal))
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();
        var missingKeys = LocCallRegex().Matches(allCode)
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .Where(key => !en.ContainsKey(key))
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();

        Assert.True(unusedKeys.Length == 0, $"Unused localization key(s): {string.Join(", ", unusedKeys)}");
        Assert.True(missingKeys.Length == 0, $"Missing localization key(s): {string.Join(", ", missingKeys)}");
    }

    [Fact]
    public void LocalizedUiHelpers_RenderKoreanWhenKoreanActive()
    {
        try
        {
            Loc.Apply(UiLanguage.Korean);

            Assert.Equal("(미설정)", KeyboardShortcut.Format(null));
            Assert.Equal("ReShade: 대기 중", ReShadeEventBridge.ResolveUiStatus(false, true, true, null, null, null).ShortLabel);
            Assert.Equal("캡처: 기본 화면", ReShadeEventBridge.CreateDefaultViewportUiStatus().ShortLabel);

            var t0 = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
            var snapshot = new CaptureProgressSnapshot(
                IsActive: true,
                HideHudForCleanCapture: false,
                Stage: CaptureProgressStage.ResizingTarget,
                StartedUtc: t0,
                StageStartedUtc: t0,
                TargetWidth: 3840,
                TargetHeight: 2160,
                OriginalWidth: 1920,
                OriginalHeight: 1080,
                PresetName: null,
                ActiveDofName: null,
                CurrentFrames: 0,
                TargetFrames: 0,
                StableSamples: 0,
                RequiredStableSamples: 0,
                MeasuredFocus: null,
                MeasuredFps: 0,
                PreviousReloadDuration: null,
                DetailText: null);
            var vm = CaptureProgressStepper.Build(snapshot, t0.AddSeconds(1), "Ctrl+F10", isReShadeActive: false);
            Assert.Equal("해상도", vm.Steps[0].Label);
            Assert.Contains("다시 누르면 취소", vm.CancelHint, StringComparison.Ordinal);

            var overLimit = CaptureOutputSummary.Compute(3840, 2160, false, null, 2.5, CaptureImageFormat.Png);
            Assert.Contains("초과합니다", overLimit.BlockingError, StringComparison.Ordinal);

            var largeBmp = CaptureOutputSummary.Compute(3840, 2160, false, null, 2.0, CaptureImageFormat.Bmp);
            Assert.Contains("BMP 용량", largeBmp.SizeWarning, StringComparison.Ordinal);

            var cappedTarget = TargetResolutionSolver.Solve(3840, 2160, true, new CaptureRegion(960, 330, 1920, 1500), 5120);
            Assert.Contains("목표 5120px", cappedTarget.CapNotice, StringComparison.Ordinal);
        }
        finally
        {
            Loc.Apply(UiLanguage.English);
        }
    }

    private static int[] ExtractPlaceholderIndices(string template)
        => PlaceholderRegex()
            .Matches(template)
            .Select(m => int.Parse(m.Groups[1].Value))
            .Distinct()
            .OrderBy(x => x)
            .ToArray();
}
