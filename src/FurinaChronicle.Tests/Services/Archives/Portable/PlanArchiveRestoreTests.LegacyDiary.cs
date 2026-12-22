// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.History;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Infrastructure.Archives.Portable;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Infrastructure.TravelersDiary;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Services.TravelersDiary;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Services.Archives.Portable;

public sealed partial class PlanArchiveRestoreTests
{
    [Theory]
    [InlineData(ArchiveRestoreMode.Merge, null)]
    [InlineData(ArchiveRestoreMode.Replace, ArchiveReplaceScopeKind.Account)]
    [InlineData(ArchiveRestoreMode.Replace, ArchiveReplaceScopeKind.Archive)]
    public async Task OriginalVersionOneArchiveRestoresGachaAndLeavesLocalDiaryIntactAfterReopen(
        ArchiveRestoreMode mode, ArchiveReplaceScopeKind? scope)
    {
        await using var target = SqliteRepositoryTestContext.Create();
        Guid other = await CreateDiaryRestoreAccountsAsync(target);
        SeedAchievements(target, TargetAccountId, AchievementFixture());
        var ode = OdeFixture(TargetAccountId);
        await target.Gacha.SaveBatchAsync([Record(TargetAccountId, "10000002", "Neuvillette"), ode]);
        var reward = new DiaryEntry(DiaryCurrency.Mora, 5, "活动", 100, new DateTime(2026, 1, 1, 10, 0, 0));
        var original = DiaryFixture();
        var january = original with
        {
            Total = original.Total with { Mora = 400 },
            Entries = [.. original.Entries, reward, reward, reward with { Action = "每日任务", Amount = 200 }],
        };
        var december = original with
        {
            Year = 2025, Month = 12,
            Entries = [original.Entries.Single() with { Time = new DateTime(2025, 12, 31, 23, 59, 59) }],
        };
        DiaryMonth[] expected = [january, december];
        await new SqliteTravelersDiaryStore(target.Database)
            .SaveAsync(TargetArchiveId, TargetAccountId, expected);

        string root = CreateRestoreSnapshotRoot();
        try
        {
            // Written by the signed pre-1.1 Windows build's ArchivePackageWriter
            // using a synthetic snapshot. Never regenerate with the current writer.
            await using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory,
                "Fixtures", "ArchiveDomainExamples", "archive-1.0-legacy.fca"));
            var stager = new SqliteArchiveRestoreInputStager(
                new ArchivePackageReader(), new ArchiveRestoreStorageOptions(root));
            await using var staged = await stager.StageAsync(file);
            Assert.Equal("1.0", staged.Summary.Manifest.FormatVersion);
            Assert.Equal("0.10.0.362", staged.Summary.Manifest.Generator.AppVersion);
            Assert.DoesNotContain(staged.Summary.Manifest.Datasets, d => d.Kind == "travelers-diary");
            Assert.Equal(1, staged.Summary.GachaCurrentFactCount);

            var planner = new PlanArchiveRestore(CreateTargetFactory(target, root), TimeProvider.System);
            var request = new ArchiveRestorePlanRequest(staged, Mode: mode,
                ReplaceSelections: scope is null ? null : [new(SourceArchiveId, scope.Value,
                    scope == ArchiveReplaceScopeKind.Account ? SourceAccountId : null)]);
            var preview = await planner.PlanAsync(request);
            Assert.Empty(preview.Conflicts);
            Assert.DoesNotContain(preview.Preview.Datasets, d => d.Kind == ArchiveRestoreFactKind.DiaryMonth);
            Assert.DoesNotContain(preview.Removals, r => r.Kind == ArchiveRestoreFactKind.DiaryMonth);
            Assert.Equal(ArchiveRestoreFactKind.GachaCurrent, Assert.Single(preview.Facts).Kind);
            var plan = await planner.PlanAsync(request with
            {
                Confirmations = preview.Confirmations.Select(c =>
                    new ArchiveRestoreConfirmation(c.Kind, c.Reference, c.MarkerKey, c.MarkerVersion)).ToArray(),
            });
            Assert.True(plan.CanApply);
            var now = DateTimeOffset.UtcNow;
            var result = await target.AtomicGacha.ApplyAsync(
                new ArchiveRestoreApplyRequest(staged, plan, OperationId.New(), now, now));
            Assert.Equal(ChangeExecutionStatus.Applied, result.Status);
            Assert.Equal(TargetAccountId, Assert.Single(result.Receipt!.Accounts).TargetAccountId);
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }

        await target.Database.DisposeAsync();
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(target.DatabasePath));
        var achievements = await new FurinaChronicle.Infrastructure.Achievements.SqliteAchievementStore(reopened)
            .ReadAsync(TargetAccountId);
        Assert.Equal(AchievementFixture(), Assert.Single(achievements));
        var records = await new SqliteGachaRecordRepository(reopened).GetRecentAsync(TargetAccountId, 10);
        Assert.Contains(records, r => r.ExternalRecordId == "10000001");
        Assert.Contains(ode, records);
        Assert.Equal(mode == ArchiveRestoreMode.Merge, records.Any(r => r.ExternalRecordId == "10000002"));
        Assert.Equal(scope == ArchiveReplaceScopeKind.Archive,
            await new SqliteGameAccountRepository(reopened).GetByIdAsync(other) is null);
        var actual = await new SqliteTravelersDiaryStore(reopened).ReadAsync(TargetAccountId);
        Assert.Equal(expected.Length, actual.Count);
        foreach (var (before, after) in expected.Zip(actual))
        {
            Assert.Equal(ArchiveRestoreSemanticDigest.ForDiaryMonth(before),
                ArchiveRestoreSemanticDigest.ForDiaryMonth(after));
            Assert.Equal(before.Entries, after.Entries);
            Assert.Equal(before.Sources, after.Sources);
            Assert.Equal(DiaryReport.GetMoraSources(before), DiaryReport.GetMoraSources(after));
        }
    }
}
