// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.TravelersDiary;
using SQLite;

namespace FurinaChronicle.Infrastructure.ThirdParty;

public static partial class StarwardReader
{
    // sqlite3_column_int64 silently truncates REALs and converts malformed text to zero.
    // Only project integer or numeric text candidates, then parse the entire value below.
    private static string DiaryNumbers(params string[] columns) =>
        string.Join(", ", columns.Select(column => $"""
            CASE WHEN typeof({column}) = 'integer'
                   OR (typeof({column}) = 'text' AND length({column}) <= 32 AND instr({column}, char(0)) = 0)
                 THEN {column} END AS {column}
            """));

    private static bool TryMonthKey(string? uid, string? year, string? month, out MonthKey key)
    {
        key = default;
        if (!GameUidValidation.IsValidUid(uid) ||
            !int.TryParse(year, NumberStyles.None, CultureInfo.InvariantCulture, out int y) || y is < 2020 or > 9999 ||
            !int.TryParse(month, NumberStyles.None, CultureInfo.InvariantCulture, out int m) || m is < 1 or > 12)
            return false;
        key = new(uid!, y, m);
        return true;
    }

    private static bool ReadDiary(SQLiteConnection db, ThirdPartyBuffer output, bool allowLegacy, CancellationToken token)
    {
        const string summaryName = "TravelersDiaryMonthData";
        const string detailName = "TravelersDiaryAwardItem";
        string prefix = "Genshin";
        if (!output.HasTable(prefix + summaryName) && !output.HasTable(prefix + detailName))
        {
            if (!allowLegacy || (!output.HasTable(summaryName) && !output.HasTable(detailName))) return false;
            prefix = "";
        }
        if (!output.HasTable(prefix + summaryName, "Uid", "Year", "Month", "CurrentPrimogems", "CurrentMora",
                "LastPrimogems", "LastMora", "CurrentPrimogemsLevel", "PrimogemsChangeRate", "MoraChangeRate",
                "PrimogemsGroupBy") ||
            !output.HasTable(prefix + detailName, "Id", "Uid", "Year", "Month", "Type", "ActionId",
                "ActionName", "Time", "Number"))
        {
            output.Skip("Starward 札记缺少月报或逐笔明细表，无法核对收入。");
            return true;
        }

        // All table and column names come from fixed lists, never the source file.
        var months = new Dictionary<MonthKey, DiarySummaryRow>();
        var rejected = new HashSet<MonthKey>();
        foreach (var row in db.DeferredQuery<DiarySummaryRow>($"""
            SELECT {DiaryNumbers("Uid", "Year", "Month", "CurrentPrimogems", "CurrentMora", "LastPrimogems",
                "LastMora", "CurrentPrimogemsLevel", "PrimogemsChangeRate", "MoraChangeRate")}, PrimogemsGroupBy
            FROM {prefix}{summaryName}
            """))
        {
            token.ThrowIfCancellationRequested();
            if (!TryMonthKey(row.Uid, row.Year, row.Month, out var key))
            {
                output.Skip("Starward 札记月报的账号或年月无效。");
                continue;
            }
            if (!months.TryAdd(key, row)) rejected.Add(key);
        }

        // The source has no provider transaction ID. Preserve identical awards and use
        // Starward's insertion order to retain the original ordering for equal times.
        foreach (var row in db.DeferredQuery<DiaryDetailRow>($"""
            SELECT {DiaryNumbers("Uid", "Year", "Month", "Type", "ActionId", "Number")}, ActionName, Time
            FROM {prefix}{detailName} ORDER BY CAST(Type AS INTEGER), Time DESC, CAST(Id AS INTEGER)
            """))
        {
            token.ThrowIfCancellationRequested();
            if (!TryMonthKey(row.Uid, row.Year, row.Month, out var key))
            {
                output.Skip("Starward 札记明细的账号或年月无效。");
                continue;
            }
            if (rejected.Contains(key)) continue;
            if (!months.TryGetValue(key, out var summary) ||
                !int.TryParse(row.Type, NumberStyles.None, CultureInfo.InvariantCulture, out int type) || type is not (1 or 2) ||
                !int.TryParse(row.ActionId, NumberStyles.None, CultureInfo.InvariantCulture, out int action) ||
                !long.TryParse(row.Number, NumberStyles.None, CultureInfo.InvariantCulture, out long number) || number <= 0 ||
                string.IsNullOrWhiteSpace(row.ActionName) || !ParseTime(row.Time, out var time))
            {
                rejected.Add(key);
                continue;
            }
            summary.Entries.Add(new((DiaryCurrency)type, action, row.ActionName, number, time));
        }

        foreach (var (key, row) in months)
        {
            token.ThrowIfCancellationRequested();
            if (rejected.Contains(key)) continue;
            if (!long.TryParse(row.CurrentPrimogems, NumberStyles.None, CultureInfo.InvariantCulture, out long gems) ||
                !long.TryParse(row.CurrentMora, NumberStyles.None, CultureInfo.InvariantCulture, out long mora) ||
                !long.TryParse(row.LastPrimogems, NumberStyles.None, CultureInfo.InvariantCulture, out long lastGems) ||
                !long.TryParse(row.LastMora, NumberStyles.None, CultureInfo.InvariantCulture, out long lastMora) ||
                !int.TryParse(row.CurrentPrimogemsLevel, NumberStyles.None, CultureInfo.InvariantCulture, out int level) ||
                !int.TryParse(row.PrimogemsChangeRate, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int gemsRate) ||
                !int.TryParse(row.MoraChangeRate, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int moraRate) ||
                !TryReadSources(row.PrimogemsGroupBy, out var sources))
            {
                rejected.Add(key);
                continue;
            }
            var month = DiaryMonth.FromStarward(key.Year, key.Month, new(gems, mora), new(lastGems, lastMora),
                level, gemsRate, moraRate, sources, row.Entries, output.ImportedAt);
            if (month.IsComplete()) output.Diary(key.Uid, month);
            else rejected.Add(key);
        }

        if (rejected.Count > 0)
            output.Skip("Starward 札记月份重复、明细无效或原石分类及逐笔收入与月报不符，已跳过整月。", rejected.Count);
        return true;
    }

    private static bool TryReadSources(string? json, out List<DiarySource> result)
    {
        result = [];
        if (string.IsNullOrWhiteSpace(json) || json.Length > 65536) return false;
        try
        {
            using var document = JsonDocument.Parse(json, JsonOptions);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return false;
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object ||
                    !item.TryGetProperty("action_id", out var actionId) || actionId.ValueKind != JsonValueKind.Number ||
                    !actionId.TryGetInt32(out int id) ||
                    !item.TryGetProperty("action", out var action) || action.ValueKind != JsonValueKind.String ||
                    !item.TryGetProperty("num", out var num) || num.ValueKind != JsonValueKind.Number ||
                    !num.TryGetInt64(out long amount) ||
                    !item.TryGetProperty("percent", out var percent) || percent.ValueKind != JsonValueKind.Number ||
                    !percent.TryGetInt32(out int percentage)) return false;
                result.Add(new(id, action.GetString()!, amount, percentage));
            }
            return true;
        }
        catch (JsonException) { return false; }
    }

    private readonly record struct MonthKey(string Uid, int Year, int Month);

    private sealed class DiarySummaryRow
    {
        public string? Uid { get; set; }
        public string? Year { get; set; }
        public string? Month { get; set; }
        public string? CurrentPrimogems { get; set; }
        public string? CurrentMora { get; set; }
        public string? LastPrimogems { get; set; }
        public string? LastMora { get; set; }
        public string? CurrentPrimogemsLevel { get; set; }
        public string? PrimogemsChangeRate { get; set; }
        public string? MoraChangeRate { get; set; }
        public string? PrimogemsGroupBy { get; set; }
        [Ignore] public List<DiaryEntry> Entries { get; } = [];
    }

    private sealed class DiaryDetailRow
    {
        public string? Uid { get; set; }
        public string? Year { get; set; }
        public string? Month { get; set; }
        public string? Type { get; set; }
        public string? ActionId { get; set; }
        public string? ActionName { get; set; }
        public string Time { get; set; } = "";
        public string? Number { get; set; }
    }
}
