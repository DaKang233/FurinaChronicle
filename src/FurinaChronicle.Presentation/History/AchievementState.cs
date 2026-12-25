// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Services.Archives;
using static FurinaChronicle.Presentation.Localization.AppLanguage;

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
    public string Name => DisplayName(Definition);
    public string SeriesName => Definition.Series is { } series
        ? Localize(series.Name, series.LocalizedNames) : Text("Unknown series");
    public string Description => Localize(Definition.Description, Definition.LocalizedDescriptions);
    public bool? IsHidden => Definition.IsHidden;
    public bool? IsDailyQuest => Definition.IsDailyQuest;
    public string Version => Definition.Version ?? "";
    public bool IsRecorded => Record is not null;
    public bool IsCompleted => Record?.IsCompleted == true;
    public bool IsRewardTaken => Record?.Status == AchievementStatus.RewardTaken;
    public int EditIndex => Math.Max(0, AchievementOptions.EditIndex(Record?.Status));
    public int EditStatus => (int)AchievementOptions.EditStatusAt(EditIndex);
    public string EditCurrent => (Record?.Current ?? 0).ToString(CultureInfo.InvariantCulture);
    public string EditTime => Record?.CompletedAt is null ? "" : TimeText;
    public string RewardText => Definition.Primogems?.ToString(CultureInfo.InvariantCulture) ?? "—";
    public string StatusText => AchievementOptions.StatusLabel(Record?.Status);
    public string ProgressText => Definition.Target is int goal
        ? $"{Record?.Current.ToString(CultureInfo.InvariantCulture) ?? "—"} / {goal}"
        : Record?.Current.ToString(CultureInfo.InvariantCulture) ?? "—";
    public string TimeText => Record?.CompletedAt is { } time
        ? time.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
        : IsCompleted ? Text("Completion time unknown") : "";
    public string SourceText => DataOriginLabels.ForAchievement(Record);

    internal static string DisplayName(AchievementDefinition definition) => definition.IsKnown
        ? Localize(definition.Name, definition.LocalizedNames)
        : Format($"Unknown achievement #{definition.Id}");

    private static string Localize(string source, IReadOnlyDictionary<string, string>? translations) =>
        GameText.ItemName(translations, source, SimplifiedChinese) ?? source;

    internal bool Matches(string query)
    {
        bool Contains(string value) => value.Contains(query, StringComparison.OrdinalIgnoreCase);
        return query.Length == 0 || Id.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.Ordinal) ||
            Contains(Definition.Name) || Contains(Definition.Description) || Contains(Definition.SeriesName) ||
            Definition.LocalizedNames?.Values.Any(Contains) == true ||
            Definition.LocalizedDescriptions?.Values.Any(Contains) == true ||
            Definition.Series?.LocalizedNames?.Values.Any(Contains) == true ||
            !Definition.IsKnown && (Contains(Name) || Contains(SeriesName));
    }
}

public sealed class AchievementState(
    GetPlayerArchives archives,
    GetGameAccounts accounts,
    IAchievementStore store,
    AchievementCatalog catalog)
{
    private const int UnknownGroup = -1;
    private GameAccount? account;
    private int generation;
    private string search = "";
    private int filterIndex;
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
        Groups = [new(null, Text("All series"), completed, rows.Count),
            .. rows.GroupBy(r => r.Definition.SeriesId ?? UnknownGroup)
                .Select(g => new AchievementGroup(g.Key, g.First().SeriesName, g.Count(r => r.IsCompleted), g.Count())
                    { Icon = g.First().Definition.Series?.Icon })];
        Summary = Format($"{completed:N0} / {rows.Count:N0} completed · {rows.Count(r => r.IsRewardTaken):N0} claimed · {rows.Count - records.Count:N0} unrecorded");
        StatusText = !HasAccount ? Text("Add a Genshin Impact account with a UID and server to this archive.") :
            !HasRecords ? Text("No achievement records yet. Import a UIAF file to view your progress.") :
            Format($"{records.Count:N0} recorded. Unrecorded achievements have unknown status. Times are shown in UTC+8.");
        Filter(SelectedGroup, search, filterIndex);
    }

    public void Filter(int? group, string query, int filter)
    {
        SelectedGroup = Groups.Any(g => g.Id == group) ? group : null;
        search = query.Trim();
        filterIndex = filter;
        var matches = AchievementOptions.FilterAt(filter);
        Rows = !HasAccount ? [] : all.Where(r =>
            (SelectedGroup is null || (r.Definition.SeriesId ?? UnknownGroup) == SelectedGroup) &&
            matches(r) && r.Matches(search)).ToArray();
    }

    private string TargetLabel => $"{Archives.First(a => a.Id == SelectedArchiveId).Label} · {HistoryLabels.AccountLabel(account!)}";

    public string EditTarget => HasAccount ? TargetLabel : "";

    public AchievementPlan PreviewEdit(AchievementRow row, int status, string current, string completedAt) =>
        PreviewEdit(row, (AchievementStatus)status, current, completedAt);

    public AchievementPlan PreviewEdit(AchievementRow row, AchievementStatus status, string current, string completedAt)
    {
        if (!HasAccount || !all.Any(item => ReferenceEquals(row, item)))
            throw new InvalidDataException(Text("The achievement or target account changed. Open the editor again."));
        if (AchievementOptions.EditIndex(status) < 0) throw new InvalidDataException(Text("Select an achievement status."));
        if (!uint.TryParse(current.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out uint value))
            throw new InvalidDataException(Text("Enter a whole number from 0 to 4,294,967,295 for progress."));
        DateTimeOffset? time = null;
        var now = DateTimeOffset.UtcNow;
        if (AchievementRecord.IsCompletedStatus(status) && !string.IsNullOrWhiteSpace(completedAt))
        {
            if (!DateTimeOffset.TryParseExact(completedAt.Trim() + " +08:00", "yyyy-MM-dd HH:mm:ss zzz",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                date <= DateTimeOffset.UnixEpoch || date > now)
                throw new InvalidDataException(Text("Enter a completion time in UTC+8 (yyyy-MM-dd HH:mm:ss) or leave it blank. Future times are invalid."));
            time = date;
        }
        return AchievementPlan.PrepareEdit(account!, TargetLabel, records,
            new(row.Id, value, status, time, now, DataOrigin.UserEntered));
    }

    public Task<AchievementPlan> PreviewAsync(byte[] utf8, CancellationToken token = default) =>
        PrepareAsync(utf8, null, token);

    public Task<AchievementPlan> PreviewCaptureAsync(AchievementCapture capture, CancellationToken token = default) =>
        PrepareAsync(capture.Uiaf, capture, token);

    private async Task<AchievementPlan> PrepareAsync(byte[] input, AchievementCapture? capture, CancellationToken token)
    {
        if (!HasAccount) throw new InvalidOperationException(Text("Select a game account first."));
        int request = generation;
        var plan = await AchievementPlan.PrepareAsync(store, account!, TargetLabel, input, DateTimeOffset.UtcNow, token, capture);
        if (request != generation) throw new InvalidOperationException(Text("The target account changed. Import the file again."));
        return plan;
    }

    public async Task<string> ApplyAsync(AchievementPlan plan, CancellationToken token = default)
    {
        if (SelectedArchiveId != plan.ArchiveId || SelectedAccountId != plan.AccountId ||
            account?.RoleIdentity?.NaturalIdentity != plan.Role)
            throw new InvalidOperationException(Text("The target changed after the preview. Import the file again."));
        if (!plan.CanApply) return Text("There are no achievement changes to save.");
        int request = generation;
        // The store rechecks this entire baseline in its transaction. A second read after
        // commit could fail or select a different account. Publish the exact accepted set.
        var merged = plan.Baseline.ToDictionary(row => row.Id);
        foreach (var change in plan.Changes) merged[change.After.Id] = change.After;
        var snapshot = merged.Values.OrderBy(row => row.Id).ToArray();
        await store.ApplyAsync(plan, token);
        string result = plan.Origin == DataOrigin.UserEntered ? Text("Manual entry saved.") :
            Format($"Added {plan.Added}, updated {plan.Updated}, and kept {plan.Conflicts.Count} conflicting records.");
        if (request != generation) return result;
        records = snapshot;
        try { Rebuild(); }
        catch (Exception)
        {
            records = [];
            all = Rows = [];
            Groups = [];
            StatusText = Text("Changes saved. Reload the page.");
            return result + " " + StatusText;
        }
        return result;
    }

    public async Task<IReadOnlyList<AchievementHistoryEntry>> ReadHistoryAsync(AchievementRow row,
        CancellationToken token = default)
    {
        if (!HasAccount || account is not { } selected)
            throw new InvalidOperationException(Text("Select a game account first."));
        if (row is null || !all.Any(item => ReferenceEquals(item, row)))
            throw new InvalidDataException(Text("The achievement or target account changed. Open the editor again."));
        int request = generation;
        Guid accountId = selected.Id;
        var corrections = await store.ReadCorrectionsAsync(accountId, row.Id, token);
        token.ThrowIfCancellationRequested();
        if (request != generation || account?.Id != accountId)
            throw new InvalidOperationException(Text("The target account changed. Open the achievement again."));
        if (corrections.Any(correction => correction.AccountId != accountId || correction.AchievementId != row.Id))
            throw new InvalidDataException(Text("Could not read local correction history."));
        return corrections.Select(correction => new AchievementHistoryEntry(correction, row.Definition.Target)).ToArray();
    }

    public byte[] ExportUiaf(string appVersion) =>
        UiafCodec.Write(records, appVersion, DateTimeOffset.UtcNow);

    public string ExportMarkdown()
    {
        if (!HasAccount) throw new InvalidOperationException(Text("Select a game account first."));
        var output = new StringBuilder(Text("# Genshin Impact Achievements\n\n"))
            .AppendLine(Cell(TargetLabel)).AppendLine().AppendLine(Summary).AppendLine()
            .AppendLine(Text("Only recorded achievements are listed. Times are shown in UTC+8. Primogem rewards come from the catalog."));
        foreach (var group in all.Where(row => row.IsRecorded).GroupBy(row => row.Definition.SeriesId))
        {
            output.AppendLine().Append("## ").AppendLine(Cell(group.First().Definition.SeriesName)).AppendLine()
                .AppendLine(Text("| ID | Achievement | Description | Status | Progress | Primogems | Completion time | Source |"))
                .AppendLine("|---:|---|---|---|---:|---:|---|---|");
            foreach (var row in group)
                output.AppendLine($"| {row.Id} | {Cell(row.Definition.Name)} | {Cell(row.Definition.Description)} | {row.StatusText} | {row.ProgressText} | {row.RewardText} | {row.TimeText} | {Cell(row.SourceText)} |");
        }
        return output.ToString();
    }

    private static string Cell(string value) => value.Replace("\\", "\\\\").Replace("|", "\\|")
        .Replace("[", "\\[").Replace("]", "\\]").Replace("&", "&amp;")
        .Replace("<", "&lt;").Replace(">", "&gt;").ReplaceLineEndings(" ");
}
