// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.History;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Infrastructure.Archives.Portable;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Infrastructure.TravelersDiary;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Services.TravelersDiary;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Services.Archives.Portable;

public sealed partial class ArchiveSemanticComparerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelectedArchivePreservesEachRewardAndDistributionAcrossTwoReopenedDatabases(
        bool includesStarward)
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var primary = SqliteRepositoryTestContext.CreateArchive("primary");
        var independent = SqliteRepositoryTestContext.CreateArchive("same UID");
        await db.Archives.AddAsync(primary);
        await db.Archives.AddAsync(independent);
        var account = SqliteRepositoryTestContext.CreateAccount(primary.Id);
        var copy = SqliteRepositoryTestContext.CreateAccount(independent.Id);
        await db.Accounts.AddAsync(account);
        await db.Accounts.AddAsync(copy);
        var time = new DateTime(2026, 1, 13, 12, 34, 56);
        var repeated = new DiaryEntry(DiaryCurrency.Mora, 7, "地脉之花", 60000, time);
        var month = new DiaryMonth(2026, 1, new DateOnly(2026, 1, 19),
            new(100, 120005000), new(50, 9000000), new(0, 0), new(0, 0), 2, 100, -11,
            [new(1, "活动", 40, 40), new(6, "探索", 60, 60)],
            [new(DiaryCurrency.Primogems, 1, "活动奖励", 40, time),
                new(DiaryCurrency.Primogems, 6, "宝箱", 60, time.AddSeconds(-1)),
                .. Enumerable.Repeat(repeated, 2000),
                repeated with { Amount = 5000, Action = "探索奖励" }],
            new DateTimeOffset(2026, 1, 19, 20, 2, 1, TimeSpan.FromMinutes(345)).AddTicks(37));
        var december = month with
        {
            Year = 2025, Month = 12,
            Entries = month.Entries.Select(item => item with { Time = item.Time.AddMonths(-1) }).ToArray(),
        };
        if (includesStarward)
            december = DiaryMonth.FromStarward(december.Year, december.Month, december.Total, december.Previous,
                december.PrimogemsLevel, december.PrimogemsRate, december.MoraRate, december.Sources,
                december.Entries, month.FetchedAt.AddDays(10));
        var store = new SqliteTravelersDiaryStore(db.Database);
        await store.SaveAsync(primary.Id, account.Id, [december, month]);
        await store.SaveAsync(independent.Id, copy.Id, [month with { MoraRate = 999 }]);

        var root = Directory.CreateTempSubdirectory("FurinaDiaryRoundTrip-");
        try
        {
            var snapshots = new SqliteArchiveExportSnapshotFactory(db.Database, TimeProvider.System,
                new ArchiveSnapshotStorageOptions(root.FullName));
            using var output = new MemoryStream();
            var exporter = new ArchiveLogicalExporter(snapshots, new ArchivePackageWriter(), new ArchivePackageReader());
            var result = await exporter.ExportAsync(output, ArchiveExportScope.Selected([primary.Id]),
                new ArchiveGeneratorInfo("FurinaChronicle", "0.10.0", "10.0", "fixture", "windows"));
            Assert.Equal("1.3", result.Summary.Manifest.FormatVersion);
            Assert.Equal(1, result.Summary.Catalog.AccountCount);
            var dataset = Assert.Single(result.Summary.Manifest.Datasets, d => d.Kind == "travelers-diary");
            Assert.Equal(includesStarward ? "1.1" : "1.0", dataset.FormatVersion);
            Assert.Equal(2, dataset.RecordCounts["months"]);
            Assert.Equal(4006, dataset.RecordCounts["entries"]);

            byte[] original = output.ToArray(), input = original;
            foreach (string platform in new[] { "android-like", "windows-like" })
            {
                string directory = Path.Combine(root.FullName, platform);
                var target = new RoundTripDatabase(directory);
                var imported = await target.ApplyMergeAsync(input);
                Assert.Equal(ChangeExecutionStatus.Applied, imported.Status);
                Guid id = Assert.Single(imported.Receipt!.Accounts).TargetAccountId;
                Assert.Equal(ChangeExecutionStatus.NoOp, (await target.ApplyMergeAsync(input)).Status);
                await using (var reopened = new FurinaDatabase(
                    new SqliteDatabaseOptions(Path.Combine(directory, "roundtrip.db3"))))
                {
                    var restored = await new SqliteTravelersDiaryStore(reopened).ReadAsync(id);
                    Assert.Equal([202601, 202512], restored.Select(m => m.YearMonth));
                    foreach (var (expected, actual) in new[] { month, december }.Zip(restored))
                    {
                        var before = DiaryCalendarYear.FromMonths(expected.Year, [month, december]);
                        var after = DiaryCalendarYear.FromMonths(expected.Year, restored);
                        Assert.Equal(before.Primogems.Days.ToArray(), after.Primogems.Days.ToArray());
                        Assert.Equal(before.Mora.Days.ToArray(), after.Mora.Days.ToArray());
                        Assert.Equal(2001, after.Mora.TotalEntries);
                        Assert.Equal(120005000m, after.Mora.TotalAmount);
                        Assert.True(expected.FetchedAt.EqualsExact(actual.FetchedAt));
                        Assert.Equal(expected.AsOf, actual.AsOf);
                        Assert.Equal(expected.Today, actual.Today);
                        Assert.Equal(expected.Yesterday, actual.Yesterday);
                        Assert.Equal(expected.StarwardImportedAt, actual.StarwardImportedAt);
                        Assert.Equal(expected.StarwardImportedAt?.Offset, actual.StarwardImportedAt?.Offset);
                        Assert.Equal(expected.Entries.ToArray(), actual.Entries.ToArray());
                        Assert.Equal(expected.Sources.ToArray(), actual.Sources.ToArray());
                        Assert.Equal(DiaryReport.GetMoraSources(expected).ToArray(),
                            DiaryReport.GetMoraSources(actual).ToArray());
                        Assert.Equal(2, DiaryReport.GetMoraSources(actual).Count);
                        Assert.Equal(ArchiveRestoreSemanticDigest.ForDiaryMonth(expected),
                            ArchiveRestoreSemanticDigest.ForDiaryMonth(actual));
                        Assert.Equal(DiaryReport.ToMarkdown(expected, "a", "b", "fixture"),
                            DiaryReport.ToMarkdown(actual, "a", "b", "fixture"));
                    }
                }
                input = await target.ExportAfterReopenAsync(platform);
                Assert.True((await ComparePackagesAsync(root.FullName, original, input)).IsEquivalent);
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
