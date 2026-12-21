// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.History;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Infrastructure.TravelersDiary;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Services.Archives.Portable;

public sealed partial class PlanArchiveRestoreTests
{
    [Fact]
    public async Task ExportNeverSilentlyOmitsDiaryOfFormerRole()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            Guid other = await CreateDiaryRestoreAccountsAsync(context);
            await new SqliteTravelersDiaryStore(context.Database).SaveAsync(
                TargetArchiveId, TargetAccountId, [DiaryFixture()]);
            using (var raw = context.OpenRawConnection())
            {
                raw.Execute("""
                    UPDATE TravelersDiaryMonths
                    SET RoleIdentityId = (SELECT GameRoleIdentityId FROM GameAccounts WHERE Id = ?)
                    WHERE GameAccountId = ?;
                    """, other.ToString("D"), TargetAccountId.ToString("D"));
            }
            await using var snapshot = await CreateTargetFactory(context, root).OpenAsync();
            Assert.True(await snapshot.HasTravelersDiaryAsync(TargetAccountId));
            await Assert.ThrowsAsync<InvalidDataException>(async () =>
            {
                await foreach (var _ in snapshot.ReadDiaryMonthsAsync(TargetAccountId)) { }
            });
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplacingDiaryRollsBackDeletesAndUpdatesTogetherAndRetainsOtherAccounts(bool starward)
    {
        await using var context = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            Guid other = await CreateDiaryRestoreAccountsAsync(context);
            var store = new SqliteTravelersDiaryStore(context.Database);
            var january = DiaryFixture();
            var previous = january with
            {
                Year = 2025, Month = 12,
                Entries = january.Entries.Select(e => e with { Time = e.Time.AddMonths(-1) }).ToArray(),
            };
            await store.SaveAsync(TargetArchiveId, TargetAccountId, [january, previous]);
            await store.SaveAsync(TargetArchiveId, other, [previous]);
            var replacement = january with
            {
                Entries = [january.Entries[0] with { Amount = 10 }, january.Entries[0] with { Amount = 10 }],
                Sources = [january.Sources[0] with { Action = "其他活动" }],
                FetchedAt = january.FetchedAt.AddHours(-1),
            };
            if (starward)
                replacement = DiaryMonth.FromStarward(replacement.Year, replacement.Month, replacement.Total,
                    replacement.Previous, replacement.PrimogemsLevel, replacement.PrimogemsRate,
                    replacement.MoraRate, replacement.Sources, replacement.Entries, january.FetchedAt.AddDays(1));
            var source = SourceData("Main", []);
            source.DiaryMonths[SourceAccountId] = [replacement];
            if (starward) source.DeclareAchievements(); // Archive 1.2 contains both required datasets.
            else source.DeclareDiary();
            var plan = await PlanReplaceForTargetAsync(context, root, source,
                [new(SourceArchiveId, ArchiveReplaceScopeKind.Domain, SourceAccountId,
                    ArchiveReplaceDomain.TravelersDiary)]);
            Assert.Equal(ArchiveRestoreFactAction.Replace, Assert.Single(plan.Facts).Action);
            Assert.Equal("202512", Assert.Single(plan.Removals).StableReference);
            var request = Request(source, plan);
            var failing = new SqliteGachaAtomicChangeStore(context.Database, new UnlimitedCapacityProvider(),
                new ThrowingArchiveRestoreFailureInjector(ArchiveRestoreFailurePoint.AfterReceipt));
            await Assert.ThrowsAsync<InjectedArchiveRestoreException>(() => failing.ApplyAsync(request));
            Assert.Null(await failing.FindReceiptAsync(request.OperationId));
            var original = await store.ReadAsync(TargetAccountId);
            Assert.Equal(new[] { january, previous }.Select(ArchiveRestoreSemanticDigest.ForDiaryMonth),
                original.Select(ArchiveRestoreSemanticDigest.ForDiaryMonth));
            var target = new SqliteGachaAtomicChangeStore(context.Database);
            Assert.Equal(ChangeExecutionStatus.Applied, (await target.ApplyAsync(request)).Status);
            Assert.Equal(ChangeExecutionStatus.AlreadyCommitted, (await target.ApplyAsync(request)).Status);
            await context.Database.DisposeAsync();
            await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
            var reader = new SqliteTravelersDiaryStore(reopened);
            Assert.Equivalent(replacement, Assert.Single(await reader.ReadAsync(TargetAccountId)));
            Assert.Equivalent(previous, Assert.Single(await reader.ReadAsync(other)));
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }

    [Fact]
    public async Task NewCollectionAfterPreviewInvalidatesDiaryReplacement()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            await CreateDiaryRestoreAccountsAsync(context);
            var store = new SqliteTravelersDiaryStore(context.Database);
            var original = DiaryFixture();
            await store.SaveAsync(TargetArchiveId, TargetAccountId, [original]);
            var source = SourceData("Main", []);
            source.DeclareDiary();
            var plan = await PlanReplaceForTargetAsync(context, root, source,
                [new(SourceArchiveId, ArchiveReplaceScopeKind.Domain, SourceAccountId,
                    ArchiveReplaceDomain.TravelersDiary)]);
            var refreshed = original with { FetchedAt = original.FetchedAt.AddHours(1) };
            await store.SaveAsync(TargetArchiveId, TargetAccountId, [refreshed]);
            var target = new SqliteGachaAtomicChangeStore(context.Database);
            var request = Request(source, plan);
            Assert.Equal(ChangeExecutionStatus.Conflict, (await target.ApplyAsync(request)).Status);
            Assert.Null(await target.FindReceiptAsync(request.OperationId));
            Assert.Equivalent(refreshed, Assert.Single(await store.ReadAsync(TargetAccountId)));
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }
}
