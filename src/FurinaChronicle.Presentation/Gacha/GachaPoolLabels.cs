// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Gacha;

public static class GachaPoolLabels
{
    public static string DisplayName(GachaPoolGroup group) => AppLanguage.Text(group switch
    {
        GachaPoolGroup.CharacterEvent => "Character Event Wish",
        GachaPoolGroup.WeaponEvent => "Weapon Event Wish",
        GachaPoolGroup.Standard => "Standard Wish",
        GachaPoolGroup.Novice => "Beginners' Wish",
        GachaPoolGroup.Chronicled => "Chronicled Wish",
        GachaPoolGroup.StandardOde => "Standard Ode",
        GachaPoolGroup.EventOde => "Event Ode",
        _ => "Unknown banner"
    });
}
