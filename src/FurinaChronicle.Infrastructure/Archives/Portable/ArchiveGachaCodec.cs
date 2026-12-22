// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.Infrastructure.Archives.Portable;

internal static class ArchiveGachaCodec
{
    internal static ArchiveDatasetDescriptor ResolveDataset(ArchiveManifest manifest)
    {
        var candidates = manifest.Datasets.Where(d => d.DatasetReference == "gacha-history" ||
            d.Kind == "gacha-history" || d.Format == "furina-archive-gacha-history" ||
            d.Paths.Contains(ArchivePackageWriter.GachaHistoryPath)).ToArray();
        if (candidates is not [{ DatasetReference: "gacha-history", Kind: "gacha-history",
            Format: "furina-archive-gacha-history", Required: true, Paths: [ArchivePackageWriter.GachaHistoryPath] }])
            throw new ArchivePackageException(ArchivePackageErrorCode.InvalidPackage,
                "The Gacha history descriptor is invalid.");
        if (candidates[0].FormatVersion != ArchiveVersionDispatcher.GachaHistoryVersion(manifest.FormatVersion))
            throw new ArchivePackageException(ArchivePackageErrorCode.UnsupportedVersion,
                "The Gacha history version does not match the Archive version.");
        return candidates[0];
    }

    internal static void ValidateSystem(ArchiveGachaHistoryLine line, bool includesOdes)
    {
        bool ode = GachaSystems.IsOdeId(line.ExternalRecordId);
        if (ode && !includesOdes)
            throw new ArchivePackageException(ArchivePackageErrorCode.UnsupportedVersion,
                "This Archive version cannot contain Odes.");
        if (ode && !GachaSystems.IsNumber(GachaSystems.SourceId(line.ExternalRecordId)))
            throw new ArchivePackageException(ArchivePackageErrorCode.InvalidReference,
                "Invalid Ode history reference.");
        if (line.Record is not null) ValidateRecord(line.Record);
        if (line.Revision?.Before is not null) ValidateRecord(line.Revision.Before);
        if (line.Revision?.After is not null) ValidateRecord(line.Revision.After);
    }

    internal static void ValidateRecord(GachaRecord record)
    {
        if (string.IsNullOrWhiteSpace(record.ExternalRecordId) || record.Provenance is null)
            throw new ArchivePackageException(ArchivePackageErrorCode.InvalidReference,
                "Missing Gacha record identity or provenance.");
        try
        {
            GachaSystems.Validate(record);
        }
        catch (ArgumentException error)
        {
            throw new ArchivePackageException(ArchivePackageErrorCode.InvalidPackage,
                "Invalid Gacha history fields.", innerException: error);
        }
    }

    internal static GachaRecord ReadStandard(
        Guid accountId, GachaSystem system, IReadOnlyDictionary<string, string> fields)
    {
        string id = Required("id");
        string itemId = Required("item_id");
        bool ode = system == GachaSystem.Ode;
        foreach (string key in fields.Keys)
        {
            if (key is "id" or "item_id" or "item_type" or "rank_type" or "time") continue;
            if (ode ? key is "item_name" or "op_gacha_type" or "schedule_id" or "is_up"
                    : key is "name" or "gacha_type" or "uigf_gacha_type" or "count") continue;
            throw new JsonException("Unexpected field in embedded UIGF section.");
        }
        string type = Required(ode ? "op_gacha_type" : "gacha_type");
        if (!GachaSystems.IsNumber(id) || GachaSystems.SystemFor(type) != system ||
            !DateTimeOffset.TryParseExact(Required("time"), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out DateTimeOffset time))
            throw new JsonException("Invalid Gacha identity, type or time.");
        int? rank = !ode && fields.GetValueOrDefault("rank_type") == "" ? null : Number("rank_type");
        var record = new GachaRecord(accountId, GachaSystems.RecordId(system, id),
            ode ? Required("item_name") : fields.GetValueOrDefault("name"), rank, time)
        {
            ItemType = ode ? Required("item_type") : fields.GetValueOrDefault("item_type"),
            ItemId = itemId,
            GachaType = type,
            UigfGachaType = ode ? GachaSystems.NormalizeType(type) : Required("uigf_gacha_type"),
            ScheduleId = ode ? Required("schedule_id") : null,
            IsUp = fields.ContainsKey("is_up") ? Number("is_up") : null,
            Count = ode ? 1 : Number("count"),
        };
        if (record.Count <= 0 || !GachaSystems.ValidRank(type, rank))
            throw new JsonException("Invalid Gacha rank or count.");
        try
        {
            GachaSystems.Validate(record);
        }
        catch (ArgumentException error)
        {
            throw new JsonException("Invalid embedded Gacha fields.", error);
        }
        return record;

        string Required(string key) =>
            fields.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value)
                ? value : throw new JsonException("Missing embedded UIGF field.");

        int Number(string key) =>
            int.TryParse(Required(key), NumberStyles.None, CultureInfo.InvariantCulture, out int value)
                ? value : throw new JsonException("Invalid embedded UIGF integer.");
    }
}
