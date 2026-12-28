// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Infrastructure.Inventory;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Tests.Infrastructure.Inventory;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Services.Archives.Portable;

public sealed partial class PlanArchiveRestoreTests
{
    private static async Task<BagSnapshot> SeedBagAsync(SqliteRepositoryTestContext context, Guid accountId,
        Guid? id = null, long quantity = 99)
    {
        var account = await context.Accounts.GetByIdAsync(accountId);
        Assert.NotNull(account);
        var sample = BagCollectionTests.Sample(account, id, quantity: quantity);
        Assert.True(await new SqliteBagSnapshotStore(context.Database).AppendAsync(account, sample));
        return sample;
    }

    private static async Task<BagSnapshot> SeedInventoryAsync(SqliteRepositoryTestContext context, Guid id)
    {
        var account = await context.Accounts.GetByIdAsync(id);
        Assert.NotNull(account);
        var snapshot = BagArchiveSample.Pack().ToObservation(id, account.RoleIdentity!.Id.Value);
        Assert.True(await new SqliteBagSnapshotStore(context.Database).AppendAsync(account, snapshot));
        return snapshot;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task LegacyVersionsBlockRemovingAccountsWithBagsInPlanAndTransaction(int minor)
    {
        await using var target = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            Guid other = await CreateDiaryRestoreAccountsAsync(target);
            var existing = minor == 4 ? await SeedInventoryAsync(target, other) : await SeedBagAsync(target, other);
            var source = SourceData("Main", []);
            if (minor == 1) source.DeclareDiary();
            if (minor == 2) source.DeclareAchievements();
            if (minor == 3) source.DeclareOdes();
            if (minor == 4) source.DeclareBags();
            ArchiveReplaceSelection[] scopes = [new(SourceArchiveId, ArchiveReplaceScopeKind.Archive)];
            var factory = CreateTargetFactory(target, root);
            var planner = new PlanArchiveRestore(factory, TimeProvider.System);
            var preview = await planner.PlanAsync(new(source, Mode: ArchiveRestoreMode.Replace,
                ReplaceSelections: scopes));
            Assert.False(preview.CanApply);
            Assert.Contains(preview.Conflicts, c => c.Code == ArchiveRestoreConflictCode.BagAccountRemoval);
            Assert.Empty(preview.AccountRemovals);
            if (minor < 4)
                Assert.DoesNotContain(preview.Preview.Datasets, d => d.Kind == ArchiveRestoreFactKind.BagSnapshot);
            var unsupported = await planner.PlanAsync(new(source, Mode: ArchiveRestoreMode.Replace,
                ReplaceSelections: [new(SourceArchiveId, ArchiveReplaceScopeKind.Domain,
                    SourceAccountId, ArchiveReplaceDomain.BagSnapshots)]));
            Assert.Equal(minor < 4, unsupported.Conflicts.Any(c => c.Code == ArchiveRestoreConflictCode.UnsupportedPartialRestore));
            await using var snapshot = await factory.OpenAsync();
            var incomplete = MemoryArchiveData.Target(snapshot.Catalog, snapshot.Settings, snapshot.StateToken);
            incomplete.SchemaVersion = snapshot.SchemaVersion;
            var unsafePlan = await PlanReplaceForTargetAsync(target, root, source, scopes,
                new QueueTargetFactory(incomplete));
            Assert.Equal(other, Assert.Single(unsafePlan.AccountRemovals).TargetAccountId);
            var blocked = await target.AtomicGacha.ApplyAsync(Request(source, unsafePlan));
            Assert.Equal(ChangeExecutionStatus.Conflict, blocked.Status);
            Assert.Contains("bag", blocked.ConflictReason);
            Assert.NotNull(await target.Accounts.GetByIdAsync(other));
            Assert.True(BagObservations.SameObservation(existing,
                Assert.Single(await new SqliteBagSnapshotStore(target.Database).ReadAsync(other))));
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }

    [Theory]
    [InlineData(ArchiveReplaceScopeKind.Archive)]
    [InlineData(ArchiveReplaceScopeKind.Account)]
    public async Task Version13ReplacePreservesExistingBags(ArchiveReplaceScopeKind scope)
    {
        await using var target = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            await CreateDiaryRestoreAccountsAsync(target);
            var existing = await SeedBagAsync(target, TargetAccountId);
            var source = SourceData("Main", []);
            source.Achievements[SourceAccountId] = [AchievementFixture()];
            source.DeclareOdes();
            var plan = await PlanReplaceForTargetAsync(target, root, source,
                [new(SourceArchiveId, scope, scope == ArchiveReplaceScopeKind.Account ? SourceAccountId : null)]);
            Assert.DoesNotContain(plan.Removals, r => r.Kind == ArchiveRestoreFactKind.BagSnapshot);
            Assert.Equal(ArchiveRestoreFactKind.Achievement, Assert.Single(plan.Facts).Kind);
            var result = await target.AtomicGacha.ApplyAsync(Request(source, plan));
            Assert.Equal(ChangeExecutionStatus.Applied, result.Status);
            await target.Database.DisposeAsync();
            await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(target.DatabasePath));
            Assert.True(BagObservations.SameObservation(existing,
                Assert.Single(await new SqliteBagSnapshotStore(reopened).ReadAsync(TargetAccountId))));
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BagReplaceCannotChangeAnExistingSnapshotFromPackToMaterials(bool inventory)
    {
        await using var target = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            await CreateDiaryRestoreAccountsAsync(target);
            var existing = await SeedInventoryAsync(target, TargetAccountId);
            var source = SourceData("Main", []);
            source.Bags[SourceAccountId] = [BagArchiveSample.Create() with { SnapshotId = existing.SnapshotId }];
            source.DeclareBags(inventory);
            var planner = new PlanArchiveRestore(CreateTargetFactory(target, root), TimeProvider.System);
            var plan = await planner.PlanAsync(new(source, Mode: ArchiveRestoreMode.Replace,
                ReplaceSelections: [new(SourceArchiveId, ArchiveReplaceScopeKind.Domain,
                    SourceAccountId, ArchiveReplaceDomain.BagSnapshots)]));
            Assert.False(plan.CanApply);
            Assert.Contains(plan.Conflicts, conflict => conflict.Code == ArchiveRestoreConflictCode.BagAccountRemoval);
            var stored = Assert.Single(await new SqliteBagSnapshotStore(target.Database).ReadAsync(TargetAccountId));
            Assert.True(BagObservations.SameObservation(existing, stored));
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BagDomainReplaceRespectsScopeAndRollsBackOnReceiptFailure(bool empty, bool inventory)
    {
        await using var target = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            Guid other = await CreateDiaryRestoreAccountsAsync(target);
            var current = BagArchiveSample.Create();
            var existing = await SeedBagAsync(target, TargetAccountId, current.SnapshotId);
            var removed = await SeedBagAsync(target, TargetAccountId);
            var independent = await SeedBagAsync(target, other, current.SnapshotId, 77);
            var full = await SeedInventoryAsync(target, TargetAccountId);
            var manual = await AddManualAchievementAsync(target, TargetAccountId, 84575);
            var source = SourceData("Main", []);
            source.Bags[SourceAccountId] = empty ? [] : [current];
            source.DeclareBags(inventory);
            if (!empty)
            {
                var merge = await new PlanArchiveRestore(CreateTargetFactory(target, root), TimeProvider.System)
                    .PlanAsync(new(source));
                Assert.False(merge.CanApply);
                Assert.Equal(ArchiveRestoreConflictCode.CurrentFactDifference, Assert.Single(merge.Conflicts).Code);
                Assert.Empty(merge.Removals);
            }
            var plan = await PlanReplaceForTargetAsync(target, root, source,
                [new(SourceArchiveId, ArchiveReplaceScopeKind.Domain, SourceAccountId,
                    ArchiveReplaceDomain.BagSnapshots)]);
            Assert.Equal((empty ? 2 : 1) + (inventory ? 1 : 0), plan.Removals.Count);
            Assert.Equal(inventory, plan.Removals.Any(r => r.StableReference == full.SnapshotId.ToString("D")));
            Assert.Contains(plan.Removals, r => r.StableReference == removed.SnapshotId.ToString("D"));
            Assert.False(plan.Undo.IsEligibleCandidate);
            var request = Request(source, plan);
            var failing = new SqliteGachaAtomicChangeStore(target.Database, new UnlimitedCapacityProvider(),
                new ThrowingArchiveRestoreFailureInjector(ArchiveRestoreFailurePoint.AfterReceipt));
            await Assert.ThrowsAsync<InjectedArchiveRestoreException>(() => failing.ApplyAsync(request));
            Assert.Null(await failing.FindReceiptAsync(request.OperationId));
            var original = await new SqliteBagSnapshotStore(target.Database).ReadAsync(TargetAccountId);
            Assert.Equal(3, original.Count);
            Assert.Contains(original, item => BagObservations.SameObservation(full, item));
            Assert.Contains(original, item => BagObservations.SameObservation(existing, item));
            Assert.Contains(original, item => BagObservations.SameObservation(removed, item));
            Assert.Equal(ChangeExecutionStatus.Applied, (await target.AtomicGacha.ApplyAsync(request)).Status);
            Assert.Equal(ChangeExecutionStatus.AlreadyCommitted, (await target.AtomicGacha.ApplyAsync(request)).Status);
            await target.Database.DisposeAsync();
            await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(target.DatabasePath));
            var reader = new SqliteBagSnapshotStore(reopened);
            var saved = await reader.ReadAsync(TargetAccountId);
            Assert.Equal(!inventory, saved.Any(item => BagObservations.SameObservation(full, item)));
            var actual = saved.Where(item => item.Inventory is null).ToArray();
            if (empty) Assert.Empty(actual);
            else Assert.True(BagObservations.SameObservation(current.ToObservation(TargetAccountId, Role.Id.Value),
                Assert.Single(actual)));
            Assert.True(BagObservations.SameObservation(independent, Assert.Single(await reader.ReadAsync(other))));
            Assert.Equal(manual, Assert.Single(await new SqliteAchievementStore(reopened)
                .ReadAsync(TargetAccountId)));
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }
}
