// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.Presentation;

public static class ItemRarityPresentation
{
    public static int StarCount(int? rarity) => rarity is >= 1 and <= 5 ? rarity.Value : 0;

    public static string Stars(int? rarity) => new('★', StarCount(rarity));

    public static string Background(int? rarity, bool classic = false)
    {
        int rank = Math.Max(1, StarCount(rarity));
        return classic ? $"gacha_quality_{rank}.png" : $"item_background_{rank}.png";
    }
}
