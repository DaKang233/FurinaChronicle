// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FurinaChronicle.Infrastructure.ThirdParty;

/// <summary>Recognizes the two theater layouts described in ADR 0037, before ordinary validation.</summary>
internal static class ThirdPartyTheaterCompatibility
{
    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false, MaxDepth = 32 };

    // The first Lunar Mode season started on 2025-10-01 at 04:00 server time.
    // The latest server boundary is America (UTC-5). Check the season number and both dates.
    private static readonly long LatestLunarStart = new DateTimeOffset(2025, 10, 1, 4, 0, 0, TimeSpan.FromHours(-5))
        .ToUnixTimeSeconds();

    public static string Normalize(string json)
    {
        if (JsonNode.Parse(json, documentOptions: Options) is not JsonObject period ||
            period["schedule"] is not JsonObject schedule || period["stat"] is not JsonObject summary ||
            period["detail"] is not JsonObject detail || detail["detail_stat"] is not JsonObject counters ||
            detail["rounds_data"] is not JsonArray { Count: > 0 and <= 12 } rounds)
            return json;

        if (IsBeforeLunarMode(schedule) && !summary.ContainsKey("tarot_finished_cnt") &&
            !counters.ContainsKey("tarot_finished_cnt") && Number(summary["max_round_id"]) == rounds.Count &&
            rounds.All(r => r is JsonObject round && !round.ContainsKey("is_tarot") &&
                !round.ContainsKey("tarot_serial_no")))
        {
            // No tarot challenges existed in this season. Never infer zero from missing fields alone.
            summary["tarot_finished_cnt"] = 0;
            return period.ToJsonString();
        }

        // Some archives interleave the two tarot stages with the ten ordinary acts,
        // but the medal vector indexes acts 1..10 followed by tarot serials 1..2.
        if (rounds.Count != 12 || Number(summary["max_round_id"]) != 10 ||
            Number(summary["tarot_finished_cnt"]) != 2 || Number(counters["tarot_finished_cnt"]) != 2 ||
            summary["get_medal_round_list"] is not JsonArray { Count: 12 } flags ||
            !JsonNode.DeepEquals(flags, counters["get_medal_round_list"]))
            return json;

        var sourceIndex = new int[12];
        Array.Fill(sourceIndex, -1);
        bool inOrder = true;
        bool bySlot = true;
        for (int i = 0; i < rounds.Count; i++)
        {
            if (rounds[i] is not JsonObject round ||
                round["is_tarot"] is not JsonValue kind || !kind.TryGetValue(out bool tarot) ||
                round["is_get_medal"] is not JsonValue medal || !medal.TryGetValue(out bool earned))
                return json;
            var ordinal = Number(round[tarot ? "tarot_serial_no" : "round_id"]);
            if (ordinal < 1 || ordinal > (tarot ? 2 : 10)) return json;
            int slot = (int)ordinal - 1 + (tarot ? 10 : 0);
            if (sourceIndex[slot] != -1) return json;
            sourceIndex[slot] = i;
            inOrder &= Number(flags[i]) == (earned ? 1 : 0);
            bySlot &= Number(flags[slot]) == (earned ? 1 : 0);
        }

        // The official Lunar reader now checks fixed slots itself. Only translate
        // an older, fully verified vector stored in the order of play.
        if (Number(summary["difficulty_id"]) == 5)
        {
            if (bySlot || !inOrder) return json;
            var indexed = new JsonArray(sourceIndex.Select(i => flags[i]!.DeepClone()).ToArray());
            summary["get_medal_round_list"] = indexed;
            counters["get_medal_round_list"] = indexed.DeepClone();
            return period.ToJsonString();
        }

        if (inOrder || !bySlot) return json;
        var ordered = sourceIndex.Select(i => rounds[i]).ToArray();
        rounds.Clear();
        foreach (var round in ordered) rounds.Add(round);
        return period.ToJsonString();
    }

    private static bool IsBeforeLunarMode(JsonObject schedule)
    {
        long start = Number(schedule["start_time"]);
        long end = Number(schedule["end_time"]);
        return IsBeforeLunarMode(Number(schedule["schedule_id"]), start, end);
    }

    internal static bool IsBeforeLunarMode(long season, long start, long end) =>
        season is >= 1 and <= 17 && start > 0 && end > start && end < LatestLunarStart;

    private static long Number(JsonNode? value) => value is JsonValue scalar &&
        long.TryParse(scalar.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1;
}
