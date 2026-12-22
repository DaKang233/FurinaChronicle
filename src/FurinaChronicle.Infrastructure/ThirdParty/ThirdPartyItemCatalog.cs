// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Infrastructure.Gacha.Metadata;

namespace FurinaChronicle.Infrastructure.ThirdParty;

/// <summary>Fills missing display metadata without resolving an identity by name or contacting a service.</summary>
public static class ThirdPartyItemCatalog
{
    private sealed record Item(string Name, int Rank, string Type);
    private static readonly Lazy<Dictionary<string, Item>> Items = new(Load);

    public static GachaRecord Enrich(GachaRecord record)
    {
        if (record.System == GachaSystem.Ode)
        {
            if (record.ItemId is null || OdeGachaItems.FindById(record.ItemId, "chs") is not { } ode)
                return record;
            return record with
            {
                ItemName = string.IsNullOrWhiteSpace(record.ItemName) ? ode.Name : record.ItemName,
                ItemType = string.IsNullOrWhiteSpace(record.ItemType) ? ode.ItemType : record.ItemType,
                RankType = record.RankType ?? ode.RankType,
            };
        }
        if (record.ItemId is null || !Items.Value.TryGetValue(record.ItemId, out var item))
            return record;
        return record with
        {
            ItemName = string.IsNullOrWhiteSpace(record.ItemName) ? item.Name : record.ItemName,
            ItemType = string.IsNullOrWhiteSpace(record.ItemType) ? item.Type : record.ItemType,
            RankType = record.RankType ?? item.Rank
        };
    }

    // The pinned Snap.Metadata CHS projection groups Avatar entries by Quality and
    // Weapon entries by RankLevel (3–5). Existing chs names were checked by item ID.
    private static Dictionary<string, Item> Load()
    {
        const string asset = "FurinaChronicle.Infrastructure.ThirdParty.Assets.genshin-gacha-items.json";
        using Stream stream = typeof(ThirdPartyItemCatalog).Assembly.GetManifestResourceStream(asset)
            ?? throw new InvalidDataException("缺少第三方抽卡物品目录。");
        using var document = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var items = new Dictionary<string, Item>(StringComparer.Ordinal);
        foreach (string type in new[] { "角色", "武器" })
        {
            foreach (var group in document.RootElement.GetProperty(type).EnumerateObject())
            {
                int rank = int.Parse(group.Name, CultureInfo.InvariantCulture);
                foreach (var entry in group.Value.EnumerateObject())
                    items.Add(entry.Name, new(entry.Value.GetString()!, rank, type));
            }
        }
        return items;
    }
}
