// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.Core.Inventory;

public enum BagEntryKind
{
    Unknown = 0,
    Material = 1,
    Weapon = 2,
    Artifact = 3,
    Furniture = 4,
    BeyondMaterial = 5,
    Facility = 6,
    Virtual = 7,
    SpecialWeapon = 8,
}

public enum BagExpiryKind
{
    Unspecified = 0,
    Countdown = 1,
    Date = 2,
    Delayed = 3,
    Schedule = 4,
}

public readonly record struct BagValue(uint Id, uint Value);

public sealed record BagExpiry(BagExpiryKind Kind, bool Configured, uint Date, uint DelayWeeks,
    uint Countdown, IReadOnlyList<BagValue> Schedule);

public sealed record BagWeapon(uint Level, uint Experience, uint Promotion, bool Locked,
    bool Ousia, IReadOnlyList<BagValue> Affixes)
{
    public long RefinementRank() => 1 + Affixes.Sum(affix => (long)affix.Value);
}

/// <summary>The source stores artifact level as displayed level plus one. Preserve roll order and repeats.</summary>
public sealed record BagArtifact(uint Level, uint Experience, uint Promotion, bool Locked,
    bool Marked, uint MainProperty, IReadOnlyList<uint> Rolls, IReadOnlyList<uint> Purchased,
    IReadOnlyList<uint> Definite);

/// <summary>One source row. Instance IDs are canonical decimal uint64 strings, independent of display metadata.</summary>
public sealed record BagEntry(BagEntryKind Kind, uint ItemId, string? InstanceId, long? Quantity,
    BagWeapon? Weapon = null, BagArtifact? Artifact = null, BagExpiry? Expiry = null)
{
    public bool SameContent(BagEntry other)
    {
        if (Kind != other.Kind || ItemId != other.ItemId || InstanceId != other.InstanceId ||
            Quantity != other.Quantity) return false;
        if (Weapon is { } w && other.Weapon is { } w2)
            return w == w2 with { Affixes = w.Affixes } && w.Affixes.SequenceEqual(w2.Affixes);
        if (Artifact is { } a && other.Artifact is { } a2)
            return a == a2 with { Rolls = a.Rolls, Purchased = a.Purchased, Definite = a.Definite } &&
                a.Rolls.SequenceEqual(a2.Rolls) && a.Purchased.SequenceEqual(a2.Purchased) &&
                a.Definite.SequenceEqual(a2.Definite);
        if (Expiry is { } e && other.Expiry is { } e2)
            return e == e2 with { Schedule = e.Schedule } && e.Schedule.SequenceEqual(e2.Schedule);
        return Weapon == other.Weapon && Artifact == other.Artifact && Expiry == other.Expiry;
    }
}
