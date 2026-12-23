// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.RegularExpressions;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.History;

internal static partial class TalentText
{
    // Official affixes do not have individual IDs. A matching talent and level
    // are necessary, but row counts and the numeric payload must also agree.
    public static IReadOnlyList<CharacterTalentValue>? Attributes(
        IReadOnlyList<CharacterTalentValue>? observed, IReadOnlyList<CharacterTalentValue>? localized,
        string? sourceLanguage, string? language)
    {
        if (observed is not { Count: > 0 }) return localized;
        if (localized is null || observed.Count != localized.Count || GameText.PreferSource(sourceLanguage))
            return observed;

        return observed.Select((row, index) =>
        {
            var candidate = localized[index];
            if (row.Value is not { } value || candidate.Value is not { } translated ||
                !SameNumbers(value, translated))
                return row;
            return new CharacterTalentValue(
                GameText.Select(row.Name, sourceLanguage, candidate.Name, language),
                value.Any(char.IsLetter) && translated.Any(char.IsLetter)
                    ? GameText.Select(value, sourceLanguage, translated, language) : value);
        }).ToArray();
    }

    private static bool SameNumbers(string left, string right)
    {
        var source = Number().Matches(left);
        var target = Number().Matches(right);
        if (source.Count == 0 || source.Count != target.Count) return false;
        for (int i = 0; i < source.Count; i++)
        {
            if (source[i].Groups[2].Success != target[i].Groups[2].Success ||
                !TryRead(source[i], out decimal original) || !TryRead(target[i], out decimal candidate) ||
                original != candidate)
                return false;
        }
        return true;

        static bool TryRead(Match match, out decimal result) => decimal.TryParse(
            match.Groups[1].ValueSpan, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out result);
    }

    [GeneratedRegex(@"(-?[0-9]+(?:\.[0-9]+)?)\s*([%％])?", RegexOptions.CultureInvariant)]
    private static partial Regex Number();
}
