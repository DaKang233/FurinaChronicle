// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Services.Archives;

namespace FurinaChronicle.Presentation.History;

public sealed record AchievementGroup(int? Id, string Name, int Completed, int Total)
{
    public string? Icon { get; init; }
    public string Label => $"{Name}   {Completed:N0} / {Total:N0}";
    public double Progress => Total == 0 ? 0 : (double)Completed / Total;
}

public sealed record AchievementRow(AchievementDefinition Definition, AchievementRecord? Record)
{
    public int Id => Definition.Id;
    public string Name => Definition.Name;
    public string SeriesName => Definition.SeriesName;
    public string Description => Definition.Description;
    public bool? IsHidden => Definition.IsHidden;
    public bool? IsDailyQuest => Definition.IsDailyQuest;
    public string Version => Definition.Version ?? "";
    public bool IsRecorded => Record is not null;
    public bool IsCompleted => Record?.IsCompleted == true;
    public bool IsRewardTaken => Record?.Status == AchievementStatus.RewardTaken;
    public int EditStatus => IsRewardTaken ? 3 : IsCompleted ? 2 : 1;
    public string EditCurrent => (Record?.Current ?? 0).ToString(CultureInfo.InvariantCulture);
    public string EditTime => Record?.CompletedAt is null ? "" : TimeText;
    public string RewardText => Definition.Primogems?.ToString(CultureInfo.InvariantCulture) ?? "—";
    public string StatusText => Record?.Status switch
    {
        AchievementStatus.Invalid => "无效状态",
        AchievementStatus.Unfinished => "未完成",
        AchievementStatus.Finished => "已完成",
        AchievementStatus.RewardTaken => "已领取",
        _ => "未记录",
    };
    public string ProgressText => Definition.Target is int goal
        ? $"{Record?.Current.ToString(CultureInfo.InvariantCulture) ?? "—"} / {goal}"
        : Record?.Current.ToString(CultureInfo.InvariantCulture) ?? "—";
    public string TimeText => Record?.CompletedAt is { } time
        ? time.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
        : IsCompleted ? "完成时间未知" : "";
    public string SourceText => Record?.Origin switch
    {
        DataOrigin.LocalCollector => $"Yae {Record.CollectorVersion} · 原神 {Record.GameVersion}",
        DataOrigin.StandardImport => "UIAF 导入",
        DataOrigin.UserEntered => "手动记录",
        _ => "",
    };
}

public sealed class AchievementState(
    GetPlayerArchives archives,
    GetGameAccounts accounts,
    IAchievementStore store,
    AchievementCatalog catalog)
{
    public static string[] StatusLabels { get; } =
        ["全部状态", "已完成（含已领取）", "已完成（领取未标记）", "已领取", "未完成", "未记录", "已记录", "隐藏成就", "每日委托", "手动记录"];
    private const int UnknownGroup = -1;
    private GameAccount? account;
    private int generation;
    private string search = "";
    private int status;
    private IReadOnlyList<AchievementRow> all = [];
    private IReadOnlyList<AchievementRecord> records = [];

    public IReadOnlyList<HistoryChoice> Archives { get; private set; } = [];
    public IReadOnlyList<HistoryChoice> Accounts { get; private set; } = [];
    public Guid? SelectedArchiveId { get; private set; }
    public Guid? SelectedAccountId => account?.Id;
    public string? GameBiz => account?.RoleIdentity?.NaturalIdentity.GameBiz;
    public bool HasAccount => GameBiz is GenshinGameRoleIdentity.MainlandGameBiz or GenshinGameRoleIdentity.GlobalGameBiz;
    public bool HasRecords => records.Count > 0;
    public int RecordedCount => records.Count;
    public int CompletedCount => records.Count(r => r.IsCompleted);
    public int RewardTakenCount => records.Count(r => r.Status == AchievementStatus.RewardTaken);
    public string Summary { get; private set; } = "";
    public string StatusText { get; private set; } = "";
    public IReadOnlyList<AchievementGroup> Groups { get; private set; } = [];
    public int? SelectedGroup { get; private set; }
    public IReadOnlyList<AchievementRow> Rows { get; private set; } = [];

    public Task EnterAsync(CancellationToken token = default) => LoadAsync(SelectedArchiveId, SelectedAccountId, token);
    public Task SelectArchiveAsync(Guid id, CancellationToken token = default) => LoadAsync(id, null, token);
    public Task SelectAccountAsync(Guid id, CancellationToken token = default) => LoadAsync(SelectedArchiveId, id, token);

    private async Task LoadAsync(Guid? archiveId, Guid? accountId, CancellationToken token)
    {
        int request = ++generation;
        var list = await archives.ExecuteAsync(token);
        var archive = list.FirstOrDefault(a => a.Id == archiveId) ?? list.FirstOrDefault();
        IReadOnlyList<GameAccount> copies = archive is null ? [] : await accounts.ExecuteAsync(archive.Id, token);
        var selected = copies.FirstOrDefault(a => a.Id == accountId)
            ?? copies.FirstOrDefault(a => a.RoleIdentity is not null) ?? copies.FirstOrDefault();
        IReadOnlyList<AchievementRecord> data = selected?.RoleIdentity is null
            ? [] : await store.ReadAsync(selected.Id, token);
        token.ThrowIfCancellationRequested();
        if (generation != request) return;
        Archives = list.Select(a => new HistoryChoice(a.Id, HistoryLabels.ArchiveChoice(a))).ToArray();
        Accounts = copies.Select(a => new HistoryChoice(a.Id, HistoryLabels.AccountLabel(a))).ToArray();
        SelectedArchiveId = archive?.Id;
        account = selected;
        records = data;
        Rebuild();
    }

    private void Rebuild()
    {
        var index = records.ToDictionary(item => item.Id);
        var rows = new List<AchievementRow>(catalog.Entries.Count);
        foreach (var def in catalog.Entries)
        {
            index.Remove(def.Id, out var saved);
            rows.Add(new(def, saved));
        }
        foreach (var other in index.Values.OrderBy(r => r.Id)) rows.Add(new(catalog.Resolve(other.Id), other));
        all = rows;
        int completed = rows.Count(row => row.IsCompleted);
        Groups = [new(null, "全部系列", completed, rows.Count),
            .. rows.GroupBy(r => r.Definition.SeriesId ?? UnknownGroup)
                .Select(g => new AchievementGroup(g.Key, g.First().SeriesName, g.Count(r => r.IsCompleted), g.Count())
                    { Icon = g.First().Definition.Series?.Icon })];
        Summary = $"已完成 {completed:N0} / {rows.Count:N0}   ·   已领取 {rows.Count(r => r.IsRewardTaken):N0}   ·   " +
            $"未记录 {rows.Count - records.Count:N0}";
        StatusText = !HasAccount ? "请先在档案中添加原神账号并补全 UID 和服务器。" :
            !HasRecords ? "尚无成就记录。可导入 UIAF 查看进度。" :
            $"已记录 {records.Count:N0} 项。未记录不代表未完成。时间按 UTC+8 显示。";
        Filter(SelectedGroup, search, status);
    }

    public void Filter(int? group, string query, int filter)
    {
        SelectedGroup = Groups.Any(g => g.Id == group) ? group : null;
        search = query.Trim();
        status = filter;
        Rows = !HasAccount ? [] : all.Where(r =>
            (SelectedGroup is null || (r.Definition.SeriesId ?? UnknownGroup) == SelectedGroup) &&
            (search.Length == 0 || r.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                r.Description.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                r.SeriesName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                r.Id.ToString(CultureInfo.InvariantCulture).Contains(search, StringComparison.Ordinal)) &&
            (status switch
            {
                1 => r.IsCompleted,
                2 => r.Record?.Status == AchievementStatus.Finished,
                3 => r.IsRewardTaken,
                4 => r.Record?.Status == AchievementStatus.Unfinished,
                5 => !r.IsRecorded,
                6 => r.IsRecorded,
                7 => r.IsHidden == true,
                8 => r.IsDailyQuest == true,
                9 => r.Record?.Origin == DataOrigin.UserEntered,
                _ => true,
            })).ToArray();
    }

    private string TargetLabel => $"{Archives.First(a => a.Id == SelectedArchiveId).Label} · {HistoryLabels.AccountLabel(account!)}";

    public string EditTarget => HasAccount ? TargetLabel : "";

    public AchievementPlan PreviewEdit(AchievementRow row, int status, string current, string completedAt)
    {
        if (!HasAccount || !all.Any(item => ReferenceEquals(row, item)))
            throw new InvalidDataException("成就或目标账号已切换，请重新打开编辑。");
        if (status is < 1 or > 3) throw new InvalidDataException("请选择完成状态。");
        if (!uint.TryParse(current.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out uint value))
            throw new InvalidDataException("进度应为 0 至 4294967295 之间的整数。");
        DateTimeOffset? time = null;
        var now = DateTimeOffset.UtcNow;
        if (status != 1 && !string.IsNullOrWhiteSpace(completedAt))
        {
            if (!DateTimeOffset.TryParseExact(completedAt.Trim() + " +08:00", "yyyy-MM-dd HH:mm:ss zzz",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                date <= DateTimeOffset.UnixEpoch || date > now)
                throw new InvalidDataException("请输入有效的完成时间（UTC+8，yyyy-MM-dd HH:mm:ss），不能晚于现在，也可留空。");
            time = date;
        }
        return AchievementPlan.PrepareEdit(account!, TargetLabel, records,
            new(row.Id, value, (AchievementStatus)status, time, now, DataOrigin.UserEntered));
    }

    public Task<AchievementPlan> PreviewAsync(byte[] utf8, CancellationToken token = default) =>
        PrepareAsync(utf8, null, token);

    public Task<AchievementPlan> PreviewCaptureAsync(AchievementCapture capture, CancellationToken token = default) =>
        PrepareAsync(capture.Uiaf, capture, token);

    private async Task<AchievementPlan> PrepareAsync(byte[] input, AchievementCapture? capture, CancellationToken token)
    {
        if (!HasAccount) throw new InvalidOperationException("请先选择游戏账号。");
        int request = generation;
        var plan = await AchievementPlan.PrepareAsync(store, account!, TargetLabel, input, DateTimeOffset.UtcNow, token, capture);
        if (request != generation) throw new InvalidOperationException("目标账号已切换，请重新导入。");
        return plan;
    }

    public async Task<string> ApplyAsync(AchievementPlan plan, CancellationToken token = default)
    {
        if (SelectedArchiveId != plan.ArchiveId || SelectedAccountId != plan.AccountId ||
            account?.RoleIdentity?.NaturalIdentity != plan.Role)
            throw new InvalidOperationException("预览后的目标已改变，请重新导入。");
        if (!plan.CanApply) return "没有需要写入的成就记录。";
        int request = generation;
        // The store rechecks this entire baseline in its transaction. A second read after
        // commit could fail or select a different account. Publish the exact accepted set.
        var merged = plan.Baseline.ToDictionary(row => row.Id);
        foreach (var change in plan.Changes) merged[change.After.Id] = change.After;
        var snapshot = merged.Values.OrderBy(row => row.Id).ToArray();
        await store.ApplyAsync(plan, token);
        string result = plan.Origin == DataOrigin.UserEntered ? "已保存手动记录。" :
            $"已新增 {plan.Added} 项，更新 {plan.Updated} 项，保留 {plan.Conflicts.Count} 项冲突。";
        if (request != generation) return result;
        records = snapshot;
        try { Rebuild(); }
        catch (Exception)
        {
            records = [];
            all = Rows = [];
            Groups = [];
            StatusText = "数据已保存，请重新载入页面。";
            return result + " " + StatusText;
        }
        return result;
    }

    public byte[] ExportUiaf(string appVersion) =>
        UiafCodec.Write(records, appVersion, DateTimeOffset.UtcNow);

    public string ExportMarkdown()
    {
        if (!HasAccount) throw new InvalidOperationException("请先选择游戏账号。");
        var output = new StringBuilder("# 原神成就记录\n\n")
            .AppendLine(Cell(TargetLabel)).AppendLine().AppendLine(Summary).AppendLine()
            .AppendLine("仅列出已记录的成就，时间按 UTC+8 显示。原石为目录奖励值。");
        foreach (var group in all.Where(row => row.IsRecorded).GroupBy(row => row.SeriesName))
        {
            output.AppendLine().Append("## ").AppendLine(Cell(group.Key)).AppendLine()
                .AppendLine("| ID | 成就 | 描述 | 状态 | 进度 | 原石 | 完成时间 | 来源 |")
                .AppendLine("|---:|---|---|---|---:|---:|---|---|");
            foreach (var row in group)
                output.AppendLine($"| {row.Id} | {Cell(row.Name)} | {Cell(row.Description)} | {row.StatusText} | {row.ProgressText} | {row.RewardText} | {row.TimeText} | {Cell(row.SourceText)} |");
        }
        return output.ToString();
    }

    private static string Cell(string value) => value.Replace("\\", "\\\\").Replace("|", "\\|")
        .Replace("[", "\\[").Replace("]", "\\]").Replace("&", "&amp;")
        .Replace("<", "&lt;").Replace(">", "&gt;").ReplaceLineEndings(" ");
}
