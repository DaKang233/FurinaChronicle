// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using static FurinaChronicle.Presentation.Localization.AppLanguage;

namespace FurinaChronicle.Presentation.History;

public static class CharacterLabels
{
    public static string Stat(int propertyId, string? sourceName, string? sourceLanguage = null)
    {
        if (!string.IsNullOrWhiteSpace(sourceName) && GameText.PreferSource(sourceLanguage))
            return sourceName;

        return propertyId switch
        {
            1 => Text("Base HP"), 2 or 3 => Text("HP"), 2000 => Text("Max HP"),
            4 => Text("Base ATK"), 5 or 6 or 2001 => Text("ATK"),
            7 => Text("Base DEF"), 8 or 9 or 2002 => Text("DEF"),
            20 => Text("CRIT Rate"), 22 => Text("CRIT DMG"), 23 => Text("Energy Recharge"),
            26 => Text("Healing Bonus"), 27 => Text("Incoming Healing Bonus"), 28 => Text("Elemental Mastery"),
            29 => Text("Physical RES"), 30 => Text("Physical DMG Bonus"),
            80 => Text("Cooldown Reduction"), 81 => Text("Shield Strength"),
            999999 => Text("Max Stamina"),
            _ => CharacterElement.PropertyName(propertyId) ??
                (string.IsNullOrWhiteSpace(sourceName) ? Format($"Stat {propertyId}") : sourceName),
        };
    }

    public static string? ArtifactSlot(int? slot, string? sourceName, string? sourceLanguage = null) =>
        GameText.Select(sourceName, sourceLanguage, slot switch
        {
            1 => Text("Flower of Life"),
            2 => Text("Plume of Death"),
            3 => Text("Sands of Eon"),
            4 => Text("Goblet of Eonothem"),
            5 => Text("Circlet of Logos"),
            _ => null,
        }, Culture.Name);

    public static string? WeaponType(int? type, string? sourceName, string? sourceLanguage = null) =>
        GameText.Select(sourceName, sourceLanguage, type switch
        {
            1 => Text("Sword"),
            10 => Text("Catalyst"),
            11 => Text("Claymore"),
            12 => Text("Bow"),
            13 => Text("Polearm"),
            _ => null,
        }, Culture.Name);
}
