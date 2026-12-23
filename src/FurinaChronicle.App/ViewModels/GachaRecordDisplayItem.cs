// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Gacha.Metadata;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.ViewModels;

public sealed record GachaRecordDisplayItem(
    string Name,
    string Rank,
    string Time,
    string Pool,
    string ItemType)
{
    public static GachaRecordDisplayItem FromDomain(
        GachaRecord record, GachaDisplayNames? names = null, GachaItemMetadata? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(record);

        string rank = record.RankType is int rankType
            ? AppLanguage.Format($"{rankType}-star")
            : AppLanguage.Text("Unknown rarity");

        return new GachaRecordDisplayItem(
            GachaDisplayNames.RecordName(record, names, metadata?.Name),
            rank,
            record.Time.ToString("yyyy-MM-dd HH:mm:ss zzz"),
            GetPoolName(record),
            GachaDisplayNames.ItemType(record.ItemType) ?? GachaDisplayNames.ItemType(metadata?.ItemType)
                ?? AppLanguage.Text("Unknown type"));
    }

    private static string GetPoolName(GachaRecord record)
    {
        var group = GachaPoolGroupResolver.Resolve(record);
        string? code = string.IsNullOrWhiteSpace(record.UigfGachaType) ? record.GachaType : record.UigfGachaType;
        return group == GachaPoolGroup.Unknown && !string.IsNullOrWhiteSpace(code)
            ? AppLanguage.Format($"Banner {code}")
            : GachaPoolLabels.DisplayName(group);
    }
}
