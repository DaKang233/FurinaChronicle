// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Infrastructure.Metadata;
using FurinaChronicle.Services.Inventory;

namespace FurinaChronicle.Tests.Infrastructure.Metadata;

public sealed class EmbeddedBagCatalogTests
{
    [Fact]
    public void CatalogResolvesBothLocalesAndItemKindsOffline()
    {
        using var catalog = new EmbeddedBagCatalog();
        var sword = new BagEntry(BagEntryKind.Weapon, 11510, "123", 1,
            new(90, 0, 6, true, false, [new(1, 4)]));
        var weapon = catalog.Lookup(sword, "en")!;
        Assert.Equal("Haran Geppaku Futsu", weapon.Name);
        Assert.Equal("波乱月白经津", catalog.Lookup(sword, "zh-Hans")!.Name);
        Assert.Contains("24%", Assert.Single(catalog.Effects(sword, "en")).Description);
        var stats = catalog.Attributes(sword);
        Assert.Equal(608, Math.Round(stats.Single(a => a.Property == 4).Value!.Value));
        Assert.Equal(33.1, Math.Round(100 * stats.Single(a => a.Property == 20).Value!.Value, 1));
        using var png = catalog.OpenIcon(weapon.Icon!)!;
        Assert.Equal(137, png.ReadByte());
        Assert.Equal("原石", catalog.Lookup(new(BagEntryKind.Virtual, 201, null, 5), "zh-Hans")!.Name);
        Assert.NotEmpty(catalog.Lookup(new(BagEntryKind.Furniture, 360101, null, 1), "en")!.Name);
        Assert.NotEmpty(catalog.Lookup(new(BagEntryKind.BeyondMaterial, 250001, null, 8), "en")!.Name);
        Assert.Null(catalog.Lookup(new(BagEntryKind.Material, uint.MaxValue, null, 1), "en"));
        Assert.Null(catalog.OpenIcon("missing"));
    }

    [Fact]
    public void SpecialWeaponAndFacilityComeFromTheSupplementInBothLanguages()
    {
        using var catalog = new EmbeddedBagCatalog();
        foreach (var entry in new[]
            {
                new BagEntry(BagEntryKind.SpecialWeapon, 224001, "1", 1),
                new BagEntry(BagEntryKind.Facility, 351101, "2", 3),
            })
        {
            var zh = catalog.Lookup(entry, "zh-Hans")!;
            var en = catalog.Lookup(entry, "en")!;
            Assert.NotEmpty(zh.Name);
            Assert.NotEmpty(en.Name);
            Assert.NotEqual(zh.Name, en.Name);
            Assert.Equal(4, en.Rarity);
            Assert.Empty(catalog.Attributes(entry));
        }
    }

    [Fact]
    public void SelectedPropertyIdsAreLabelsAndDoNotAddAnotherRoll()
    {
        using var catalog = new EmbeddedBagCatalog();
        var entry = new BagEntry(BagEntryKind.Artifact, 77544, "1", 1, Artifact:
            new(21, 0, 0, false, false, 10001, [943004, 943004], [20, 99], []));
        var stats = catalog.Attributes(entry);
        var actual = Assert.Single(stats, stat => stat.Kind == BagAttributeKind.Secondary);
        Assert.Equal(1, actual.Enhancements);
        var selection = stats.Where(stat => stat.Kind == BagAttributeKind.Purchased).ToArray();
        Assert.Equal([20, 0], selection.Select(stat => stat.Property));
        Assert.All(selection, stat => Assert.Null(stat.Value));
    }

    [Fact]
    public void ArtifactMapsAliasesUsesRawLevelAndKeepsUnknownAndInactiveRolls()
    {
        using var catalog = new EmbeddedBagCatalog();
        var flower = new BagEntry(BagEntryKind.Artifact, 77544, "111", 1, Artifact:
            new(21, 0, 0, true, true, 10001, [941004, 941004, 9999999], [943004], [943004, 101021]));
        var def = catalog.Lookup(flower, "zh-Hans")!;
        Assert.Equal("乐团的晨光", def.Name);
        Assert.Equal(def, catalog.Lookup(flower with { ItemId = 23394 }, "zh-Hans"));
        Assert.Equal(2, catalog.Effects(flower, "zh-Hans").Count);
        var stats = catalog.Attributes(flower);
        Assert.Equal(4780, stats[0].Value);
        Assert.Equal(0.1244, stats[1].Value!.Value, 4);
        Assert.Equal(1, stats[1].Enhancements);
        Assert.Null(stats[2].Value);
        Assert.Equal(9999999u, stats[2].SourceId);
        Assert.Equal(2, stats.Single(s => s.Kind == BagAttributeKind.Inactive).Property);
        Assert.Equal(20, stats.Single(s => s.Kind == BagAttributeKind.Purchased).Property);
    }
}
