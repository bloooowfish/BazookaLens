using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace BazookaLens.Localization;

internal static class Loc
{
    private const string ResourcePrefix = "BazookaLens.Localization.";

    private static readonly Lazy<IReadOnlyDictionary<string, string>> EnglishTable =
        new(() => LoadTable("en"));

    private static readonly Lazy<IReadOnlyDictionary<string, string>> KoreanTable =
        new(() => LoadTable("ko"));

    public static string ActiveCode { get; private set; } = "en";

    public static UiLanguage ConfiguredLanguage { get; private set; } = UiLanguage.Auto;

    public static string ResolveAutoLanguageCode(string? dalamudUiLanguage, string? clientLanguageName)
    {
        if (!string.IsNullOrWhiteSpace(dalamudUiLanguage))
        {
            var normalized = dalamudUiLanguage.Trim().ToLowerInvariant();
            var sepIdx = normalized.IndexOfAny(['-', '_']);
            if (sepIdx > 0)
                normalized = normalized[..sepIdx];

            if (normalized == "ko" || normalized == "korean")
                return "ko";
            if (normalized == "en" || normalized == "english")
                return "en";
        }

        if (!string.IsNullOrWhiteSpace(clientLanguageName))
        {
            var clientLower = clientLanguageName.Trim().ToLowerInvariant();
            if (clientLower.StartsWith("ko", StringComparison.Ordinal))
                return "ko";
        }

        return "en";
    }

    public static void Apply(UiLanguage configured, string? dalamudUiLanguage = null, string? clientLanguageName = null)
    {
        ConfiguredLanguage = Enum.IsDefined(configured) ? configured : UiLanguage.Auto;
        ActiveCode = ConfiguredLanguage switch
        {
            UiLanguage.English => "en",
            UiLanguage.Korean => "ko",
            _ => ResolveAutoLanguageCode(dalamudUiLanguage, clientLanguageName),
        };
    }

    public static string T(string key)
    {
        if (string.IsNullOrEmpty(key))
            return string.Empty;

        var active = GetTable(ActiveCode);
        if (active.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value))
            return value;

        var fallback = EnglishTable.Value;
        if (fallback.TryGetValue(key, out var enValue) && !string.IsNullOrEmpty(enValue))
            return enValue;

        return key;
    }

    public static string Tf(string key, params object[] args)
    {
        var template = T(key);
        if (args is null || args.Length == 0)
            return template;

        try
        {
            return string.Format(CultureInfo.InvariantCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    public static IReadOnlyDictionary<string, string> GetTable(string langCode) => langCode switch
    {
        "ko" => KoreanTable.Value,
        _ => EnglishTable.Value,
    };

    private static IReadOnlyDictionary<string, string> LoadTable(string langCode)
    {
        var asm = Assembly.GetExecutingAssembly();
        var resName = $"{ResourcePrefix}{langCode}.json";
        using var stream = asm.GetManifestResourceStream(resName);
        if (stream is null)
            return new Dictionary<string, string>(StringComparer.Ordinal);

        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
            return parsed is not null
                ? new Dictionary<string, string>(parsed, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }
}
