// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Services.Inventory;

namespace FurinaChronicle.Infrastructure.Metadata;

public sealed class EmbeddedBagCatalog : IBagCatalog, IDisposable
{
    private readonly Lazy<ZipArchive> icons = new(() => new ZipArchive(EmbeddedMetadata.Open(EmbeddedMetadata.BagIcons)));
    private readonly Lazy<Index> chinese = new(() => new Index("CHS", "EN"));
    private readonly Lazy<Index> english = new(() => new Index("EN", "CHS"));
    private readonly Lazy<AttributesIndex> stats = new(() => new AttributesIndex());

    private Index Localized(string locale) => locale == "zh-Hans" ? chinese.Value : english.Value;

    public BagDefinition? Lookup(BagEntry entry, string locale)
    {
        var catalog = Localized(locale);
        if (catalog.Find(entry) is not { } row) return null;
        var set = catalog.Sets.GetValueOrDefault(row.SetId);
        var icon = entry.Weapon is { Promotion: >= 2 } && HasIcon(row.AwakenIcon) ? row.AwakenIcon :
            HasIcon(row.Icon) ? row.Icon : HasIcon(row.ItemIcon) ? row.ItemIcon : null;
        return new(row.Name, row.Description, row.TypeDescription, row.WeaponType ?? row.EquipType ?? row.MaterialType,
            row.RankLevel, icon, set?.Name ?? "", row.Comfort);
    }

    public IReadOnlyList<BagEffect> Effects(BagEntry entry, string locale)
    {
        var catalog = Localized(locale);
        if (catalog.Find(entry) is not { } row) return [];
        if (entry.Weapon is { } weapon && row.Affix is { } affix)
        {
            var level = affix.Descriptions.FirstOrDefault(description => description.Level + 1 == weapon.RefinementRank());
            if (level is not null) return [new(0, affix.Name, level.Description)];
        }
        if (entry.Artifact is not null && catalog.Sets.TryGetValue(row.SetId, out var set))
            return set.NeedNumber.Zip(set.Descriptions, (pieces, text) => new BagEffect(pieces, set.Name, text)).ToArray();
        return [];
    }

    public IReadOnlyList<BagAttribute> Attributes(BagEntry entry)
    {
        if (entry.Artifact is null && entry.Weapon is null) return [];
        var index = english.IsValueCreated ? english.Value : chinese.Value;
        return stats.Value.Resolve(entry, index.Find(entry));
    }

    private bool HasIcon(string? icon)
    {
        if (string.IsNullOrEmpty(icon)) return false;
        lock (icons) return icons.Value.GetEntry(icon + ".png") is not null;
    }

    public Stream? OpenIcon(string icon)
    {
        lock (icons)
        {
            if (icons.Value.GetEntry(icon + ".png") is not { } entry) return null;
            using var input = entry.Open();
            var buffer = new byte[checked((int)entry.Length)];
            input.ReadExactly(buffer);
            return new MemoryStream(buffer, writable: false);
        }
    }

    public void Dispose()
    {
        lock (icons)
            if (icons.IsValueCreated) icons.Value.Dispose();
    }

    private static CatalogRow[] Read(ZipArchive zip, string file)
    {
        using var stream = (zip.GetEntry(file + ".json") ?? throw new InvalidDataException("Missing bag metadata.")).Open();
        return JsonSerializer.Deserialize(stream, BagCatalogJson.Default.CatalogRowArray)
            ?? throw new InvalidDataException("Invalid bag metadata.");
    }

    private sealed class Index
    {
        public readonly Dictionary<uint, CatalogRow> Sets = [];
        private readonly Dictionary<uint, CatalogRow> materials = [];
        private readonly Dictionary<uint, CatalogRow> weapons = [];
        private readonly Dictionary<uint, CatalogRow> artifacts = [];
        private readonly Dictionary<uint, CatalogRow> furnishings = [];
        private readonly Dictionary<uint, CatalogRow> beyond = [];
        private readonly Dictionary<uint, CatalogRow> facilities = [];
        private readonly Dictionary<uint, CatalogRow> specialWeapons = [];

        public Index(string language, string fallback)
        {
            using var archive = new ZipArchive(EmbeddedMetadata.Open(EmbeddedMetadata.BagCatalog));
            foreach (string directory in new[] { language, fallback })
            {
                Add("Material", materials);
                Add("MaterialSupplement", materials);
                Add("Weapon", weapons);
                Add("TpsWeaponSupplement", specialWeapons);
                Add("BeyondHallFacilitySupplement", facilities);
                Add("Reliquary", artifacts);
                Add("ReliquarySet", Sets);
                Add("Furniture", furnishings);
                Add("BeyondItem", beyond);

                void Add(string file, Dictionary<uint, CatalogRow> table)
                {
                    foreach (var row in Read(archive, directory + "/" + file))
                    {
                        if (string.IsNullOrWhiteSpace(row.Name)) continue;
                        if (row.Ids is { } ids)
                            foreach (var id in ids) table.TryAdd(id, row);
                        else table.TryAdd(file == "ReliquarySet" ? row.SetId : row.Id, row);
                    }
                }
            }
        }

        public CatalogRow? Find(BagEntry entry)
        {
            var id = entry.ItemId;
            return entry.Kind switch
            {
                BagEntryKind.Weapon => weapons.GetValueOrDefault(id),
                BagEntryKind.SpecialWeapon => specialWeapons.GetValueOrDefault(id),
                BagEntryKind.Unknown when specialWeapons.ContainsKey(id) => specialWeapons[id],
                BagEntryKind.Artifact => artifacts.GetValueOrDefault(id),
                BagEntryKind.Furniture => furnishings.GetValueOrDefault(id) ?? materials.GetValueOrDefault(id),
                BagEntryKind.Facility => facilities.GetValueOrDefault(id) ?? furnishings.GetValueOrDefault(id),
                BagEntryKind.BeyondMaterial => beyond.GetValueOrDefault(id) ?? materials.GetValueOrDefault(id),
                _ => materials.GetValueOrDefault(id) ?? beyond.GetValueOrDefault(id) ?? furnishings.GetValueOrDefault(id),
            };
        }
    }

    private sealed class AttributesIndex
    {
        private readonly Dictionary<uint, int> main;
        private readonly Dictionary<(int, uint, int), double> levels = [];
        private readonly Dictionary<uint, CatalogRow> rolls;
        private readonly Dictionary<(uint, int), double> curves = [];
        private readonly Dictionary<(uint, uint, int), double> promotions = [];

        public AttributesIndex()
        {
            using var zip = new ZipArchive(EmbeddedMetadata.Open(EmbeddedMetadata.BagCatalog));
            main = Read(zip, "ReliquaryMainAffix").ToDictionary(row => row.Id, row => row.Type);
            rolls = Read(zip, "ReliquarySubAffix").ToDictionary(row => row.Id);
            foreach (var row in Read(zip, "ReliquaryMainAffixLevel"))
            foreach (var value in row.Properties)
                levels[(row.Rank, row.Level, value.Type)] = value.Value;
            foreach (var row in Read(zip, "WeaponCurve"))
            foreach (var value in row.Curves)
                curves[(row.Level, value.Type)] = value.Value;
            foreach (var row in Read(zip, "WeaponPromote"))
            foreach (var value in row.AddProperties)
                promotions[(row.Id, row.Level, value.Type)] = value.Value;
        }

        public IReadOnlyList<BagAttribute> Resolve(BagEntry entry, CatalogRow? row)
        {
            List<BagAttribute> result = [];
            if (row is not null && entry.Weapon is { } weapon)
            {
                foreach (var prop in row.GrowCurves)
                {
                    if (!curves.TryGetValue((weapon.Level, (int)prop.Value), out var curve)) continue;
                    if (!promotions.TryGetValue((row.PromoteId, weapon.Promotion, prop.Type), out var bonus) &&
                        weapon.Promotion > 0 && prop.Type == 4) continue;
                    result.Add(new(prop.Type == 4 ? BagAttributeKind.Main : BagAttributeKind.Secondary,
                        prop.Type, prop.InitValue * curve + bonus, 0));
                }
            }
            if (entry.Artifact is not { } artifact) return result;
            int property = main.GetValueOrDefault(artifact.MainProperty);
            result.Add(new(BagAttributeKind.Main, property,
                row is not null && levels.TryGetValue((row.RankLevel, artifact.Level, property), out var value)
                    ? value : null, artifact.MainProperty));
            var active = new Dictionary<int, int>();
            foreach (uint id in artifact.Rolls)
            {
                if (!rolls.TryGetValue(id, out var stat))
                    result.Add(new(BagAttributeKind.Secondary, 0, null, id));
                else if (active.TryGetValue(stat.Type, out int index))
                {
                    var first = result[index];
                    result[index] = first with { Value = first.Value + stat.Value, Enhancements = first.Enhancements + 1 };
                }
                else
                {
                    active[stat.Type] = result.Count;
                    result.Add(new(BagAttributeKind.Secondary, stat.Type, stat.Value, id));
                }
            }
            foreach (uint id in artifact.Definite)
            {
                var stat = rolls.GetValueOrDefault(id);
                if (stat is null || active.TryAdd(stat.Type, result.Count))
                    result.Add(new(BagAttributeKind.Inactive, stat?.Type ?? 0, stat?.Value, id));
            }
            foreach (uint id in artifact.Purchased)
            {
                var stat = rolls.GetValueOrDefault(id);
                int propertyId = stat?.Type ?? (id <= int.MaxValue && active.ContainsKey((int)id) ? (int)id : 0);
                result.Add(new(BagAttributeKind.Purchased, propertyId, stat?.Value, id));
            }
            return result;
        }
    }
}

internal sealed class CatalogRow
{
    public uint Id { get; init; }
    public uint[]? Ids { get; init; }
    public uint SetId { get; init; }
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string TypeDescription { get; init; } = "";
    public string? Icon { get; init; }
    public string? ItemIcon { get; init; }
    public string? AwakenIcon { get; init; }
    public int RankLevel { get; init; }
    public int MaterialType { get; init; }
    public int? WeaponType { get; init; }
    public int? EquipType { get; init; }
    public int Comfort { get; init; }
    public uint PromoteId { get; init; }
    public CatalogAffix? Affix { get; init; }
    public int[] NeedNumber { get; init; } = [];
    public string[] Descriptions { get; init; } = [];
    public uint Level { get; init; }
    public int Type { get; init; }
    public int Rank { get; init; }
    public double Value { get; init; }
    public CatalogProperty[] GrowCurves { get; init; } = [];
    public CatalogProperty[] Properties { get; init; } = [];
    public CatalogProperty[] Curves { get; init; } = [];
    public CatalogProperty[] AddProperties { get; init; } = [];
}

internal sealed record CatalogAffix(string Name, CatalogDescription[] Descriptions);
internal sealed record CatalogDescription(int Level, string Description);
internal readonly record struct CatalogProperty(int Type, double Value, double InitValue);

[JsonSerializable(typeof(CatalogRow[]))]
internal sealed partial class BagCatalogJson : JsonSerializerContext;
