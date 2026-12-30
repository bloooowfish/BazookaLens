using System.Text.RegularExpressions;
using BazookaLens.Localization;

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

            Assert.Equal(
                ExtractPlaceholderIndices(en[key]),
                ExtractPlaceholderIndices(ko[key]));
        }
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

    private static int[] ExtractPlaceholderIndices(string template)
        => PlaceholderRegex()
            .Matches(template)
            .Select(m => int.Parse(m.Groups[1].Value))
            .Distinct()
            .OrderBy(x => x)
            .ToArray();
}
