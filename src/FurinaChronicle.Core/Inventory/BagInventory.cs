// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Core.Inventory;

/// <summary>A single returned PACK. Coverage is limited to the rows received, never the game's catalog.</summary>
public sealed class BagInventory
{
    public const int MaximumEntries = 100_000;
    public static BagSnapshotScope Scope { get; } = new(BagItemCategory.Pack, []);

    private static bool IsSpecialWeapon(uint id) => id is >= 224001 and <= 224008 or 224101 or 224102;

    public static BagEntry ResolveInstance(BagEntry entry) =>
        entry is { Kind: BagEntryKind.Unknown, InstanceId: not null, Quantity: null } && IsSpecialWeapon(entry.ItemId)
            ? entry with { Kind = BagEntryKind.SpecialWeapon, Quantity = 1 }
            : entry;

    public BagInventory(IReadOnlyList<BagEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count is < 1 or > MaximumEntries)
            throw new ArgumentException("Invalid inventory size.", nameof(entries));

        var instances = new HashSet<string>(StringComparer.Ordinal);
        var uniqueWeapons = new HashSet<uint>();
        var totals = new Dictionary<(BagEntryKind, uint), long>();
        var rows = new BagEntry[entries.Count];
        bool complete = true;
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry is null || entry.ItemId == 0 || !Enum.IsDefined(entry.Kind) ||
                entry.Quantity is < 0 || (entry.Kind != BagEntryKind.Virtual && entry.Quantity > uint.MaxValue) ||
                (entry.Kind == BagEntryKind.Weapon) != (entry.Weapon is not null) ||
                (entry.Kind == BagEntryKind.Artifact) != (entry.Artifact is not null) ||
                (entry.Kind == BagEntryKind.Unknown && entry.Quantity.HasValue) ||
                (entry.InstanceId is { } id && (id.Length is 0 or > 20 || id[0] == '0' ||
                    !ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out _))))
                throw new ArgumentException("Invalid inventory row.", nameof(entries));

            var resolved = ResolveInstance(entry);
            if (resolved.Kind == BagEntryKind.SpecialWeapon &&
                (!IsSpecialWeapon(entry.ItemId) || entry.InstanceId is null || !uniqueWeapons.Add(entry.ItemId)))
                throw new ArgumentException("Invalid special weapon.", nameof(entries));

            if (entry.InstanceId is { } key && !instances.Add(key))
                throw new ArgumentException("Repeated inventory instance.", nameof(entries));

            if (resolved.Kind is BagEntryKind.Weapon or BagEntryKind.Artifact or BagEntryKind.SpecialWeapon)
            {
                if (resolved.Quantity != 1)
                    throw new ArgumentException("Invalid equipment instance.", nameof(entries));
                complete &= entry.InstanceId is not null && entry.Quantity.HasValue;
            }
            else if (entry.Quantity is { } quantity)
            {
                var stackKey = (entry.Kind, entry.ItemId);
                long previous = totals.GetValueOrDefault(stackKey);
                if (quantity > long.MaxValue - previous)
                    throw new ArgumentException("Invalid stack total.", nameof(entries));
                totals[stackKey] = previous + quantity;
            }
            else complete = false;

            if (entry.Weapon is { } weapon)
                entry = entry with { Weapon = weapon with { Affixes = Map(weapon.Affixes, 64) } };
            if (entry.Artifact is { } artifact)
                entry = entry with
                {
                    Artifact = artifact with
                    {
                        Rolls = Rolls(artifact.Rolls),
                        Purchased = Rolls(artifact.Purchased),
                        Definite = Rolls(artifact.Definite),
                    },
                };
            if (entry.Expiry is { } expiry)
            {
                if (!Enum.IsDefined(expiry.Kind) || entry.Kind is not (BagEntryKind.Material or BagEntryKind.BeyondMaterial) ||
                    (expiry.Kind == BagExpiryKind.Schedule) != (entry.Kind == BagEntryKind.BeyondMaterial) ||
                    (expiry.Kind != BagExpiryKind.Date && expiry.Date != 0) ||
                    (expiry.Kind != BagExpiryKind.Delayed && expiry.DelayWeeks != 0) ||
                    (expiry.Kind is not (BagExpiryKind.Delayed or BagExpiryKind.Countdown) && expiry.Countdown != 0) ||
                    (expiry.Kind is BagExpiryKind.Unspecified or BagExpiryKind.Date && expiry.Schedule is not { Count: 0 }))
                    throw new ArgumentException("Invalid expiration data.", nameof(entries));
                entry = entry with { Expiry = expiry with { Schedule = Map(expiry.Schedule, 1024) } };
            }
            rows[i] = entry;
        }
        Entries = Array.AsReadOnly(rows.OrderBy(row => row.Kind).ThenBy(row => row.ItemId)
            .ThenBy(row => row.InstanceId, StringComparer.Ordinal).ThenBy(row => row.Quantity).ToArray());
        Coverage = complete ? DataCompleteness.Complete : DataCompleteness.Partial;
    }

    public IReadOnlyList<BagEntry> Entries { get; }
    public DataCompleteness Coverage { get; }

    public bool SameContent(BagInventory other) =>
        Entries.Count == other.Entries.Count && Entries.Zip(other.Entries).All(pair => pair.First.SameContent(pair.Second));

    private static IReadOnlyList<BagValue> Map(IReadOnlyList<BagValue> input, int limit)
    {
        if (input is null || input.Count > limit || input.Any(pair => pair.Id == 0) ||
            input.Select(pair => pair.Id).Distinct().Count() != input.Count)
            throw new ArgumentException("Invalid inventory map.", nameof(input));
        return Array.AsReadOnly(input.OrderBy(pair => pair.Id).ToArray());
    }

    private static IReadOnlyList<uint> Rolls(IReadOnlyList<uint> input)
    {
        if (input is null || input.Count > 128 || input.Contains(0u))
            throw new ArgumentException("Invalid artifact rolls.", nameof(input));
        return Array.AsReadOnly(input.ToArray());
    }
}
