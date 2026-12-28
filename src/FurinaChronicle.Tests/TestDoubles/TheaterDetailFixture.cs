// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json.Nodes;
using FurinaChronicle.Core.Challenges;

namespace FurinaChronicle.Tests.TestDoubles;

internal static class TheaterDetailFixture
{
    public const string Response = """
        {"retcode":0,"data":{"is_unlock":true,"data":[{
          "schedule":{"schedule_id":37,"start_time":1794000000,"end_time":1795000000},
          "has_data":true,"has_detail_data":true,
          "stat":{"difficulty_id":4,"medal_num":3,"max_round_id":10,"heraldry":4,
            "coin_num":1250,"avatar_bonus_num":2,"rent_cnt":3,"tarot_finished_cnt":1,
            "get_medal_round_list":[1,1,1,0,0,0,0,0,0,0,0]},
          "detail":{
            "backup_avatars":[
              {"avatar_id":10000093,"name":"合成自有角色","level":90,"rarity":5,"avatar_type":1},
              {"avatar_id":10000089,"name":"合成试用角色","level":80,"rarity":5,"avatar_type":2},
              {"avatar_id":10000087,"name":"合成助演角色","level":90,"rarity":5,"avatar_type":3}],
            "fight_statisic":{
              "total_use_time":90761,"is_show_battle_stats":true,
              "max_defeat_avatar":{"avatar_id":10000093,"value":"22","rarity":5},
              "max_damage_avatar":{"avatar_id":10000089,"value":3000000000,"rarity":5},
              "max_take_damage_avatar":{"avatar_id":10000087,"value":"","rarity":5},
              "total_coin_consumed":{"avatar_id":0,"value":"1250"},
              "shortest_avatar_list":[{"avatar_id":10000093,"value":"27","rarity":5}]},
            "rounds_data":[
              {"round_id":10,"is_get_medal":true,"finish_time":1794100010,"is_tarot":false,
               "avatars":[{"avatar_id":10000087,"avatar_type":3,"name":"合成助演角色","level":90,"rarity":5}]},
              {"round_id":2,"is_get_medal":true,"finish_time":1794100002,"is_tarot":false,
               "avatars":[{"avatar_id":10000089,"avatar_type":2,"name":"合成试用角色","level":80,"rarity":5}]},
              {"round_id":1,"is_get_medal":true,"finish_time":1794100001,"is_tarot":false,
               "avatars":[{"avatar_id":10000093,"avatar_type":1,"name":"合成自有角色","level":90,"rarity":5}]},
              {"round_id":11,"is_get_medal":false,"finish_time":1794100011,"is_tarot":true,"tarot_serial_no":1,
               "avatars":[{"avatar_id":10000093}]},
              {"round_id":3,"is_get_medal":false,"finish_time":1794100003,"avatars":[{"avatar_id":10000093}]},
              {"round_id":4,"is_get_medal":false,"finish_time":1794100004,"avatars":[{"avatar_id":10000093}]},
              {"round_id":5,"is_get_medal":false,"finish_time":1794100005,"avatars":[{"avatar_id":10000093}]},
              {"round_id":6,"is_get_medal":false,"finish_time":1794100006,"avatars":[{"avatar_id":10000093}]},
              {"round_id":7,"is_get_medal":false,"finish_time":1794100007,"avatars":[{"avatar_id":10000093}]},
              {"round_id":8,"is_get_medal":false,"finish_time":1794100008,"avatars":[{"avatar_id":10000093}]},
              {"round_id":9,"is_get_medal":false,"finish_time":1794100009,"avatars":[{"avatar_id":10000093}]}]
          }}]}}
        """;

    public static JsonNode LunarWindow(int maxRound = 9, int tarotCount = 1)
    {
        var root = JsonNode.Parse(CompleteChallengeFixture.TheaterResponse)!;
        var current = root["data"]!["data"]![0]!;
        var stat = current["stat"]!;
        stat["difficulty_id"] = 5;
        stat["max_round_id"] = maxRound;
        stat["medal_num"] = maxRound;
        stat["tarot_finished_cnt"] = tarotCount;
        var flags = new JsonArray();
        for (int act = 1; act <= 10; act++) flags.Add(act <= maxRound ? 1 : 0);
        flags.Add(tarotCount >= 1 ? 1 : 0);
        flags.Add(tarotCount == 2 ? 1 : 0);
        stat["get_medal_round_list"] = flags;
        var detail = current["detail"]!;
        detail["detail_stat"] = stat.DeepClone();
        detail["detail_stat"]!["medal_num"] = maxRound + tarotCount;

        var rounds = detail["rounds_data"]!.AsArray();
        for (int act = 2; act <= maxRound; act++)
        {
            var ordinary = rounds[0]!.DeepClone();
            ordinary["round_id"] = act;
            rounds.Add(ordinary);
        }
        // Insert the Arcana challenges immediately before the act whose number they share.
        int sharedAct = Math.Min(9, maxRound);
        int insertAt = sharedAct - 1;
        for (int serial = 1; serial <= tarotCount; serial++)
        {
            var tarot = rounds[0]!.DeepClone();
            tarot["round_id"] = sharedAct;
            tarot["is_tarot"] = true;
            tarot["tarot_serial_no"] = serial;
            rounds.Insert(insertAt++, tarot);
        }
        return root;
    }

    public static JsonNode LegacyLunarWindow()
    {
        var root = LunarWindow(10, 2);
        var entry = root["data"]!["data"]![0]!;
        // Older exports can put the first Arcana result at its position in the battle list.
        entry["detail"]!["rounds_data"]![8]!["is_get_medal"] = false;
        entry["stat"]!["get_medal_round_list"]![8] = 0;
        entry["detail"]!["detail_stat"]!["get_medal_round_list"]![8] = 0;
        entry["detail"]!["detail_stat"]!["medal_num"] = 11;
        return root;
    }

    public static JsonNode IndependentProgressWindow(int overviewAct = 10, int overviewTarot = 2,
        int detailAct = 9, int detailTarot = 1)
    {
        var root = LunarWindow(detailAct, detailTarot);
        var entry = root["data"]!["data"]![0]!;
        var summary = LunarWindow(overviewAct, overviewTarot)["data"]!["data"]![0]!["stat"]!.DeepClone();
        summary["heraldry"] = 5;
        summary["medal_num"] = overviewAct - 1;
        summary["get_medal_round_list"]![overviewAct - 1] = 0;
        entry["stat"] = summary;
        entry["detail"]!["detail_stat"]!["heraldry"] = 4;
        return root;
    }

    public static TheaterStatistics Statistics(int coinCount = 1250) => new(
        maxRoundId: 10, heraldry: 4, coinCount: coinCount, avatarBonusCount: 2, rentCount: 3,
        tarotFinishedCount: 1, totalUseTime: 90761, showBattleStats: true, medalRounds: [1, 2, 10],
        backupAvatars: [Avatar("10000093", "合成自有角色", ChallengeParticipantOrigin.Owned),
            Avatar("10000089", "合成试用角色", ChallengeParticipantOrigin.Trial),
            Avatar("10000087", "合成助演角色", ChallengeParticipantOrigin.Support)],
        maxDefeat: new(Avatar("10000093", null), "22"),
        maxDamage: new(Avatar("10000089", null), "3000000000"),
        maxTakeDamage: new(Avatar("10000087", null), "0"),
        totalCoinsConsumed: "1250", shortestAvatars: [new(Avatar("10000093", null), "27")]);

    private static ChallengeParticipant Avatar(string id, string? name,
        ChallengeParticipantOrigin? origin = null) => new(id, name, null, 90, 5, origin);
}
