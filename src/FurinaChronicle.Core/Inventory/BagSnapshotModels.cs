// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using System.Globalization;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Core.Inventory;

public enum BagItemCategory
{
    Material = 1,
    Pack = 2,
}

/// <summary>
/// Canonical positive decimal official item ID used as bag item identity. Display names and
/// localized text are never part of item identity.
/// </summary>
public sealed record BagItemId
{
    public BagItemId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length == 0 || value[0] == '0' || value.Any(character => !char.IsAsciiDigit(character)))
            throw new ArgumentException("A bag item ID must be a canonical positive decimal integer.", nameof(value));
        Value = value;
    }

    public string Value { get; }

    public static BagItemId FromUInt32(uint value) => new(value.ToString(CultureInfo.InvariantCulture));

    public override string ToString() => Value;
}

public sealed record BagSnapshotItem
{
    public BagSnapshotItem(BagItemId itemId, long quantity)
    {
        ArgumentNullException.ThrowIfNull(itemId);
        if (quantity < 0) throw new ArgumentOutOfRangeException(nameof(quantity), "Bag item quantities cannot be negative.");
        ItemId = itemId;
        Quantity = quantity;
    }

    public BagItemId ItemId { get; }

    /// <summary>Explicit non-negative count at the observation; absence of a row is never zero.</summary>
    public long Quantity { get; }
}

/// <summary>
/// The declared target subrange of a snapshot. The first bag phase declares an explicit set of
/// Material item IDs; completeness applies only to that declared set.
/// </summary>
public sealed record BagSnapshotScope : IEquatable<BagSnapshotScope>
{
    public BagSnapshotScope(BagItemCategory category, IEnumerable<BagItemId> declaredItemIds)
    {
        if (!Enum.IsDefined(category)) throw new ArgumentOutOfRangeException(nameof(category));
        ArgumentNullException.ThrowIfNull(declaredItemIds);
        BagItemId[] ids = declaredItemIds.ToArray();
        if ((category == BagItemCategory.Pack) != (ids.Length == 0))
            throw new ArgumentException("Only material scopes must declare item IDs.", nameof(declaredItemIds));
        if (ids.Any(id => id is null))
            throw new ArgumentException("A bag snapshot scope cannot declare a null item ID.", nameof(declaredItemIds));
        if (ids.Distinct().Count() != ids.Length)
            throw new ArgumentException("A bag snapshot scope cannot declare duplicate item IDs.", nameof(declaredItemIds));
        Category = category;
        DeclaredItemIds = Array.AsReadOnly(ids.OrderBy(id => id.Value, StringComparer.Ordinal).ToArray());
    }

    public BagItemCategory Category { get; }

    public IReadOnlyList<BagItemId> DeclaredItemIds { get; }

    public bool Covers(BagItemId itemId) => DeclaredItemIds.Contains(itemId);

    public bool Equals(BagSnapshotScope? other) =>
        other is not null && Category == other.Category && DeclaredItemIds.SequenceEqual(other.DeclaredItemIds);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Category);
        foreach (BagItemId id in DeclaredItemIds) hash.Add(id);
        return hash.ToHashCode();
    }
}

/// <summary>
/// One observed bag snapshot for a single archive game-account copy. The stable snapshot ID is
/// identity; content is never used as identity. Missing rows stay absent and are not zero-filled.
/// </summary>
public sealed record BagSnapshot
{
    public BagSnapshot(
        Guid snapshotId,
        Guid gameAccountId,
        Guid gameRoleIdentityId,
        BagSnapshotScope scope,
        DataCompleteness completeness,
        DataOrigin origin,
        DateTimeOffset? observedAt,
        DateTimeOffset importedAt,
        IEnumerable<BagSnapshotItem> items,
        BagInventory? inventory = null)
    {
        if (snapshotId == Guid.Empty)
            throw new ArgumentException("Bag snapshot ID cannot be empty.", nameof(snapshotId));
        if (gameAccountId == Guid.Empty)
            throw new ArgumentException("Game account ID cannot be empty.", nameof(gameAccountId));
        if (gameRoleIdentityId == Guid.Empty)
            throw new ArgumentException("Game role identity ID cannot be empty.", nameof(gameRoleIdentityId));
        ArgumentNullException.ThrowIfNull(scope);
        if (!Enum.IsDefined(completeness)) throw new ArgumentOutOfRangeException(nameof(completeness));
        if (!Enum.IsDefined(origin)) throw new ArgumentOutOfRangeException(nameof(origin));
        if (observedAt is { } observed && observed <= DateTimeOffset.UnixEpoch)
            throw new ArgumentOutOfRangeException(nameof(observedAt), "A known observation time must be after the Unix epoch.");
        if (importedAt <= DateTimeOffset.UnixEpoch)
            throw new ArgumentOutOfRangeException(nameof(importedAt), "The import time must be after the Unix epoch.");
        ArgumentNullException.ThrowIfNull(items);
        BagSnapshotItem[] normalized = items.ToArray();
        if (normalized.Any(item => item is null))
            throw new ArgumentException("Bag snapshot items cannot contain null entries.", nameof(items));
        if (normalized.Select(item => item.ItemId).Distinct().Count() != normalized.Length)
            throw new ArgumentException("A bag snapshot cannot contain duplicate item IDs.", nameof(items));

        if ((scope.Category == BagItemCategory.Pack) != (inventory is not null) ||
            (inventory is not null && (normalized.Length != 0 || completeness != inventory.Coverage)))
            throw new ArgumentException("Snapshot coverage does not match the inventory.", nameof(inventory));
        Inventory = inventory;
        SnapshotId = snapshotId;
        GameAccountId = gameAccountId;
        GameRoleIdentityId = gameRoleIdentityId;
        Scope = scope;
        Completeness = completeness;
        Origin = origin;
        ObservedAt = observedAt;
        ImportedAt = importedAt;
        Items = Array.AsReadOnly(normalized.OrderBy(item => item.ItemId.Value, StringComparer.Ordinal).ToArray());
        Quantities = new ReadOnlyDictionary<BagItemId, long>(
            normalized.ToDictionary(item => item.ItemId, item => item.Quantity));
    }

    public Guid SnapshotId { get; }

    /// <summary>Archive-local game-account copy; the same UID in another archive is a different account.</summary>
    public Guid GameAccountId { get; }

    public Guid GameRoleIdentityId { get; }

    public BagSnapshotScope Scope { get; }

    /// <summary>Completeness relative only to <see cref="Scope"/>, never to the whole bag.</summary>
    public DataCompleteness Completeness { get; }

    public DataOrigin Origin { get; }

    /// <summary>Observed game/capture time with its offset; null means unknown. Import order never proves it.</summary>
    public DateTimeOffset? ObservedAt { get; }

    public DateTimeOffset ImportedAt { get; }

    public BagInventory? Inventory { get; }

    /// <summary>Explicit quantities for the legacy material scope only.</summary>
    public IReadOnlyList<BagSnapshotItem> Items { get; }

    /// <summary>Explicit observed quantities only; absent IDs are not present here.</summary>
    public IReadOnlyDictionary<BagItemId, long> Quantities { get; }
}
