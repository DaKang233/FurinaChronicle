// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;

namespace FurinaChronicle.Core.Inventory;

public enum BagChangeKind
{
    Single, Unchanged, Changed, EarlierOnly, LaterOnly, Unknown, UnmatchedInstance,
}

public sealed record BagListing(BagEntry Item, long? Quantity, IReadOnlyList<BagEntry> Sources);

public sealed record BagComparisonRow(BagListing? Earlier, BagListing? Later, BagChangeKind Change, long? Difference)
{
    public BagEntry Item => (Later ?? Earlier!).Item;
}

public static class BagInventoryComparer
{
    private readonly record struct Key(BagEntryKind Kind, uint Id, string? Instance, int Unmatched);

    public static IReadOnlyList<BagComparisonRow> Build(BagSnapshot current, BagSnapshot? earlier = null)
    {
        if (!BagObservations.IsValidObservation(current) ||
            earlier is not null && (!BagObservations.IsValidObservation(earlier) ||
            earlier.GameAccountId != current.GameAccountId || earlier.GameRoleIdentityId != current.GameRoleIdentityId ||
            earlier.SnapshotId == current.SnapshotId || earlier.ObservedAt >= current.ObservedAt))
            throw new ArgumentException("The selected inventory observations are not comparable.");

        var previous = earlier is null ? [] : Index(earlier, -1);
        List<BagComparisonRow> result = [];
        foreach (var (key, item) in Index(current, 1))
        {
            if (earlier is null)
            {
                result.Add(new(null, item, BagChangeKind.Single, null));
                continue;
            }

            if (!previous.Remove(key, out var before))
            {
                result.Add(new(null, item, item.Sources.Count == 0 ? BagChangeKind.Unknown :
                    key.Unmatched != 0 ? BagChangeKind.UnmatchedInstance : BagChangeKind.LaterOnly, null));
                continue;
            }

            if (key.Instance is not null)
            {
                var status = item.Item.Kind == BagEntryKind.Unknown ? BagChangeKind.Unknown :
                    before.Item.SameContent(item.Item) ? BagChangeKind.Unchanged : BagChangeKind.Changed;
                result.Add(new(before, item, status, null));
                continue;
            }

            long? change = item.Quantity - before.Quantity;
            var kind = !change.HasValue ? BagChangeKind.Unknown :
                change == 0 && ExpirationsEqual(before, item) ? BagChangeKind.Unchanged : BagChangeKind.Changed;
            result.Add(new(before, item, kind, change));
        }
        foreach (var (key, item) in previous)
            result.Add(new(item, null, item.Sources.Count == 0 ? BagChangeKind.Unknown :
                key.Unmatched != 0 ? BagChangeKind.UnmatchedInstance : BagChangeKind.EarlierOnly, null));
        return result;
    }

    private static bool ExpirationsEqual(BagListing before, BagListing after)
    {
        if (before.Sources.All(s => s.Expiry is null) && after.Sources.All(s => s.Expiry is null)) return true;
        if (before.Sources.Count != after.Sources.Count) return false;
        var counts = before.Sources.CountBy(row => new StackExpiry(row.Quantity, row.Expiry)).ToDictionary();
        foreach (var row in after.Sources)
        {
            var key = new StackExpiry(row.Quantity, row.Expiry);
            if (!counts.TryGetValue(key, out var remaining) || remaining == 0) return false;
            counts[key] = remaining - 1;
        }
        return true;
    }

    private readonly record struct StackExpiry(long? Quantity, BagExpiry? Expiry)
    {
        public bool Equals(StackExpiry other) => Quantity == other.Quantity && (Expiry is null ? other.Expiry is null :
            other.Expiry is { } value && Expiry == value with { Schedule = Expiry.Schedule } &&
            Expiry.Schedule.SequenceEqual(value.Schedule));

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Quantity);
            if (Expiry is { } expiry)
            {
                hash.Add(expiry.Kind);
                hash.Add(expiry.Configured);
                hash.Add(expiry.Date);
                hash.Add(expiry.DelayWeeks);
                hash.Add(expiry.Countdown);
                foreach (var value in expiry.Schedule) hash.Add(value);
            }
            return hash.ToHashCode();
        }
    }

    private static Dictionary<Key, BagListing> Index(BagSnapshot snapshot, int side)
    {
        var result = new Dictionary<Key, BagListing>();
        if (snapshot.Inventory is null)
        {
            foreach (var id in snapshot.Scope.DeclaredItemIds)
            {
                long? quantity = snapshot.Quantities.TryGetValue(id, out var value) ? value : null;
                var item = new BagEntry(BagEntryKind.Material, uint.Parse(id.Value, CultureInfo.InvariantCulture), null, quantity);
                result.Add(new(item.Kind, item.ItemId, null, 0), new(item, quantity, quantity.HasValue ? [item] : []));
            }
            return result;
        }

        int unmatched = 0;
        var stacks = new Dictionary<Key, List<BagEntry>>();
        foreach (var source in snapshot.Inventory.Entries)
        {
            var item = BagInventory.ResolveInstance(source);
            bool byInstance = item.Kind is BagEntryKind.Weapon or BagEntryKind.Artifact or BagEntryKind.SpecialWeapon or BagEntryKind.Unknown;
            var key = new Key(item.Kind, item.ItemId, byInstance ? item.InstanceId : null,
                byInstance && item.InstanceId is null ? side * ++unmatched : 0);
            if (byInstance)
            {
                result.Add(key, new(item, item.Quantity, [source]));
                continue;
            }
            if (!stacks.TryGetValue(key, out var stack)) stacks.Add(key, stack = []);
            stack.Add(source);
        }
        foreach (var (key, stack) in stacks)
        {
            long? quantity = 0;
            foreach (var row in stack) quantity += row.Quantity;
            result.Add(key, new(stack[0], quantity, stack.AsReadOnly()));
        }
        return result;
    }
}
