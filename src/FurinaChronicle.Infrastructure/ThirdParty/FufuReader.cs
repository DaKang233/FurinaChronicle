// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Records;
using SQLite;

namespace FurinaChronicle.Infrastructure.ThirdParty;

/// <summary>FufuLauncher stores its three kinds of history in separate databases.</summary>
public static class FufuReader
{
    public static IEnumerable<string> DetectPaths()
    {
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FufuLauncher");
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine(root, "Data") };
        if (documents.Length > 0) directories.Add(Path.Combine(documents, "fufu"));
        if (CustomDirectory(Path.Combine(root, "Settings", "paths.json")) is { } custom)
            directories.Add(custom);

        foreach (string directory in directories)
        {
            foreach (string name in new[] { "metadata.db", "achievements.db", "cycle_challenge.db" })
            {
                string path = Path.Combine(directory, name);
                if (File.Exists(path)) yield return path;
            }
            string[] archives;
            try
            {
                archives = Directory.EnumerateFiles(Path.Combine(directory, "archives"), "*.db")
                    .Take(100).ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (string archive in archives) yield return archive;
        }
    }

    private static string? CustomDirectory(string path)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 16 * 1024) return null;
            using var config = JsonDocument.Parse(File.ReadAllText(path),
                new JsonDocumentOptions { MaxDepth = 4, AllowDuplicateProperties = false });
            if (config.RootElement.ValueKind != JsonValueKind.Object ||
                !config.RootElement.TryGetProperty("DataDir", out var value) ||
                value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 2 } directory ||
                !Path.IsPathFullyQualified(directory) || directory[1] != ':') return null;
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    public static async Task<bool> ReadAsync(SQLiteConnection db, ThirdPartyBuffer output, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool gacha = output.HasTable("GachaLogs", "Id", "Uid", "GachaType", "ItemId", "Count", "Time",
            "Name", "Lang", "ItemType", "RankType");
        bool achievements = output.HasTable("Achievements", "Uid", "Id", "IsCompleted", "CurrentProgress",
            "MaxProgress", "CompletionTimestamp");
        bool challenges = output.HasTable("CycleChallengeRecord", "Uid", "Mode", "ScheduleId", "Summary",
            "Payload", "FetchedAt");
        if (gacha) ReadGacha(db, output, token);
        if (achievements) ReadAchievements(db, output, token);
        if (challenges) await ReadChallengesAsync(db, output, token);
        return gacha || achievements || challenges;
    }

    private static void ReadGacha(SQLiteConnection db, ThirdPartyBuffer output, CancellationToken token)
    {
        foreach (var row in db.DeferredQuery<GachaRow>("""
            SELECT Id, Uid, GachaType, ItemId, "Count", Time, Name, ItemType, RankType FROM GachaLogs
            """))
        {
            token.ThrowIfCancellationRequested();
            if (!GameUidValidation.IsValidUid(row.Uid) || !NumericId(row.Id) || !NumericId(row.ItemId) ||
                row.Name is { Length: > 128 } || row.ItemType is { Length: > 64 } ||
                !DateTime.TryParseExact(row.Time, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var time) || time.Year is < 2020 or 9999 ||
                !int.TryParse(string.IsNullOrWhiteSpace(row.Count) ? "1" : row.Count,
                    NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count != 1)
            {
                output.Skip("FufuLauncher 抽卡记录的账号、编号、祈愿类型、时间或数量无效");
                continue;
            }

            int? rank = null;
            if (!string.IsNullOrWhiteSpace(row.RankType))
            {
                if (row.RankType is not ("3" or "4" or "5"))
                {
                    output.Skip("FufuLauncher 抽卡记录的星级无效");
                    continue;
                }
                rank = row.RankType[0] - '0';
            }

            // Fufu stores server wall time. Neither the PC timezone nor daylight saving applies.
            int offset = GameServerRegionResolver.Resolve(row.Uid) switch
            {
                GameServerRegion.America => -5,
                GameServerRegion.Europe => 1,
                _ => 8
            };
            output.Gacha(row.Uid, new GachaRecord(Guid.Empty, row.Id,
                string.IsNullOrWhiteSpace(row.Name) ? null : row.Name, rank,
                new DateTimeOffset(time, TimeSpan.FromHours(offset)))
            {
                ItemId = row.ItemId,
                ItemType = string.IsNullOrWhiteSpace(row.ItemType) ? null : row.ItemType,
                Count = count,
                GachaType = row.GachaType
            });
        }
    }

    private static bool NumericId(string? value) =>
        value is { Length: > 0 and <= 19 } && value[0] != '0' && value.All(char.IsAsciiDigit);

    private static void ReadAchievements(SQLiteConnection db, ThirdPartyBuffer output, CancellationToken token)
    {
        // Uid is the auto-increment primary key of a catalog entry, never a game account.
        var records = new List<AchievementRecord>();
        foreach (var row in db.DeferredQuery<AchievementRow>("""
            SELECT Id, IsCompleted, CurrentProgress, MaxProgress, CompletionTimestamp FROM Achievements
            """))
        {
            token.ThrowIfCancellationRequested();
            if (!int.TryParse(row.Id, NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id < 1 ||
                row.IsCompleted is not ("0" or "1") ||
                !uint.TryParse(row.CurrentProgress, NumberStyles.None, CultureInfo.InvariantCulture, out uint current) ||
                !uint.TryParse(row.MaxProgress, NumberStyles.None, CultureInfo.InvariantCulture, out uint target) ||
                !long.TryParse(row.CompletionTimestamp, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds) ||
                seconds > 253402271999L)
            {
                output.Skip("FufuLauncher 成就编号、进度或时间无效");
                continue;
            }
            bool completed = row.IsCompleted == "1" || (target > 0 && current >= target);
            if (!completed && current == 0 && seconds is 0 or 253402271999L)
            {
                output.Skip("FufuLauncher 成就目录项没有玩家进度");
                continue;
            }

            // Fufu collapses UIAF statuses 2 and 3 into the same completed flag.
            var record = new AchievementRecord(id, current,
                completed ? AchievementStatus.Finished : AchievementStatus.Unfinished,
                seconds is 0 or 253402271999L ? null : DateTimeOffset.FromUnixTimeSeconds(seconds),
                output.ImportedAt, DataOrigin.StandardImport);
            if (!record.IsValid()) output.Skip("FufuLauncher 成就状态与时间不一致");
            else records.Add(record);
        }
        if (records.Count != 0)
            output.Achievements("fufu:achievements", "FufuLauncher 成就档案（需分配账号）", null, records);
    }

    private static async Task ReadChallengesAsync(SQLiteConnection db, ThirdPartyBuffer output, CancellationToken token)
    {
        foreach (var row in db.DeferredQuery<ChallengeRow>("""
            SELECT Uid, Mode, ScheduleId, Summary, Payload, FetchedAt FROM CycleChallengeRecord
            """))
        {
            token.ThrowIfCancellationRequested();
            ChallengeMode mode = row.Mode switch
            {
                "0" => ChallengeMode.SpiralAbyss,
                "1" => ChallengeMode.ImaginariumTheater,
                "2" => ChallengeMode.StygianOnslaught,
                _ => default
            };
            DateTimeOffset? observedAt = null;
            if (!string.IsNullOrWhiteSpace(row.FetchedAt))
            {
                if (!(row.FetchedAt.EndsWith('Z') || row.FetchedAt is { Length: >= 6 } && row.FetchedAt[^6] is '+' or '-') ||
                    !DateTimeOffset.TryParseExact(row.FetchedAt, "O", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var fetched) || fetched <= DateTimeOffset.UnixEpoch)
                {
                    output.Skip("FufuLauncher 挑战记录的采集时间无效");
                    continue;
                }
                observedAt = fetched;
            }

            if (row.Summary is { Length: > 0 })
            {
                try
                {
                    using var summary = JsonDocument.Parse(row.Summary,
                        new JsonDocumentOptions { MaxDepth = 8, AllowDuplicateProperties = false });
                    if (summary.RootElement.ValueKind != JsonValueKind.Object ||
                        summary.RootElement.TryGetProperty("is_unlock", out var unlocked) &&
                        unlocked.ValueKind != JsonValueKind.True)
                    {
                        output.Skip("FufuLauncher 挑战记录未解锁或摘要无效");
                        continue;
                    }
                }
                catch (JsonException)
                {
                    output.Skip("FufuLauncher 挑战摘要不是有效的 JSON");
                    continue;
                }
            }

            await ThirdPartyChallengeReader.ReadAsync(output, row.Uid, mode, row.ScheduleId,
                row.Payload, observedAt, token);
        }
    }

    private sealed class GachaRow
    {
        public string Id { get; set; } = "";
        public string Uid { get; set; } = "";
        public string GachaType { get; set; } = "";
        public string ItemId { get; set; } = "";
        public string? Count { get; set; }
        public string? Time { get; set; }
        public string? Name { get; set; }
        public string? ItemType { get; set; }
        public string? RankType { get; set; }
    }

    private sealed class AchievementRow
    {
        public string Id { get; set; } = "";
        public string IsCompleted { get; set; } = "";
        public string CurrentProgress { get; set; } = "";
        public string MaxProgress { get; set; } = "";
        public string CompletionTimestamp { get; set; } = "";
    }

    private sealed class ChallengeRow
    {
        public string Uid { get; set; } = "";
        public string Mode { get; set; } = "";
        public string ScheduleId { get; set; } = "";
        public string? Summary { get; set; }
        public string Payload { get; set; } = "";
        public string? FetchedAt { get; set; }
    }
}
