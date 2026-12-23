// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Presentation.Localization;

public static class GameText
{
    // Both game-record collectors currently request the Chinese feed. Imported
    // records without this provenance do not carry a reliable language tag.
    public static string? RecordLanguage(RecordProvenance provenance) =>
        provenance is { Origin: DataOrigin.OfficialApi, Source.Provider: "miyoushe" or "hoyolab" }
            ? AppLanguage.SimplifiedChinese : null;

    public static bool PreferSource(string? sourceLanguage) =>
        string.IsNullOrWhiteSpace(sourceLanguage) || Matches(sourceLanguage, AppLanguage.Culture.Name);

    public static string? Select(string? source, string? sourceLanguage, string? translated, string? translationLanguage)
    {
        if (string.IsNullOrWhiteSpace(source)) return NonEmpty(translated);
        if (PreferSource(sourceLanguage) || string.IsNullOrWhiteSpace(translated)) return source;
        return Matches(translationLanguage, AppLanguage.Culture.Name) ||
            Matches(translationLanguage, AppLanguage.English) && !Matches(sourceLanguage, AppLanguage.English)
            ? translated : source;
    }

    public static string? ItemName(IReadOnlyDictionary<string, string>? names, string? source,
        string? sourceLanguage = null) =>
        ItemName(names, source, sourceLanguage, AppLanguage.Culture.Name);

    public static string? ItemName(IReadOnlyDictionary<string, string>? names, string? source,
        string? sourceLanguage, string targetLanguage)
    {
        source = NonEmpty(source);
        if (names is null || source is not null && Matches(sourceLanguage, targetLanguage)) return source;
        string? preferred = Find(targetLanguage);
        if (source is not null && string.IsNullOrWhiteSpace(sourceLanguage))
        {
            // Some records have no language field. Only a name already known
            // for this exact ID can identify its language. Preserve custom text.
            if (string.Equals(preferred, source.Trim(), StringComparison.Ordinal)) return source;
            sourceLanguage = names.FirstOrDefault(pair => pair.Value == source.Trim()).Key;
            if (sourceLanguage is null) return source;
        }
        return preferred ?? Find(AppLanguage.English) ?? Find(AppLanguage.SimplifiedChinese) ?? source;

        string? Find(string language)
        {
            if (Matches(sourceLanguage, language) && source is not null) return source;
            string key = LanguageKey(language);
            if (names.TryGetValue(key, out string? exact) && NonEmpty(exact) is not null) return exact;
            return names.FirstOrDefault(pair => Matches(pair.Key, language) && NonEmpty(pair.Value) is not null).Value;
        }
    }

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static bool Matches(string? language, string target) =>
        !string.IsNullOrWhiteSpace(language) && LanguageKey(language) == LanguageKey(target);

    private static string LanguageKey(string value) => value.Trim().Replace('_', '-').ToLowerInvariant() switch
    {
        "zh" or "zh-cn" or "zh-hans" or "zh-hans-cn" or "zh-sg" => "chs",
        "zh-tw" or "zh-hant" or "zh-hk" => "cht",
        string tag when tag.StartsWith("en-", StringComparison.Ordinal) => "en",
        string tag => tag,
    };
}
