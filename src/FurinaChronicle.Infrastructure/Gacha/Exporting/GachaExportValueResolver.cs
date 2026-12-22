// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Gacha.Metadata;
using FurinaChronicle.Services.Gacha.Abstractions;
using FurinaChronicle.Services.Gacha.Exporting;

namespace FurinaChronicle.Infrastructure.Gacha.Exporting;

internal sealed class GachaExportValueResolver(
    IGachaItemMetadataProvider metadataProvider)
{
    private readonly Dictionary<string, GachaItemMetadata?> metadataCache =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, GachaItemMetadata?> metadataByName =
        new(StringComparer.Ordinal);

    public async ValueTask<string> GetItemIdAsync(
        GachaRecord record,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(record.ItemId))
        {
            return record.ItemId.Trim();
        }

        GachaItemMetadata? metadata =
            await GetMetadataAsync(record, cancellationToken);
        return !string.IsNullOrWhiteSpace(metadata?.ItemId)
            ? metadata.ItemId
            : throw MissingValue(record, "item_id");
    }

    public async ValueTask<string> GetItemNameAsync(
        GachaRecord record,
        string language,
        CancellationToken cancellationToken)
    {
        GachaItemMetadata? metadata =
            await GetMetadataAsync(record, cancellationToken);
        string metadataLanguage = language switch
        {
            GachaExportLanguages.TraditionalChinese => "cht",
            GachaExportLanguages.English => "en",
            _ => "chs"
        };

        if (metadata?.LocalizedNames?.TryGetValue(
            metadataLanguage,
            out string? localizedName) == true &&
            !string.IsNullOrWhiteSpace(localizedName))
        {
            return localizedName;
        }

        string? fallback = record.ItemName ?? metadata?.Name;
        return !string.IsNullOrWhiteSpace(fallback)
            ? fallback
            : throw MissingValue(record, "name");
    }

    public async ValueTask<string> GetItemTypeAsync(
        GachaRecord record,
        string language,
        CancellationToken cancellationToken)
    {
        GachaItemMetadata? metadata =
            await GetMetadataAsync(record, cancellationToken);
        string? sourceType = metadata?.ItemType ?? record.ItemType;
        if (string.IsNullOrWhiteSpace(sourceType))
        {
            throw MissingValue(record, "item_type");
        }

        bool isWeapon =
            sourceType.Contains("weapon", StringComparison.OrdinalIgnoreCase) ||
            sourceType.Contains("武器", StringComparison.Ordinal);
        bool isCharacter =
            sourceType.Contains("avatar", StringComparison.OrdinalIgnoreCase) ||
            sourceType.Contains("character", StringComparison.OrdinalIgnoreCase) ||
            sourceType.Contains("角色", StringComparison.Ordinal);

        if (!isWeapon && !isCharacter)
        {
            return sourceType.Trim();
        }

        return language switch
        {
            GachaExportLanguages.English =>
                isWeapon ? "Weapon" : "Character",
            _ => isWeapon ? "武器" : "角色"
        };
    }

    public async ValueTask<int> GetRankTypeAsync(
        GachaRecord record,
        CancellationToken cancellationToken)
    {
        GachaItemMetadata? metadata =
            await GetMetadataAsync(record, cancellationToken);
        return record.RankType ?? metadata?.RankType
            ?? throw MissingValue(record, "rank_type");
    }

    public async ValueTask<string> GetReadableItemNameAsync(
        GachaRecord record,
        string language,
        CancellationToken cancellationToken)
    {
        try
        {
            return await GetItemNameAsync(record, language, cancellationToken);
        }
        catch (InvalidDataException)
        {
            return !string.IsNullOrWhiteSpace(record.ItemId)
                ? $"Unknown ({record.ItemId})"
                : "Unknown";
        }
    }

    public async ValueTask<string> GetReadableItemTypeAsync(
        GachaRecord record,
        string language,
        CancellationToken cancellationToken)
    {
        try
        {
            return await GetItemTypeAsync(record, language, cancellationToken);
        }
        catch (InvalidDataException)
        {
            return "Unknown";
        }
    }

    public async ValueTask<int?> GetReadableRankTypeAsync(
        GachaRecord record,
        CancellationToken cancellationToken)
    {
        try
        {
            return await GetRankTypeAsync(record, cancellationToken);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    public static string GetPoolKey(GachaRecord record)
    {
        // Use the effective code for unknown pools as well. A single Unknown enum
        // bucket would incorrectly merge their counters and Markdown summaries.
        string? type = string.IsNullOrWhiteSpace(record.UigfGachaType)
            ? record.GachaType : record.UigfGachaType;
        return GachaSystems.NormalizeType(type?.Trim() ?? string.Empty);
    }

    public static string GetPoolName(GachaRecord record, string language) =>
        GetPoolName(GachaPoolGroupResolver.Resolve(record), GetPoolKey(record), language);

    public static string GetPoolName(GachaPoolGroup group, string poolKey, string language) =>
        language switch
        {
            GachaExportLanguages.TraditionalChinese => group switch
            {
                GachaPoolGroup.Novice => "新手祈願",
                GachaPoolGroup.Standard => "常駐祈願",
                GachaPoolGroup.CharacterEvent => "角色活動祈願",
                GachaPoolGroup.WeaponEvent => "武器活動祈願",
                GachaPoolGroup.Chronicled => "集錄祈願",
                GachaPoolGroup.StandardOde => "常駐頌願",
                GachaPoolGroup.EventOde => "活動頌願",
                _ => $"未知卡池（{poolKey}）"
            },
            GachaExportLanguages.English => group switch
            {
                GachaPoolGroup.Novice => "Beginners' Gacha",
                GachaPoolGroup.Standard => "Wanderlust Invocation",
                GachaPoolGroup.CharacterEvent => "Character Event Gacha",
                GachaPoolGroup.WeaponEvent => "Weapon Event Gacha",
                GachaPoolGroup.Chronicled => "Chronicled Gacha",
                GachaPoolGroup.StandardOde => "Standard Ode",
                GachaPoolGroup.EventOde => "Event Ode",
                _ => $"Unknown Gacha ({poolKey})"
            },
            _ => group == GachaPoolGroup.Unknown
                ? $"未知卡池（{poolKey}）"
                : GachaPoolGroupResolver.GetDisplayName(group)
        };

    private async ValueTask<GachaItemMetadata?> GetMetadataAsync(
        GachaRecord record,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(record.ItemId))
        {
            if (string.IsNullOrWhiteSpace(record.ItemName))
            {
                return null;
            }

            string itemName = record.ItemName.Trim();
            if (!metadataByName.TryGetValue(
                itemName,
                out GachaItemMetadata? nameMetadata))
            {
                nameMetadata = await metadataProvider.FindByNameAsync(
                    record.MetadataGame,
                    itemName,
                    cancellationToken);
                metadataByName.Add(itemName, nameMetadata);
                if (nameMetadata is not null)
                {
                    metadataCache.TryAdd(
                        record.MetadataGame + ":" + nameMetadata.ItemId,
                        nameMetadata);
                }
            }

            return nameMetadata;
        }

        string itemId = record.ItemId.Trim();
        if (!metadataCache.TryGetValue(record.MetadataGame + ":" + itemId, out GachaItemMetadata? metadata))
        {
            metadata = await metadataProvider.FindByIdAsync(
                record.MetadataGame,
                itemId,
                cancellationToken);
            metadataCache.Add(record.MetadataGame + ":" + itemId, metadata);
        }

        return metadata;
    }

    private static InvalidDataException MissingValue(
        GachaRecord record,
        string field)
    {
        return new InvalidDataException(
            $"记录 {record.SourceRecordId} 无法补全 {field}。");
    }
}
