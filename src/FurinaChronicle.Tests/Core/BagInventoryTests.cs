// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Core;

public sealed class BagInventoryTests
{
    private static readonly Guid Account = Guid.NewGuid(), Role = Guid.NewGuid();
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-12-20T08:00:00+08:00");

    private static BagSnapshot Snapshot(int day, params BagEntry[] entries)
    {
        var value = new BagInventory(entries);
        return new(Guid.NewGuid(), Account, Role, BagInventory.Scope, value.Coverage,
            DataOrigin.LocalCollector, Start.AddDays(day), Start.AddDays(day), [], value);
    }

    private static BagEntry Sword(string? key, uint level = 70) =>
        new(BagEntryKind.Weapon, 11510, key, 1, new(level, 0, 5, false, false, [new(11001, 0)]));

    [Fact]
    public void ImmutableCapturePreservesRollOrderMapsAndUnsignedIdentities()
    {
        BagValue[] map = [new(8, 1), new(1, 2)];
        uint[] rolls = [501201, 501221, 501201];
        var artifact = new BagArtifact(21, 1, 0, true, true, 10001, rolls, [20, 22], [501021]);
        var weapon = Sword("18446744073709551615");
        BagEntry[] source =
        [
            new(BagEntryKind.Artifact, 77544, "5", 1, Artifact: artifact),
            weapon with { Weapon = weapon.Weapon! with { Affixes = map } },
        ];
        var value = new BagInventory(source);
        Assert.Equal(DataCompleteness.Complete, value.Coverage);
        Assert.True(value.SameContent(new BagInventory(source.Reverse().ToArray())));
        source[1] = Sword("11");
        map[0] = default;
        rolls[0] = 0;
        Assert.Equal("18446744073709551615", value.Entries[0].InstanceId);
        Assert.Equal(4, value.Entries[0].Weapon!.RefinementRank());
        Assert.Equal([501201u, 501221u, 501201u], value.Entries[1].Artifact!.Rolls);
        Assert.False(value.SameContent(new BagInventory([value.Entries[0],
            value.Entries[1] with { Artifact = artifact with { Rolls = [501201, 501201, 501221] } }])));
        Assert.Throws<ArgumentException>(() => new BagInventory([value.Entries[0],
            value.Entries[1] with { InstanceId = value.Entries[0].InstanceId }]));
        Assert.Throws<ArgumentException>(() => new BagInventory([Sword("18446744073709551616")]));
    }

    [Fact]
    public void EquipmentPairsOnlyMatchingInstancesAndDoesNotInferAcquisitionOrConsumption()
    {
        var before = Snapshot(0, Sword("1"), Sword("2"), Sword("3"), Sword(null));
        var after = Snapshot(1, Sword("4"), Sword(null), Sword("2", 90), Sword("1"));
        var rows = BagInventoryComparer.Build(after, before);
        Assert.Equal(DataCompleteness.Partial, before.Completeness);
        Assert.Equal(6, rows.Count);
        Assert.All(rows, row => Assert.Null(row.Difference));
        Assert.Equal("1", Assert.Single(rows, row => row.Change == BagChangeKind.Unchanged).Item.InstanceId);
        Assert.Equal("2", Assert.Single(rows, row => row.Change == BagChangeKind.Changed).Item.InstanceId);
        Assert.Equal("3", Assert.Single(rows, row => row.Change == BagChangeKind.EarlierOnly).Item.InstanceId);
        Assert.Equal("4", Assert.Single(rows, row => row.Change == BagChangeKind.LaterOnly).Item.InstanceId);
        Assert.Equal(2, rows.Count(row => row.Change == BagChangeKind.UnmatchedInstance));
        Assert.Throws<ArgumentException>(() => BagInventoryComparer.Build(before, after));
        Assert.Throws<ArgumentException>(() => BagInventoryComparer.Build(Snapshot(0, Sword("1")), before));
        Assert.Throws<ArgumentException>(() => BagInventoryComparer.Build(after, BagArchiveSample.Pack().ToObservation(Guid.NewGuid(), Role)));
    }

    [Fact]
    public void UnknownRowsKeepInstancesAndLegacySpecialWeaponsCanBeComparedWithoutMutation()
    {
        var unknown = new BagEntry(BagEntryKind.Unknown, 999998, "91", null);
        var known = unknown with { ItemId = 224001, InstanceId = "101" };
        var raw = Snapshot(0, known, unknown, unknown with { InstanceId = "92" });
        var normalized = Snapshot(1, BagInventory.ResolveInstance(known), unknown, unknown with { InstanceId = "92" });
        var rows = BagInventoryComparer.Build(normalized, raw);
        Assert.Equal(3, rows.Count);
        Assert.Equal(2, rows.Count(row => row.Change == BagChangeKind.Unknown));
        var resolved = Assert.Single(rows, row => row.Change == BagChangeKind.Unchanged);
        Assert.Equal(1, resolved.Earlier!.Quantity);
        Assert.Null(Assert.Single(resolved.Earlier.Sources).Quantity);
        Assert.Equal(BagEntryKind.Unknown, raw.Inventory!.Entries[0].Kind);
        Assert.Equal(BagEntryKind.SpecialWeapon, resolved.Item.Kind);
        Assert.Null(resolved.Item.Weapon);
    }

    [Fact]
    public void StacksCompareTotalsAndExpirationRegardlessOfInstanceOrder()
    {
        static BagEntry Stack(string key, long? count, uint end) =>
            new(BagEntryKind.Material, 104001, key, count, Expiry: new(BagExpiryKind.Date, true, end, 0, 0, []));
        var first = Snapshot(0, Stack("1", 5, 90), Stack("2", 6, 95));
        var same = Snapshot(1, Stack("3", 6, 95), Stack("4", 5, 90));
        var renewed = Snapshot(2, Stack("4", 5, 93), Stack("3", 6, 95));
        var missing = Snapshot(3, Stack("1", 5, 90), Stack("2", null, 95));
        var row = Assert.Single(BagInventoryComparer.Build(same, first));
        Assert.Equal(BagChangeKind.Unchanged, row.Change);
        Assert.Equal(11, row.Later!.Quantity);
        Assert.Equal(BagChangeKind.Changed, Assert.Single(BagInventoryComparer.Build(renewed, same)).Change);
        var incomplete = Assert.Single(BagInventoryComparer.Build(missing, renewed));
        Assert.Null(incomplete.Difference);
        Assert.Equal(BagChangeKind.Unknown, incomplete.Change);
        Assert.Throws<ArgumentException>(() => new BagInventory([Stack("5", 3, 90), Stack("5", 6, 92)]));
        Assert.Throws<ArgumentException>(() => new BagInventory([
            new(BagEntryKind.Virtual, 202, null, long.MaxValue), new(BagEntryKind.Virtual, 202, null, 1)]));
    }

    [Fact]
    public void LegacyComparisonUsesOnlySharedKnownMaterials()
    {
        var old = BagArchiveSample.Create().ToObservation(Account, Role);
        var one = Snapshot(0, new BagEntry(BagEntryKind.Material, 104002, null, 13), Sword("91"));
        var rows = BagInventoryComparer.Build(one, old);
        Assert.Equal(5, Assert.Single(rows, r => r.Item.ItemId == 104002).Difference);
        Assert.Equal(BagChangeKind.EarlierOnly, Assert.Single(rows, r => r.Item.ItemId == 104001).Change);
        Assert.Equal(BagChangeKind.LaterOnly, Assert.Single(rows, r => r.Item.Kind == BagEntryKind.Weapon).Change);
        Assert.Equal(7, rows.Count(r => r.Change == BagChangeKind.Unknown));
        Assert.False(BagSnapshotComparer.Compare(old, one).IsReliable);
    }
}
