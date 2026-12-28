// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Services.Archives.Portable;

public sealed record ArchiveBagQuantity(string ItemId, long Quantity);

/// <summary>Account and role references are resolved by the archive catalog at each end.</summary>
public sealed record ArchiveBagSnapshot(Guid SnapshotId, BagItemCategory Category, string[] DeclaredItemIds,
    DataOrigin Origin, DataCompleteness Coverage, DateTimeOffset ObservedAt, DateTimeOffset ImportedAt,
    ArchiveBagQuantity[] Materials, BagEntry[]? Entries = null)
{
    public static ArchiveBagSnapshot FromObservation(BagSnapshot value)
    {
        if (!BagObservations.IsValidObservation(value)) throw new InvalidDataException("Invalid bag snapshot.");
        return new(value.SnapshotId, value.Scope.Category, value.Scope.DeclaredItemIds.Select(id => id.Value).ToArray(),
            value.Origin, value.Completeness, value.ObservedAt!.Value, value.ImportedAt,
            value.Items.Select(item => new ArchiveBagQuantity(item.ItemId.Value, item.Quantity)).ToArray(),
            value.Inventory?.Entries.ToArray());
    }

    public BagSnapshot ToObservation(Guid account, Guid role)
    {
        if (DeclaredItemIds is null || Materials is null || Materials.Any(item => item is null))
            throw new InvalidDataException("Missing bag material data.");
        var value = new BagSnapshot(SnapshotId, account, role,
            new BagSnapshotScope(Category, DeclaredItemIds.Select(id => new BagItemId(id))), Coverage,
            Origin, ObservedAt, ImportedAt, Materials.Select(item => new BagSnapshotItem(new(item.ItemId), item.Quantity)),
            Entries is null ? null : new BagInventory(Entries));
        if (!BagObservations.IsValidObservation(value)) throw new InvalidDataException("Invalid bag snapshot scope.");
        return value;
    }
}
