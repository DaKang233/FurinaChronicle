// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Infrastructure.ThirdParty;
using SQLite;
using System.Text.Json;

namespace FurinaChronicle.Phase12Probe;

internal enum QuantityCheck
{
    Missing,
    StoredZero,
    Present,
    Match,
    Mismatch,
}

internal sealed record EquipmentAssignments(int WithAvatar, int Unequipped, int Unknown);

internal sealed record BackpackInspection(
    int Rows,
    int DistinctIds,
    int NonInstanceRows,
    int WeaponRows,
    int ReliquaryRows,
    EquipmentAssignments? StoredAssignments,
    IReadOnlyDictionary<uint, QuantityCheck> Samples,
    IReadOnlyDictionary<CatalogKind, int>? CatalogRows)
{
    // Freeze the scope before a run. The diamond is a separate absence/zero control.
    public static IReadOnlyList<uint> Materials => BagMaterials.Ids;
    public const uint Control = 104104;

    public bool HasAllSamples => Materials.All(id => Samples[id] != QuantityCheck.Missing);
    public bool AllMaterialsMatch => Materials.All(id => Samples[id] == QuantityCheck.Match);
    public int MatchedMaterials => Materials.Count(id => Samples[id] == QuantityCheck.Match);

    public static async Task<BackpackInspection> InspectAsync(
        string path, IReadOnlyDictionary<uint, uint>? gameCounts = null, string? catalogDirectory = null,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        Dictionary<uint, CatalogKind>? catalog;
        try
        {
            catalog = catalogDirectory is null ? null : ReadCatalog(catalogDirectory);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new InvalidDataException("物品目录结构不受支持。");
        }
        var totals = catalog is null ? null : Enum.GetValues<CatalogKind>().ToDictionary(kind => kind, _ => 0);
        using var snapshot = new ThirdPartySnapshot();
        using var db = await ThirdPartyDatabase.OpenSnapshotAsync(snapshot, Path.GetFullPath(path), token);
        if (db.ExecuteScalar<int>("""
                SELECT count(*) FROM sqlite_schema WHERE type = 'table'
                AND name IN ('backpack_archives', 'backpack_items')
                """) != 2)
            throw new InvalidDataException("找不到受支持的背包表。");

        if (db.ExecuteScalar<long>("SELECT count(*) FROM backpack_archives") != 1)
            throw new InvalidDataException("需要只含一个背包存档的隔离库，不能跨存档合并检查。");
        var archive = db.ExecuteScalar<string>("SELECT InnerId FROM backpack_archives");
        if (!Guid.TryParse(archive, out var id) || id == Guid.Empty)
            throw new InvalidDataException("背包存档标识无效。");

        bool hasAssignments = db.ExecuteScalar<int>("""
            SELECT EXISTS(SELECT 1 FROM pragma_table_info('backpack_items')
                WHERE name = 'EquippedAvatarId' COLLATE NOCASE)
            """) != 0;
        if (hasAssignments && db.ExecuteScalar<int>("""
                SELECT EXISTS(SELECT 1 FROM backpack_items WHERE EquippedAvatarId IS NOT NULL AND
                    (typeof(EquippedAvatarId) <> 'integer' OR EquippedAvatarId NOT BETWEEN 0 AND 4294967295
                    OR (Guid = 0 AND EquippedAvatarId <> 0)))
                """) != 0)
            throw new InvalidDataException("装备角色字段无效。");

        // Check SQLite storage classes before the driver can coerce NULL or text into an integer.
        if (db.ExecuteScalar<int>("""
                SELECT EXISTS(SELECT 1 FROM backpack_items WHERE
                    ArchiveId IS NOT ? OR typeof(ArchiveId) <> 'text' OR
                    typeof(ItemId) <> 'integer' OR ItemId NOT BETWEEN 1 AND 4294967295 OR
                    typeof(Count) <> 'integer' OR Count NOT BETWEEN 0 AND 4294967295 OR
                    typeof(Guid) <> 'integer' OR typeof(Level) <> 'integer' OR
                    (Guid = 0 AND (MainPropId IS NOT NULL OR Level <> 0)) OR
                    (Guid <> 0 AND (Count <> 1 OR Level NOT BETWEEN 1 AND 4294967295)) OR
                    (MainPropId IS NOT NULL AND (typeof(MainPropId) <> 'integer' OR MainPropId NOT BETWEEN 1 AND 4294967295)))
                """, archive) != 0)
            throw new InvalidDataException("行归属、物品编号、数量或装备字段无效。");

        var itemIds = new HashSet<uint>();
        var instances = new HashSet<long>();
        var counts = new Dictionary<uint, uint>();
        int reliquaries = 0, withAvatar = 0, unequipped = 0;
        string query = hasAssignments
            ? "SELECT ItemId, Count, Guid, MainPropId, EquippedAvatarId FROM backpack_items"
            : "SELECT ItemId, Count, Guid, MainPropId FROM backpack_items";
        foreach (var row in db.DeferredQuery<ItemRow>(query))
        {
            token.ThrowIfCancellationRequested();
            itemIds.Add(row.ItemId);
            if (catalog is not null && totals is not null)
            {
                var kind = catalog.GetValueOrDefault(row.ItemId);
                if (kind != CatalogKind.Unknown && !row.MatchesShape(kind)) kind = CatalogKind.Conflict;
                totals[kind]++;
            }

            if (row.Guid == 0)
            {
                if (!counts.TryAdd(row.ItemId, row.Count))
                    throw new InvalidDataException("非实例物品编号重复，不能相加或取最后一条。");
                continue;
            }

            if (Materials.Contains(row.ItemId) || row.ItemId == Control || !instances.Add(row.Guid))
                throw new InvalidDataException("装备实例标识重复或与材料样本冲突。");
            if (row.MainPropId.HasValue) reliquaries++;
            if (row.EquippedAvatarId is > 0) withAvatar++;
            if (row.EquippedAvatarId is 0) unequipped++;
        }

        if (itemIds.Count == 0)
            throw new InvalidDataException("没有采集结果，无法核对数量。");

        var samples = Materials.Append(Control).ToDictionary(key => key, key =>
        {
            if (!counts.TryGetValue(key, out var value)) return QuantityCheck.Missing;
            if (gameCounts is not null && gameCounts.TryGetValue(key, out var expected))
                return expected == value ? QuantityCheck.Match : QuantityCheck.Mismatch;
            return value == 0 ? QuantityCheck.StoredZero : QuantityCheck.Present;
        });
        // Extended may retain an earlier assignment when the current capture has no avatar data.
        EquipmentAssignments? stored = hasAssignments
            ? new(withAvatar, unequipped, instances.Count - withAvatar - unequipped)
            : null;
        return new(counts.Count + instances.Count, itemIds.Count, counts.Count,
            instances.Count - reliquaries, reliquaries, stored, samples, totals);
    }

    private static Dictionary<uint, CatalogKind> ReadCatalog(string directory)
    {
        var result = new Dictionary<uint, CatalogKind>();
        foreach (CatalogKind kind in new[] { CatalogKind.Material, CatalogKind.Furniture,
            CatalogKind.Weapon, CatalogKind.Reliquary, CatalogKind.BeyondItem })
        {
            using var input = File.OpenRead(Path.Combine(directory, $"{kind}.json"));
            using var document = JsonDocument.Parse(input);
            foreach (var row in document.RootElement.EnumerateArray())
            {
                if (kind == CatalogKind.Reliquary)
                {
                    foreach (var id in row.GetProperty("Ids").EnumerateArray()) Add(id);
                }
                else Add(row.GetProperty("Id"));
            }

            void Add(JsonElement element)
            {
                if (!element.TryGetUInt32(out uint id) || id == 0 || !result.TryAdd(id, kind))
                    throw new InvalidDataException("目录中的物品编号无效或重复。");
            }
        }
        if (Materials.Append(Control).Any(id => result.GetValueOrDefault(id) != CatalogKind.Material))
            throw new InvalidDataException("物品目录未将全部样本识别为材料。");
        return result;
    }

    private sealed class ItemRow
    {
        public uint ItemId { get; set; }
        public uint Count { get; set; }
        public long Guid { get; set; }
        public uint? MainPropId { get; set; }
        public uint? EquippedAvatarId { get; set; }

        public bool MatchesShape(CatalogKind kind) => kind switch
        {
            CatalogKind.Weapon => Guid != 0 && MainPropId is null,
            CatalogKind.Reliquary => Guid != 0 && MainPropId.HasValue,
            _ => Guid == 0,
        };
    }
}

internal enum CatalogKind
{
    Unknown,
    Material,
    Furniture,
    Weapon,
    Reliquary,
    BeyondItem,
    Conflict,
}
