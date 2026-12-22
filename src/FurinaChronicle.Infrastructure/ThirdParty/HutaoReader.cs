// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Records;
using SQLite;

namespace FurinaChronicle.Infrastructure.ThirdParty;

/// <summary>Reads the shared Snap.Hutao and Snap.Hutao.Remastered gameplay schema from a private copy.</summary>
public static class HutaoReader
{
    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd HH:mm:ss.FFFFFFFzzz", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"
    ];

    public static IEnumerable<string> DetectPaths()
    {
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(documents))
        {
            foreach (string folder in new[] { "Hutao", "HutaoCanary", "HutaoAlpha" })
                yield return Path.Combine(documents, folder, "Userdata.db");
        }
        if (string.IsNullOrEmpty(local)) yield break;
        yield return Path.Combine(local, "SnapHutaoRemastered", "Userdata.db");

        string packages = Path.Combine(local, "Packages");
        if (!Directory.Exists(packages)) yield break;
        foreach (string family in new[]
        {
            "60568DGPStudio.SnapHutao_*",
            "E8B6E2B3-D2A0-4435-A81D-2A16AAF405C8_*",
            "E8B6E2B3-D2A0-4435-A81D-2A16AAF405C7_*"
        })
        {
            string[] installed;
            try { installed = Directory.GetDirectories(packages, family); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (string folder in installed)
                yield return Path.Combine(folder, "LocalState", "Hutao", "Userdata.db");
        }
    }

    public static async Task<bool> ReadAsync(SQLiteConnection db, ThirdPartyBuffer output, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool gacha = output.HasTable("gacha_archives", "InnerId", "Uid") &&
            output.HasTable("gacha_items", "ArchiveId", "GachaType", "Id", "ItemId", "QueryType", "Time");
        bool odes = output.HasTable("gacha_archives", "InnerId", "Uid") &&
            output.HasTable("beyond_gacha_items", "ArchiveId", "GachaType", "Id", "ItemId");
        bool achievements = output.HasTable("achievement_archives", "InnerId", "Name") &&
            output.HasTable("achievements", "ArchiveId", "Id", "Current", "Status", "Time");
        if (gacha) ReadGacha(db, output, token);
        if (odes) ReadOdes(db, output, token);
        if (achievements) ReadAchievements(db, output, token);

        bool found = gacha || odes || achievements;
        foreach (var (table, column, mode) in new[]
        {
            ("spiral_abysses", "SpiralAbyss", ChallengeMode.SpiralAbyss),
            ("role_combats", "RoleCombatData", ChallengeMode.ImaginariumTheater),
            ("hard_challenges", "HardChallengeData", ChallengeMode.StygianOnslaught)
        })
        {
            if (!output.HasTable(table, "Uid", "ScheduleId", column)) continue;
            found = true;
            // Identifiers above are constants. Do not materialize oversized JSON in managed memory.
            string query = $"""
                SELECT Uid, ScheduleId,
                       CASE WHEN typeof({column}) = 'text' AND length(CAST({column} AS BLOB)) <= 2097152
                            THEN {column} END AS Payload
                FROM {table} ORDER BY Uid, ScheduleId
                """;
            foreach (var row in db.DeferredQuery<ChallengeRow>(query))
            {
                token.ThrowIfCancellationRequested();
                // Hutao stores battle times, but no timestamp for the observation itself.
                await ThirdPartyChallengeReader.ReadAsync(output, row.Uid, mode, row.ScheduleId,
                    row.Payload ?? "", null, token).ConfigureAwait(false);
            }
        }

        // Hutao only queries the diary online. No local diary data can be inferred from its caches.
        return found;
    }

    private static void ReadGacha(SQLiteConnection db, ThirdPartyBuffer output, CancellationToken token)
    {
        const string query = """
            SELECT a.Uid, g.Id, g.GachaType, g.QueryType, g.ItemId, g.Time
            FROM gacha_items g LEFT JOIN gacha_archives a ON g.ArchiveId = a.InnerId
            ORDER BY a.Uid, g.Id
            """;
        foreach (var row in db.DeferredQuery<GachaRow>(query))
        {
            token.ThrowIfCancellationRequested();
            if (!GameUidValidation.IsValidUid(row.Uid) || !TryReadTime(row.Time, out var time) || time.Year < 2020 ||
                row.GachaType is not ("100" or "200" or "301" or "302" or "400" or "500") ||
                row.QueryType != (row.GachaType == "400" ? "301" : row.GachaType) ||
                string.IsNullOrEmpty(row.ItemId) || !row.ItemId.All(char.IsAsciiDigit))
            {
                output.Skip("胡桃抽卡记录的账号、物品、卡池或时间无效");
                continue;
            }
            output.Gacha(row.Uid, new GachaRecord(Guid.Empty, row.Id, null, null, time)
            {
                ItemId = row.ItemId,
                GachaType = row.GachaType,
                UigfGachaType = row.QueryType
            });
        }
    }

    // Snap.Hutao.Remastered ea77a793b restored the region-offset callback on 2026-07-29.
    // Older rows can also come from a valid UTC import, so the preview offers an opt-out.
    private static readonly DateTimeOffset OdeOffsetFix = new(2026, 7, 29, 0, 0, 0, TimeSpan.Zero);

    internal static bool HasLegacyOdeTime(GachaRecord record) =>
        record.System == GachaSystem.Ode && record.Provenance.Source?.Provider == "hutao" &&
        record.Time.Offset == TimeSpan.Zero && record.Time < OdeOffsetFix;

    private static void ReadOdes(SQLiteConnection db, ThirdPartyBuffer output, CancellationToken token)
    {
        if (!output.HasTable("beyond_gacha_items", "QueryType", "Time", "ScheduleId"))
        {
            output.Skip("胡桃颂愿记录表缺少卡池、时间或期次列",
                db.ExecuteScalar<int>("SELECT COUNT(*) FROM beyond_gacha_items"));
            return;
        }
        string flag = output.HasTable("beyond_gacha_items", "IsUp") ? "g.IsUp" : "NULL";
        string query = $"""
            SELECT a.Uid, g.Id, g.GachaType, g.QueryType, g.ItemId, g.Time, g.ScheduleId, {flag} AS IsUp
            FROM beyond_gacha_items g LEFT JOIN gacha_archives a ON g.ArchiveId = a.InnerId
            ORDER BY a.Uid, g.Id
            """;
        foreach (var row in db.DeferredQuery<GachaRow>(query))
        {
            token.ThrowIfCancellationRequested();
            if (!TryReadTime(row.Time, out var time))
            {
                output.Skip("胡桃颂愿记录时间或时区无效");
                continue;
            }
            output.Ode(row.Uid, new GachaRecord(Guid.Empty, row.Id, null, null, time)
            {
                ItemId = row.ItemId, GachaType = row.GachaType, UigfGachaType = row.QueryType,
                ScheduleId = row.ScheduleId,
            }, row.IsUp);
        }
    }

    private static void ReadAchievements(SQLiteConnection db, ThirdPartyBuffer output, CancellationToken token)
    {
        int orphans = db.ExecuteScalar<int>("""
            SELECT COUNT(*) FROM achievements a
            LEFT JOIN achievement_archives p ON p.InnerId = a.ArchiveId
            WHERE p.InnerId IS NULL
            """);
        output.Skip("胡桃成就记录缺少所属档案", orphans);
        const string query = """
            SELECT Id, Current, Status, Time FROM achievements WHERE ArchiveId = ? ORDER BY Id
            """;
        int ordinal = 0;
        foreach (var archive in db.DeferredQuery<ArchiveRow>(
            "SELECT InnerId, substr(Name, 1, 80) AS Name FROM achievement_archives ORDER BY InnerId"))
        {
            token.ThrowIfCancellationRequested();
            ordinal++;
            if (!Guid.TryParse(archive.InnerId, out var id) || id == Guid.Empty)
            {
                output.Skip("胡桃成就档案标识无效");
                continue;
            }

            var records = new List<AchievementRecord>();
            foreach (var row in db.DeferredQuery<AchievementRow>(query, archive.InnerId))
            {
                token.ThrowIfCancellationRequested();
                if (!int.TryParse(row.Id, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ||
                    !uint.TryParse(row.Current, NumberStyles.None, CultureInfo.InvariantCulture, out uint current) ||
                    !int.TryParse(row.Status, NumberStyles.None, CultureInfo.InvariantCulture, out int status) ||
                    !TryReadTime(row.Time, out var time))
                {
                    output.Skip("胡桃成就编号、进度、状态或时间无效");
                    continue;
                }

                long timestamp = time.ToUnixTimeSeconds();
                DateTimeOffset? completed = time == DateTimeOffset.MinValue || timestamp is 0 or 253402271999L
                    ? null : DateTimeOffset.FromUnixTimeSeconds(timestamp);
                // Untouched Hutao catalog placeholders have no status, progress or timestamp.
                if (status == 0 && current == 0 && completed is null) continue;
                var record = new AchievementRecord(number, current, (AchievementStatus)status,
                    completed, output.ImportedAt, DataOrigin.StandardImport);
                if (!record.IsValid())
                {
                    output.Skip("胡桃成就编号、进度、状态或时间无效");
                    continue;
                }
                records.Add(record);
                if (records.Count > 500000) throw new InvalidDataException("胡桃单个成就档案过大。");
            }

            // An achievement archive is named by the player and has no verified UID, even for numeric names.
            string name = string.IsNullOrWhiteSpace(archive.Name) ? "未命名" : archive.Name.Trim();
            output.Achievements(id.ToString("D"), $"胡桃成就 {ordinal} · {name}", null, records);
        }
    }

    private static bool TryReadTime(string value, out DateTimeOffset time) =>
        DateTimeOffset.TryParseExact(value, DateFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out time);

    private sealed class GachaRow
    {
        public string Uid { get; set; } = "";
        public string Id { get; set; } = "";
        public string ItemId { get; set; } = "";
        public string GachaType { get; set; } = "";
        public string QueryType { get; set; } = "";
        public string? ScheduleId { get; set; }
        public string? IsUp { get; set; }
        public string Time { get; set; } = "";
    }

    private sealed class ArchiveRow
    {
        public string InnerId { get; set; } = "";
        public string Name { get; set; } = "";
    }

    private sealed class AchievementRow
    {
        public string Id { get; set; } = "";
        public string Current { get; set; } = "";
        public string Status { get; set; } = "";
        public string Time { get; set; } = "";
    }

    private sealed class ChallengeRow
    {
        public string Uid { get; set; } = "";
        public string ScheduleId { get; set; } = "";
        public string? Payload { get; set; }
    }
}
