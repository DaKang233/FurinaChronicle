// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.TravelersDiary;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.History;

public sealed record TravelersDiarySnapshot
{
    public IReadOnlyList<HistoryChoice> Archives { get; init; } = [];
    public IReadOnlyList<HistoryChoice> Accounts { get; init; } = [];
    public Guid? SelectedArchiveId { get; init; }
    public Guid? SelectedAccountId { get; init; }
    public PassportRealm? Realm { get; init; }
    public IReadOnlyList<int> Months { get; init; } = [];
    public int? SelectedMonth => Current?.YearMonth;
    public DiaryMonth? Current { get; init; }
    public IReadOnlyList<int> CalendarYears { get; init; } = [];
    public DiaryCalendarYear? Calendar { get; init; }
    public DateOnly? SelectedDay { get; init; }
    public DiaryCurrency? Currency { get; init; }
    public string Search { get; init; } = "";
    public IReadOnlyList<DiaryEntry> Entries { get; init; } = [];
    public IReadOnlyList<DiarySource> PrimogemSources { get; init; } = [];
    public IReadOnlyList<DiarySource> MoraSources { get; init; } = [];
    public int Offset { get; init; }
    public int TotalCount { get; init; }
    public bool HasNext => Offset + Entries.Count < TotalCount;
    public bool HasPrevious => Offset > 0;
    public string PageText => TotalCount == 0 ? AppLanguage.Text("0 entries") : AppLanguage.Format($"{Offset + 1}–{Offset + Entries.Count} of {TotalCount:N0} entries");
    public bool IsBusy { get; init; }
    public string Status { get; init; } = AppLanguage.Text("Traveler's Diary has not loaded yet.");
    public string? Error { get; init; }
}

public sealed class TravelersDiaryState(
    GetPlayerArchives archives,
    GetGameAccounts accounts,
    ITravelersDiaryStore store,
    CollectTravelersDiary collect)
{
    public const int PageSize = 30;
    private IReadOnlyList<DiaryMonth> months = [];
    private DiaryEntry[] filtered = [];
    private int generation;

    public TravelersDiarySnapshot Snapshot { get; private set; } = new();

    public Task EnterAsync(CancellationToken cancellationToken = default) => ReloadAsync(cancellationToken);
    public Task ReloadAsync(CancellationToken cancellationToken = default) =>
        LoadAsync(Snapshot.SelectedArchiveId, Snapshot.SelectedAccountId, Snapshot.SelectedMonth, cancellationToken);
    public Task SelectArchiveAsync(Guid archiveId, CancellationToken cancellationToken = default) =>
        LoadAsync(archiveId, null, null, cancellationToken);
    public Task SelectAccountAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        LoadAsync(Snapshot.SelectedArchiveId, accountId, null, cancellationToken);

    private async Task LoadAsync(Guid? archiveId, Guid? accountId, int? month, CancellationToken token)
    {
        int request = ++generation;
        var old = Snapshot;
        bool switching = old.SelectedArchiveId != archiveId || old.SelectedAccountId != accountId;
        Snapshot = (switching ? new TravelersDiarySnapshot() : old) with { IsBusy = true, Error = null };
        try
        {
            var list = await archives.ExecuteAsync(token);
            if (request != generation) return;
            var archive = list.FirstOrDefault(x => x.Id == archiveId) ?? list.FirstOrDefault();
            IReadOnlyList<GameAccount> copies = archive is null ? [] : await accounts.ExecuteAsync(archive.Id, token);
            if (request != generation) return;
            var copy = copies.FirstOrDefault(x => x.Id == accountId)
                ?? copies.FirstOrDefault(x => x.RoleIdentity is not null) ?? copies.FirstOrDefault();
            var data = copy is null ? [] : await store.ReadAsync(copy.Id, token);
            token.ThrowIfCancellationRequested();
            if (request != generation) return;

            months = data.OrderByDescending(m => m.YearMonth).ToArray();
            PassportRealm? realm = copy?.RoleIdentity?.NaturalIdentity.GameBiz switch
            {
                GenshinGameRoleIdentity.MainlandGameBiz => PassportRealm.MainlandChina,
                GenshinGameRoleIdentity.GlobalGameBiz => PassportRealm.Oversea,
                _ => null,
            };
            Snapshot = new TravelersDiarySnapshot
            {
                Archives = list.Select(a => new HistoryChoice(a.Id, HistoryLabels.ArchiveChoice(a))).ToArray(),
                Accounts = copies.Select(a => new HistoryChoice(a.Id, HistoryLabels.AccountLabel(a))).ToArray(),
                SelectedArchiveId = archive?.Id,
                SelectedAccountId = copy?.Id,
                Realm = realm,
                Months = months.Select(m => m.YearMonth).ToArray(),
                CalendarYears = months.Select(m => m.Year).Distinct().ToArray(),
                Currency = old.Currency,
                Status = copy is null ? AppLanguage.Text("Add a game account to this archive.") :
                    realm is null ? AppLanguage.Text("Complete the account's UID and server.") :
                    months.Count == 0 ? AppLanguage.Text("This account has no saved Traveler's Diary records.") : AppLanguage.Format($"Saved income records for {months.Count} months."),
            };
            filtered = [];
            if (months.Count > 0)
                SelectMonth(months.FirstOrDefault(m => m.YearMonth == month)?.YearMonth ?? months[0].YearMonth);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (request == generation) Snapshot = old;
            throw;
        }
        catch (Exception)
        {
            if (request != generation) return;
            if (switching) { months = []; filtered = []; }
            Snapshot = Snapshot with { IsBusy = false, Error = AppLanguage.Text("Couldn't read Traveler's Diary. Check the local archive and try again.") };
        }
    }

    public void SelectMonth(int yearMonth)
    {
        if (Snapshot.IsBusy || months.FirstOrDefault(m => m.YearMonth == yearMonth) is not { } m) return;
        ShowMonth(m, null, Snapshot.Currency);
    }

    public void SelectCalendarYear(int year)
    {
        if (Snapshot.IsBusy || Snapshot.Calendar?.Year == year) return;
        if (months.FirstOrDefault(m => m.Year == year) is { } latest)
            ShowMonth(latest, null, Snapshot.Currency);
    }

    public bool OpenCalendarDay(DateOnly date, DiaryCurrency currency)
    {
        if (Snapshot.IsBusy || Snapshot.Calendar is not { } calendar || calendar.Year != date.Year) return false;
        var map = currency switch
        {
            DiaryCurrency.Primogems => calendar.Primogems,
            DiaryCurrency.Mora => calendar.Mora,
            _ => null,
        };
        if (map is null || map.Days[date.DayOfYear - 1] is not { IsCovered: true, Count: > 0 } ||
            months.FirstOrDefault(m => m.Year == date.Year && m.Month == date.Month) is not { } month)
            return false;
        ShowMonth(month, date, currency);
        return true;
    }

    public void ClearCalendarDay()
    {
        if (Snapshot.IsBusy || Snapshot.SelectedDay is null) return;
        Snapshot = Snapshot with { SelectedDay = null };
        SetFilter(Snapshot.Currency, Snapshot.Search);
    }

    private void ShowMonth(DiaryMonth m, DateOnly? day, DiaryCurrency? currency)
    {
        Snapshot = Snapshot with
        {
            Current = m,
            Calendar = Snapshot.Calendar is { } calendar && calendar.Year == m.Year
                ? calendar : DiaryCalendarYear.FromMonths(m.Year, months),
            SelectedDay = day,
            PrimogemSources = m.Sources.OrderByDescending(s => s.Amount).ToArray(),
            MoraSources = DiaryReport.GetMoraSources(m),
        };
        SetFilter(currency, "");
    }

    public void SetFilter(DiaryCurrency? currency, string? search)
    {
        if (Snapshot.IsBusy) return;
        string term = search?.Trim() ?? "";
        filtered = (Snapshot.Current?.Entries ?? [])
            .Where(item => (currency is null || item.Currency == currency) &&
                (Snapshot.SelectedDay is not DateOnly selected || DateOnly.FromDateTime(item.Time) == selected) &&
                item.Action.Contains(term, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.Time).ToArray();
        Snapshot = Snapshot with { Currency = currency, Search = term, TotalCount = filtered.Length };
        SetPage(0);
    }

    public void PreviousPage() { if (Snapshot.HasPrevious) SetPage(Snapshot.Offset - PageSize); }
    public void NextPage() { if (Snapshot.HasNext) SetPage(Snapshot.Offset + PageSize); }
    private void SetPage(int offset) =>
        Snapshot = Snapshot with { Offset = offset, Entries = filtered.Skip(offset).Take(PageSize).ToArray() };

    public async Task<string> CollectAsync(PassportAccount passport, CancellationToken cancellationToken = default,
        PreparedCollectionTarget? target = null)
    {
        if (Snapshot.IsBusy) return AppLanguage.Text("Processing Traveler's Diary…");
        if (Snapshot.SelectedArchiveId is not Guid archiveId ||
            (target?.Account.Id ?? Snapshot.SelectedAccountId) is not Guid accountId)
            return Fail(AppLanguage.Text("Select an archive and game account first."));
        if (target is not null && target.Account.PlayerArchiveId != archiveId)
            return Fail(AppLanguage.Text("The archive has changed. Select it again."));
        int request = ++generation;
        Snapshot = Snapshot with { IsBusy = true, Error = null };
        try
        {
            var result = await collect.ExecuteAsync(archiveId, accountId, passport, cancellationToken, target);
            if (request != generation) return AppLanguage.Text("The account changed. View the results under the original account.");
            if (result.Status != DiaryStatus.Saved)
            {
                string reason = result.Status switch
                {
                    DiaryStatus.AuthenticationRequired => AppLanguage.Text("Your session has expired. Sign in again."),
                    DiaryStatus.RoleNotBound => AppLanguage.Text("The selected passport does not contain this game role."),
                    DiaryStatus.UnsupportedRealm => AppLanguage.Text("Select a passport for the same server region."),
                    DiaryStatus.TargetUnavailable => AppLanguage.Text("The archive or account changed. Select it again."),
                    DiaryStatus.NetworkError => AppLanguage.Text("The connection timed out or the network is unavailable."),
                    DiaryStatus.RateLimited => AppLanguage.Text("Too many requests. Try again later."),
                    DiaryStatus.NoData => AppLanguage.Text("No months are available from the official service."),
                    DiaryStatus.Incomplete => AppLanguage.Text("Some entries are missing, or the totals do not match the monthly report."),
                    DiaryStatus.InvalidResponse => AppLanguage.Text("The official response does not match the diary format."),
                    _ => AppLanguage.Text("The official service returned no valid diary records."),
                };
                return Fail(reason + AppLanguage.Text(" Local records were kept."));
            }
            string message = AppLanguage.Format($"Saved {result.Months!.Count} months and {result.Months.Sum(m => m.Entries.Count):N0} entries.");
            if (target is { CreateAccount: true }) message = AppLanguage.Text("A game account was added to this archive. ") + message;
            Snapshot = Snapshot with { IsBusy = false };
            // Switch the displayed account only after the account and all months commit.
            int? month = Snapshot.SelectedAccountId == accountId ? Snapshot.SelectedMonth : null;
            await LoadAsync(archiveId, accountId, month, CancellationToken.None);
            if (generation != request + 1) return message;
            return Snapshot.Error is null ? message : Fail(message + AppLanguage.Text(" Reload this page."));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            return request == generation ? Fail(AppLanguage.Text("Couldn't collect the diary. Check the account and local storage.")) : AppLanguage.Text("The account changed.");
        }
        finally
        {
            if (request == generation) Snapshot = Snapshot with { IsBusy = false };
        }
    }

    private string Fail(string message)
    {
        Snapshot = Snapshot with { Error = message };
        return message;
    }

    public string ExportMarkdown() => DiaryReport.ToMarkdown(
        Snapshot.Current ?? throw new InvalidOperationException(AppLanguage.Text("No month is available to export.")),
        Snapshot.Archives.Single(a => a.Id == Snapshot.SelectedArchiveId).Label,
        Snapshot.Accounts.Single(a => a.Id == Snapshot.SelectedAccountId).Label,
        Snapshot.Realm == PassportRealm.Oversea ? "HoYoLAB" : AppLanguage.Text("Miyoushe"));
}
