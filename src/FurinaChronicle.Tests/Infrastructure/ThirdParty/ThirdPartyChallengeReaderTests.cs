// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Nodes;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Infrastructure.ThirdParty;
using FurinaChronicle.Tests.TestDoubles;
using SQLite;

namespace FurinaChronicle.Tests.Infrastructure.ThirdParty;

public sealed class ThirdPartyChallengeReaderTests
{
    [Theory]
    [InlineData(ThirdPartySource.Hutao)]
    [InlineData(ThirdPartySource.Starward)]
    public async Task AbyssPlaceholdersAndIndependentStygianRunsUseTheSameChecksAsOnline(ThirdPartySource source)
    {
        using var db = new SQLiteConnection(":memory:");
        var output = new ThirdPartyBuffer(db, source, DateTimeOffset.Parse("2026-12-01T10:00:00Z"));
        const string uid = "100000001";
        var abyss = JsonNode.Parse(CompleteChallengeFixture.AbyssResponse)!["data"]!;
        abyss["reveal_rank"] = new JsonArray(new JsonObject { ["avatar_id"] = 0, ["value"] = 0 });
        var stygian = StygianDetailFixture.WithProgress(1, 2)["data"]!["data"]![0]!;
        bool hutao = source == ThirdPartySource.Hutao;
        string towerTable = hutao ? "spiral_abysses" : "GenshinSpiralAbyssInfo";
        string stygianTable = hutao ? "hard_challenges" : "GenshinStygianOnslaughtInfo";
        db.Execute($"CREATE TABLE {towerTable} (Uid, ScheduleId, {(hutao ? "SpiralAbyss" : "Value")})");
        db.Execute($"CREATE TABLE {stygianTable} (Uid, ScheduleId, {(hutao ? "HardChallengeData" : "Value")})");
        void AddPair()
        {
            db.Execute($"INSERT INTO {towerTable} VALUES (?, 901, ?)", uid, abyss.ToJsonString());
            db.Execute($"INSERT INTO {stygianTable} VALUES (?, 5269007, ?)", uid, stygian.ToJsonString());
        }
        AddPair();
        abyss["floors"]![0]!["levels"]![0]!["battles"]!.AsArray().RemoveAt(0);
        stygian["mp"]!["challenge"]!.AsArray().RemoveAt(1);
        AddPair();
        Assert.True(hutao
            ? await HutaoReader.ReadAsync(db, output, default)
            : await StarwardReader.ReadAsync(db, output, default));
        Assert.Equal(2, output.Skipped.Values.Sum());
        var observations = Assert.Single(output.Groups).Challenges;
        var tower = Assert.Single(observations, item => item.Mode == ChallengeMode.SpiralAbyss);
        Assert.Empty(tower.SpiralAbyssStatistics!.RevealRank);
        var run = Assert.Single(observations, item => item.Mode == ChallengeMode.StygianOnslaught);
        Assert.Single(run.Stages);
        Assert.Equal(2, run.MultiplayerStages.Count);
        Assert.All(observations, item => Assert.True(ChallengeSeasonCoverage.IsComplete(item)));
    }

    private static async Task<ThirdPartyBuffer> ReadTheaterAsync(
        ThirdPartySource source, params (int Season, string Json)[] periods)
    {
        const string uid = "100000001";
        using var db = new SQLiteConnection(":memory:");
        var output = new ThirdPartyBuffer(db, source, DateTimeOffset.Parse("2026-12-01T10:00:00Z"));
        switch (source)
        {
            case ThirdPartySource.Hutao:
                db.Execute("CREATE TABLE role_combats (Uid, ScheduleId, RoleCombatData)");
                foreach (var (season, json) in periods)
                    db.Execute("INSERT INTO role_combats VALUES (?, ?, ?)", uid, season, json);
                Assert.True(await HutaoReader.ReadAsync(db, output, default));
                break;
            case ThirdPartySource.Starward:
                db.Execute("CREATE TABLE GenshinImaginariumTheaterInfo (Uid, ScheduleId, Value)");
                foreach (var (season, json) in periods)
                    db.Execute("INSERT INTO GenshinImaginariumTheaterInfo VALUES (?, ?, ?)", uid, season, json);
                Assert.True(await StarwardReader.ReadAsync(db, output, default));
                break;
            case ThirdPartySource.Fufu:
                db.Execute("CREATE TABLE CycleChallengeRecord (Uid, Mode, ScheduleId, Summary, Payload, FetchedAt)");
                foreach (var (season, json) in periods)
                    db.Execute("INSERT INTO CycleChallengeRecord VALUES (?, 1, ?, NULL, ?, NULL)", uid, season, json);
                Assert.True(await FufuReader.ReadAsync(db, output, default));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(source));
        }
        return output;
    }

    [Theory]
    [InlineData(ThirdPartySource.Hutao)]
    [InlineData(ThirdPartySource.Starward)]
    [InlineData(ThirdPartySource.Fufu)]
    public async Task PreLunarSeasonAcceptsOnlyAnUnambiguousAbsenceOfTarotChallenges(ThirdPartySource source)
    {
        const string old = """
            {"schedule":{"schedule_id":17,"start_time":1756670400,"end_time":1759262399},
             "stat":{"difficulty_id":4,"medal_num":1,"max_round_id":1},
             "detail":{"detail_stat":{"max_round_id":1},
                       "rounds_data":[{"round_id":1,"is_get_medal":true,"avatars":[{"avatar_id":10000001}]}]},
             "has_data":true,"has_detail_data":true}
            """;
        var output = await ReadTheaterAsync(source,
            (17, old),
            (18, old.Replace("id\":17", "id\":18")),
            (17, old.Replace("1759262399", "1761940799")),
            (17, old.Replace("\"round_id\":1", "\"round_id\":1,\"is_tarot\":false")),
            (17, old.Replace("\"medal_num\":1", "\"medal_num\":0")));
        Assert.Equal(4, output.Skipped.Values.Sum());
        var record = Assert.Single(Assert.Single(output.Groups).Challenges);
        Assert.Equal(0, record.TheaterStatistics!.TarotFinishedCount);
        Assert.Equal("17", record.SeasonId);
    }

    [Theory]
    [InlineData(ThirdPartySource.Hutao)]
    [InlineData(ThirdPartySource.Starward)]
    [InlineData(ThirdPartySource.Fufu)]
    public async Task LunarSnapshotsSupportReservedSlotsAndLegacyRoundOrder(ThirdPartySource source)
    {
        var current = TheaterDetailFixture.LunarWindow()["data"]!["data"]![0]!;
        var legacy = TheaterDetailFixture.LegacyLunarWindow()["data"]!["data"]![0]!;
        legacy["schedule"]!["schedule_id"] = 38;
        var output = await ReadTheaterAsync(source, (37, current.ToJsonString()), (38, legacy.ToJsonString()));
        Assert.Empty(output.Skipped);
        var observations = Assert.Single(output.Groups).Challenges;
        Assert.Equal(10, Assert.Single(observations, item => item.SeasonId == "37").Stages.Count);
        var stages = Assert.Single(observations, item => item.SeasonId == "38").Stages;
        Assert.Equal(0, Assert.Single(stages, item => item.StageId == "tarot:9:1").Score);
        Assert.Equal(1, Assert.Single(stages, item => item.StageId == "9").Score);
    }

    [Theory]
    [InlineData(ThirdPartySource.Hutao)]
    [InlineData(ThirdPartySource.Starward)]
    [InlineData(ThirdPartySource.Fufu)]
    public async Task OverviewAndRecordedPerformanceStaySeparateAcrossImports(ThirdPartySource source)
    {
        var entry = TheaterDetailFixture.IndependentProgressWindow()["data"]!["data"]![0]!;
        if (source == ThirdPartySource.Starward)
        {
            // Starward's extra list columns include the Arcana results.
            entry["max_round_id"] = 12;
            entry["medal_num"] = 11;
        }
        var output = await ReadTheaterAsync(source, (37, entry.ToJsonString()));
        Assert.Empty(output.Skipped);
        var season = Assert.Single(Assert.Single(output.Groups).Challenges);
        Assert.True(ChallengeSeasonCoverage.IsComplete(season));
        Assert.Equal(10, season.TheaterStatistics!.MaxRoundId);
        Assert.Equal(2, season.TheaterStatistics.TarotFinishedCount);
        Assert.Equal(9, season.MedalCount);
        Assert.Equal(11, TheaterCoverage.CountOverviewMedals(season));
        Assert.Equal(9, season.TheaterStatistics.DetailProgress!.MaxRoundId);
        Assert.Equal(1, season.TheaterStatistics.DetailProgress.TarotFinishedCount);
        Assert.Equal(10, season.Stages.Count);
    }

    [Theory]
    [InlineData(ThirdPartySource.Hutao)]
    [InlineData(ThirdPartySource.Starward)]
    [InlineData(ThirdPartySource.Fufu)]
    public async Task MixedTarotOrderRequiresUniqueOrdinalsAndExactlyMatchingMedals(ThirdPartySource source)
    {
        int[] flags = [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 1];
        var summary = new { difficulty_id = 5, max_round_id = 10, medal_num = 10,
            tarot_finished_cnt = 2, get_medal_round_list = flags };
        var order = new[] { 1, 2, 3, 4, 5, 6, 11, 12, 7, 8, 9, 10 };
        var json = JsonSerializer.Serialize(new
        {
            schedule = new { schedule_id = 25, start_time = 1777608000, end_time = 1780286399 },
            stat = summary,
            detail = new
            {
                detail_stat = summary,
                rounds_data = order.Select(id => new
                {
                    round_id = id <= 10 ? id : 6,
                    is_tarot = id > 10, tarot_serial_no = id > 10 ? id - 10 : -1,
                    is_get_medal = id != 11, avatars = new[] { new { avatar_id = 10000001 } }
                })
            },
            has_data = true, has_detail_data = true
        });
        var output = await ReadTheaterAsync(source,
            (25, json),
            (25, json.Replace("tarot_serial_no\":2", "tarot_serial_no\":1")),
            (25, json.Replace("is_get_medal\":false", "is_get_medal\":true")));
        Assert.Equal(2, output.Skipped.Values.Sum());
        var record = Assert.Single(Assert.Single(output.Groups).Challenges);
        Assert.Equal(12, record.Stages.Count);
        Assert.Equal(0, record.Stages.Single(s => s.StageId == "tarot:6:1").Score);
        Assert.Equal(10, record.MedalCount);
    }
}
