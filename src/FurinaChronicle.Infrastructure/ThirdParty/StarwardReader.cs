// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Gacha;
using SQLite;

namespace FurinaChronicle.Infrastructure.ThirdParty;

public static partial class StarwardReader
{
    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowDuplicateProperties = false,
        MaxDepth = 32
    };

    public static async Task<bool> ReadAsync(SQLiteConnection db, ThirdPartyBuffer output, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool gacha = output.HasTable("GenshinGachaItem", "Uid", "Id", "Time", "ItemId",
            "Name", "ItemType", "RankType", "GachaType", "Count");
        bool odes = output.HasTable("GenshinBeyondGachaItem", "Uid", "Id", "ItemId", "OpGachaType");
        if (gacha) ReadGacha(db, output, token);
        if (odes) ReadOdes(db, output, token);

        bool found = gacha || odes;
        foreach (var (table, mode) in new[]
        {
            ("SpiralAbyssInfo", ChallengeMode.SpiralAbyss),
            ("ImaginariumTheaterInfo", ChallengeMode.ImaginariumTheater),
            ("StygianOnslaughtInfo", ChallengeMode.StygianOnslaught)
        })
        {
            // Earlier Starward schemas used unprefixed record tables. Only accept those
            // when the database also has Starward's game-specific gacha schema.
            string name = "Genshin" + table;
            if (!output.HasTable(name, "Uid", "ScheduleId", "Value"))
            {
                if (!gacha || !output.HasTable(table, "Uid", "ScheduleId", "Value")) continue;
                name = table;
            }
            found = true;
            await ReadChallengesAsync(db, output, name, mode, token).ConfigureAwait(false);
        }

        return ReadDiary(db, output, gacha, token) || found;
    }

    private static void ReadGacha(SQLiteConnection db, ThirdPartyBuffer output, CancellationToken token)
    {
        const string query = """
            SELECT Uid, Id, Time, ItemId, Name, ItemType, RankType, GachaType, Count
            FROM GenshinGachaItem ORDER BY Uid, Id
            """;
        foreach (var row in db.DeferredQuery<GachaRow>(query))
        {
            token.ThrowIfCancellationRequested();
            if (!GameUidValidation.IsValidUid(row.Uid) || !ParseTime(row.Time, out var time) || time.Year < 2020 ||
                !int.TryParse(row.Count, NumberStyles.None, CultureInfo.InvariantCulture, out int count) ||
                row.RankType is not (null or "" or "0" or "3" or "4" or "5"))
            {
                output.Skip("Starward 抽卡记录的账号、编号、时间、卡池、数量或星级无效。");
                continue;
            }

            int? rank = row.RankType is "3" or "4" or "5" ? row.RankType[0] - '0' : null;
            output.Gacha(row.Uid, new GachaRecord(Guid.Empty, row.Id, row.Name, rank, ServerTime(row.Uid, time))
            {
                ItemId = row.ItemId,
                ItemType = row.ItemType,
                GachaType = row.GachaType,
                Count = count
            });
        }
    }

    private static void ReadOdes(SQLiteConnection db, ThirdPartyBuffer output, CancellationToken token)
    {
        if (!output.HasTable("GenshinBeyondGachaItem", "ItemType", "ItemName", "RankType", "Time", "ScheduleId"))
        {
            output.Skip("Starward 颂愿记录表缺少物品、时间或期次列",
                db.ExecuteScalar<int>("SELECT COUNT(*) FROM GenshinBeyondGachaItem"));
            return;
        }
        string flag = output.HasTable("GenshinBeyondGachaItem", "IsUp") ? "IsUp" : "NULL";
        string query = $"""
            SELECT Uid, Id, Time, ItemId, ItemName AS Name, ItemType, RankType, OpGachaType AS GachaType,
                ScheduleId, {flag} AS IsUp
            FROM GenshinBeyondGachaItem ORDER BY Uid, Id
            """;
        foreach (var row in db.DeferredQuery<GachaRow>(query))
        {
            token.ThrowIfCancellationRequested();
            if (!GameUidValidation.IsValidUid(row.Uid) || !ParseTime(row.Time, out var time) ||
                row.RankType is not ("2" or "3" or "4" or "5"))
            {
                output.Skip("Starward 颂愿记录的账号、时间或星级无效");
                continue;
            }
            output.Ode(row.Uid, new GachaRecord(Guid.Empty, row.Id, row.Name, row.RankType[0] - '0',
                ServerTime(row.Uid, time))
            {
                ItemId = row.ItemId, ItemType = row.ItemType, GachaType = row.GachaType,
                UigfGachaType = GachaSystems.NormalizeType(row.GachaType), ScheduleId = row.ScheduleId,
            }, row.IsUp);
        }
    }

    // Starward stores server wall time for both systems.
    private static DateTimeOffset ServerTime(string uid, DateTime time) =>
        new(time, TimeSpan.FromHours(GameServerRegionResolver.Resolve(uid) switch
        {
            GameServerRegion.America => -5,
            GameServerRegion.Europe => 1,
            _ => 8
        }));

    private static bool PositiveId(string? value) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long id) && id > 0;

    private static bool ParseTime(string? text, out DateTime time) =>
        DateTime.TryParseExact(text, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    private static async Task ReadChallengesAsync(SQLiteConnection db, ThirdPartyBuffer output,
        string table, ChallengeMode mode, CancellationToken token)
    {
        // Table names come only from the fixed game-mode list above.
        string sql = $"SELECT Uid, ScheduleId, CASE WHEN length(CAST(Value AS BLOB)) <= 2097152 THEN Value END AS Value FROM {table}";
        foreach (var row in db.DeferredQuery<SeasonRow>(sql))
        {
            token.ThrowIfCancellationRequested();
            if (!GameUidValidation.IsValidUid(row.Uid) || !PositiveId(row.ScheduleId) ||
                string.IsNullOrWhiteSpace(row.Value))
            {
                output.Skip("Starward 挑战记录的账号、期次或详情无效。");
                continue;
            }

            string json = row.Value;
            if (mode == ChallengeMode.ImaginariumTheater)
            {
                try
                {
                    if (JsonNode.Parse(json, documentOptions: JsonOptions) is not JsonObject detail ||
                        (detail.ContainsKey("uid") && detail["uid"]?.ToString() != row.Uid) ||
                        (detail.ContainsKey("schedule_id") && detail["schedule_id"]?.ToString() != row.ScheduleId))
                    {
                        output.Skip("Starward 剧诗的账号或期次与详情不符。");
                        continue;
                    }
                    // Starward flattens extra display columns into the serialized theater
                    // entry. Its displayed round count includes tarot. Retain the original
                    // schedule, stat and detail instead of interpreting those projections.
                    foreach (string key in TheaterProjection)
                        detail.Remove(key);
                    json = detail.ToJsonString();
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
                {
                    output.Skip("Starward 剧诗详情格式无效。");
                    continue;
                }
            }

            // None of Starward's three per-season tables records the observation time.
            await ThirdPartyChallengeReader.ReadAsync(output, row.Uid, mode, row.ScheduleId, json, null, token)
                .ConfigureAwait(false);
        }
    }

    private static readonly string[] TheaterProjection =
        ["uid", "schedule_id", "start_time", "end_time", "difficulty_id", "max_round_id", "heraldry", "medal_num"];

    private sealed class GachaRow
    {
        public string Uid { get; set; } = "";
        public string Id { get; set; } = "";
        public string Time { get; set; } = "";
        public string ItemId { get; set; } = "";
        public string? Name { get; set; }
        public string? ItemType { get; set; }
        public string? RankType { get; set; }
        public string? ScheduleId { get; set; }
        public string? IsUp { get; set; }
        public string GachaType { get; set; } = "";
        public string Count { get; set; } = "";
    }

    private sealed class SeasonRow
    {
        public string Uid { get; set; } = "";
        public string ScheduleId { get; set; } = "";
        public string? Value { get; set; }
    }
}
