// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Resources;

namespace FurinaChronicle.Presentation.Localization;

public static class AppLanguage
{
    public const string System = "system";
    public const string English = "en";
    public const string SimplifiedChinese = "zh-Hans";
    public const string PreferenceName = "app-language";

    public static IReadOnlyList<string> SupportedLanguages { get; } =
        Array.AsReadOnly(new[] { English, SimplifiedChinese });

    private static readonly ResourceManager Resources =
        new("FurinaChronicle.Presentation.Localization.AppStrings", typeof(AppLanguage).Assembly);

    private static CultureInfo culture = CultureInfo.GetCultureInfo(English);

    public static CultureInfo Culture => culture;

    public static bool IsExplicit(string? value) =>
        SupportedLanguages.Contains(value, StringComparer.OrdinalIgnoreCase);

    public static string Resolve(string? preference, CultureInfo systemLanguage)
    {
        ArgumentNullException.ThrowIfNull(systemLanguage);
        if (!string.IsNullOrWhiteSpace(preference) &&
            !preference.Equals(System, StringComparison.OrdinalIgnoreCase))
        {
            return IsExplicit(preference)
                ? SupportedLanguages.First(language => language.Equals(preference, StringComparison.OrdinalIgnoreCase))
                : English;
        }

        for (CultureInfo candidate = systemLanguage; candidate.Name.Length > 0; candidate = candidate.Parent)
        {
            if (IsExplicit(candidate.Name))
                return candidate.Name;
        }
        if (systemLanguage.Name is "zh" or "zh-CN" or "zh-SG")
            return SimplifiedChinese;

        return English;
    }

    public static void Initialize(string? preference, CultureInfo systemLanguage)
    {
        culture = CultureInfo.GetCultureInfo(Resolve(preference, systemLanguage));
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    public static string Text(string english) => Text(english, culture);

    public static string Text(string english, CultureInfo language)
    {
        return Find(english, language)
            ?? Find(english, CultureInfo.GetCultureInfo(English))
            ?? Find(english, CultureInfo.GetCultureInfo(SimplifiedChinese))
            ?? english;
    }

    private static string? Find(string key, CultureInfo language) =>
        Resources.GetResourceSet(language, createIfNotExists: true, tryParents: false)?.GetString(key);

    public static string Format(FormattableString english) =>
        string.Format(CultureInfo.CurrentCulture, Text(english.Format), english.GetArguments());

    public static string DisplayName(string value) => value switch
    {
        System => Text("System default"),
        English => "English",
        SimplifiedChinese => "简体中文",
        _ => CultureInfo.GetCultureInfo(value).NativeName
    };
}
