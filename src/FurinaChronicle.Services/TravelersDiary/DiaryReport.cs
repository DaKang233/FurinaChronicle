// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using FurinaChronicle.Core.TravelersDiary;

namespace FurinaChronicle.Services.TravelersDiary;

public static class DiaryReport
{
    public static IReadOnlyList<DiarySource> GetMoraSources(DiaryMonth month) =>
        month.Entries.Where(x => x.Currency == DiaryCurrency.Mora)
            // A single provider category can have several award descriptions.
            // Keep them separate for display. Neither value identifies an individual award.
            .GroupBy(x => (x.ActionId, x.Action))
            .Select(g =>
            {
                long sum = g.Sum(e => e.Amount);
                return new DiarySource(g.Key.ActionId, g.Key.Action, sum,
                    (int)Math.Round(sum * 100m / month.Total.Mora, MidpointRounding.AwayFromZero));
            })
            .OrderByDescending(x => x.Amount).ThenBy(x => x.ActionId).ToArray();

    public static string ToMarkdown(DiaryMonth month, string archive, string account, string provider)
    {
        static string Escape(string value) => value.Replace("\\", "\\\\").Replace("|", "\\|")
            .Replace("\r", " ").Replace("\n", " ").Replace("<", "&lt;").Replace(">", "&gt;")
            .Replace("[", "\\[").Replace("]", "\\]");
        var text = new StringBuilder();
        bool fromStarward = month.StarwardImportedAt.HasValue;
        string origin = month.StarwardImportedAt is { } imported
            ? $"来源 Starward · 导入时间 {imported:O} · 统计日和原始采集时间未知"
            : $"来源 {provider} · 官方数据日期 {month.AsOf:yyyy-MM-dd} · 采集时间 {month.FetchedAt:O}";
        text.AppendLine($"# 旅行者札记 · {month.Year:D4}-{month.Month:D2}")
            .AppendLine().AppendLine($"档案 {Escape(archive)} · 账号 {Escape(account)}")
            .AppendLine().AppendLine(origin)
            .AppendLine().AppendLine(fromStarward
                ? "仅含来源数据库中已保存的收入。未记载的日期收入未知。明细保留原始当地时间。"
                : "仅含本月截至采集时可见的收入。明细时间为官方当地时间，未转换时区。")
            .AppendLine().AppendLine("| 统计 | 原石 | 摩拉 |").AppendLine("|---|---:|---:|")
            .AppendLine($"| 本月 | {month.Total.Primogems} | {month.Total.Mora} |")
            .AppendLine($"| 上月 | {month.Previous.Primogems} | {month.Previous.Mora} |")
            .AppendLine($"| {(fromStarward ? "环比" : "官方环比")} | {month.PrimogemsRate}% | {month.MoraRate}% |");
        if (month.IsCurrentMonth && month.Today is { } today && month.Yesterday is { } yesterday)
            text.AppendLine($"| 当日 | {today.Primogems} | {today.Mora} |")
                .AppendLine($"| 前日 | {yesterday.Primogems} | {yesterday.Mora} |");

        void Sources(string heading, IReadOnlyList<DiarySource> sources)
        {
            text.AppendLine().AppendLine("## " + heading).AppendLine()
                .AppendLine("| 来源编号 | 来源 | 数量 | 占比 |").AppendLine("|---:|---|---:|---:|");
            foreach (var s in sources)
                text.AppendLine($"| {s.ActionId} | {Escape(s.Action)} | {s.Amount} | {s.Percent}% |");
        }
        Sources(fromStarward ? "原石来源（Starward 保存的分类）" : "原石来源（官方分类）", month.Sources);
        Sources("摩拉来源（按明细在本地统计）", GetMoraSources(month));
        text.AppendLine().AppendLine($"## 全部收入明细（{month.Entries.Count} 条）").AppendLine()
            .AppendLine("| 时间 | 货币 | 来源编号 | 来源 | 数量 |").AppendLine("|---|---|---:|---|---:|");
        foreach (var item in month.Entries.OrderByDescending(x => x.Time))
        {
            string currency = item.Currency == DiaryCurrency.Primogems ? "原石" : "摩拉";
            text.AppendLine($"| {item.Time:yyyy-MM-dd HH:mm:ss} | {currency} | {item.ActionId} | {Escape(item.Action)} | {item.Amount} |");
        }
        return text.ToString();
    }
}
