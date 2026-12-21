// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.ThirdParty;
using SQLite;

namespace FurinaChronicle.Tests.Infrastructure.ThirdParty;

public sealed class FufuReaderTests
{
    private static readonly DateTimeOffset Imported = DateTimeOffset.Parse("2026-12-01T10:00:00Z");
    private const string Uid = "100000001";

    [Fact]
    public async Task GachaUsesServerWallTimeAndRejectsMissingIdentityWithoutChangingSource()
    {
        using var db = new SQLiteConnection(":memory:");
        db.Execute("CREATE TABLE GachaLogs (Uid, Id, GachaType, ItemId, Count, Time, Name, Lang, ItemType, RankType)");
        foreach (var uid in new[] { Uid, "600000001", "700000001", "1800000001", "bad" })
            db.Execute("INSERT INTO GachaLogs VALUES (?, '1234', '400', '11501', NULL, '2026-11-30 02:31:00', NULL, NULL, NULL, '5')", uid);
        db.Execute("INSERT INTO GachaLogs VALUES (?, '1235', '400', NULL, '1', '2026-11-30 02:31:00', '示例', NULL, NULL, '5')", Uid);
        db.Execute("PRAGMA query_only=ON");
        var output = new ThirdPartyBuffer(db, ThirdPartySource.Fufu, Imported);

        Assert.True(await FufuReader.ReadAsync(db, output, default));
        Assert.Equal(4, output.Groups.Count);
        Assert.Equal(2, output.Skipped.Values.Sum());
        foreach (var group in output.Groups)
        {
            var record = Assert.Single(group.Gacha);
            Assert.Equal("1234", record.ExternalRecordId);
            Assert.Equal("11501", record.ItemId);
            Assert.Equal("400", record.GachaType);
            Assert.Equal("301", record.UigfGachaType);
            Assert.Equal(5, record.RankType);
            Assert.Equal(1, record.Count);
            var offset = TimeSpan.FromHours(group.Uid switch { "600000001" => -5, "700000001" => 1, _ => 8 });
            Assert.Equal(offset, record.Time.Offset);
            Assert.Equal(new DateTimeOffset(2026, 11, 30, 2, 31, 0, offset), record.Time);
            Assert.Equal(DataOrigin.StandardImport, record.Provenance.Origin);
        }
        Assert.Equal(6, db.ExecuteScalar<int>("SELECT COUNT(*) FROM GachaLogs"));
    }

    [Fact]
    public async Task AchievementRowIdsAreNeverAccountIdsAndCompletionDoesNotProveRewardCollection()
    {
        using var db = new SQLiteConnection(":memory:");
        db.Execute("CREATE TABLE Achievements (Uid INTEGER PRIMARY KEY, Id, IsCompleted, CurrentProgress, MaxProgress, CompletionTimestamp)");
        db.Execute("""
            INSERT INTO Achievements VALUES
                (100000001, 80001, 0, 0, 0, 0), (100000002, 80002, 1, 0, 0, 1700000000),
                (100000003, 80003, 0, 2, 10, 0), (100000004, 80004, 1, 1, 1, 253402271999),
                (100000005, 80005, 0, -1, 1, 0), (100000006, 80006, 0, 2, 2, 0)
            """);
        var output = new ThirdPartyBuffer(db, ThirdPartySource.Fufu, Imported);

        Assert.True(await FufuReader.ReadAsync(db, output, default));
        var group = Assert.Single(output.Groups);
        Assert.Null(group.Uid);
        Assert.Equal(2, output.Skipped.Values.Sum());
        var records = group.Achievements.ToDictionary(r => r.Id);
        Assert.Equal(4, records.Count);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000), records[80002].CompletedAt);
        Assert.Equal(AchievementStatus.Unfinished, records[80003].Status);
        Assert.Equal(2, records[80003].Current);
        Assert.Null(records[80004].CompletedAt);
        Assert.True(records[80006].IsCompleted);
        Assert.All(records.Values, item =>
        {
            Assert.NotEqual(AchievementStatus.RewardTaken, item.Status);
            Assert.Equal(DataOrigin.StandardImport, item.Origin);
            Assert.Equal(Imported, item.RecordedAt);
        });
    }

    private const string Abyss = """
        {"schedule_id":12,"start_time":1794000000,"end_time":1795000000,"total_star":3,"max_floor":"1-1",
         "floors":[{"index":1,"levels":[{"index":1,"star":3,
          "battles":[{"index":1,"timestamp":1794100000,"avatars":[{"id":10000001}]}]}]}]}
        """;

    private const string Theater = """
        {"schedule":{"schedule_id":13,"start_time":1794000000,"end_time":1795000000},
         "stat":{"difficulty_id":4,"medal_num":1,"max_round_id":1,"tarot_finished_cnt":0},
         "detail":{"rounds_data":[{"round_id":1,"is_get_medal":true,"finish_time":1794100000,
           "avatars":[{"avatar_id":10000001}]}]},"has_data":true,"has_detail_data":true}
        """;

    private const string Stygian = """
        {"schedule":{"schedule_id":14,"start_time":1794000000,"end_time":1795000000},
         "single":{"has_data":true,"best":{"difficulty":6,"second":120},"challenge":[
          {"second":60,"teams":[{"avatar_id":10000001}],"monster":{"monster_id":11,"name":"甲"}},
          {"second":40,"teams":[{"avatar_id":10000002}],"monster":{"monster_id":12,"name":"乙"}},
          {"second":20,"teams":[{"avatar_id":10000003}],"monster":{"monster_id":13,"name":"丙"}}]},
         "mp":{"has_data":false}}
        """;

    [Fact]
    public async Task CompletePeriodsSurviveInvalidRowsAndRetainSeparateObservationTimes()
    {
        using var db = new SQLiteConnection(":memory:");
        db.Execute("CREATE TABLE CycleChallengeRecord (Uid, Mode, ScheduleId, Summary, Payload, FetchedAt)");
        void Add(int mode, int season, string payload, string? time = null) =>
            db.Execute("INSERT INTO CycleChallengeRecord VALUES (?, ?, ?, '{\"is_unlock\":true}', ?, ?)",
                Uid, mode, season, payload, time);

        Add(0, 12, Abyss, "2026-11-18T02:00:00.0000000+08:00");
        Add(1, 13, Theater.Replace("\"has_detail_data\":true", "\"has_detail_data\":false"));
        Add(1, 13, Theater);
        Add(2, 14, Stygian.Replace("\"second\":120", "\"second\":121"));
        Add(0, 15, Abyss);
        Add(0, 12, Abyss.Replace("{\"schedule_id\"", "{\"uid\":100000002,\"schedule_id\""));
        Add(0, 12, Abyss.Replace("\"total_star\":3", "\"total_star\":3,\"total_star\":3"));
        Add(0, 12, Abyss.Replace("\"total_star\":3", "\"new_stat\":1,\"total_star\":3"));
        Add(0, 12, "{");
        Add(2, 14, Stygian);
        var output = new ThirdPartyBuffer(db, ThirdPartySource.Fufu, Imported);

        Assert.True(await FufuReader.ReadAsync(db, output, default));
        var records = Assert.Single(output.Groups).Challenges.ToDictionary(c => c.Mode);
        Assert.Equal(3, records.Count);
        Assert.Equal(7, output.Skipped.Values.Sum());
        Assert.All(records.Values, item =>
        {
            Assert.True(ChallengeSeasonCoverage.IsComplete(item));
            Assert.Equal(DataOrigin.StandardImport, item.Provenance.Origin);
            Assert.Equal(Imported, item.Provenance.Timestamps.ImportedAt);
        });
        Assert.Equal(TimeSpan.FromHours(8),
            records[ChallengeMode.SpiralAbyss].Provenance.Timestamps.ObservedAt?.Offset);
        Assert.Null(records[ChallengeMode.ImaginariumTheater].Provenance.Timestamps.ObservedAt);
        Assert.Equal(3, records[ChallengeMode.StygianOnslaught].Stages.Count);
    }

    [Fact]
    public async Task UnknownTablesAndCancellationDoNotExposeRows()
    {
        using var db = new SQLiteConnection(":memory:");
        db.Execute("CREATE TABLE Achievements (Uid,Id,Title)");
        var output = new ThirdPartyBuffer(db, ThirdPartySource.Fufu, Imported);
        Assert.False(await FufuReader.ReadAsync(db, output, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FufuReader.ReadAsync(db, output, new CancellationToken(true)));
        Assert.Empty(output.Groups);
    }
}
