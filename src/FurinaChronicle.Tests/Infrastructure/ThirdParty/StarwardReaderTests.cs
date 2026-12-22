// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Infrastructure.ThirdParty;
using SQLite;

namespace FurinaChronicle.Tests.Infrastructure.ThirdParty;

public sealed class StarwardReaderTests
{
    private static readonly DateTimeOffset Imported = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private static void CreateGacha(SQLiteConnection db) =>
        db.Execute("CREATE TABLE GenshinGachaItem (Uid INTEGER, Id INTEGER, Name, Time, ItemId INTEGER, ItemType, RankType, GachaType, Count, Lang)");

    private static async Task<ThirdPartyBuffer> ReadAsync(SQLiteConnection db)
    {
        db.Execute("PRAGMA query_only=ON");
        var output = new ThirdPartyBuffer(db, ThirdPartySource.Starward, Imported);
        Assert.True(await StarwardReader.ReadAsync(db, output, default));
        return output;
    }

    [Fact]
    public async Task SameRawIdInBothTablesSurvivesAndMissingOdeFlagRemainsUnknown()
    {
        using var db = new SQLiteConnection(":memory:");
        CreateGacha(db);
        db.Execute("""
            INSERT INTO GenshinGachaItem VALUES
            (600000001,42,'示例','2026-03-01 09:11:12',11501,'武器',5,400,1,NULL)
            """);
        db.Execute("""
            CREATE TABLE GenshinBeyondGachaItem
            (Uid, Id, OpGachaType, ScheduleId, ItemType, ItemId, ItemName, RankType, Time)
            """);
        db.Execute("""
            INSERT INTO GenshinBeyondGachaItem VALUES
            (600000001,42,20011,13,'示例类别',999999,'未收录物品',5,'2026-03-01 09:11:12')
            """);
        var result = await ReadAsync(db);
        Assert.Empty(result.Skipped);
        var pulls = Assert.Single(result.Groups).Gacha;
        Assert.Equal(2, pulls.Count);
        Assert.Contains(pulls, record => record.ExternalRecordId == "42");
        var ode = Assert.Single(pulls, record => record.ExternalRecordId == "ugc:42");
        Assert.Equal("20011", ode.GachaType);
        Assert.Equal("2000", ode.UigfGachaType);
        Assert.Equal(TimeSpan.FromHours(-5), ode.Time.Offset);
        Assert.Null(ode.IsUp);
        Assert.Equal("未收录物品", ode.ItemName);
    }

    [Fact]
    public async Task GachaKeepsInt64IdsAndSourceWallClockPerServer()
    {
        using var db = new SQLiteConnection(":memory:");
        CreateGacha(db);
        foreach (var uid in new[] { "100000001", "600000001", "700000001", "1800000001", "invalid" })
            db.Execute("""
                INSERT INTO GenshinGachaItem VALUES
                (?, 3856789012345678901, '示例', '2026-03-01 09:11:12', 11501, '武器', 5, 400, 1, NULL)
                """, uid);
        db.Execute("INSERT INTO GenshinGachaItem VALUES (100000001, 2, '同名', '2026-03-01 09:11:12', 0, '武器', 5, 301, 1, NULL)");
        db.Execute("CREATE TABLE StarRailGachaItem AS SELECT * FROM GenshinGachaItem");
        var result = await ReadAsync(db);
        Assert.Equal(4, result.Groups.Count);
        Assert.Equal(2, result.Skipped.Values.Sum());
        foreach (var group in result.Groups)
        {
            var item = Assert.Single(group.Gacha);
            Assert.Equal("3856789012345678901", item.ExternalRecordId);
            Assert.Equal("11501", item.ItemId);
            Assert.Equal("400", item.GachaType);
            Assert.Equal("301", item.UigfGachaType);
            Assert.Equal(5, item.RankType);
            Assert.Equal("示例", item.ItemName);
            Assert.Equal("武器", item.ItemType);
            Assert.Equal(new DateTime(2026, 3, 1, 9, 11, 12), item.Time.DateTime);
            Assert.Equal(TimeSpan.FromHours(group.Uid switch { "600000001" => -5, "700000001" => 1, _ => 8 }), item.Time.Offset);
            Assert.Equal(DataOrigin.StandardImport, item.Provenance.Origin);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("Genshin")]
    public async Task ChallengeProjectionRetainsOnlyCompleteMatchingSinglePeriodResults(string prefix)
    {
        using var db = new SQLiteConnection(":memory:");
        CreateGacha(db);
        foreach (string name in new[] { "SpiralAbyssInfo", "ImaginariumTheaterInfo", "StygianOnslaughtInfo" })
            db.Execute($"CREATE TABLE {prefix}{name} (Uid INTEGER, ScheduleId INTEGER, Value TEXT)");
        void Add(string name, int period, string data) =>
            db.Execute($"INSERT INTO {prefix}{name} VALUES (100000001, ?, ?)", period, data);

        const string abyss = """
            {"uid":100000001,"schedule_id":12,"start_time":1794000000,"end_time":1795000000,
             "total_star":3,"max_floor":"1-1","floors":[{"index":1,"levels":[{"index":1,"star":3,
             "battles":[{"index":1,"timestamp":1794100000,"avatars":[{"id":10000001}]}]}]}]}
            """;
        const string theater = """
            {"uid":"100000001","schedule_id":13,"start_time":"2026-11-07 10:40:00",
             "end_time":"2026-11-19 00:26:40","difficulty_id":4,"max_round_id":1,"medal_num":1,"heraldry":0,
             "schedule":{"schedule_id":13,"start_time":1794000000,"end_time":1795000000},
             "stat":{"difficulty_id":4,"medal_num":1,"max_round_id":1,"tarot_finished_cnt":0},
             "detail":{"rounds_data":[{"round_id":1,"is_get_medal":true,"finish_time":1794100000,
              "avatars":[{"avatar_id":10000001}]}]},"has_data":true,"has_detail_data":true}
            """;
        const string stygian = """
            {"schedule":{"schedule_id":14,"start_time":1794000000,"end_time":1795000000},
             "single":{"has_data":true,"best":{"difficulty":6,"second":120},"challenge":[
               {"second":60,"teams":[{"avatar_id":10000001}],"monster":{"monster_id":11,"name":"甲"}},
               {"second":40,"teams":[{"avatar_id":10000002}],"monster":{"monster_id":12,"name":"乙"}},
               {"second":20,"teams":[{"avatar_id":10000003}],"monster":{"monster_id":13,"name":"丙"}}]},
             "mp":{"has_data":false}}
            """;
        Add("SpiralAbyssInfo", 12, abyss);
        Add("SpiralAbyssInfo", 12, abyss.Replace("\"total_star\":3", "\"total_star\":12"));
        Add("ImaginariumTheaterInfo", 13, theater.Replace("100000001", "100000002"));
        Add("ImaginariumTheaterInfo", 13, theater.Replace("\"schedule\":{\"schedule_id\":13", "\"schedule\":{\"schedule_id\":9"));
        Add("ImaginariumTheaterInfo", 13, theater.Replace("\"uid\":", "\"uid\":\"100000001\",\"uid\":"));
        Add("ImaginariumTheaterInfo", 13, theater);
        Add("StygianOnslaughtInfo", 14, stygian);
        var result = await ReadAsync(db);
        var group = Assert.Single(result.Groups);
        Assert.Equal(4, result.Skipped.Values.Sum());
        Assert.Equal(3, group.Challenges.DistinctBy(c => c.Mode).Count());
        Assert.All(group.Challenges, item =>
        {
            Assert.True(ChallengeSeasonCoverage.IsComplete(item));
            Assert.Equal(DataOrigin.StandardImport, item.Provenance.Origin);
            Assert.Null(item.Provenance.Timestamps.ObservedAt);
            Assert.Equal(Imported, item.Provenance.Timestamps.ImportedAt);
        });
    }

    [Theory]
    [InlineData("")]
    [InlineData("Genshin")]
    public async Task DiaryRequiresBalancedUniqueMonthsAndKeepsEqualAwards(string prefix)
    {
        using var db = new SQLiteConnection(":memory:");
        CreateGacha(db);
        db.Execute($"""
            CREATE TABLE {prefix}TravelersDiaryMonthData
                (Uid INTEGER, Year, Month, CurrentPrimogems, CurrentMora, LastPrimogems, LastMora,
                 CurrentPrimogemsLevel, PrimogemsChangeRate, MoraChangeRate, PrimogemsGroupBy)
            """);
        db.Execute($"CREATE TABLE {prefix}TravelersDiaryAwardItem (Id, Uid INTEGER, Year, Month, Type, ActionId, ActionName, Time, Number)");
        const string sources = """[{"action_id":5,"action":"活动","num":20,"percent":100}]""";
        foreach (int month in new[] { 1, 2, 3, 3, 4, 5 })
            db.Execute($"INSERT INTO {prefix}TravelersDiaryMonthData VALUES (100000001, 2026, ?, 20, 2000, 25, 1400, 2, -20, 43, ?)",
                month, month == 4 ? sources.Replace("\"num\":20", "\"num\":0") : sources);
        foreach (int month in Enumerable.Range(1, 6))
        {
            string time = $"2026-{month:00}-02 22:00:00";
            foreach (int id in new[] { 1, 2 })
                db.Execute($"INSERT INTO {prefix}TravelersDiaryAwardItem VALUES (?,100000001,2026,?,1,5,'活动',?,10)", id, month, time);
            if (month != 2)
                db.Execute($"INSERT INTO {prefix}TravelersDiaryAwardItem VALUES (3,100000001,2026,?,2,8,'副本',?,2000)",
                    month, month == 5 ? "invalid" : time);
        }
        var result = await ReadAsync(db);
        Assert.Equal(5, result.Skipped.Values.Sum());
        var saved = Assert.Single(Assert.Single(result.Groups).Diary);
        Assert.True(saved.IsComplete());
        Assert.Equal(202601, saved.YearMonth);
        Assert.Equal(Imported, saved.StarwardImportedAt);
        Assert.Equal(default, saved.AsOf);
        Assert.Null(saved.Today);
        Assert.Null(saved.Yesterday);
        Assert.Equal(new DiaryAmounts(20, 2000), saved.Total);
        Assert.Equal(new DiaryAmounts(25, 1400), saved.Previous);
        Assert.Equal(-20, saved.PrimogemsRate);
        Assert.Equal(3, saved.Entries.Count);
        Assert.Equal(saved.Entries[0], saved.Entries[1]);
        Assert.Equal(new DiarySource(5, "活动", 20, 100), Assert.Single(saved.Sources));
    }

    [Fact]
    public async Task DiaryPreservesNumericTextWithoutCoercingCorruptValuesIntoBalancedMonths()
    {
        using var db = new SQLiteConnection(":memory:");
        db.Execute("""
            CREATE TABLE GenshinTravelersDiaryMonthData
                (Uid, Year, Month, CurrentPrimogems, CurrentMora, LastPrimogems, LastMora,
                 CurrentPrimogemsLevel, PrimogemsChangeRate, MoraChangeRate, PrimogemsGroupBy)
            """);
        db.Execute("""
            CREATE TABLE GenshinTravelersDiaryAwardItem
                (Id, Uid, Year, Month, Type, ActionId, ActionName, Time, Number)
            """);
        db.Execute("""
            INSERT INTO GenshinTravelersDiaryMonthData VALUES
                ('100000001','2026','01','0','08','25','1400','2','-20','+43','[]'),
                (100000001,2026,2,'bad',0,0,0,0,0,0,'[]'),
                (100000001,2026,3,0,8.9,0,0,0,0,0,'[]'),
                (100000001,2026,4,0,8,0,0,0,0,0,'[]'),
                (100000001,2026,5,0,8,0,0,0,0,0,'[]'),
                (100000001,2026,6,0,8,0,0,0,0,0,'[]'),
                (100000001,2026,7,0,0,0,0,0,'43x',0,'[]'),
                (100000001,2026,8,0,0,0,'9223372036854775808',0,0,0,'[]'),
                (100000001,2026,9,0,0,X'30',0,0,0,0,'[]'),
                (100000001,2026,10,0,0,0,0,'1'||char(0)||'2',0,0,'[]'),
                (100000001,2026,11.5,0,0,0,0,0,0,0,'[]')
            """);
        db.Execute("""
            INSERT INTO GenshinTravelersDiaryAwardItem VALUES
                (1,100000001,2026,1,'2','04','活动','2026-01-02 12:00:00','8'),
                (2,100000001,2026,3,2,4,'活动','2026-03-02 12:00:00',8),
                (3,100000001,2026,4,2,4,'活动','2026-04-02 12:00:00',8.9),
                (4,100000001,2026,5,2,'bad','活动','2026-05-02 12:00:00',8),
                (5,100000001,2026,6,'2x',4,'活动','2026-06-02 12:00:00',8)
            """);

        var result = await ReadAsync(db);
        Assert.Equal(10, result.Skipped.Values.Sum());
        var month = Assert.Single(Assert.Single(result.Groups).Diary);
        Assert.Equal(202601, month.YearMonth);
        Assert.Equal(new DiaryAmounts(0, 8), month.Total);
        Assert.Equal(new DiaryAmounts(25, 1400), month.Previous);
        Assert.Equal((-20, 43), (month.PrimogemsRate, month.MoraRate));
        Assert.Equal(4, Assert.Single(month.Entries).ActionId);
    }

    [Fact]
    public async Task UnrelatedTablesAndViewsAreNotSourcesAndCancellationDoesNotRead()
    {
        using var db = new SQLiteConnection(":memory:");
        db.Execute("CREATE TABLE StarRailGachaItem (Uid,Id,Time,ItemId,Name,ItemType,RankType,GachaType,Count)");
        db.Execute("CREATE VIEW GenshinGachaItem AS SELECT * FROM StarRailGachaItem");
        var result = new ThirdPartyBuffer(db, ThirdPartySource.Starward, Imported);
        Assert.False(await StarwardReader.ReadAsync(db, result, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            StarwardReader.ReadAsync(db, result, new CancellationToken(true)));
        Assert.Empty(result.Groups);
    }
}
