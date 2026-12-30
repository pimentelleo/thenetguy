using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace TheNetGuy.Core.Services;

public sealed record LanguageOption(string Code, string NativeName, string ShortCode, string MsixLanguageTag);

/// <summary>
/// Compile-time embedded localization catalog supporting 14 global languages with Windows OS
/// culture auto-detection and immutable in-memory dictionaries (no loose JSON files on disk).
/// </summary>
public static class LocalizationCatalog
{
    public static IReadOnlyList<LanguageOption> SupportedLanguages { get; } =
    [
        new("en", "English", "EN", "en-US"),
        new("pt-BR", "Português (Brasil)", "PT-BR", "pt-BR"),
        new("es", "Español", "ES", "es-ES"),
        new("fr", "Français", "FR", "fr-FR"),
        new("de", "Deutsch", "DE", "de-DE"),
        new("it", "Italiano", "IT", "it-IT"),
        new("nl", "Nederlands", "NL", "nl-NL"),
        new("pl", "Polski", "PL", "pl-PL"),
        new("ru", "Русский", "RU", "ru-RU"),
        new("tr", "Türkçe", "TR", "tr-TR"),
        new("ja", "日本語", "JA", "ja-JP"),
        new("ko", "한국어", "KO", "ko-KR"),
        new("zh-Hans", "中文 (简体)", "简体", "zh-CN"),
        new("zh-Hant", "中文 (繁體)", "繁體", "zh-TW")
    ];

    private static readonly IReadOnlyDictionary<string, LanguageOption> OptionByCode;
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Dictionaries;
    private static readonly IReadOnlyDictionary<string, string> EnglishFallback;

    static LocalizationCatalog()
    {
        var optMap = new Dictionary<string, LanguageOption>(StringComparer.OrdinalIgnoreCase);
        var dictMap = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var asm = typeof(LocalizationCatalog).Assembly;

        foreach (var lang in SupportedLanguages)
        {
            optMap[lang.Code] = lang;
            var resName = $"TheNetGuy.Core.Locales.{lang.Code}.json";
            using var stream = asm.GetManifestResourceStream(resName)
                ?? throw new InvalidOperationException($"Embedded locale resource '{resName}' was not found.");
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
                ?? throw new InvalidOperationException($"Embedded locale resource '{resName}' could not be parsed.");
            dictMap[lang.Code] = new Dictionary<string, string>(parsed, StringComparer.Ordinal);
        }

        OptionByCode = optMap;
        Dictionaries = dictMap;
        EnglishFallback = dictMap["en"];
    }

    public static string DetectSystemLanguage(CultureInfo? culture = null)
    {
        var ci = culture ?? CultureInfo.CurrentUICulture;
        if (ci is null || string.IsNullOrWhiteSpace(ci.Name))
            return "en";

        var name = ci.Name;
        var twoLetter = ci.TwoLetterISOLanguageName.ToLowerInvariant();

        if (twoLetter == "zh")
        {
            if (name.Contains("Hant", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("-TW", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("-HK", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("-MO", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ci.Parent?.Name, "zh-Hant", StringComparison.OrdinalIgnoreCase))
            {
                return "zh-Hant";
            }
            return "zh-Hans";
        }

        return twoLetter switch
        {
            "pt" => "pt-BR",
            "es" => "es",
            "fr" => "fr",
            "de" => "de",
            "it" => "it",
            "nl" => "nl",
            "pl" => "pl",
            "ru" => "ru",
            "tr" => "tr",
            "ja" => "ja",
            "ko" => "ko",
            _ => "en"
        };
    }

    public static string NormalizeLanguage(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return DetectSystemLanguage();

        var trimmed = raw.Trim();
        if (OptionByCode.TryGetValue(trimmed, out var exact))
            return exact.Code;

        try
        {
            var ci = CultureInfo.GetCultureInfo(trimmed);
            return DetectSystemLanguage(ci);
        }
        catch (CultureNotFoundException)
        {
            return "en";
        }
    }

    public static LanguageOption GetOption(string? languageCode)
    {
        var norm = NormalizeLanguage(languageCode);
        return OptionByCode.TryGetValue(norm, out var opt) ? opt : SupportedLanguages[0];
    }

    public static IReadOnlyDictionary<string, string> GetDictionary(string? languageCode)
    {
        var norm = NormalizeLanguage(languageCode);
        return Dictionaries.TryGetValue(norm, out var dict) ? dict : EnglishFallback;
    }

    public static string GetString(string? languageCode, string key)
    {
        var dict = GetDictionary(languageCode);
        if (dict.TryGetValue(key, out var val) && !string.IsNullOrEmpty(val))
            return val;
        if (EnglishFallback.TryGetValue(key, out var fb) && !string.IsNullOrEmpty(fb))
            return fb;
        return key;
    }

    public static string Format(string? languageCode, string key, params object[] args)
    {
        var template = GetString(languageCode, key);
        try
        {
            return string.Format(CultureInfo.CurrentCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }
}
