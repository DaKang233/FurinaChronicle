// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Core.Inventory;

/// <summary>
/// Conditions that prevent reporting reliable net changes for a declared bag range. Observed values
/// are still preserved in the result; none of these conditions imply zero or consumption.
/// </summary>
[Flags]
public enum BagComparisonBlockers
{
    None = 0,
    SameObservation = 1 << 0,
    DifferentAccount = 1 << 1,
    DifferentRoleIdentity = 1 << 2,
    DifferentCategory = 1 << 3,
    DifferentScope = 1 << 4,
    BeforeIncomplete = 1 << 5,
    AfterIncomplete = 1 << 6,
    OrderNotProven = 1 << 7,
    MissingBeforeValue = 1 << 8,
    MissingAfterValue = 1 << 9,
    OpenInventory = 1 << 10,
}

public sealed record BagComparisonResult(
    BagComparisonBlockers Blockers,
    IReadOnlyDictionary<BagItemId, long> BeforeObserved,
    IReadOnlyDictionary<BagItemId, long> AfterObserved,
    IReadOnlyDictionary<BagItemId, long> ScopeNetChanges)
{
    /// <summary>True only when every ADR 0041 condition for a reliable range net change holds.</summary>
    public bool IsReliable => Blockers == BagComparisonBlockers.None;

    /// <summary>Pairwise differences only. Never combine these into a range total.</summary>
    public IReadOnlyDictionary<BagItemId, long> ObservedItemChanges { get; init; } =
        ReadOnlyDictionary<BagItemId, long>.Empty;
}

/// <summary>
/// Pure ADR 0041 net-change rules for a declared Material subrange. Net changes require the same
/// archive account and role identity, same category and scope, both snapshots Complete, explicit
/// quantities on both sides, and trusted observation order. When anything is missing or unclear the
/// result preserves seen values side by side and explains why no net change is reported.
/// </summary>
public static class BagSnapshotComparer
{
    public static BagComparisonResult Compare(BagSnapshot before, BagSnapshot after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        BagComparisonBlockers blockers = BagComparisonBlockers.None;
        if (before.Inventory is not null || after.Inventory is not null) blockers |= BagComparisonBlockers.OpenInventory;
        if (before.SnapshotId == after.SnapshotId) blockers |= BagComparisonBlockers.SameObservation;
        if (before.GameAccountId != after.GameAccountId) blockers |= BagComparisonBlockers.DifferentAccount;
        if (before.GameRoleIdentityId != after.GameRoleIdentityId) blockers |= BagComparisonBlockers.DifferentRoleIdentity;
        if (before.Scope.Category != after.Scope.Category) blockers |= BagComparisonBlockers.DifferentCategory;

        bool sameScope = before.Scope.Equals(after.Scope);
        if (!sameScope) blockers |= BagComparisonBlockers.DifferentScope;
        if (before.Completeness != DataCompleteness.Complete) blockers |= BagComparisonBlockers.BeforeIncomplete;
        if (after.Completeness != DataCompleteness.Complete) blockers |= BagComparisonBlockers.AfterIncomplete;

        // Both observation times must be known and strictly ordered; import order and equal
        // instants do not prove which observation happened first.
        if (before.ObservedAt is not { } beforeTime || after.ObservedAt is not { } afterTime || beforeTime >= afterTime)
            blockers |= BagComparisonBlockers.OrderNotProven;

        if (sameScope && before.Scope.Category == after.Scope.Category)
        {
            foreach (BagItemId itemId in before.Scope.DeclaredItemIds)
            {
                if (!before.Quantities.ContainsKey(itemId)) blockers |= BagComparisonBlockers.MissingBeforeValue;
                if (!after.Quantities.ContainsKey(itemId)) blockers |= BagComparisonBlockers.MissingAfterValue;
            }
        }

        var beforeObserved = new ReadOnlyDictionary<BagItemId, long>(
            before.Quantities.ToDictionary(pair => pair.Key, pair => pair.Value));
        var afterObserved = new ReadOnlyDictionary<BagItemId, long>(
            after.Quantities.ToDictionary(pair => pair.Key, pair => pair.Value));
        if (blockers != BagComparisonBlockers.None)
        {
            const BagComparisonBlockers invalidPair = BagComparisonBlockers.SameObservation |
                BagComparisonBlockers.DifferentAccount | BagComparisonBlockers.DifferentRoleIdentity |
                BagComparisonBlockers.DifferentCategory | BagComparisonBlockers.OrderNotProven;
            var differences = (blockers & invalidPair) != 0
                ? ReadOnlyDictionary<BagItemId, long>.Empty
                : new ReadOnlyDictionary<BagItemId, long>(beforeObserved.Keys.Intersect(afterObserved.Keys)
                    .ToDictionary(id => id, id => afterObserved[id] - beforeObserved[id]));
            return new(blockers, beforeObserved, afterObserved, ReadOnlyDictionary<BagItemId, long>.Empty)
            {
                ObservedItemChanges = differences,
            };
        }

        var changes = new Dictionary<BagItemId, long>();
        foreach (BagItemId itemId in before.Scope.DeclaredItemIds)
            changes[itemId] = after.Quantities[itemId] - before.Quantities[itemId];
        return new(BagComparisonBlockers.None, beforeObserved, afterObserved,
            new ReadOnlyDictionary<BagItemId, long>(changes));
    }
}
