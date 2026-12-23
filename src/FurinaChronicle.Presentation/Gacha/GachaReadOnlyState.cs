// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Services.Gacha;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Gacha;

// One instance per page; optional device preferences belong only to this page.
// All entry points and snapshot changes run on the host's UI dispatcher; I/O may complete anywhere.
public sealed class GachaReadOnlyState(
    IGachaReadOnlySource source, IUiDispatcher dispatcher,
    GachaReadOnlyView initialView = GachaReadOnlyView.Records,
    GachaCalendarFilter? initialCalendar = null,
    GachaSelectionPreferences? selectionPreferences = null)
    : INotifyPropertyChanged
{
    public const int PageSize = 25;
    public static IReadOnlyList<int> PageSizeOptions { get; } = [25, 50, 100, 200];
    private int selectedPageSize = PageSize;
    private readonly Dictionary<Guid, Guid> rememberedAccounts = [];
    private CancellationTokenSource? pending;
    private long generation;
    private bool active;
    public GachaReadOnlySnapshot Snapshot { get; private set; } = new()
    {
        View = initialView, Calendar = initialCalendar ?? new(null, true),
    };
    public string? SelectionWarning => selectionPreferences?.Warning;
    public Task FlushSelectionAsync() => selectionPreferences?.FlushAsync() ?? Task.CompletedTask;
    public event PropertyChangedEventHandler? PropertyChanged;

    public Task EnterAsync(Func<Guid, CancellationToken, Task<Guid?>>? preferredAccount = null)
    {
        active = true;
        return LoadAsync(Snapshot.ArchiveId, Snapshot.AccountId, 1, Snapshot.ArchiveAccountIds,
            Snapshot.Filter, preferredAccount: preferredAccount);
    }

    public Task SelectArchiveAsync(Guid id) => LoadAsync(id, null, 1, null, Snapshot.Filter);
    public Task SelectAccountAsync(Guid id) => LoadAsync(Snapshot.ArchiveId, id, 1, null, Snapshot.Filter);
    public Task SelectArchiveAccountsAsync(IReadOnlyList<Guid> ids) =>
        SelectScopeAsync(Snapshot.ArchiveId, Snapshot.AccountId, ids);
    public Task SelectScopeAsync(Guid? archiveId, Guid? accountId, IReadOnlyList<Guid>? archiveAccountIds) =>
        LoadAsync(archiveId, accountId, 1, archiveAccountIds?.Distinct().ToArray(), Snapshot.Filter);
    public Task ApplyFilterAsync(GachaReadOnlyFilter filter)
    {
        filter.Validate();
        return LoadAsync(Snapshot.ArchiveId, Snapshot.AccountId, 1, Snapshot.ArchiveAccountIds, filter);
    }

    public Task ChangePageSizeAsync(int value)
    {
        if (!PageSizeOptions.Contains(value)) throw new ArgumentOutOfRangeException(nameof(value));
        selectedPageSize = value;
        return ReloadPageAsync(1);
    }
    public Task SelectSystemAsync(GachaSystem system) =>
        LoadAsync(Snapshot.ArchiveId, Snapshot.AccountId, 1, Snapshot.ArchiveAccountIds,
            new(System: system), Snapshot.View, Snapshot.Calendar with { Month = null });

    public Task SelectViewAsync(GachaReadOnlyView view) =>
        LoadAsync(Snapshot.ArchiveId, Snapshot.AccountId, 1, Snapshot.ArchiveAccountIds, Snapshot.Filter, view);
    public Task ApplyCalendarAsync(GachaCalendarFilter calendar) =>
        LoadAsync(Snapshot.ArchiveId, Snapshot.AccountId, 1, Snapshot.ArchiveAccountIds, Snapshot.Filter,
            GachaReadOnlyView.Calendar, calendar);
    public Task ShiftCalendarAsync(int months)
    {
        if (Snapshot.VisibleMonth is not DateOnly month) return Task.CompletedTask;
        if (Snapshot.Calendar.YearView && ((long)month.Year + months is < 1 or > 9998)) return Task.CompletedTask;
        return ApplyCalendarAsync(Snapshot.Calendar with
        {
            Month = Snapshot.Calendar.YearView ? month.AddYears(months) : month.AddMonths(months),
        });
    }
    public Task OpenCalendarDayAsync(DateOnly day) =>
        LoadAsync(Snapshot.ArchiveId, Snapshot.AccountId, 1, Snapshot.ArchiveAccountIds,
            new GachaReadOnlyFilter(Day: day, DayOffset: Snapshot.Calendar.Offset, System: Snapshot.System), GachaReadOnlyView.Records);
    public Task ChangePageAsync(int page) => Snapshot.View == GachaReadOnlyView.History
        ? Task.CompletedTask : ReloadPageAsync(Math.Max(1, page));

    private Task ReloadPageAsync(int page) => LoadAsync(
        Snapshot.ArchiveId, Snapshot.AccountId, page, Snapshot.ArchiveAccountIds, Snapshot.Filter);

    public void Leave()
    {
        active = false;
        Cancel();
    }

    public void Cancel()
    {
        generation++;
        pending?.Cancel();
        pending?.Dispose();
        pending = null;
        Set(Snapshot with
        {
            Rows = [], VisibleMonth = null, TotalCount = 0, PageNumber = 1, TotalPages = 1,
            IsBusy = false, Status = AppLanguage.Text("Loading canceled. You can reload.")
        });
    }

    private async Task LoadAsync(Guid? requestedArchive, Guid? requestedAccount, int page,
        IReadOnlyList<Guid>? requestedAccounts, GachaReadOnlyFilter filter, GachaReadOnlyView? requestedView = null,
        GachaCalendarFilter? requestedCalendar = null,
        Func<Guid, CancellationToken, Task<Guid?>>? preferredAccount = null)
    {
        if (!active) return;
        pending?.Cancel();
        pending?.Dispose();
        var request = new CancellationTokenSource();
        pending = request;
        CancellationToken token = request.Token;
        long version = ++generation;
        int requestedPageSize = selectedPageSize;
        GachaReadOnlyView view = requestedView ?? Snapshot.View;
        GachaCalendarFilter calendar = requestedCalendar ?? Snapshot.Calendar;
        Dictionary<Guid, Guid> remembered = new(rememberedAccounts);
        // Preserve the requested IDs immediately, so fast A -> B -> paging cannot revive A.
        Set(Snapshot with
        {
            ArchiveId = requestedArchive, AccountId = requestedAccount,
            ArchiveAccountIds = requestedAccounts, Filter = filter, View = view, Calendar = calendar,
            PageSize = requestedPageSize,
            Accounts = requestedArchive == Snapshot.ArchiveId ? Snapshot.Accounts : [],
            Rows = [], VisibleMonth = null, TotalCount = 0, PageNumber = 1, TotalPages = 1,
            IsBusy = true, Status = AppLanguage.Text("Loading local records…")
        });
        try
        {
            requestedArchive ??= selectionPreferences is null ? null :
                await selectionPreferences.LoadArchiveAsync(token).ConfigureAwait(false);
            IReadOnlyList<GachaScopeOption> archives = await source.GetArchivesAsync(token).ConfigureAwait(false);
            Guid? archiveId = archives.FirstOrDefault(a => a.Id == requestedArchive)?.Id ?? archives.FirstOrDefault()?.Id;
            IReadOnlyList<GachaScopeOption> accounts = archiveId is Guid id
                ? await source.GetAccountsAsync(id, token).ConfigureAwait(false) : [];
            Guid? desiredAccount = requestedAccount;
            if (preferredAccount is not null && requestedAccounts is null && accounts.Count > 0 &&
                archiveId is Guid currentArchive)
            {
                try
                {
                    Guid? preferred = await preferredAccount(currentArchive, token).ConfigureAwait(false);
                    if (accounts.Any(account => account.Id == preferred)) desiredAccount = preferred;
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    // Login information is optional for offline browsing.
                }
            }
            if (desiredAccount is null && archiveId is Guid rememberedArchive && remembered.TryGetValue(rememberedArchive, out Guid saved))
                desiredAccount = saved;
            if (desiredAccount is null && archiveId is Guid storedArchive && selectionPreferences is not null)
                desiredAccount = await selectionPreferences.LoadAccountAsync(storedArchive, token).ConfigureAwait(false);
            Guid? accountId = accounts.FirstOrDefault(a => a.Id == desiredAccount)?.Id ?? accounts.FirstOrDefault()?.Id;
            Guid[]? archiveAccountIds = requestedAccounts is null ? null : accounts
                .Where(account => requestedAccounts.Contains(account.Id)).Select(account => account.Id).ToArray();
            Guid[] scopeIds = archiveAccountIds ?? (accountId is Guid selected ? [selected] : []);
            bool fallback = (requestedArchive is not null && archiveId != requestedArchive) ||
                (desiredAccount is not null && accountId != desiredAccount);
            bool scopeShrank = requestedAccounts?.Count > archiveAccountIds?.Length;
            await ApplyAsync(version, token, () => Set(Snapshot with
            {
                Archives = archives, Accounts = accounts, ArchiveId = archiveId, AccountId = accountId,
                ArchiveAccountIds = archiveAccountIds
            })).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            GachaReadOnlyPage? result = await GetPageAsync(scopeIds, accounts, archiveAccountIds is not null,
                filter, view, calendar, page, requestedPageSize, token).ConfigureAwait(false);
            string? previousSelectionWarning = SelectionWarning;
            Task saveSelection = Task.CompletedTask;
            await ApplyAsync(version, token, () =>
            {
                if (selectionPreferences is not null && archiveId is Guid archive)
                    saveSelection = selectionPreferences.RememberAsync(archive, accountId);
                if (archiveId is Guid a && accountId is Guid b) rememberedAccounts[a] = b;
                Set(new GachaReadOnlySnapshot
                {
                    Archives = archives, Accounts = accounts, ArchiveId = archiveId, AccountId = accountId,
                    ArchiveAccountIds = archiveAccountIds, Filter = filter, View = view, Calendar = calendar,
                    PageSize = requestedPageSize,
                    Rows = result?.Rows ?? [], TotalCount = result?.TotalCount ?? 0,
                    VisibleMonth = result?.VisibleMonth ?? (view == GachaReadOnlyView.Calendar ? calendar.Month : null),
                    PageNumber = result?.PageNumber ?? 1, TotalPages = result?.TotalPages ?? 1,
                    Status = (scopeShrank ? AppLanguage.Text(" Removed unavailable accounts from the selection. ") :
                        fallback ? AppLanguage.Text(" The previous selection is unavailable. Showing the first available scope. ") : "") +
                        (archiveId is null ? AppLanguage.Text("No local archive exists.") : accountId is null ? AppLanguage.Text("This archive has no game accounts.") :
                        scopeIds.Length == 0 ? AppLanguage.Text("Select accounts for this archive.") :
                        result?.TotalCount == 0 ? (view == GachaReadOnlyView.Records && archiveAccountIds is null && filter == new GachaReadOnlyFilter(System: filter.System)
                            ? AppLanguage.Text("This account has no saved gacha records.") : AppLanguage.Text("No records match the selection and filters.")) : AppLanguage.Text("Local records loaded."))
                });
            }).ConfigureAwait(false);
            await saveSelection.ConfigureAwait(false);
            if (SelectionWarning != previousSelectionWarning)
                await ApplyAsync(version, token, () =>
                    PropertyChanged?.Invoke(this, new(nameof(SelectionWarning)))).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            // Platform exceptions can contain paths or source contents. Keep the UI message bounded.
            await ApplyAsync(version, token, () => Set(Snapshot with
            {
                Rows = [], IsBusy = false, Status = AppLanguage.Text("Couldn't load local records. Reload to try again.")
            })).ConfigureAwait(false);
        }
    }

    private async Task<GachaReadOnlyPage?> GetPageAsync(Guid[] scopeIds, IReadOnlyList<GachaScopeOption> accounts,
        bool archiveScope, GachaReadOnlyFilter filter, GachaReadOnlyView view, GachaCalendarFilter calendar,
        int page, int pageSize, CancellationToken token)
    {
        if (scopeIds.Length == 0) return null;
        if (source is not IGachaScopedReadOnlySource scoped)
            return await source.GetPageAsync(scopeIds[0], page, pageSize, token).ConfigureAwait(false);

        if (view != GachaReadOnlyView.Records)
        {
            var analysisQuery = view == GachaReadOnlyView.Calendar
                ? new GachaRecordQuery(scopeIds, StartTime: calendar.Start, EndTime: calendar.End, System: filter.System)
                : new GachaRecordQuery(scopeIds, System: filter.System);
            return await scoped.GetAnalysisAsync(analysisQuery, view, accounts, page, pageSize, calendar,
                archiveScope, token).ConfigureAwait(false);
        }

        var query = new GachaRecordQuery(scopeIds,
            RankTypes: filter.Rank is int rank ? new HashSet<int> { rank } : null,
            PoolGroups: filter.Pool is { } pool ? new HashSet<GachaPoolGroup> { pool } : null,
            StartTime: filter.StartTime, EndTime: filter.EndTime,
            SortOrder: filter.SortOrder, System: filter.System);
        IReadOnlyDictionary<Guid, string> labels = archiveScope
            ? accounts.ToDictionary(account => account.Id, account => account.Label)
            : new Dictionary<Guid, string>();
        return await scoped.GetPageAsync(query, page, pageSize, labels, token).ConfigureAwait(false);
    }

    private Task ApplyAsync(long version, CancellationToken token, Action action) =>
        token.IsCancellationRequested ? Task.CompletedTask : dispatcher.InvokeAsync(() =>
        {
            if (active && generation == version && !token.IsCancellationRequested) action();
        });

    private void Set(GachaReadOnlySnapshot value)
    {
        Snapshot = value;
        PropertyChanged?.Invoke(this, new(nameof(Snapshot)));
    }
}
