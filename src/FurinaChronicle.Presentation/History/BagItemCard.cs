// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Services.Inventory;
using static FurinaChronicle.Presentation.Localization.AppLanguage;

namespace FurinaChronicle.Presentation.History;

public enum BagCategory
{
    All, Weapons, Artifacts, Upgrade, Food, Materials, Gadgets, Quest, Precious, Furniture, Beyond, Other,
}

public enum BagSort { Rarity, Level, Quantity, Name, Change, Locked, Marked, Refinement, Type }

public sealed record BagTab(BagCategory Category, string Title, int Count)
{
    public string Label => $"{Title} {Count:N0}";
}

public sealed class BagItemCard
{
    private readonly IBagCatalog catalog;

    internal BagItemCard(IBagCatalog catalog, BagComparisonRow row)
    {
        this.catalog = catalog;
        Row = row;
        var item = row.Item;
        ItemId = item.ItemId.ToString(CultureInfo.InvariantCulture);
        Definition = catalog.Lookup(item, Culture.Name);
        Name = Definition?.Name ?? Format($"Item {ItemId}");
        Rarity = Math.Clamp(Definition?.Rarity ?? 0, 0, 5);
        Category = Classify(item, Definition);
        TypeName = item.Kind switch
        {
            BagEntryKind.Weapon => CharacterLabels.WeaponType(Definition?.TypeId, null),
            BagEntryKind.SpecialWeapon => Text("Special weapon"),
            BagEntryKind.Facility => Text("Miliastra facility"),
            BagEntryKind.Artifact => CharacterLabels.ArtifactSlot(Definition?.TypeId, null),
            _ => Definition?.TypeName,
        } is { Length: > 0 } type ? type : CategoryName(Category);
        Earlier = Value(row.Earlier);
        Current = Value(row.Later);
        Change = row.Change switch
        {
            BagChangeKind.EarlierOnly => Text("Earlier only"),
            BagChangeKind.LaterOnly => Text("Later only"),
            BagChangeKind.UnmatchedInstance => Text("Instance unknown"),
            BagChangeKind.Changed when row.Difference is null or 0 => Text("Details changed"),
            _ => row.Difference?.ToString("+#,0;-#,0;0", CultureInfo.CurrentCulture) ?? "—",
        };
    }

    public BagComparisonRow Row { get; }
    public BagDefinition? Definition { get; }
    public string ItemId { get; }
    public string Name { get; }
    public int Rarity { get; }
    public BagCategory Category { get; }
    public string TypeName { get; }
    public long? Quantity => Row.Later?.Quantity;
    public string Earlier { get; }
    public string Current { get; }
    public string Change { get; }
    public string Icon => Definition?.Icon ?? "";
    public string Background => ItemRarityPresentation.Background(Rarity);
    public bool HasStars => Rarity > 0;
    public string Stars => ItemRarityPresentation.Stars(Rarity);
    public string DetailId => HasStars ? $"{Stars}  ID {ItemId}" : $"ID {ItemId}";
    public uint Level => Row.Item.Weapon?.Level ?? (Row.Item.Artifact is { Level: > 0 } a ? a.Level - 1 : 0);
    public bool Locked => Row.Item.Weapon?.Locked == true || Row.Item.Artifact?.Locked == true;
    public bool Marked => Row.Item.Artifact?.Marked == true;
    public long Refinement => Row.Item.Weapon?.RefinementRank() ?? 0;
    public string Flags => (Locked ? "🔒" : "") + (Marked ? "◆" : "");
    public string Amount => Row.Later is null ? Earlier : Current;
    public bool HasDifference => Row.Change is BagChangeKind.Changed or BagChangeKind.EarlierOnly or
        BagChangeKind.LaterOnly or BagChangeKind.UnmatchedInstance;
    public string DifferenceBadge => HasDifference ? Change : "";
    public string Label => $"{Name} · {Amount} {Flags} {DifferenceBadge}".Trim();
    public string DetailTitle => $"{Name} · ID {ItemId}";
    public string Placeholder => Icon.Length != 0 ? "" : Category switch
    {
        BagCategory.Weapons => "⚔", BagCategory.Artifacts => "✿", BagCategory.Furniture => "⌂",
        BagCategory.Quest => "!", BagCategory.Food => "♨", BagCategory.Precious => "✦",
        BagCategory.Upgrade => "↑", BagCategory.Beyond => "◇", _ => "◈",
    };

    public Stream? OpenIcon() => Icon.Length == 0 ? null : catalog.OpenIcon(Icon);

    public bool Matches(string query) =>
        query.Length == 0 || ItemId.Contains(query, StringComparison.Ordinal) ||
        Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        TypeName.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
        Definition?.SetName.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true ||
        Row.Item.InstanceId?.Contains(query, StringComparison.Ordinal) == true;

    private static string Value(BagListing? listing)
    {
        if (listing is null) return "—";
        if (listing.Item.Weapon is { } w)
            return Format($"Lv. {w.Level} · R{w.RefinementRank()}");
        if (listing.Item.Artifact is { } a)
            return a.Level > 0 ? $"+{a.Level - 1}" : Text("Unknown");
        return listing.Quantity?.ToString("N0") ?? Text("Unknown");
    }

    internal static BagCategory Classify(BagEntry item, BagDefinition? definition) => item.Kind switch
    {
        BagEntryKind.Weapon or BagEntryKind.SpecialWeapon => BagCategory.Weapons,
        BagEntryKind.Artifact => BagCategory.Artifacts,
        BagEntryKind.Furniture => BagCategory.Furniture,
        BagEntryKind.BeyondMaterial or BagEntryKind.Facility => BagCategory.Beyond,
        _ => item.ItemId switch
        {
            >= 201 and <= 207 or >= 141001 and <= 200000 or 220007 => BagCategory.Precious,
            >= 108000 and < 109000 => BagCategory.Food,
            >= 101001 and <= 101500 or >= 130001 and <= 141000 when definition is not null => BagCategory.Materials,
            >= 220000 and <= 221000 => BagCategory.Gadgets,
            _ => definition?.TypeId switch
            {
                6 or 7 or 11 or 13 or 14 or 20 or 72 or 73 => BagCategory.Upgrade,
                2 or 41 or 46 or 49 or 64 => BagCategory.Quest,
                5 or 8 or 10 or 12 or 22 or 24 or 36 or 47 => BagCategory.Precious,
                1 or 37 => BagCategory.Food,
                18 or 21 or 28 or 32 or 33 or 53 => BagCategory.Gadgets,
                null => BagCategory.Other,
                _ => BagCategory.Materials,
            },
        },
    };

    public static string CategoryName(BagCategory category) => category switch
    {
        BagCategory.All => Text("All"),
        BagCategory.Weapons => Text("Weapons"),
        BagCategory.Artifacts => Text("Artifacts"),
        BagCategory.Upgrade => Text("Development Items"),
        BagCategory.Food => Text("Food"),
        BagCategory.Materials => Text("Materials"),
        BagCategory.Gadgets => Text("Gadgets"),
        BagCategory.Quest => Text("Quest Items"),
        BagCategory.Precious => Text("Precious Items"),
        BagCategory.Furniture => Text("Furnishings"),
        BagCategory.Beyond => Text("Miliastra"),
        _ => Text("Other"),
    };

    public static string SortLabel(BagSort sort) => sort switch
    {
        BagSort.Rarity => Text("Rarity"),
        BagSort.Level => Text("Level"),
        BagSort.Quantity => Text("Quantity"),
        BagSort.Name => Text("Name"),
        BagSort.Change => Text("Change"),
        BagSort.Locked => Text("Locked"),
        BagSort.Marked => Text("Marked"),
        BagSort.Refinement => Text("Refinement Rank"),
        _ => Text("Type"),
    };
}
