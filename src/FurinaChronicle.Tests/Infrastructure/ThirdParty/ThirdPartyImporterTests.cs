// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Infrastructure.ThirdParty;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Tests.TestDoubles;
using SQLite;

namespace FurinaChronicle.Tests.Infrastructure.ThirdParty;

public sealed class ThirdPartyImporterTests
{
    private const string Uid = "800000001";
    private const string PullId = "900000000000000001";

    [Theory]
    [InlineData("100000001", 8)]
    [InlineData("500000001", 8)]
    [InlineData("600000001", -5)]
    [InlineData("700000001", 1)]
    [InlineData("800000001", 8)]
    [InlineData("1800000001", 8)]
    [InlineData("900000001", 8)]
    [InlineData("400000001", 8)]
    public void ServerWallTimeKeepsThirdPartyFallback(string uid, int offset)
    {
        var local = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var time = ThirdPartyBuffer.GachaServerTime(uid, local);
        Assert.Equal(local, time.DateTime);
        Assert.Equal(TimeSpan.FromHours(offset), time.Offset);
    }

    [Fact]
    public async Task ScanIncludesCommittedWalAndPreservesAllSourceFiles()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var file = Source(db);
        using var writer = new SQLiteConnection(file.Path);
        Assert.Equal("wal", writer.ExecuteScalar<string>("PRAGMA journal_mode=WAL"));
        writer.ExecuteScalar<int>("PRAGMA wal_autocheckpoint=0");
        Populate(writer);
        string[] paths = [file.Path, file.Path + "-wal", file.Path + "-shm"];
        var before = paths.Select(ReadShared).ToArray();
        Assert.NotEmpty(before[1]);

        var scan = await ThirdPartyDatabase.ScanAsync(file);
        Assert.Empty(scan.Skipped);
        Assert.Single(scan.Groups.Single(g => g.Uid == Uid).Gacha);
        Assert.Single(scan.Groups.Single(g => g.Uid is null).Achievements);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ThirdPartyDatabase.ScanAsync(file with { Source = ThirdPartySource.Starward }));
        for (int i = 0; i < paths.Length; i++)
            Assert.Equal(before[i], ReadShared(paths[i]));

        static byte[] ReadShared(string path)
        {
            using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var output = new MemoryStream();
            input.CopyTo(output);
            return output.ToArray();
        }
    }

    [Fact]
    public async Task PreviewRequiresExplicitSelectionAndMatchingAccountAndScan()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var target = await AddTargetAsync(db, "A");
        var other = await AddTargetAsync(db, "B", "800000002");
        var scan = await ScanAsync(db);
        var importer = new ThirdPartyImporter(db.Database, db.AtomicGacha);
        var mappings = Map(scan, target);
        Assert.Empty(await importer.PreviewAsync(scan, []));
        await Assert.ThrowsAsync<InvalidDataException>(() => importer.PreviewAsync(scan, Map(scan, other)));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            importer.PreviewAsync(scan, [mappings[2], mappings[2] with { Target = other }]));
        var refreshed = await ThirdPartyDatabase.ScanAsync(scan.File);
        await Assert.ThrowsAsync<InvalidDataException>(() => importer.PreviewAsync(refreshed, mappings));
        Assert.Single(await importer.PreviewAsync(scan, [mappings[0]]));
        Assert.Empty(await new SqliteAchievementStore(db.Database).ReadAsync(target.Id));
        Assert.Null(await db.AtomicGacha.GetCurrentAsync(new(target.Id, PullId)));
    }

    [Fact]
    public async Task ReopeningAndRescanningPreservesDataAndSkipsDuplicates()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var target = await AddTargetAsync(db, "A");
        var scan = await ScanAsync(db);
        var importer = new ThirdPartyImporter(db.Database, db.AtomicGacha);
        var plans = await importer.PreviewAsync(scan, Map(scan, target));
        Assert.Equal(3, plans.Count);
        foreach (var plan in plans)
        {
            Assert.Equal(1, plan.Changes);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => plan.ApplyAsync(new CancellationToken(true)));
            Assert.Equal(new ThirdPartyResult(1), await plan.ApplyAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => plan.ApplyAsync());
        }

        await db.Database.DisposeAsync();
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        var history = new SqliteGachaAtomicChangeStore(reopened);
        var saved = Assert.IsType<GachaFactState>(await history.GetCurrentAsync(new(target.Id, PullId))).Record;
        Assert.Equal("芙宁娜", saved.ItemName);
        Assert.Equal(5, saved.RankType);
        Assert.Equal(DataOrigin.StandardImport, saved.Provenance.Origin);
        var challenge = Assert.Single(await history.GetChallengeObservationsAsync(target.Id, cancellationToken: default));
        Assert.True(ChallengeSeasonCoverage.IsComplete(challenge));
        Assert.Equal(DataOrigin.StandardImport, challenge.Provenance.Origin);
        Assert.Null(challenge.Provenance.Timestamps.ObservedAt);
        var achievement = Assert.Single(await new SqliteAchievementStore(reopened).ReadAsync(target.Id));
        Assert.Equal(7, achievement.Current);
        Assert.Equal(DataOrigin.StandardImport, achievement.Origin);

        var repeat = await ThirdPartyDatabase.ScanAsync(scan.File);
        var next = new ThirdPartyImporter(reopened, history);
        foreach (var plan in await next.PreviewAsync(repeat, Map(repeat, target)))
        {
            Assert.Equal(0, plan.Changes);
            Assert.Equal(1, plan.Duplicates);
            Assert.Equal(0, plan.Conflicts);
            Assert.Equal(new ThirdPartyResult(0), await plan.ApplyAsync());
        }
    }

    [Fact]
    public async Task AnonymousAchievementsRespectSeparateCopiesOfSameUidAndManualCorrections()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var first = await AddTargetAsync(db, "A");
        var second = await AddTargetAsync(db, "B");
        var scan = await ScanAsync(db);
        var group = scan.Groups.Single(g => g.Uid is null);
        var importer = new ThirdPartyImporter(db.Database, db.AtomicGacha);
        var achievements = new SqliteAchievementStore(db.Database);
        async Task<ThirdPartyPlan> Prepare(GameAccount target) =>
            Assert.Single(await importer.PreviewAsync(scan, [new(group, target, ThirdPartyDomain.Achievements)]));

        Assert.Equal(new ThirdPartyResult(1), await (await Prepare(first)).ApplyAsync());
        Assert.Empty(await achievements.ReadAsync(second.Id));
        Assert.Equal(new ThirdPartyResult(1), await (await Prepare(second)).ApplyAsync());
        var saved = Assert.Single(await achievements.ReadAsync(first.Id));
        var edit = saved with { Current = 5, Origin = DataOrigin.UserEntered, RecordedAt = DateTimeOffset.UtcNow };
        await achievements.ApplyAsync(AchievementPlan.PrepareEdit(first, "A", [saved], edit));
        var protectedPlan = await Prepare(first);
        Assert.Equal(1, protectedPlan.Conflicts);
        Assert.Equal(0, protectedPlan.Changes);
        Assert.Equal(new ThirdPartyResult(0), await protectedPlan.ApplyAsync());
        var kept = Assert.Single(await achievements.ReadAsync(first.Id));
        Assert.Equal(5, kept.Current);
        Assert.Equal(DataOrigin.UserEntered, kept.Origin);
        Assert.Equal(7, Assert.Single(await achievements.ReadAsync(second.Id)).Current);
        Assert.Equal(1, (await Prepare(second)).Duplicates);
    }

    [Fact]
    public async Task LocalDeletionIsNotReintroducedByFreshOrAlreadyPreparedImport()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var target = await AddTargetAsync(db, "A");
        var scan = await ScanAsync(db);
        var importer = new ThirdPartyImporter(db.Database, db.AtomicGacha);
        var gacha = Map(scan, target)[0];
        async Task<ThirdPartyPlan> Prepare() => Assert.Single(await importer.PreviewAsync(scan, [gacha]));
        var stale = await Prepare();
        Assert.Equal(new ThirdPartyResult(1), await (await Prepare()).ApplyAsync());
        var reference = new GachaFactReference(target.Id, PullId);
        var state = Assert.IsType<GachaFactState>(await db.AtomicGacha.GetCurrentAsync(reference));
        var now = DateTimeOffset.UtcNow;
        var deleted = await db.AtomicGacha.IrreversiblyDeleteAsync(new(OperationId.New(), reference, state.Version, now, now));
        Assert.Equal(ChangeExecutionStatus.Applied, deleted.Status);
        Assert.Equal(0, (await stale.ApplyAsync()).Written);
        var fresh = await Prepare();
        Assert.Equal(0, fresh.Changes);
        Assert.Contains("删除", fresh.Note);
        Assert.Equal(0, (await fresh.ApplyAsync()).Written);
        Assert.Null(await db.AtomicGacha.GetCurrentAsync(reference));
    }

    [Fact]
    public async Task ReassignedAccountRejectsAllPendingWrites()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var target = await AddTargetAsync(db, "A");
        var scan = await ScanAsync(db);
        var importer = new ThirdPartyImporter(db.Database, db.AtomicGacha);
        var plans = await importer.PreviewAsync(scan, Map(scan, target));
        await db.Accounts.UpdateAsync(SqliteRepositoryTestContext.CreateAccount(
            target.PlayerArchiveId, "800000002", id: target.Id));
        foreach (var plan in plans)
        {
            var result = await plan.ApplyAsync();
            Assert.Equal(0, result.Written);
            Assert.NotNull(result.Error);
        }
        Assert.Null(await db.AtomicGacha.GetCurrentAsync(new(target.Id, PullId)));
        Assert.Empty(await db.AtomicGacha.GetChallengeObservationsAsync(target.Id, cancellationToken: default));
        Assert.Empty(await new SqliteAchievementStore(db.Database).ReadAsync(target.Id));
    }

    [Fact]
    public async Task ReusingScanAcrossArchivesAssignsIndependentChallengeIds()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var first = await AddTargetAsync(db, "A");
        var second = await AddTargetAsync(db, "B");
        var scan = await ScanAsync(db);
        var importer = new ThirdPartyImporter(db.Database, db.AtomicGacha);
        foreach (var target in new[] { first, second })
        {
            var plans = await importer.PreviewAsync(scan, Map(scan, target));
            foreach (var plan in plans)
                Assert.Equal(new ThirdPartyResult(1), await plan.ApplyAsync());
        }
        var a = Assert.Single(await db.AtomicGacha.GetChallengeObservationsAsync(first.Id, cancellationToken: default));
        var b = Assert.Single(await db.AtomicGacha.GetChallengeObservationsAsync(second.Id, cancellationToken: default));
        Assert.NotEqual(a.ObservationId, b.ObservationId);
    }

    [Fact]
    public async Task OfficialRefreshAfterPreviewBlocksImportForSameSeason()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var target = await AddTargetAsync(db, "A");
        var scan = await ScanAsync(db);
        var importer = new ThirdPartyImporter(db.Database, db.AtomicGacha);
        var challenge = Map(scan, target)[1];
        var pending = Assert.Single(await importer.PreviewAsync(scan, [challenge]));
        var now = DateTimeOffset.UtcNow;
        var official = CompleteChallengeFixture.Observation(ChallengeMode.SpiralAbyss, target.Id, "901",
            new RecordProvenance(DataOrigin.OfficialApi, new RecordTimestamps(ObservedAt: now, FetchedAt: now)));
        Assert.True(ChallengeSeasonCoverage.IsComplete(official));
        var refresh = await db.AtomicGacha.CommitChallengeObservationsAsync(
            new(OperationId.New(), DataChangeOperationKind.Refresh, DataOrigin.OfficialApi, "官方刷新",
                now, now, [official], expectedTarget: target));
        Assert.Equal(ChangeExecutionStatus.Applied, refresh.Status);

        var result = await pending.ApplyAsync();
        Assert.Equal(0, result.Written);
        Assert.NotNull(result.Error);
        var saved = Assert.Single(await db.AtomicGacha.GetChallengeObservationsAsync(target.Id, cancellationToken: default));
        Assert.Equal(official.ObservationId, saved.ObservationId);
    }

    [Theory]
    [InlineData("11501")]
    [InlineData("99999999")]
    public async Task MissingRankCannotConcealConflictingStarsInAnyOrder(string itemId)
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var target = await AddTargetAsync(db, "A");
        int?[][] orders = [[null, 3, 5], [3, null, 5], [5, 3, null]];
        foreach (var order in orders)
        {
            var plan = await PreviewPullsAsync(db, target, itemId, order);
            Assert.Equal(3, plan.Conflicts);
            Assert.Equal(0, plan.Duplicates);
            Assert.Equal(0, plan.Changes);
            Assert.Equal(new ThirdPartyResult(0), await plan.ApplyAsync());
        }
        Assert.Null(await db.AtomicGacha.GetCurrentAsync(new(target.Id, PullId)));
    }

    [Fact]
    public async Task CatalogRankIsAppliedBeforeComparingIncomingDuplicates()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var target = await AddTargetAsync(db, "A");
        var conflict = await PreviewPullsAsync(db, target, "11501", null, 3);
        Assert.Equal(2, conflict.Conflicts);
        Assert.Equal(0, conflict.Changes);
        var match = await PreviewPullsAsync(db, target, "11501", null, 5);
        Assert.Equal(1, match.Duplicates);
        Assert.Equal(1, match.Changes);
    }

    [Fact]
    public async Task DuplicatePullsKeepExplicitStarsWhenCatalogHasNoEntry()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var target = await AddTargetAsync(db, "A");
        var plan = await PreviewPullsAsync(db, target, "99999999", null, 4, null);
        Assert.Equal(2, plan.Duplicates);
        Assert.Equal(0, plan.Conflicts);
        Assert.Equal(new ThirdPartyResult(1), await plan.ApplyAsync());
        var saved = Assert.IsType<GachaFactState>(await db.AtomicGacha.GetCurrentAsync(new(target.Id, PullId)));
        Assert.Equal(4, saved.Record.RankType);
    }

    [Theory]
    [InlineData(null, 3, 1)]
    [InlineData(3, null, 1)]
    [InlineData(null, 5, 0)]
    public async Task ComparesCatalogRankOnBothSidesWithoutModifyingLocalPull(
        int? localRank, int? incomingRank, int conflicts)
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var target = await AddTargetAsync(db, "A");
        var local = Pull("11501", localRank) with { GameAccountId = target.Id };
        var reference = new GachaFactReference(target.Id, PullId);
        var now = DateTimeOffset.UtcNow;
        var seeded = await db.AtomicGacha.CommitAsync(new(OperationId.New(), DataChangeOperationKind.Import,
            DataOrigin.StandardImport, "历史抽卡", now, now, [new(reference, local)]));
        Assert.Equal(ChangeExecutionStatus.Applied, seeded.Status);

        var plan = await PreviewPullsAsync(db, target, "11501", incomingRank);
        Assert.Equal(conflicts, plan.Conflicts);
        Assert.Equal(1 - conflicts, plan.Duplicates);
        Assert.Equal(new ThirdPartyResult(0), await plan.ApplyAsync());
        var saved = Assert.IsType<GachaFactState>(await db.AtomicGacha.GetCurrentAsync(reference));
        Assert.Equal(localRank, saved.Record.RankType);
    }

    [Theory]
    [InlineData(ThirdPartySource.Hutao)]
    [InlineData(ThirdPartySource.Starward)]
    public async Task OdeOnlySourcePreservesSchedulesAndDoesNotCollideWithPrayerOnReopen(ThirdPartySource source)
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var target = await AddTargetAsync(db, "A");
        await db.Gacha.SaveBatchAsync([Pull("11301", 3) with { GameAccountId = target.Id }]);
        var file = Source(db) with { Source = source };
        using (var sql = new SQLiteConnection(file.Path))
        {
            if (source == ThirdPartySource.Hutao)
            {
                sql.Execute("CREATE TABLE gacha_archives (InnerId TEXT PRIMARY KEY, Uid TEXT)");
                sql.Execute("INSERT INTO gacha_archives VALUES ('a', ?)", Uid);
                sql.Execute("CREATE TABLE beyond_gacha_items (ArchiveId, GachaType, QueryType, Id, ItemId, Time, ScheduleId, IsUp)");
                sql.Execute("""
                    INSERT INTO beyond_gacha_items VALUES
                    ('a',1000,1000,?,250013,'2026-01-03 14:15:00+01:00',13,0),
                    ('a',20021,2000,42,250001,'2026-01-03 14:15:01+01:00',53,1),
                    ('a',20021,2000,43,999999,'2026-01-03 14:15:01+01:00',53,1),
                    ('a',20021,2000,44,250001,'2026-01-03 14:15:01+01:00',0,0),
                    ('a',20021,20021,45,250001,'2026-01-03 14:15:01+01:00',53,0)
                    """, PullId);
            }
            else
            {
                sql.Execute("""
                    CREATE TABLE GenshinBeyondGachaItem
                    (Uid, Id, Region, OpGachaType, ScheduleId, ItemType, ItemId, ItemName, RankType, IsUp, Time)
                    """);
                sql.Execute("""
                    INSERT INTO GenshinBeyondGachaItem VALUES
                    (800000001,?,'os_asia',1000,13,'装扮',250013,'来源名称',2,0,'2026-01-03 21:15:00'),
                    (800000001,42,'os_asia',20021,53,'装扮',250001,'活动物品',5,1,'2026-01-03 21:15:01'),
                    (800000001,43,'os_asia',1000,13,'装扮',250001,'等级错误',5,0,'2026-01-03 21:15:01'),
                    (800000001,44,'os_asia',301,53,'装扮',250001,'池错误',5,1,'2026-01-03 21:15:01'),
                    (800000001,45,'os_asia',20021,53,'装扮',250001,'标记错误',5,2,'2026-01-03 21:15:01')
                    """, PullId);
            }
        }
        byte[] before = File.ReadAllBytes(file.Path);
        var scan = await ThirdPartyDatabase.ScanAsync(file);
        Assert.Equal(before, File.ReadAllBytes(file.Path));
        Assert.Equal(3, scan.Skipped.Values.Sum());
        var importer = new ThirdPartyImporter(db.Database, db.AtomicGacha);
        var mapping = new ThirdPartyMapping(Assert.Single(scan.Groups), target, ThirdPartyDomain.Gacha);
        var plan = Assert.Single(await importer.PreviewAsync(scan, [mapping]));
        Assert.Equal(2, plan.Changes);
        Assert.Equal(2, (await plan.ApplyAsync()).Written);
        var again = Assert.Single(await importer.PreviewAsync(scan, [mapping]));
        Assert.Equal(2, again.Duplicates);
        Assert.Equal(0, again.Changes);

        var group = mapping.Group;
        int index = group.Pulls.FindIndex(r => r.ExternalRecordId == "ugc:42");
        var original = group.Pulls[index];
        foreach (var conflicting in new[] { original with { ScheduleId = "54" }, original with { IsUp = 0 } })
        {
            group.Pulls[index] = conflicting;
            var conflict = Assert.Single(await importer.PreviewAsync(scan, [mapping]));
            Assert.Equal(1, conflict.Conflicts);
            Assert.Equal(0, conflict.Changes);
            Assert.DoesNotContain("ugc:", conflict.Note);
        }

        await db.Database.DisposeAsync();
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        var all = await new SqliteGachaRecordRepository(reopened).GetRecentAsync(target.Id, 10);
        Assert.Equal(3, all.Count);
        Assert.Contains(all, r => r.ExternalRecordId == PullId && r.System == GachaSystem.Prayer);
        var permanent = Assert.Single(all, r => r.ExternalRecordId == "ugc:" + PullId);
        Assert.Equal(2, permanent.RankType);
        Assert.Equal(source == ThirdPartySource.Hutao ? null : (int?)0, permanent.IsUp);
        Assert.Equal(source == ThirdPartySource.Hutao ? "明丽珍材·精良" : "来源名称", permanent.ItemName);
        Assert.Equal(DateTimeOffset.Parse("2026-01-03T13:15:00Z"), permanent.Time);
        Assert.Equal(TimeSpan.FromHours(source == ThirdPartySource.Hutao ? 1 : 8), permanent.Time.Offset);
        Assert.Contains(original with { GameAccountId = target.Id }, all);
        Assert.Equal("20021", original.GachaType);
        Assert.Equal("2000", original.UigfGachaType);
        Assert.Equal("53", original.ScheduleId);
        Assert.Equal(1, original.IsUp);
    }

    [Theory]
    [InlineData("100000001", 8)]
    [InlineData("600000001", -5)]
    [InlineData("700000001", 1)]
    public async Task LegacyHutaoOdeOffsetIsPreviewedAndOptionalWithoutChangingTheScanOrExistingFacts(
        string uid, int offset)
    {
        await using var db = SqliteRepositoryTestContext.Create();
        using var source = new SQLiteConnection(":memory:");
        source.Execute("CREATE TABLE gacha_archives (InnerId TEXT PRIMARY KEY, Uid TEXT)");
        source.Execute("INSERT INTO gacha_archives VALUES ('a', ?)", uid);
        source.Execute("CREATE TABLE gacha_items (ArchiveId, GachaType, QueryType, Id, ItemId, Time)");
        source.Execute("INSERT INTO gacha_items VALUES ('a',301,301,1,10000089,'2026-07-28 23:59:59+00:00')");
        source.Execute("CREATE TABLE beyond_gacha_items (ArchiveId, GachaType, QueryType, Id, ItemId, Time, ScheduleId, IsUp)");
        source.Execute("""
            INSERT INTO beyond_gacha_items VALUES
            ('a',1000,1000,1,250013,'2026-07-28 23:59:59.1234567+00:00',13,0),
            ('a',1000,1000,2,250013,'2026-07-29 00:00:00+00:00',13,0),
            ('a',1000,1000,3,250013,'2026-07-28 23:59:59+02:00',13,0)
            """);
        var buffer = new ThirdPartyBuffer(source, ThirdPartySource.Hutao, DateTimeOffset.UtcNow);
        Assert.True(await HutaoReader.ReadAsync(source, buffer, default));
        var group = Assert.Single(buffer.Groups);
        var scan = new ThirdPartyScan(Source(db), buffer.Groups, buffer.Skipped);
        Assert.Equal(1, group.LegacyHutaoOdeCount);
        Assert.Equal(4, group.Gacha.Count);
        var originals = group.Gacha.ToDictionary(r => r.ExternalRecordId);
        var importer = new ThirdPartyImporter(db.Database, db.AtomicGacha);
        foreach (bool preserve in new[] { false, true })
        {
            var target = await AddTargetAsync(db, preserve ? "UTC" : "Server", uid);
            var mapping = new ThirdPartyMapping(group, target, ThirdPartyDomain.Gacha)
                { PreserveHutaoOdeUtc = preserve };
            var plan = Assert.Single(await importer.PreviewAsync(scan, [mapping]));
            Assert.Contains("1 条旧版胡桃颂愿", plan.Note);
            Assert.Contains(preserve ? "保留原始 UTC" : "服区的当地时间", plan.Note);
            Assert.Equal(4, (await plan.ApplyAsync()).Written);
            var alternate = Assert.Single(await importer.PreviewAsync(scan,
                [mapping with { PreserveHutaoOdeUtc = !preserve }]));
            Assert.Equal(1, alternate.Conflicts);
            Assert.Equal(3, alternate.Duplicates);
            Assert.Equal(0, (await alternate.ApplyAsync()).Written);
            var records = await db.Gacha.GetRecentAsync(target.Id, 10);
            Assert.Equal(4, records.Count);
            foreach (var record in records)
            {
                var original = originals[record.ExternalRecordId];
                var expected = !preserve && record.ExternalRecordId == "ugc:1"
                    ? new DateTimeOffset(original.Time.DateTime, TimeSpan.FromHours(offset)) : original.Time;
                Assert.True(expected.EqualsExact(record.Time));
            }
            Assert.True(group.Gacha.Single(r => r.ExternalRecordId == "ugc:1").Time.EqualsExact(
                DateTimeOffset.Parse("2026-07-28T23:59:59.1234567Z")));
        }
    }

    private static GachaRecord Pull(string itemId, int? rank) =>
        new(Guid.Empty, PullId, null, rank, DateTimeOffset.FromUnixTimeSeconds(1740000000))
        {
            ItemId = itemId, GachaType = "302", UigfGachaType = "302"
        };

    private static async Task<ThirdPartyPlan> PreviewPullsAsync(
        SqliteRepositoryTestContext db, GameAccount target, string itemId, params int?[] ranks)
    {
        using var source = new SQLiteConnection(":memory:");
        var buffer = new ThirdPartyBuffer(source, ThirdPartySource.Hutao, DateTimeOffset.UtcNow);
        foreach (var rank in ranks) buffer.Gacha(Uid, Pull(itemId, rank));
        var scan = new ThirdPartyScan(Source(db), buffer.Groups, buffer.Skipped);
        var importer = new ThirdPartyImporter(db.Database, db.AtomicGacha);
        return Assert.Single(await importer.PreviewAsync(scan,
            [new(Assert.Single(scan.Groups), target, ThirdPartyDomain.Gacha)]));
    }

    private static ThirdPartyMapping[] Map(ThirdPartyScan scan, GameAccount target)
    {
        var identified = scan.Groups.Single(g => g.Uid == Uid);
        var unassigned = scan.Groups.Single(g => g.Uid is null);
        return
        [
            new(identified, target, ThirdPartyDomain.Gacha),
            new(identified, target, ThirdPartyDomain.Challenges),
            new(unassigned, target, ThirdPartyDomain.Achievements)
        ];
    }

    private static async Task<GameAccount> AddTargetAsync(SqliteRepositoryTestContext db, string name, string uid = Uid)
    {
        var archive = SqliteRepositoryTestContext.CreateArchive(name);
        await db.Archives.AddAsync(archive);
        var target = SqliteRepositoryTestContext.CreateAccount(archive.Id, uid, GameServerRegionResolver.Resolve(uid));
        await db.Accounts.AddAsync(target);
        return target;
    }

    private static ThirdPartyFile Source(SqliteRepositoryTestContext db) =>
        new(ThirdPartySource.Hutao, Path.Combine(Path.GetDirectoryName(db.DatabasePath)!, "Userdata.db"));

    private static Task<ThirdPartyScan> ScanAsync(SqliteRepositoryTestContext db)
    {
        var file = Source(db);
        using (var source = new SQLiteConnection(file.Path)) Populate(source);
        return ThirdPartyDatabase.ScanAsync(file);
    }

    private static void Populate(SQLiteConnection source)
    {
        source.Execute("CREATE TABLE gacha_archives (InnerId TEXT PRIMARY KEY, Uid TEXT)");
        source.Execute("CREATE TABLE gacha_items (ArchiveId, GachaType, QueryType, Id, ItemId, Time)");
        source.Execute("INSERT INTO gacha_archives VALUES ('a', ?)", Uid);
        source.Execute("INSERT INTO gacha_items VALUES ('a',400,301,?,10000089,'2025-01-01 03:04:05+08:00')", PullId);
        source.Execute("CREATE TABLE achievement_archives (InnerId TEXT PRIMARY KEY, Name TEXT)");
        source.Execute("CREATE TABLE achievements (ArchiveId, Id, Current, Status, Time)");
        string key = Guid.NewGuid().ToString();
        source.Execute("INSERT INTO achievement_archives VALUES (?, ?)", key, Uid);
        source.Execute("INSERT INTO achievements VALUES (?,80008,7,1,'1970-01-01 08:00:00+08:00')", key);
        source.Execute("CREATE TABLE spiral_abysses (Uid, ScheduleId, SpiralAbyss)");
        using var abyss = JsonDocument.Parse(CompleteChallengeFixture.AbyssResponse);
        source.Execute("INSERT INTO spiral_abysses VALUES (?,901,?)", Uid, abyss.RootElement.GetProperty("data").GetRawText());
    }
}
