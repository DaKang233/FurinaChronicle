// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Infrastructure.TravelersDiary;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Services.Archives.Portable;

public sealed partial class PlanArchiveRestoreTests
{
    [Fact]
    public async Task DiaryMergeRequiresNonUndoableConsentForNewMonthAndSkipsExactRepeat()
    {
        MemoryArchiveData source = SourceData("Main", []);
        source.DiaryMonths[SourceAccountId] = [DiaryFixture()];
        source.DeclareDiary();
        MemoryArchiveData target = TargetData("Main", []);
        var planner = Planner(target);

        ArchiveRestorePlan preview = await planner.PlanAsync(new(source));
        ArchiveRestoreFactPlan add = Assert.Single(preview.Facts);
        Assert.Equal(ArchiveRestoreFactKind.DiaryMonth, add.Kind);
        Assert.Equal("202601", add.StableReference);
        Assert.Equal(TargetAccountId, add.TargetAccountId);
        Assert.Equal(ArchiveRestoreFactAction.Add, add.Action);
        Assert.Empty(preview.Tombstones);
        Assert.False(preview.CanApply);
        Assert.False(preview.Undo.IsEligibleCandidate);
        Assert.Equal(ArchiveRestoreConfirmationKind.NonUndoableOperation,
            Assert.Single(preview.Confirmations).Kind);
        ArchiveRestorePlan confirmed = await planner.PlanAsync(new(source,
            Confirmations: [new(ArchiveRestoreConfirmationKind.NonUndoableOperation, source.PackageFingerprint)]));
        Assert.True(confirmed.CanApply);

        target.DiaryMonths[TargetAccountId] = [DiaryFixture()];
        ArchiveRestorePlan repeat = await planner.PlanAsync(new(source));
        Assert.Equal(ArchiveRestoreFactAction.Skip, Assert.Single(repeat.Facts).Action);
        Assert.True(repeat.CanApply);
        Assert.Empty(repeat.Confirmations);
        Assert.Equal(1, repeat.Preview.Datasets.Single(d => d.Kind == add.Kind).SkipCount);
    }

    [Theory]
    [InlineData("earlier")]
    [InlineData("later")]
    [InlineData("origin")]
    [InlineData("entries")]
    public async Task DiaryMergeRejectsAnyDifferentSameMonthAndReplaceReportsIt(string difference)
    {
        MemoryArchiveData source = SourceData("Main", []);
        DiaryMonth month = DiaryFixture();
        source.DiaryMonths[SourceAccountId] = [month];
        source.DeclareDiary();
        MemoryArchiveData target = TargetData("Main", []);
        DiaryEntry half = month.Entries.Single() with { Amount = 10 };
        DiaryMonth changed = difference switch
        {
            "earlier" => month with { FetchedAt = month.FetchedAt.AddMinutes(-1) },
            "later" => month with { FetchedAt = month.FetchedAt.AddMinutes(1) },
            "origin" => month with { Sources = [month.Sources.Single() with { Action = "其他" }] },
            _ => month with { Entries = [half, half] },
        };
        Assert.True(changed.IsComplete());
        target.DiaryMonths[TargetAccountId] = [changed];
        var planner = Planner(target);
        ArchiveRestorePlan merge = await planner.PlanAsync(new(source));
        Assert.False(merge.CanApply);
        var conflict = Assert.Single(merge.Conflicts);
        Assert.Equal(ArchiveRestoreConflictCode.CurrentFactDifference, conflict.Code);
        Assert.Equal(ArchiveRestoreFactKind.DiaryMonth, conflict.FactKind);
        Assert.Equal("202601", conflict.StableReference);
        Assert.Equal(1, merge.Preview.Datasets.Single(d => d.Kind == conflict.FactKind).ConflictCount);
        Assert.Empty(merge.Removals);

        ArchiveRestorePlan replace = await planner.PlanAsync(new(source, Mode: ArchiveRestoreMode.Replace,
            ReplaceSelections: [new(SourceArchiveId, ArchiveReplaceScopeKind.Domain,
                SourceAccountId, ArchiveReplaceDomain.TravelersDiary)]));
        Assert.Empty(replace.Conflicts);
        Assert.Equal(1, replace.Preview.Datasets.Single(d => d.Kind == conflict.FactKind).ReplaceCount);
        Assert.Equal(ArchiveRestoreFactAction.Replace, Assert.Single(replace.Facts).Action);
        Assert.Empty(replace.Removals);
        Assert.False(replace.CanApply);
        Assert.Contains(replace.Confirmations, c =>
            c.Kind == ArchiveRestoreConfirmationKind.DestructiveReplace && !c.Satisfied);
    }

    [Theory]
    [InlineData(ArchiveReplaceScopeKind.Account)]
    [InlineData(ArchiveReplaceScopeKind.Archive)]
    [InlineData(ArchiveReplaceScopeKind.Domain)]
    public async Task EmptyDiaryIsCoveredOnlyByExplicitNewDataset(ArchiveReplaceScopeKind scope)
    {
        MemoryArchiveData source = SourceData("Main", []);
        MemoryArchiveData target = TargetData("Main", []);
        target.DiaryMonths[TargetAccountId] = [DiaryFixture()];
        var planner = Planner(target);
        var request = new ArchiveRestorePlanRequest(source, Mode: ArchiveRestoreMode.Replace,
            ReplaceSelections: [new(SourceArchiveId, scope,
                scope == ArchiveReplaceScopeKind.Archive ? null : SourceAccountId,
                scope == ArchiveReplaceScopeKind.Domain ? ArchiveReplaceDomain.TravelersDiary : null)]);
        ArchiveRestorePlan legacy = await planner.PlanAsync(request);
        Assert.Empty(legacy.Removals);
        Assert.DoesNotContain(legacy.Preview.Datasets, d => d.Kind == ArchiveRestoreFactKind.DiaryMonth);
        if (scope == ArchiveReplaceScopeKind.Domain)
            Assert.Equal(ArchiveRestoreConflictCode.UnsupportedPartialRestore, Assert.Single(legacy.Conflicts).Code);
        else
            Assert.Empty(legacy.Conflicts);

        source.DeclareDiary();
        ArchiveRestorePlan current = await planner.PlanAsync(request);
        var removal = Assert.Single(current.Removals);
        Assert.Equal(ArchiveRestoreFactKind.DiaryMonth, removal.Kind);
        Assert.Equal("202601", removal.StableReference);
        Assert.Equal(TargetAccountId, removal.TargetAccountId);
        Assert.Equal(1, current.Preview.Datasets.Single(d => d.Kind == removal.Kind).RemoveCount);
        Assert.Empty(current.Conflicts);

        source.RemoveDataset("travelers-diary");
        ArchiveRestorePlan missing = await planner.PlanAsync(request);
        Assert.False(missing.CanApply);
        Assert.Equal(ArchiveRestoreConflictCode.UnsupportedPartialRestore, Assert.Single(missing.Conflicts).Code);
        Assert.Empty(missing.Removals);
    }

    [Fact]
    public async Task DiaryCannotMapToADifferentRoleEvenWhenExplicitlyRequested()
    {
        MemoryArchiveData source = SourceData("Main", []);
        source.DiaryMonths[SourceAccountId] = [DiaryFixture()];
        source.DeclareDiary();
        GameRoleIdentity other = GenshinGameRoleIdentity.CreateIdentity(
            "100000002", GameServerRegion.ChinaOfficial);
        MemoryArchiveData target = TargetData("Main", [],
            Catalog(TargetArchiveId, TargetAccountId, "Main",
                new(other.Id.Value, other.Id.Value, other.NaturalIdentity)));
        ArchiveRestorePlan plan = await Planner(target).PlanAsync(new(source,
            AccountDecisions: [new(SourceAccountId, ArchiveRestoreAccountDecisionKind.MapExisting, TargetAccountId)]));
        Assert.False(plan.CanApply);
        Assert.Equal(ArchiveRestoreConflictCode.AccountMapping, Assert.Single(plan.Conflicts).Code);
        Assert.Empty(plan.Facts);
    }

    [Fact]
    public async Task DiaryCannotBeAddedToAnUnresolvedNewAccount()
    {
        MemoryArchiveData template = SourceData("Main", []);
        ArchiveCatalogArchive archive = template.Catalog.Archives.Single();
        var unresolved = archive.Accounts.Single() with { RoleIdentityReference = null, IsPlaceholder = true };
        MemoryArchiveData source = MemoryArchiveData.Source(
            new([], [archive with { Accounts = [unresolved] }]), template.Settings);
        source.DiaryMonths[SourceAccountId] = [DiaryFixture()];
        source.DeclareDiary();
        var target = MemoryArchiveData.Target(new([], []), new(true, []), "empty");
        ArchiveRestorePlan plan = await Planner(target).PlanAsync(new(source));
        Assert.False(plan.CanApply);
        var conflict = Assert.Single(plan.Conflicts);
        Assert.Equal(ArchiveRestoreConflictCode.AccountMapping, conflict.Code);
        Assert.Equal(ArchiveRestoreFactKind.DiaryMonth, conflict.FactKind);
        Assert.Empty(plan.Facts);
    }

    [Fact]
    public async Task OtherDomainReplaceDoesNotCompareOrDeleteDiaryMonths()
    {
        MemoryArchiveData source = SourceData("Main", []);
        source.DiaryMonths[SourceAccountId] = [DiaryFixture()];
        source.DeclareDiary();
        MemoryArchiveData target = TargetData("Main", []);
        target.DiaryMonths[TargetAccountId] = [DiaryFixture() with { PrimogemsRate = 3 }];
        ArchiveRestorePlan plan = await Planner(target).PlanAsync(new(source, Mode: ArchiveRestoreMode.Replace,
            ReplaceSelections: [new(SourceArchiveId, ArchiveReplaceScopeKind.Domain,
                SourceAccountId, ArchiveReplaceDomain.Gacha)]));
        Assert.Empty(plan.Facts);
        Assert.Empty(plan.Conflicts);
        Assert.Empty(plan.Removals);
    }

    [Fact]
    public async Task ArchiveReplaceWithDiaryCoverageListsMonthsBeforeRemovingTargetOnlyAccount()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            Guid other = await CreateDiaryRestoreAccountsAsync(context);
            var diary = new SqliteTravelersDiaryStore(context.Database);
            await diary.SaveAsync(TargetArchiveId, other, [DiaryFixture()]);
            MemoryArchiveData source = SourceData("Main", []);
            source.DeclareDiary();
            ArchiveRestorePlan plan = await PlanReplaceForTargetAsync(
                context, root, source, [new(SourceArchiveId, ArchiveReplaceScopeKind.Archive)]);
            Assert.Equal(other, Assert.Single(plan.AccountRemovals).TargetAccountId);
            var removed = Assert.Single(plan.Removals);
            Assert.Equal(other, removed.TargetAccountId);
            Assert.Equal(ArchiveRestoreFactKind.DiaryMonth, removed.Kind);
            Assert.Equal("202601", removed.StableReference);
            Assert.Equal(1, plan.Preview.Datasets.Single(d => d.Kind == removed.Kind).RemoveCount);
            Assert.Single(await diary.ReadAsync(other));

            var store = new SqliteGachaAtomicChangeStore(context.Database);
            ArchiveRestoreApplyResult applied = await store.ApplyAsync(Request(source, plan));
            Assert.Equal(ChangeExecutionStatus.Applied, applied.Status);
            Assert.Null(await context.Accounts.GetByIdAsync(other));
            Assert.Empty(await diary.ReadAsync(other));
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }

    [Fact]
    public async Task ArchiveReplaceBlocksRemovalAfterTargetOnlyAccountReceivesDiary()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            Guid other = await CreateDiaryRestoreAccountsAsync(context);
            MemoryArchiveData source = SourceData("Main", []);
            ArchiveReplaceSelection[] selections =
                [new(SourceArchiveId, ArchiveReplaceScopeKind.Archive)];
            ArchiveRestorePlan original = await PlanReplaceForTargetAsync(
                context, root, source, selections);
            Assert.Equal(other, Assert.Single(original.AccountRemovals).TargetAccountId);

            var diary = new SqliteTravelersDiaryStore(context.Database);
            await diary.SaveAsync(TargetArchiveId, other, [DiaryFixture()]);
            var store = new SqliteGachaAtomicChangeStore(context.Database);
            ArchiveRestoreApplyResult stale = await store.ApplyAsync(Request(source, original));
            Assert.Equal(ChangeExecutionStatus.Conflict, stale.Status);

            var factory = CreateTargetFactory(context, root);
            var planner = new PlanArchiveRestore(factory, TimeProvider.System);
            ArchiveRestorePlan preview = await planner.PlanAsync(new ArchiveRestorePlanRequest(
                source, Mode: ArchiveRestoreMode.Replace, ReplaceSelections: selections));
            Assert.False(preview.CanApply);
            Assert.Contains(preview.Conflicts, conflict =>
                conflict.Code == ArchiveRestoreConflictCode.TravelersDiaryAccountRemoval &&
                conflict.SourceArchiveReference == SourceArchiveId);
            Assert.Empty(preview.AccountRemovals);

            // Simulate a planner that missed the diary but used the current database state.
            // This exercises the transaction guard independently of stale-plan detection.
            await using var snapshot = await factory.OpenAsync();
            MemoryArchiveData target = MemoryArchiveData.Target(
                snapshot.Catalog, snapshot.Settings, snapshot.StateToken);
            target.SchemaVersion = snapshot.SchemaVersion;
            ArchiveRestorePlan unsafePlan = await PlanReplaceForTargetAsync(
                context, root, source, selections, new QueueTargetFactory(target));
            Assert.Equal(other, Assert.Single(unsafePlan.AccountRemovals).TargetAccountId);

            ArchiveRestoreApplyResult blocked = await store.ApplyAsync(Request(source, unsafePlan));
            Assert.Equal(ChangeExecutionStatus.Conflict, blocked.Status);
            Assert.Contains("Traveler's Diary", blocked.ConflictReason);
            Assert.NotNull(await context.Accounts.GetByIdAsync(other));
            Assert.Equivalent(DiaryFixture(), Assert.Single(await diary.ReadAsync(other)));
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }

    [Fact]
    public async Task ArchiveReplaceKeepsMappedAccountDiaryAndRemovesUnprotectedAccount()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            Guid other = await CreateDiaryRestoreAccountsAsync(context);
            var diary = new SqliteTravelersDiaryStore(context.Database);
            await diary.SaveAsync(TargetArchiveId, TargetAccountId, [DiaryFixture()]);
            MemoryArchiveData source = SourceData("Main", []);
            ArchiveRestorePlan plan = await PlanReplaceForTargetAsync(
                context, root, source, [new(SourceArchiveId, ArchiveReplaceScopeKind.Archive)]);
            Assert.Equal(other, Assert.Single(plan.AccountRemovals).TargetAccountId);

            var store = new SqliteGachaAtomicChangeStore(context.Database);
            ArchiveRestoreApplyResult applied = await store.ApplyAsync(Request(source, plan));

            Assert.Equal(ChangeExecutionStatus.Applied, applied.Status);
            Assert.Null(await context.Accounts.GetByIdAsync(other));
            Assert.Equivalent(DiaryFixture(), Assert.Single(await diary.ReadAsync(TargetAccountId)));
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }

    private static async Task<Guid> CreateDiaryRestoreAccountsAsync(
        SqliteRepositoryTestContext context)
    {
        var archive = SqliteRepositoryTestContext.CreateArchive("Main", TargetArchiveId);
        await context.Archives.AddAsync(archive);
        await context.Accounts.AddAsync(SqliteRepositoryTestContext.CreateAccount(
            archive.Id, Role.NaturalIdentity.Uid, GameServerRegion.ChinaOfficial,
            "Traveler", TargetAccountId, roleIdentity: Role));
        GameRoleIdentity otherRole = GenshinGameRoleIdentity.CreateIdentity(
            "100000002", GameServerRegion.ChinaOfficial);
        Guid other = Guid.NewGuid();
        await context.Accounts.AddAsync(SqliteRepositoryTestContext.CreateAccount(
            archive.Id, otherRole.NaturalIdentity.Uid, GameServerRegion.ChinaOfficial,
            "Other", other, roleIdentity: otherRole));
        return other;
    }

    private static DiaryMonth DiaryFixture() => new(
        2026, 1, new DateOnly(2026, 1, 20),
        new(20, 0), new(0, 0), new(0, 0), new(0, 0),
        1, 0, 0, [new DiarySource(3, "活动", 20, 100)],
        [new DiaryEntry(DiaryCurrency.Primogems, 3, "活动", 20, new DateTime(2026, 1, 1, 10, 0, 0))],
        DateTimeOffset.Parse("2026-01-20T11:00:00Z"));
}
