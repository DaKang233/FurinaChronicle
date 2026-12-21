// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Services.Archives.Portable;

public sealed partial class PlanArchiveRestoreTests
{
    private static AchievementRecord AchievementFixture(int id = 84575) =>
        new(id, 17, AchievementStatus.RewardTaken,
            DateTimeOffset.Parse("2025-01-20T11:00:00+08:00"),
            DateTimeOffset.Parse("2026-01-20T11:00:00.1234567+05:45"),
            DataOrigin.LocalCollector, "5.9.3", "7.3.0");

    private static async Task<AchievementRecord> AddManualAchievementAsync(
        SqliteRepositoryTestContext context, Guid accountId, int id)
    {
        var account = await context.Accounts.GetByIdAsync(accountId);
        Assert.NotNull(account);
        var record = AchievementFixture(id) with
        {
            Origin = DataOrigin.UserEntered,
            CollectorVersion = null,
            GameVersion = null,
        };
        var store = new SqliteAchievementStore(context.Database);
        await store.ApplyAsync(AchievementPlan.PrepareEdit(account, "fixture", await store.ReadAsync(accountId), record));
        return record;
    }

    private static int CountCorrections(SqliteRepositoryTestContext context, Guid accountId)
    {
        using var db = context.OpenRawConnection();
        return db.ExecuteScalar<int>("SELECT COUNT(*) FROM AchievementCorrections WHERE GameAccountId=?",
            accountId.ToString("D"));
    }

    private static void SeedAchievements(SqliteRepositoryTestContext context, Guid accountId,
        params AchievementRecord[] records)
    {
        using var db = context.OpenRawConnection();
        foreach (var record in records)
        {
            var row = SqliteAchievementStore.RecordRow.FromRecord(record);
            Assert.Equal(1, db.Execute("""
                INSERT INTO AchievementRecords(GameAccountId, RoleIdentityId, AchievementId, Payload)
                SELECT Id, GameRoleIdentityId, ?, ? FROM GameAccounts WHERE Id = ?;
                """, row.AchievementId, row.Payload, accountId.ToString("D")));
        }
    }

    [Fact]
    public async Task AchievementMergePreviewsAddSkipAndConflictByStableId()
    {
        var source = SourceData("Main", []);
        var target = TargetData("Main", []);
        source.Achievements[SourceAccountId] =
            [AchievementFixture(), AchievementFixture(84576), AchievementFixture(84577)];
        source.DeclareAchievements();
        target.Achievements[TargetAccountId] =
            [AchievementFixture(), AchievementFixture(84577) with { CollectorVersion = "5.8.0" }];
        var planner = Planner(target);
        var plan = await planner.PlanAsync(new(source));
        Assert.False(plan.CanApply);
        Assert.Empty(plan.Tombstones);
        var conflict = Assert.Single(plan.Conflicts);
        Assert.Equal(ArchiveRestoreConflictCode.CurrentFactDifference, conflict.Code);
        Assert.Equal("84577", conflict.StableReference);
        var row = Assert.Single(plan.Preview.Datasets, d => d.Kind == ArchiveRestoreFactKind.Achievement);
        Assert.Equal(1, row.SkipCount);
        Assert.Equal(1, row.AddCount);
        Assert.Equal(1, row.ConflictCount);
        target.Achievements[TargetAccountId] = [AchievementFixture()];
        plan = await planner.PlanAsync(new(source));
        Assert.Empty(plan.Conflicts);
        Assert.False(plan.Undo.IsEligibleCandidate);
        Assert.Equal(ArchiveRestoreConfirmationKind.NonUndoableOperation, Assert.Single(plan.Confirmations).Kind);

        var unrelated = await planner.PlanAsync(new(source, Mode: ArchiveRestoreMode.Replace,
            ReplaceSelections: [new(SourceArchiveId, ArchiveReplaceScopeKind.Domain,
                SourceAccountId, ArchiveReplaceDomain.TravelersDiary)]));
        Assert.Empty(unrelated.Facts);
        Assert.Empty(unrelated.Removals);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyArchiveCannotRemoveAccountWithAchievementsEvenWhenPlannerMissesThem(bool includesDiary)
    {
        await using var target = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            Guid other = await CreateDiaryRestoreAccountsAsync(target);
            var manual = await AddManualAchievementAsync(target, other, 84575);
            var source = SourceData("Main", []);
            if (includesDiary) source.DeclareDiary();
            ArchiveReplaceSelection[] scopes = [new(SourceArchiveId, ArchiveReplaceScopeKind.Archive)];
            var factory = CreateTargetFactory(target, root);
            var planner = new PlanArchiveRestore(factory, TimeProvider.System);
            var preview = await planner.PlanAsync(new(source, Mode: ArchiveRestoreMode.Replace,
                ReplaceSelections: scopes));
            Assert.False(preview.CanApply);
            Assert.Contains(preview.Conflicts, c => c.Code == ArchiveRestoreConflictCode.AchievementAccountRemoval);
            Assert.Empty(preview.AccountRemovals);
            Assert.DoesNotContain(preview.Preview.Datasets, d => d.Kind == ArchiveRestoreFactKind.Achievement);
            var unsupported = await planner.PlanAsync(new(source, Mode: ArchiveRestoreMode.Replace,
                ReplaceSelections: [new(SourceArchiveId, ArchiveReplaceScopeKind.Domain,
                    SourceAccountId, ArchiveReplaceDomain.Achievements)]));
            Assert.Contains(unsupported.Conflicts, c => c.Code == ArchiveRestoreConflictCode.UnsupportedPartialRestore);

            await using var snapshot = await factory.OpenAsync();
            var incomplete = MemoryArchiveData.Target(snapshot.Catalog, snapshot.Settings, snapshot.StateToken);
            incomplete.SchemaVersion = snapshot.SchemaVersion;
            var unsafePlan = await PlanReplaceForTargetAsync(target, root, source, scopes,
                new QueueTargetFactory(incomplete));
            Assert.Equal(other, Assert.Single(unsafePlan.AccountRemovals).TargetAccountId);
            var blocked = await target.AtomicGacha.ApplyAsync(Request(source, unsafePlan));
            Assert.Equal(ChangeExecutionStatus.Conflict, blocked.Status);
            Assert.Contains("achievement", blocked.ConflictReason);
            Assert.NotNull(await target.Accounts.GetByIdAsync(other));
            Assert.Equal(manual, Assert.Single(await new SqliteAchievementStore(target.Database).ReadAsync(other)));
            Assert.Equal(1, CountCorrections(target, other));
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }

    [Theory]
    [InlineData(ArchiveReplaceScopeKind.Archive)]
    [InlineData(ArchiveReplaceScopeKind.Account)]
    public async Task Version11ReplaceAppliesDiaryAndPreservesLocalAchievements(ArchiveReplaceScopeKind scope)
    {
        await using var target = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            await CreateDiaryRestoreAccountsAsync(target);
            var manual = await AddManualAchievementAsync(target, TargetAccountId, 84575);
            var source = SourceData("Main", []);
            source.DiaryMonths[SourceAccountId] = [DiaryFixture()];
            source.DeclareDiary();
            var plan = await PlanReplaceForTargetAsync(target, root, source,
                [new(SourceArchiveId, scope, scope == ArchiveReplaceScopeKind.Account ? SourceAccountId : null)]);
            Assert.DoesNotContain(plan.Removals, r => r.Kind == ArchiveRestoreFactKind.Achievement);
            Assert.Equal(ArchiveRestoreFactKind.DiaryMonth, Assert.Single(plan.Facts).Kind);
            var result = await target.AtomicGacha.ApplyAsync(Request(source, plan));
            Assert.Equal(ChangeExecutionStatus.Applied, result.Status);
            await target.Database.DisposeAsync();
            await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(target.DatabasePath));
            var reader = new SqliteAchievementStore(reopened);
            Assert.Equal(manual, Assert.Single(await reader.ReadAsync(TargetAccountId)));
            Assert.Equal(1, CountCorrections(target, TargetAccountId));
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }

    [Fact]
    public async Task AchievementExportRejectsRowsFromPreviousRole()
    {
        await using var target = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            Guid other = await CreateDiaryRestoreAccountsAsync(target);
            SeedAchievements(target, TargetAccountId, AchievementFixture());
            using (var raw = target.OpenRawConnection())
            {
                raw.Execute("""
                    UPDATE AchievementRecords SET RoleIdentityId =
                        (SELECT GameRoleIdentityId FROM GameAccounts WHERE Id = ?)
                    WHERE GameAccountId = ?;
                    """, other.ToString("D"), TargetAccountId.ToString("D"));
            }
            await using var snapshot = await CreateTargetFactory(target, root).OpenAsync();
            Assert.True(await snapshot.HasAchievementsAsync(TargetAccountId));
            await Assert.ThrowsAsync<InvalidDataException>(async () =>
            {
                await foreach (var _ in snapshot.ReadAchievementsAsync(TargetAccountId)) { }
            });
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }

    [Fact]
    public async Task ScopedAchievementReplaceIsAtomicIdempotentAndIsolatedAcrossAccounts()
    {
        await using var target = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            Guid other = await CreateDiaryRestoreAccountsAsync(target);
            var replaced = await AddManualAchievementAsync(target, TargetAccountId, 84575);
            var removed = await AddManualAchievementAsync(target, TargetAccountId, 84576);
            var retained = await AddManualAchievementAsync(target, TargetAccountId, 84578);
            var independent = await AddManualAchievementAsync(target, other, 84576);
            var source = SourceData("Main", []);
            var changed = replaced with { Current = 19 };
            source.Achievements[SourceAccountId] = [changed, AchievementFixture(84577), retained];
            source.DeclareAchievements();
            var plan = await PlanReplaceForTargetAsync(target, root, source,
                [new(SourceArchiveId, ArchiveReplaceScopeKind.Domain, SourceAccountId,
                    ArchiveReplaceDomain.Achievements)]);
            Assert.Equal("84576", Assert.Single(plan.Removals).StableReference);
            Assert.Contains("84576", ArchiveDomainPresentation.DescribeRemovals(plan));
            var request = Request(source, plan);
            var failing = new SqliteGachaAtomicChangeStore(target.Database, new UnlimitedCapacityProvider(),
                new ThrowingArchiveRestoreFailureInjector(ArchiveRestoreFailurePoint.AfterReceipt));
            await Assert.ThrowsAsync<InjectedArchiveRestoreException>(() => failing.ApplyAsync(request));
            Assert.Null(await failing.FindReceiptAsync(request.OperationId));
            var original = await new SqliteAchievementStore(target.Database).ReadAsync(TargetAccountId);
            Assert.Equal([replaced, removed, retained], original);
            Assert.Equal(3, CountCorrections(target, TargetAccountId));
            Assert.Equal(ChangeExecutionStatus.Applied, (await target.AtomicGacha.ApplyAsync(request)).Status);
            Assert.Equal(ChangeExecutionStatus.AlreadyCommitted, (await target.AtomicGacha.ApplyAsync(request)).Status);
            await target.Database.DisposeAsync();
            await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(target.DatabasePath));
            var reader = new SqliteAchievementStore(reopened);
            Assert.Equal([changed, AchievementFixture(84577), retained], await reader.ReadAsync(TargetAccountId));
            Assert.Equal(independent, Assert.Single(await reader.ReadAsync(other)));
            Assert.Equal(1, CountCorrections(target, other));
            Assert.Equal(1, CountCorrections(target, TargetAccountId));
            using var db = target.OpenRawConnection();
            Assert.Equal(retained.Id, db.ExecuteScalar<int>(
                "SELECT AchievementId FROM AchievementCorrections WHERE GameAccountId=?", TargetAccountId.ToString("D")));
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }
}
