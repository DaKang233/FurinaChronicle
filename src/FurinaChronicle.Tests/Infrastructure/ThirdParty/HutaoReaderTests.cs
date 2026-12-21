// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.ThirdParty;
using FurinaChronicle.Tests.TestDoubles;
using SQLite;

namespace FurinaChronicle.Tests.Infrastructure.ThirdParty;

public sealed class HutaoReaderTests
{
    private const string Uid = "100000001";
    private static readonly DateTimeOffset Imported = DateTimeOffset.Parse("2026-12-01T10:00:00Z");

    [Fact]
    public async Task JoinsGachaArchivesAndPreservesSourceOffsetsWithoutGuessingByUid()
    {
        using var db = new SQLiteConnection(":memory:");
        db.Execute("CREATE TABLE gacha_archives (InnerId TEXT PRIMARY KEY, Uid TEXT)");
        db.Execute("CREATE TABLE gacha_items (ArchiveId, GachaType, QueryType, Id, ItemId, Time)");
        db.Execute("CREATE TABLE beyond_gacha_items (ArchiveId, GachaType, Id, ItemId)");
        db.Execute("INSERT INTO gacha_archives VALUES ('a', ?), ('b', '600000001')", Uid);
        db.Execute("""
            INSERT INTO gacha_items VALUES
            ('a',400,301,900000000000000001,10000089,'2025-01-01 03:04:05+08:00'),
            ('b',301,301,900000000000000001,11301,'2024-12-31 14:04:05-05:00'),
            ('b',301,301,3,11301,'2025-02-01 00:00:00'),
            ('a',400,400,4,11301,'2025-02-01 00:00:00+08:00'),
            ('orphan',200,200,5,11301,'2025-02-01 00:00:00+08:00')
            """);
        db.Execute("INSERT INTO beyond_gacha_items VALUES ('a', 1000, 6, 123)");
        db.Execute("PRAGMA query_only=ON");
        var output = new ThirdPartyBuffer(db, ThirdPartySource.Hutao, Imported);
        Assert.True(await HutaoReader.ReadAsync(db, output, default));
        Assert.Equal(4, output.Skipped.Values.Sum());
        Assert.Equal(2, output.Groups.Count);
        var first = Assert.Single(output.Groups.Single(g => g.Uid == Uid).Gacha);
        var second = Assert.Single(output.Groups.Single(g => g.Uid != Uid).Gacha);
        Assert.Equal("900000000000000001", first.ExternalRecordId);
        Assert.Equal("10000089", first.ItemId);
        Assert.Equal("400", first.GachaType);
        Assert.Equal("301", first.UigfGachaType);
        Assert.Equal(first.Time, second.Time);
        Assert.Equal(TimeSpan.FromHours(8), first.Time.Offset);
        Assert.Equal(TimeSpan.FromHours(-5), second.Time.Offset);
        Assert.Equal(DataOrigin.StandardImport, first.Provenance.Origin);
        Assert.Equal(5, db.ExecuteScalar<int>("SELECT COUNT(*) FROM gacha_items"));
    }

    [Fact]
    public async Task NumericOrDuplicateArchiveNamesAreNeverEvidenceOfAchievementOwnership()
    {
        using var db = new SQLiteConnection(":memory:");
        db.Execute("CREATE TABLE achievement_archives (InnerId TEXT PRIMARY KEY, Name TEXT)");
        db.Execute("CREATE TABLE achievements (ArchiveId, Id, Current, Status, Time)");
        db.Execute("INSERT INTO achievements VALUES ('orphan', 80005, 1, 3, '2025-01-01 03:04:05+08:00')");
        foreach (var key in new[] { Guid.NewGuid().ToString(), Guid.NewGuid().ToString() })
        {
            db.Execute("INSERT INTO achievement_archives VALUES (?, ?)", key, Uid);
            db.Execute("""
                INSERT INTO achievements VALUES
                (?, 80001, 0, 0, '0001-01-01 00:00:00+00:00'),
                (?, 80002, 0, 1, '1970-01-01 08:00:00+08:00'),
                (?, 80003, 1, 2, '9999-12-31 23:59:59+08:00'),
                (?, 80004, 1, 3, '2025-01-01 03:04:05+08:00'),
                (?, 80006, 1, 9, '2025-01-01 03:04:05+08:00')
                """, key, key, key, key, key);
        }
        var output = new ThirdPartyBuffer(db, ThirdPartySource.Hutao, Imported);
        Assert.True(await HutaoReader.ReadAsync(db, output, default));
        Assert.Equal(2, output.Groups.Select(g => g.Key).Distinct().Count());
        Assert.Equal(2, output.Groups.Select(g => g.Label).Distinct().Count());
        Assert.Equal(3, output.Skipped.Values.Sum());
        Assert.All(output.Groups, group =>
        {
            Assert.Null(group.Uid);
            Assert.Equal(3, group.Achievements.Count);
            var records = group.Achievements.ToDictionary(a => a.Id);
            Assert.Equal(AchievementStatus.Unfinished, records[80002].Status);
            Assert.Null(records[80002].CompletedAt);
            Assert.Null(records[80003].CompletedAt);
            Assert.Equal(AchievementStatus.RewardTaken, records[80004].Status);
            Assert.Equal(DateTimeOffset.Parse("2024-12-31T19:04:05Z"), records[80004].CompletedAt);
            Assert.All(records.Values, item =>
            {
                Assert.Equal(DataOrigin.StandardImport, item.Origin);
                Assert.Equal(Imported, item.RecordedAt);
            });
        });
    }

    [Fact]
    public async Task ChallengeRowsMustMatchScheduleAndPassFullPeriodCoverage()
    {
        using var db = new SQLiteConnection(":memory:");
        db.Execute("CREATE TABLE spiral_abysses (Uid, ScheduleId, SpiralAbyss)");
        db.Execute("CREATE TABLE role_combats (Uid, ScheduleId, RoleCombatData)");
        db.Execute("CREATE TABLE hard_challenges (Uid, ScheduleId, HardChallengeData)");
        using var abyss = JsonDocument.Parse(CompleteChallengeFixture.AbyssResponse);
        using var theater = JsonDocument.Parse(CompleteChallengeFixture.TheaterResponse);
        using var stygian = JsonDocument.Parse(CompleteChallengeFixture.StygianResponse);
        var floor = abyss.RootElement.GetProperty("data").GetRawText();
        var act = theater.RootElement.GetProperty("data").GetProperty("data")[0].GetRawText();
        var challenge = stygian.RootElement.GetProperty("data").GetProperty("data")[0].GetRawText();
        db.Execute("INSERT INTO spiral_abysses VALUES (?,901,?), (?,902,?)", Uid, floor, Uid, floor);
        db.Execute("INSERT INTO role_combats VALUES (?,37,?), (?,38,'{')", Uid, act, Uid);
        db.Execute("INSERT INTO hard_challenges VALUES (?,5269007,?), (?,5269007,?)",
            Uid, challenge, Uid, challenge.Replace("\"second\":180", "\"second\":181"));
        var output = new ThirdPartyBuffer(db, ThirdPartySource.Hutao, Imported);
        Assert.True(await HutaoReader.ReadAsync(db, output, default));
        Assert.Equal(3, output.Skipped.Values.Sum());
        var records = Assert.Single(output.Groups).Challenges.ToDictionary(c => c.Mode);
        Assert.Equal(3, records.Count);
        Assert.All(records.Values, item =>
        {
            Assert.True(ChallengeSeasonCoverage.IsComplete(item));
            Assert.Equal(DataOrigin.StandardImport, item.Provenance.Origin);
            Assert.Null(item.Provenance.Timestamps.ObservedAt);
            Assert.Null(item.Provenance.Timestamps.FetchedAt);
            Assert.Equal(Imported, item.Provenance.Timestamps.ImportedAt);
        });
    }

    [Fact]
    public async Task RejectsForeignSchemasAndHonorsCancellation()
    {
        using var db = new SQLiteConnection(":memory:");
        db.Execute("CREATE TABLE gacha_items (ArchiveId, Id, Name)");
        var output = new ThirdPartyBuffer(db, ThirdPartySource.Hutao, Imported);
        Assert.False(await HutaoReader.ReadAsync(db, output, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            HutaoReader.ReadAsync(db, output, new CancellationToken(true)));
        Assert.Empty(output.Groups);
    }

    [Theory]
    [InlineData("10000089", "芙宁娜", "角色", 5)]
    [InlineData("11301", "冷刃", "武器", 3)]
    [InlineData("11501", "风鹰剑", "武器", 5)]
    [InlineData("10000150", "奥黛塔", "角色", 5)]
    public void OfflineMetadataResolvesByIdAndPreservesExplicitSourceValues(
        string itemId, string name, string type, int rank)
    {
        var input = new GachaRecord(Guid.Empty, "12", null, null, Imported) { ItemId = itemId };
        var item = ThirdPartyItemCatalog.Enrich(input);
        Assert.Equal(name, item.ItemName);
        Assert.Equal(type, item.ItemType);
        Assert.Equal(rank, item.RankType);
        var existing = input with { ItemName = "Original", ItemType = "Other", RankType = 4 };
        Assert.Equal(existing, ThirdPartyItemCatalog.Enrich(existing));
        var unknown = input with { ItemId = "99999999", ItemName = name };
        Assert.Same(unknown, ThirdPartyItemCatalog.Enrich(unknown));
    }
}
