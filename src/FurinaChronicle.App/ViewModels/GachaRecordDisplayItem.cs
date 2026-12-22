// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Gacha;

namespace FurinaChronicle.App.ViewModels;

public sealed record GachaRecordDisplayItem(
    string Name,
    string Rank,
    string Time,
    string Pool,
    string ItemType)
{
    public static GachaRecordDisplayItem FromDomain(GachaRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        string name = string.IsNullOrWhiteSpace(record.ItemName)
            ? $"物品 {record.ItemId ?? "未知"}"
            : record.ItemName;

        string rank = record.RankType is int rankType
            ? $"{rankType} 星"
            : "未知";

        return new GachaRecordDisplayItem(
            name,
            rank,
            record.Time.ToString("yyyy-MM-dd HH:mm:ss zzz"),
            GetPoolName(record),
            GetItemTypeName(record.ItemType));
    }

    private static string GetPoolName(GachaRecord record)
    {
        var group = GachaPoolGroupResolver.Resolve(record);
        string? code = string.IsNullOrWhiteSpace(record.UigfGachaType) ? record.GachaType : record.UigfGachaType;
        return group == GachaPoolGroup.Unknown && !string.IsNullOrWhiteSpace(code)
            ? $"未知卡池（{code}）"
            : GachaPoolGroupResolver.GetDisplayName(group);
    }

    private static string GetItemTypeName(string? itemType)
    {
        if (string.IsNullOrWhiteSpace(itemType))
        {
            return "未知";
        }

        return itemType.Trim().ToLowerInvariant() switch
        {
            "avatar" or "character" or "角色" => "角色",
            "weapon" or "武器" => "武器",
            _ => itemType.Trim()
        };
    }
}
