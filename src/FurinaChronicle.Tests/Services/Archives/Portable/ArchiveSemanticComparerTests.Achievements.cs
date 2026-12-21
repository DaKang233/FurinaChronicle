// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Infrastructure.Archives.Portable;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Services.Archives.Portable;

public sealed partial class ArchiveSemanticComparerTests
{
    [Fact]
    public async Task ExportOfCorrectedAchievementRestoresOnlyCurrentValueAndManualOrigin()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var archive = SqliteRepositoryTestContext.CreateArchive();
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id);
        await db.Archives.AddAsync(archive);
        await db.Accounts.AddAsync(account);
        var store = new SqliteAchievementStore(db.Database);
        var original = new AchievementRecord(84575, 17, AchievementStatus.RewardTaken,
            DateTimeOffset.Parse("2025-03-20T23:59:59-03:30"),
            DateTimeOffset.Parse("2026-07-26T14:12:34.1234567+05:45"), DataOrigin.UserEntered);
        var current = original with
        {
            Current = 11,
            Status = AchievementStatus.Unfinished,
            CompletedAt = null,
            RecordedAt = original.RecordedAt.AddMinutes(2),
        };
        await store.ApplyAsync(AchievementPlan.PrepareEdit(account, "fixture", [], original));
        await store.ApplyAsync(AchievementPlan.PrepareEdit(account, "fixture", [original], current));
        const string count = "SELECT COUNT(*) FROM AchievementCorrections";
        using (var raw = db.OpenRawConnection())
            Assert.Equal(2, raw.ExecuteScalar<int>(count));

        var root = Directory.CreateTempSubdirectory("FurinaAchievementRoundTrip-");
        try
        {
            var snapshots = new SqliteArchiveExportSnapshotFactory(db.Database, TimeProvider.System,
                new ArchiveSnapshotStorageOptions(root.FullName));
            using var output = new MemoryStream();
            var exporter = new ArchiveLogicalExporter(snapshots, new ArchivePackageWriter(), new ArchivePackageReader());
            var result = await exporter.ExportAsync(output, ArchiveExportScope.Selected([archive.Id]),
                new ArchiveGeneratorInfo("FurinaChronicle", "0.10.0", "10.0", "fixture", "windows"));
            var dataset = Assert.Single(result.Summary.Manifest.Datasets, d => d.Kind == "achievements");
            Assert.Equal(1, dataset.RecordCounts["records"]);
            string directory = Path.Combine(root.FullName, "target");
            var target = new RoundTripDatabase(directory);
            var imported = await target.ApplyMergeAsync(output.ToArray());
            Assert.Equal(ChangeExecutionStatus.Applied, imported.Status);
            Guid id = Assert.Single(imported.Receipt!.Accounts).TargetAccountId;
            await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(Path.Combine(directory, "roundtrip.db3")));
            var restored = Assert.Single(await new SqliteAchievementStore(reopened).ReadAsync(id));
            Assert.Equal(current, restored);
            Assert.True(current.RecordedAt.EqualsExact(restored.RecordedAt));
            Assert.Equal(0, await reopened.Connection.ExecuteScalarAsync<int>(count));
            using var source = db.OpenRawConnection();
            Assert.Equal(2, source.ExecuteScalar<int>(count));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task MultiPageAchievementsAndIndependentCopiesSurviveTwoReopenedDatabaseRoundTrips()
    {
        await using var source = Create(remapped: false);
        var recorded = DateTimeOffset.Parse("2026-07-26T14:12:34.1234567+05:45");
        var completed = DateTimeOffset.Parse("2025-03-20T23:59:59-03:30");
        var first = new AchievementRecord(84575, uint.MaxValue, AchievementStatus.RewardTaken,
            completed, recorded, DataOrigin.LocalCollector, "5.9.3", "7.3.0");
        var second = new AchievementRecord(first.Id, 0, AchievementStatus.Unfinished, null,
            recorded, DataOrigin.StandardImport);
        source.Achievements[Id(0x0201)] =
        [
            first,
            second with { Id = 84576, Origin = DataOrigin.UserEntered, Status = AchievementStatus.Finished },
            .. Enumerable.Range(1, 500).Select(index => second with
            {
                Id = 9000000 + index,
                Current = index - 1,
                Status = (AchievementStatus)(index % 4),
            }),
        ];
        source.Achievements[Id(0x0202)] = [second];
        await VerifyTwoDatabaseRoundTripsAsync(source);
        Assert.NotEqual(ArchiveRestoreSemanticDigest.ForAchievement(first),
            ArchiveRestoreSemanticDigest.ForAchievement(first with { CompletedAt = completed.ToUniversalTime() }));
        Assert.NotEqual(ArchiveRestoreSemanticDigest.ForAchievement(first),
            ArchiveRestoreSemanticDigest.ForAchievement(first with { RecordedAt = recorded.ToUniversalTime() }));
    }
}
