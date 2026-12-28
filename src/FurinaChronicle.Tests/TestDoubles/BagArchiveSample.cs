// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.Tests.TestDoubles;

internal static class BagArchiveSample
{
    public static ArchiveBagSnapshot Create() =>
        new(Guid.Parse("30000000-0000-0000-0000-000000000001"), BagItemCategory.Material,
            BagMaterials.Scope.DeclaredItemIds.Select(id => id.Value).ToArray(),
            DataOrigin.LocalCollector, DataCompleteness.Partial,
            DateTimeOffset.Parse("2026-08-09T12:34:45.1234567+08:00"),
            DateTimeOffset.Parse("2026-08-09T10:20:00.0000000+05:45"),
            [new("104001", uint.MaxValue), new("104002", 8)]);

    public static ArchiveBagSnapshot Pack(int extra = 0)
    {
        var inventory = new BagInventory([
            new(BagEntryKind.Unknown, 990001, "111", null),
            new(BagEntryKind.Material, 104001, "112", 30, Expiry:
                new(BagExpiryKind.Date, true, 1800000000, 0, 0, [])),
            new(BagEntryKind.Weapon, 11510, "18446744073709551615", 1,
                new(90, 16, 6, true, false, [new(111510, 2)])),
            new(BagEntryKind.Artifact, 77544, "114", 1, Artifact:
                new(21, 13, 0, false, true, 10001, [501201, 501221, 501201], [20], [501021])),
            new(BagEntryKind.Furniture, 360001, "115", 9),
            new(BagEntryKind.BeyondMaterial, 250001, "116", 5, Expiry:
                new(BagExpiryKind.Schedule, true, 0, 0, 0, [new(1800000001, 5)])),
            new(BagEntryKind.Facility, 351101, "117", 1),
            new(BagEntryKind.Virtual, 201, null, (long)uint.MaxValue + 1),
            new(BagEntryKind.SpecialWeapon, 224001, "118", 1),
            .. Enumerable.Range(0, extra).Select(i => new BagEntry(BagEntryKind.Material,
                (uint)(800000 + i), null, i + 1)),
        ]);
        return Create() with
        {
            SnapshotId = Guid.Parse("30000000-0000-0000-0000-000000000002"),
            Category = BagItemCategory.Pack, DeclaredItemIds = [], Materials = [],
            Coverage = inventory.Coverage, Entries = inventory.Entries.ToArray(),
        };
    }
}
