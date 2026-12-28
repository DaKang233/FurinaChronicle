// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Core.Inventory;

public static class BagMaterials
{
    public static IReadOnlyList<uint> Ids => BagMaterialIds.Values;

    public static BagSnapshotScope Scope { get; } =
        new(BagItemCategory.Material, Ids.Select(BagItemId.FromUInt32));
}

public static class BagObservations
{
    public static bool IsValidObservation(BagSnapshot snapshot) =>
        snapshot.Origin == DataOrigin.LocalCollector && snapshot.ObservedAt.HasValue &&
        (snapshot.Inventory is not null ||
            (snapshot.Scope.Equals(BagMaterials.Scope) && snapshot.Items.Count > 0 &&
             snapshot.Items.All(item => BagMaterials.Scope.Covers(item.ItemId) && item.Quantity <= uint.MaxValue) &&
             snapshot.Completeness == (snapshot.Items.Count == BagMaterials.Ids.Count
                 ? DataCompleteness.Complete : DataCompleteness.Partial)));

    public static bool SameObservation(BagSnapshot left, BagSnapshot right) =>
        left.SnapshotId == right.SnapshotId && left.GameAccountId == right.GameAccountId &&
        left.GameRoleIdentityId == right.GameRoleIdentityId && left.Scope.Equals(right.Scope) &&
        left.Origin == right.Origin && left.Completeness == right.Completeness &&
        left.ObservedAt?.Ticks == right.ObservedAt?.Ticks && left.ObservedAt?.Offset == right.ObservedAt?.Offset &&
        left.ImportedAt.EqualsExact(right.ImportedAt) && left.Items.SequenceEqual(right.Items) &&
        (left.Inventory is null || (right.Inventory is not null && left.Inventory.SameContent(right.Inventory)));
}
