// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Tests.Core;

public sealed class BagSnapshotRulesTests
{
    private static readonly Guid AccountA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid AccountB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid RoleA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid RoleB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly DateTimeOffset Earlier = new(2026, 12, 20, 8, 0, 0, TimeSpan.FromHours(8));
    private static readonly DateTimeOffset Later = Earlier.AddHours(1);
    private static readonly DateTimeOffset Imported = new(2026, 12, 21, 9, 0, 0, TimeSpan.FromHours(8));

    private static BagItemId Id(uint value) => BagItemId.FromUInt32(value);

    private static BagSnapshotScope Scope(params uint[] ids) =>
        new(BagItemCategory.Material, ids.Select(Id));

    private static BagSnapshot Snapshot(
        Guid? snapshotId = null,
        Guid? account = null,
        Guid? role = null,
        BagSnapshotScope? scope = null,
        DataCompleteness completeness = DataCompleteness.Complete,
        DataOrigin origin = DataOrigin.LocalCollector,
        DateTimeOffset? observedAt = null,
        bool unknownObserved = false,
        DateTimeOffset? importedAt = null,
        params (uint Id, long Quantity)[] items) =>
        new(snapshotId ?? Guid.NewGuid(), account ?? AccountA, role ?? RoleA,
            scope ?? Scope(1001, 1002), completeness, origin,
            observedAt ?? (unknownObserved ? null : Earlier), importedAt ?? Imported,
            items.Select(item => new BagSnapshotItem(Id(item.Id), item.Quantity)));

    [Fact]
    public void SameCompleteScopeReportsNetChangesOnlyWithinDeclaredRange()
    {
        var scope = Scope(1001, 1002);
        BagSnapshot before = Snapshot(scope: scope, observedAt: Earlier,
            items: [(1001, 8), (1002, 0), (1003, 5)]);
        BagSnapshot after = Snapshot(scope: Scope(1002, 1001), observedAt: Later,
            items: [(1001, 3), (1002, 2), (1003, 9)]);

        var result = BagSnapshotComparer.Compare(before, after);

        Assert.True(result.IsReliable);
        Assert.Empty(result.ObservedItemChanges);
        Assert.Equal(BagComparisonBlockers.None, result.Blockers);
        Assert.Equal(-5, result.ScopeNetChanges[Id(1001)]);
        Assert.Equal(2, result.ScopeNetChanges[Id(1002)]);
        Assert.DoesNotContain(Id(1003), result.ScopeNetChanges.Keys);
        Assert.Equal(8, result.BeforeObserved[Id(1001)]);
        Assert.Equal(0, result.BeforeObserved[Id(1002)]);
        Assert.Equal(3, result.AfterObserved[Id(1001)]);
        Assert.Equal(2, result.AfterObserved[Id(1002)]);
        Assert.Equal(5, result.BeforeObserved[Id(1003)]);
        Assert.Equal(9, result.AfterObserved[Id(1003)]);
        Assert.Equal([Id(1001), Id(1002)], result.ScopeNetChanges.Keys.OrderBy(id => id.Value, StringComparer.Ordinal));
    }

    [Fact]
    public void IncompleteScopesOnlyShowPairedValuesWhenTimeAndOwnerAreTrusted()
    {
        var first = Snapshot(observedAt: Earlier, items: [(1001, 5), (1002, 0)]);
        var second = Snapshot(scope: Scope(1001, 1002, 1003, 1004), observedAt: Later,
            completeness: DataCompleteness.Partial, items: [(1001, 0), (1002, 3), (1003, 7)]);
        var result = BagSnapshotComparer.Compare(first, second);
        Assert.False(result.IsReliable);
        Assert.Empty(result.ScopeNetChanges);
        Assert.Equal(2, result.ObservedItemChanges.Count);
        Assert.Equal(-5L, result.ObservedItemChanges[Id(1001)]);
        Assert.Equal(3L, result.ObservedItemChanges[Id(1002)]);
        Assert.Empty(BagSnapshotComparer.Compare(second, first).ObservedItemChanges);
        foreach (var invalid in new[]
        {
            Snapshot(account: AccountB, items: [(1001, 1)]),
            Snapshot(role: RoleB, items: [(1001, 1)]),
            Snapshot(unknownObserved: true, items: [(1001, 1)]),
            Snapshot(observedAt: Later, items: [(1001, 1)]),
            Snapshot(snapshotId: second.SnapshotId, items: [(1001, 1)]),
        })
            Assert.Empty(BagSnapshotComparer.Compare(invalid, second).ObservedItemChanges);
    }

    [Fact]
    public void MissingItemOnEitherSideIsNotTreatedAsZero()
    {
        BagSnapshot before = Snapshot(observedAt: Earlier, items: [(1001, 8), (1002, 4)]);
        BagSnapshot after = Snapshot(observedAt: Later, items: [(1001, 3)]);

        var result = BagSnapshotComparer.Compare(before, after);

        Assert.False(result.IsReliable);
        Assert.True(result.Blockers.HasFlag(BagComparisonBlockers.MissingAfterValue));
        Assert.Equal(-5L, Assert.Single(result.ObservedItemChanges).Value);
        Assert.Equal(8, result.BeforeObserved[Id(1001)]);
        Assert.Equal(3, result.AfterObserved[Id(1001)]);
        Assert.Equal(4, result.BeforeObserved[Id(1002)]);
        Assert.False(result.AfterObserved.ContainsKey(Id(1002)));
        Assert.Empty(result.ScopeNetChanges);
    }

    [Fact]
    public void MissingBeforeValueIsNotFilledFromLaterObservation()
    {
        BagSnapshot before = Snapshot(observedAt: Earlier, items: [(1001, 8)]);
        BagSnapshot after = Snapshot(observedAt: Later, items: [(1001, 3), (1002, 2)]);

        var result = BagSnapshotComparer.Compare(before, after);

        Assert.False(result.IsReliable);
        Assert.True(result.Blockers.HasFlag(BagComparisonBlockers.MissingBeforeValue));
        Assert.False(result.BeforeObserved.ContainsKey(Id(1002)));
        Assert.Equal(2, result.AfterObserved[Id(1002)]);
        Assert.Empty(result.ScopeNetChanges);
    }

    [Theory]
    [InlineData(DataCompleteness.Partial, DataCompleteness.Complete, BagComparisonBlockers.BeforeIncomplete)]
    [InlineData(DataCompleteness.Complete, DataCompleteness.Partial, BagComparisonBlockers.AfterIncomplete)]
    [InlineData(DataCompleteness.Unknown, DataCompleteness.Complete, BagComparisonBlockers.BeforeIncomplete)]
    [InlineData(DataCompleteness.Complete, DataCompleteness.Unknown, BagComparisonBlockers.AfterIncomplete)]
    [InlineData(DataCompleteness.Partial, DataCompleteness.Partial, BagComparisonBlockers.BeforeIncomplete | BagComparisonBlockers.AfterIncomplete)]
    [InlineData(DataCompleteness.Unknown, DataCompleteness.Unknown, BagComparisonBlockers.BeforeIncomplete | BagComparisonBlockers.AfterIncomplete)]
    public void IncompleteCoverageBlocksNetChangeButKeepsObservedValues(
        DataCompleteness beforeCompleteness, DataCompleteness afterCompleteness, BagComparisonBlockers expected)
    {
        BagSnapshot before = Snapshot(completeness: beforeCompleteness, observedAt: Earlier,
            items: [(1001, 8), (1002, 4)]);
        BagSnapshot after = Snapshot(completeness: afterCompleteness, observedAt: Later,
            items: [(1001, 3), (1002, 6)]);

        var result = BagSnapshotComparer.Compare(before, after);

        Assert.False(result.IsReliable);
        Assert.Equal(expected, result.Blockers);
        Assert.Equal(8, result.BeforeObserved[Id(1001)]);
        Assert.Equal(4, result.BeforeObserved[Id(1002)]);
        Assert.Equal(3, result.AfterObserved[Id(1001)]);
        Assert.Equal(6, result.AfterObserved[Id(1002)]);
        Assert.Empty(result.ScopeNetChanges);
    }

    [Fact]
    public void DifferentDeclaredScopesBlockNetChangeAndKeepBothObservedSets()
    {
        BagSnapshot before = Snapshot(scope: Scope(1001, 1002), observedAt: Earlier,
            items: [(1001, 8), (1002, 4)]);
        BagSnapshot after = Snapshot(scope: Scope(1001), observedAt: Later,
            items: [(1001, 3)]);

        var result = BagSnapshotComparer.Compare(before, after);

        Assert.False(result.IsReliable);
        Assert.True(result.Blockers.HasFlag(BagComparisonBlockers.DifferentScope));
        Assert.Equal(8, result.BeforeObserved[Id(1001)]);
        Assert.Equal(3, result.AfterObserved[Id(1001)]);
        Assert.Equal(4, result.BeforeObserved[Id(1002)]);
        Assert.False(result.AfterObserved.ContainsKey(Id(1002)));
        Assert.Empty(result.ScopeNetChanges);
    }

    [Fact]
    public void SameUidInAnotherArchiveCopyOrAnotherRoleIdentityIsNotMerged()
    {
        BagSnapshot before = Snapshot(account: AccountA, role: RoleA, observedAt: Earlier,
            items: [(1001, 8), (1002, 4)]);
        BagSnapshot otherArchive = Snapshot(account: AccountB, role: RoleA, observedAt: Later,
            items: [(1001, 3), (1002, 6)]);
        BagSnapshot otherRole = Snapshot(account: AccountA, role: RoleB, observedAt: Later,
            items: [(1001, 3), (1002, 6)]);

        var archiveResult = BagSnapshotComparer.Compare(before, otherArchive);
        Assert.False(archiveResult.IsReliable);
        Assert.True(archiveResult.Blockers.HasFlag(BagComparisonBlockers.DifferentAccount));
        Assert.False(archiveResult.Blockers.HasFlag(BagComparisonBlockers.DifferentRoleIdentity));
        Assert.Empty(archiveResult.ScopeNetChanges);
        Assert.Equal(8, archiveResult.BeforeObserved[Id(1001)]);
        Assert.Equal(3, archiveResult.AfterObserved[Id(1001)]);

        var roleResult = BagSnapshotComparer.Compare(before, otherRole);
        Assert.False(roleResult.IsReliable);
        Assert.True(roleResult.Blockers.HasFlag(BagComparisonBlockers.DifferentRoleIdentity));
        Assert.False(roleResult.Blockers.HasFlag(BagComparisonBlockers.DifferentAccount));
        Assert.Empty(roleResult.ScopeNetChanges);
    }

    [Fact]
    public void UnknownOrEqualObservationTimesDoNotProveOrder()
    {
        BagSnapshot unknownBefore = Snapshot(unknownObserved: true, items: [(1001, 8), (1002, 4)]);
        BagSnapshot unknownAfter = Snapshot(unknownObserved: true, importedAt: Later, items: [(1001, 3), (1002, 6)]);
        var unknown = BagSnapshotComparer.Compare(unknownBefore, unknownAfter);
        Assert.False(unknown.IsReliable);
        Assert.True(unknown.Blockers.HasFlag(BagComparisonBlockers.OrderNotProven));
        Assert.Empty(unknown.ScopeNetChanges);
        Assert.Equal(8, unknown.BeforeObserved[Id(1001)]);
        Assert.Equal(3, unknown.AfterObserved[Id(1001)]);

        BagSnapshot equalBefore = Snapshot(observedAt: Earlier, items: [(1001, 8), (1002, 4)]);
        BagSnapshot equalAfter = Snapshot(observedAt: Earlier, importedAt: Later, items: [(1001, 3), (1002, 6)]);
        var equal = BagSnapshotComparer.Compare(equalBefore, equalAfter);
        Assert.False(equal.IsReliable);
        Assert.True(equal.Blockers.HasFlag(BagComparisonBlockers.OrderNotProven));
        Assert.Empty(equal.ScopeNetChanges);

        BagSnapshot reversed = Snapshot(observedAt: Later, items: [(1001, 8), (1002, 4)]);
        BagSnapshot earlier = Snapshot(observedAt: Earlier, items: [(1001, 3), (1002, 6)]);
        var reverse = BagSnapshotComparer.Compare(reversed, earlier);
        Assert.False(reverse.IsReliable);
        Assert.True(reverse.Blockers.HasFlag(BagComparisonBlockers.OrderNotProven));
        Assert.Empty(reverse.ScopeNetChanges);
    }

    [Fact]
    public void TrustedObservationOrderComparesInstantsAcrossOffsets()
    {
        // 09:00 +08:00 is 01:00 UTC; 02:00 +00:00 is 10:00 +08:00, so the first is earlier.
        BagSnapshot before = Snapshot(observedAt: new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.FromHours(8)),
            items: [(1001, 8), (1002, 4)]);
        BagSnapshot after = Snapshot(observedAt: new DateTimeOffset(2026, 12, 20, 2, 0, 0, TimeSpan.Zero),
            items: [(1001, 3), (1002, 6)]);

        var result = BagSnapshotComparer.Compare(before, after);

        Assert.True(result.IsReliable);
        Assert.Equal(-5, result.ScopeNetChanges[Id(1001)]);
        Assert.Equal(2, result.ScopeNetChanges[Id(1002)]);
    }

    [Fact]
    public void SameSnapshotReplayIsNotReportedAsTwoPointChange()
    {
        Guid snapshotId = Guid.NewGuid();
        BagSnapshot snapshot = Snapshot(snapshotId: snapshotId, observedAt: Earlier,
            items: [(1001, 8), (1002, 0)]);

        var result = BagSnapshotComparer.Compare(snapshot, snapshot);

        Assert.False(result.IsReliable);
        Assert.True(result.Blockers.HasFlag(BagComparisonBlockers.SameObservation));
        Assert.Empty(result.ScopeNetChanges);
        Assert.Equal(8, result.BeforeObserved[Id(1001)]);
        Assert.Equal(8, result.AfterObserved[Id(1001)]);
    }

    [Fact]
    public void TwoIndependentObservationsWithEqualQuantitiesRemainComparable()
    {
        BagSnapshot before = Snapshot(observedAt: Earlier, items: [(1001, 8), (1002, 0)]);
        BagSnapshot after = Snapshot(observedAt: Later, items: [(1001, 8), (1002, 0)]);

        var result = BagSnapshotComparer.Compare(before, after);

        Assert.True(result.IsReliable);
        Assert.Equal(0, result.ScopeNetChanges[Id(1001)]);
        Assert.Equal(0, result.ScopeNetChanges[Id(1002)]);
    }

    [Fact]
    public void ExplicitZeroIsAValueAndDeclaredZeroMissingLaterIsNot()
    {
        BagSnapshot before = Snapshot(observedAt: Earlier, items: [(1001, 0), (1002, 8)]);
        BagSnapshot after = Snapshot(observedAt: Later, items: [(1001, 0), (1002, 3)]);
        var result = BagSnapshotComparer.Compare(before, after);
        Assert.True(result.IsReliable);
        Assert.Equal(0, result.ScopeNetChanges[Id(1001)]);
        Assert.Equal(-5, result.ScopeNetChanges[Id(1002)]);

        BagSnapshot zeroBefore = Snapshot(observedAt: Earlier, items: [(1001, 0), (1002, 8)]);
        BagSnapshot missingAfter = Snapshot(observedAt: Later, items: [(1002, 3)]);
        var blocked = BagSnapshotComparer.Compare(zeroBefore, missingAfter);
        Assert.False(blocked.IsReliable);
        Assert.True(blocked.Blockers.HasFlag(BagComparisonBlockers.MissingAfterValue));
        Assert.Equal(0, blocked.BeforeObserved[Id(1001)]);
        Assert.False(blocked.AfterObserved.ContainsKey(Id(1001)));
        Assert.Empty(blocked.ScopeNetChanges);
    }

    [Fact]
    public void DeclaredScopeValueAbsentOnBothSidesBlocksNetChange()
    {
        BagSnapshot before = Snapshot(scope: Scope(1001, 1002, 1003), observedAt: Earlier,
            items: [(1001, 8), (1002, 4)]);
        BagSnapshot after = Snapshot(scope: Scope(1001, 1002, 1003), observedAt: Later,
            items: [(1001, 3), (1002, 6)]);

        var result = BagSnapshotComparer.Compare(before, after);

        Assert.False(result.IsReliable);
        Assert.True(result.Blockers.HasFlag(BagComparisonBlockers.MissingBeforeValue));
        Assert.True(result.Blockers.HasFlag(BagComparisonBlockers.MissingAfterValue));
        Assert.Empty(result.ScopeNetChanges);
        Assert.Equal(8, result.BeforeObserved[Id(1001)]);
        Assert.Equal(3, result.AfterObserved[Id(1001)]);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("01")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("1.0")]
    [InlineData("10a")]
    [InlineData(" 1")]
    [InlineData("")]
    [InlineData(" ")]
    public void InvalidOfficialItemIdsAreRejected(string value) =>
        Assert.ThrowsAny<ArgumentException>(() => new BagItemId(value));

    [Fact]
    public void InvalidSnapshotInputsAreRejectedInsteadOfPartiallyStored()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BagSnapshotItem(Id(1001), -1));
        Assert.Throws<ArgumentException>(() => Scope(1001, 1001));
        Assert.Throws<ArgumentException>(() => new BagSnapshotScope(BagItemCategory.Material, []));
        Assert.Throws<ArgumentException>(() => Snapshot(items: [(1001, 1), (1001, 2)]));
        Assert.Throws<ArgumentException>(() => Snapshot(snapshotId: Guid.Empty, items: [(1001, 1)]));
        Assert.Throws<ArgumentException>(() => Snapshot(account: Guid.Empty, items: [(1001, 1)]));
        Assert.Throws<ArgumentException>(() => Snapshot(role: Guid.Empty, items: [(1001, 1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Snapshot(observedAt: DateTimeOffset.UnixEpoch, items: [(1001, 1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Snapshot(importedAt: DateTimeOffset.UnixEpoch, items: [(1001, 1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BagSnapshotScope((BagItemCategory)99, [Id(1001)]));
    }

    [Fact]
    public void ObservedValuesAndUnknownOriginStayExplicit()
    {
        BagSnapshot before = Snapshot(origin: DataOrigin.StandardImport, unknownObserved: true,
            items: [(1001, 8), (1002, 4)]);
        BagSnapshot after = Snapshot(origin: DataOrigin.StandardImport, unknownObserved: true,
            items: [(1001, 3), (1002, 6)]);

        var result = BagSnapshotComparer.Compare(before, after);

        Assert.False(result.IsReliable);
        Assert.Equal(BagComparisonBlockers.OrderNotProven, result.Blockers);
        Assert.Equal(DataOrigin.StandardImport, before.Origin);
        Assert.Equal(DataOrigin.StandardImport, after.Origin);
        Assert.Null(before.ObservedAt);
        Assert.Equal(Imported, before.ImportedAt);
        Assert.Equal(8, result.BeforeObserved[Id(1001)]);
        Assert.Equal(3, result.AfterObserved[Id(1001)]);
    }
}
