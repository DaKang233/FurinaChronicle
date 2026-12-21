// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Tests.TestDoubles;

internal static class CompleteChallengeFixture
{
    public static string AbyssResponse => Abyss(901, 1794000000, 1795000000);

    public static string TheaterResponse => BothSeasons(
        Theater(37, 1794000000, 1795000000),
        Theater(36, 1793000000, 1793999999));

    public static string StygianResponse => BothSeasons(
        Stygian(5269007, 1794000000, 1795000000),
        Stygian(5269006, 1793000000, 1793999999));

    // Only the Abyss endpoint takes a period selector. The other endpoints return both.
    public static string Response(ChallengeMode mode, bool previous = false) => mode switch
    {
        ChallengeMode.SpiralAbyss => previous ? Abyss(900, 1793000000, 1793999999) : AbyssResponse,
        ChallengeMode.ImaginariumTheater => TheaterResponse,
        ChallengeMode.StygianOnslaught => StygianResponse,
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    public static ChallengeObservation Observation(
        ChallengeMode mode, Guid gameAccountId, string seasonId, RecordProvenance provenance)
    {
        var id = ChallengeObservationId.New();
        var start = DateTimeOffset.FromUnixTimeSeconds(1794000000);
        var end = DateTimeOffset.FromUnixTimeSeconds(1795000000);
        var first = new ChallengeParticipant("10000089", null, null, 90, 5);
        var second = new ChallengeParticipant("10000093", null, null, 90, 5);
        var third = new ChallengeParticipant("10000087", null, null, 90, 5);
        var enemy = new ChallengeEnemy("合成敌人", 90, null);
        var finished = OccurrenceTime.At(start.AddSeconds(90), TimePrecision.Second);
        return mode switch
        {
            ChallengeMode.SpiralAbyss => new(id, gameAccountId, mode, seasonId, start, end,
                DataCompleteness.Complete,
                [new SpiralAbyssFloorResult(9, DataCompleteness.Complete,
                    [new SpiralAbyssChamberResult(1, 2, finished,
                        [new SpiralAbyssBattleResult(1, OccurrenceTime.At(start.AddSeconds(10), TimePrecision.Second), [first], [enemy]),
                         new SpiralAbyssBattleResult(2, finished, [second], [enemy])])])],
                provenance, spiralAbyssStatistics: new(1, 1, "9-1", 2)),
            ChallengeMode.ImaginariumTheater => new(id, gameAccountId, mode, seasonId, start, end,
                DataCompleteness.Complete, [], provenance,
                [new ChallengeStageResult("1", 1, finished, [second], enemies: [enemy], theaterRound: new(false, null))],
                difficulty: 4, medalCount: 1,
                theaterStatistics: new(maxRoundId: 1, tarotFinishedCount: 0, medalRounds: [1], backupAvatars: [second])),
            ChallengeMode.StygianOnslaught => new(id, gameAccountId, mode, seasonId, start, end,
                DataCompleteness.Complete, [], provenance,
                [Stage("123456", 50, first), Stage("123457", 60, second), Stage("123458", 70, third)],
                stygianStatistics: new(new(true, 6, 180), new(false))),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };

        static ChallengeStageResult Stage(string monsterId, int seconds, ChallengeParticipant participant) =>
            new(monsterId, seconds, OccurrenceTime.Unknown, [participant],
                enemies: [new ChallengeEnemy("合成敌人" + monsterId, 110, null)],
                stygianDetails: new(monsterId));
    }

    private static string BothSeasons(string current, string previous) => $$$"""
        {"retcode":0,"data":{"is_unlock":true,"data":[{{{current}}},{{{previous}}}]}}
        """;

    private static string Settlement(long timestamp)
    {
        var date = DateTimeOffset.FromUnixTimeSeconds(timestamp).ToOffset(TimeSpan.FromHours(8));
        return JsonSerializer.Serialize(new
        {
            year = date.Year, month = date.Month, day = date.Day,
            hour = date.Hour, minute = date.Minute, second = date.Second,
        });
    }

    private static string Abyss(int season, long start, long end) => $$$"""
        {"retcode":0,"data":{
          "schedule_id":{{{season}}},"start_time":{{{start}}},"end_time":{{{end}}},"is_unlock":true,
          "max_floor":"9-1","total_star":2,"total_battle_times":1,"total_win_times":1,
          "is_just_skipped_floor":false,"skipped_floor":"0",
          "damage_rank":[{"avatar_id":10000089,"value":3000000000,"rarity":5}],
          "floors":[{"index":9,"star":2,"max_star":9,"is_unlock":true,
           "settle_time":"{{{start + 90}}}","settle_date_time":{{{Settlement(start + 90)}}},
           "ley_line_disorder":["异常"],"ley_line_disorder_upper":["上半"],"ley_line_disorder_lower":["下半"],
           "levels":[{
            "index":1,"star":2,"battles":[
              {"index":1,"timestamp":{{{start + 10}}},"avatars":[{"id":10000089,"level":90,"rarity":5}]},
              {"index":2,"timestamp":{{{start + 90}}},"settle_date_time":{{{Settlement(start + 90)}}},
               "avatars":[{"id":10000093,"level":90,"rarity":5}]}],
            "top_half_floor_monster":[{"name":"合成敌人甲","level":72}],
            "bottom_half_floor_monster":[{"name":"合成敌人乙","level":72}]
          }]}]
        }}
        """;

    private static string Theater(int season, long start, long end) => $$$"""
        {
          "schedule":{"schedule_id":{{{season}}},"start_time":{{{start}}},"end_time":{{{end}}}},
          "has_data":true,"has_detail_data":true,
          "stat":{"difficulty_id":4,"max_round_id":1,"tarot_finished_cnt":0,"medal_num":1,"get_medal_round_list":[1]},
          "detail":{
            "detail_stat":{"medal_num":0,"coin_num":0,"avatar_bonus_num":0,"rent_cnt":0},
            "backup_avatars":[{"avatar_id":10000093,"avatar_type":1,"level":90,"rarity":5,"element":"Hydro"}],
            "fight_statisic":{"total_use_time":90,"is_show_battle_stats":true,
              "max_damage_avatar":{"avatar_id":10000093,"value":3000000000,"rarity":5}},
            "rounds_data":[{
              "round_id":1,"is_tarot":false,"is_get_medal":true,"finish_time":{{{start + 90}}},
              "avatars":[{"avatar_id":10000093,"avatar_type":1,"level":90,"rarity":5,"element":"Hydro"}],
              "enemies":[{"name":"合成敌人","level":90}],
              "splendour_buff":{"summary":{"total_level":2,"desc":"合成摘要"},"buffs":[
                {"name":"祝福","level":2,"level_effect":[
                  {"name":"效果名","desc":"效果说明","icon":"icon.png",
                   "links":{"11":{"id":11,"name":"效果引用","desc":"其他内容"}}
                  }]
                }]},
              "buffs":[{"id":102,"name":"合成增益","desc":"合成说明","is_enhanced":false}]
            }]
          }
        }
        """;

    private static string Stygian(int season, long start, long end) => $$$"""
        {
          "schedule":{"schedule_id":{{{season}}},"start_time":{{{start}}},"end_time":{{{end}}}},
          "single":{"has_data":true,"best":{"difficulty":6,"second":180},"challenge":[
            {"name":"甲","second":50,"teams":[{"avatar_id":10000093,"rank":0,"level":90,"rarity":5,"element":"Hydro"}],
             "monster":{"monster_id":123456,"name":"合成敌人甲","level":110,"desc":["合成机制"]},
             "best_avatar":[{"avatar_id":10000093,"dps":3000000000,"type":1}]},
            {"name":"乙","second":60,"teams":[{"avatar_id":10000089,"rank":2,"level":90,"rarity":5}],
             "monster":{"monster_id":123457,"name":"合成敌人乙","level":110}},
            {"name":"丙","second":70,"teams":[{"avatar_id":10000087,"rank":6,"level":90,"rarity":5}],
             "monster":{"monster_id":123458,"name":"合成敌人丙","level":110}}
          ]},
          "mp":{"has_data":false,"challenge":[]},
          "blings":[{"avatar_id":10000089,"is_plus":true,"element":"水","rarity":5}]
        }
        """;
}
