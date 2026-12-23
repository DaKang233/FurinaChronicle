// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.HistoryDomains;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.History;

public sealed record ChallengeHistorySnapshot
{
    public IReadOnlyList<HistoryChoice> Archives { get; init; } = [];
    public Guid? SelectedArchiveId { get; init; }
    public IReadOnlyList<HistoryChoice> Accounts { get; init; } = [];
    public Guid? SelectedAccountId { get; init; }
    public ChallengeMode Mode { get; init; } = ChallengeMode.SpiralAbyss;
    public IReadOnlyList<string> Seasons { get; init; } = [];
    public IReadOnlyList<ChallengeSeasonChoice> SeasonChoices { get; init; } = [];
    public string? SelectedSeasonId { get; init; }
    public IReadOnlyList<ChallengeObservationView> Observations { get; init; } = [];
    public Guid? SelectedObservationId { get; init; }
    public int Offset { get; init; }
    public int PageSize { get; init; } = ChallengeHistoryState.DefaultPageSize;
    public int TotalCount { get; init; }
    public bool IsBusy { get; init; }
    public string Status { get; init; } = AppLanguage.Text("Challenge snapshots have not loaded yet.");
    public string? Error { get; init; }
    public string EmptyMessage { get; init; } = string.Empty;

    public bool HasPrevious => Offset > 0;

    public bool HasNext => Offset + PageSize < TotalCount;

    public ChallengeObservationView? SelectedObservation =>
        Observations.FirstOrDefault(item =>
            item.ObservationId == SelectedObservationId);

    public string PageText => TotalCount == 0
        ? AppLanguage.Text("0 snapshots")
        : AppLanguage.Format($"{Offset + 1}–{Math.Min(Offset + PageSize, TotalCount)} of {TotalCount} snapshots");
}

/// <summary>
/// Page-local challenge history for all three modes. Mode/season/account changes
/// cancel the previous query and rebuild the observation context; each entry
/// keeps its own observation time, source and completeness.
/// </summary>
public sealed class ChallengeHistoryState
{
    public const int DefaultPageSize = 20;

    private readonly IArchiveDomainHistoryStore history;
    private readonly GetPlayerArchives archives;
    private readonly GetGameAccounts accounts;
    private readonly IDomainMetadataService metadata;
    private Guid? preferredArchiveId;
    private Guid? preferredAccountId;
    private Guid? preferredObservationId;
    private ChallengeMode mode = ChallengeMode.SpiralAbyss;
    private string? selectedSeasonId;
    private int offset;
    private int generation;
    private CancellationTokenSource? active;

    public ChallengeHistoryState(
        IArchiveDomainHistoryStore history,
        GetPlayerArchives archives,
        GetGameAccounts accounts,
        IDomainMetadataService metadata)
    {
        this.history = history ?? throw new ArgumentNullException(nameof(history));
        this.archives = archives ?? throw new ArgumentNullException(nameof(archives));
        this.accounts = accounts ?? throw new ArgumentNullException(nameof(accounts));
        this.metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
    }

    public ChallengeHistoryState(
        IArchiveDomainHistoryStore history,
        GetPlayerArchives archives,
        GetGameAccounts accounts)
        : this(history, archives, accounts, NullDomainMetadataService.Instance)
    {
    }

    public ChallengeHistorySnapshot Snapshot { get; private set; } = new();

    public Task EnterAsync(CancellationToken cancellationToken = default) =>
        LoadAsync(cancellationToken);

    public Task ReloadAsync(CancellationToken cancellationToken = default) =>
        LoadAsync(cancellationToken);

    public Task SelectArchiveAsync(
        Guid archiveId,
        CancellationToken cancellationToken = default)
    {
        preferredArchiveId = archiveId;
        preferredAccountId = null;
        preferredObservationId = null;
        selectedSeasonId = null;
        offset = 0;
        return LoadAsync(cancellationToken);
    }

    public Task SelectAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        preferredAccountId = accountId;
        preferredObservationId = null;
        selectedSeasonId = null;
        offset = 0;
        return LoadAsync(cancellationToken);
    }

    public Task SetModeAsync(
        ChallengeMode value,
        CancellationToken cancellationToken = default)
    {
        if (mode == value)
        {
            return Task.CompletedTask;
        }
        mode = value;
        preferredObservationId = null;
        selectedSeasonId = null;
        offset = 0;
        return LoadAsync(cancellationToken);
    }

    public Task SetSeasonAsync(
        string? seasonId,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(selectedSeasonId, seasonId, StringComparison.Ordinal))
        {
            return Task.CompletedTask;
        }
        selectedSeasonId = seasonId;
        preferredObservationId = null;
        offset = 0;
        return LoadAsync(cancellationToken);
    }

    public Task NextPageAsync(CancellationToken cancellationToken = default)
    {
        if (!Snapshot.HasNext)
        {
            return Task.CompletedTask;
        }
        offset += DefaultPageSize;
        return LoadAsync(cancellationToken);
    }

    public Task PreviousPageAsync(CancellationToken cancellationToken = default)
    {
        offset = Math.Max(0, offset - DefaultPageSize);
        return LoadAsync(cancellationToken);
    }

    public void SelectObservation(Guid? observationId)
    {
        preferredObservationId = observationId;
        Set(Snapshot with { SelectedObservationId = observationId });
    }

    public void Cancel()
    {
        generation++;
        active?.Cancel();
        if (Snapshot.IsBusy)
        {
            Set(Snapshot with { IsBusy = false });
        }
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        int request = ++generation;
        CancelActive();
        var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        active = linked;
        bool switching = Snapshot.Mode != mode || Snapshot.SelectedArchiveId != preferredArchiveId ||
            Snapshot.SelectedAccountId != preferredAccountId || Snapshot.SelectedSeasonId != selectedSeasonId;
        Set(Snapshot with
        {
            Mode = mode,
            Observations = switching ? [] : Snapshot.Observations,
            SelectedObservationId = switching ? null : Snapshot.SelectedObservationId,
            SelectedSeasonId = selectedSeasonId,
            SeasonChoices = switching && selectedSeasonId is null ? [] : Snapshot.SeasonChoices,
            Seasons = switching && selectedSeasonId is null ? [] : Snapshot.Seasons,
            TotalCount = switching ? 0 : Snapshot.TotalCount,
            EmptyMessage = string.Empty,
            IsBusy = true,
            Error = null,
            Status = AppLanguage.Text("Loading challenge snapshots…"),
        });
        try
        {
            IReadOnlyList<PlayerArchive> archiveList =
                await archives.ExecuteAsync(linked.Token);
            if (request != generation)
            {
                return;
            }
            Guid? archiveId = Resolve(
                archiveList.Select(item => item.Id),
                preferredArchiveId);
            IReadOnlyList<HistoryChoice> archiveChoices = archiveList
                .Select(item => new HistoryChoice(
                    item.Id,
                    HistoryLabels.ArchiveChoice(item)))
                .ToArray();

            IReadOnlyList<GameAccount> accountList = archiveId is Guid selectedArchive
                ? await accounts.ExecuteAsync(selectedArchive, linked.Token)
                : [];
            if (request != generation)
            {
                return;
            }
            Guid? accountId = Resolve(
                accountList.Select(item => item.Id),
                preferredAccountId);
            IReadOnlyList<HistoryChoice> accountChoices = accountList
                .Select(item => new HistoryChoice(
                    item.Id,
                    HistoryLabels.AccountLabel(item)))
                .ToArray();

            string[] seasons = [];
            var seasonChoices = new List<ChallengeSeasonChoice>();
            IReadOnlyList<Core.Challenges.ChallengeObservation> items = [];
            int total = 0;
            bool hasOnlyUnqualified = false;
            if (accountId is Guid selectedAccount)
            {
                IReadOnlyList<Core.Challenges.ChallengeObservation> all =
                    await history.GetChallengeObservationsAsync(
                        selectedAccount,
                        mode,
                        linked.Token);
                if (request != generation)
                {
                    return;
                }
                bool hasSaved = all.Count > 0;
                all = all.Where(Core.Challenges.ChallengeSeasonCoverage.IsComplete).ToArray();
                hasOnlyUnqualified = hasSaved && all.Count == 0;
                seasons = all
                    .GroupBy(item => item.SeasonId, StringComparer.Ordinal)
                    .Select(group => new
                    {
                        SeasonId = group.Key,
                        PeriodStart = group.Max(item => item.PeriodStart),
                        PeriodEnd = group.Max(item => item.PeriodEnd),
                        Latest = group.Max(item =>
                            item.Provenance.Timestamps.ObservedAt ??
                            DateTimeOffset.MinValue),
                    })
                    .OrderByDescending(item => item.PeriodStart)
                    .ThenByDescending(item => item.PeriodEnd)
                    .ThenByDescending(item => item.Latest)
                    .ThenBy(item => item.SeasonId, StringComparer.Ordinal)
                    .Select(item => item.SeasonId)
                    .ToArray();

                foreach (string season in seasons)
                {
                    var records = all.Where(item => item.SeasonId == season).ToArray();
                    var period = records.OrderByDescending(item => item.Provenance.Timestamps.ObservedAt).First();
                    var schedule = await metadata.ResolveScheduleAsync(mode, season, linked.Token);
                    if (request != generation) return;
                    if (schedule is not null && (schedule.Mode != mode || schedule.ScheduleId != season)) schedule = null;
                    seasonChoices.Add(new(season, schedule?.Name ?? AppLanguage.Format($"Season {season}"),
                        $"{(period.PeriodStart ?? schedule?.Start)?.ToString("yyyy.MM.dd") ?? AppLanguage.Text("Unknown start")} ～ {(period.PeriodEnd ?? schedule?.End)?.ToString("yyyy.MM.dd") ?? AppLanguage.Text("Unknown end")}", records.Length));
                }
                if (seasons.Length > 0)
                {
                    string selected = selectedSeasonId is { } preferredSeason &&
                        seasons.Contains(preferredSeason, StringComparer.Ordinal)
                            ? preferredSeason
                            : seasons[0];
                    selectedSeasonId = selected;
                    ArchiveDomainPage<Core.Challenges.ChallengeObservation> page =
                        await history.GetChallengeObservationPageAsync(
                            new ChallengeObservationPageQuery(
                                selectedAccount,
                                mode,
                                selected,
                                Offset: offset,
                                Limit: DefaultPageSize, CompleteSeasonsOnly: true),
                            linked.Token);
                    items = page.Items;
                    total = page.TotalCount;
                    if (items.Count == 0 && offset > 0 && total > 0)
                    {
                        offset = 0;
                        page = await history.GetChallengeObservationPageAsync(
                            new ChallengeObservationPageQuery(
                                selectedAccount,
                                mode,
                                selected,
                                Offset: offset,
                                Limit: DefaultPageSize, CompleteSeasonsOnly: true),
                            linked.Token);
                        items = page.Items;
                        total = page.TotalCount;
                    }
                }
                else
                {
                    selectedSeasonId = null;
                }
            }
            if (request != generation)
            {
                return;
            }

            GameAccount? selectedAccountEntity = accountList.FirstOrDefault(
                item => item.Id == accountId);
            string accountLabel = selectedAccountEntity is null
                ? AppLanguage.Text("Unknown account")
                : HistoryLabels.AccountLabel(selectedAccountEntity);
            var views = new List<ChallengeObservationView>(items.Count);
            foreach (Core.Challenges.ChallengeObservation item in items)
            {
                views.Add(await HistoryObservationViewBuilder.ChallengeAsync(
                    item,
                    metadata,
                    accountLabel,
                    linked.Token));
                if (request != generation)
                {
                    return;
                }
            }

            string modeLabel = HistoryLabels.Mode(mode);
            string empty = archiveChoices.Count == 0
                ? AppLanguage.Text("Create a local archive in Archives & Accounts.")
                : accountChoices.Count == 0
                    ? AppLanguage.Text("Add a game account in Archives & Accounts.")
                    : seasons.Length == 0
                        ? hasOnlyUnqualified ? AppLanguage.Text("The saved snapshot lacks details for the full season. Collect it again. The original remains in backups.")
                            : AppLanguage.Format($"This account has no {HistoryLabels.Mode(mode)} snapshots.")
                        : views.Count == 0
                            ? AppLanguage.Text("There are no snapshots to display for this season.")
                            : string.Empty;
            Guid? selectedObservation = views.Any(item =>
                    item.ObservationId == preferredObservationId)
                ? preferredObservationId
                : views.FirstOrDefault()?.ObservationId;
            preferredArchiveId = archiveId;
            preferredAccountId = accountId;
            preferredObservationId = selectedObservation;
            Set(new ChallengeHistorySnapshot
            {
                Archives = archiveChoices,
                SelectedArchiveId = archiveId,
                Accounts = accountChoices,
                SelectedAccountId = accountId,
                Mode = mode,
                Seasons = seasons,
                SeasonChoices = seasonChoices,
                SelectedSeasonId = selectedSeasonId,
                Observations = views,
                SelectedObservationId = selectedObservation,
                Offset = offset,
                PageSize = DefaultPageSize,
                TotalCount = total,
                IsBusy = false,
                Status = empty.Length > 0
                    ? empty
                    : AppLanguage.Format($"{total} {modeLabel} snapshots for season {selectedSeasonId}. Select a snapshot to see older records."),
                Error = null,
                EmptyMessage = empty,
            });
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            if (request == generation)
            {
                Set(Snapshot with { IsBusy = false });
            }
        }
        catch (Exception)
        {
            if (request == generation)
            {
                Set(Snapshot with
                {
                    IsBusy = false,
                    Status = AppLanguage.Text("Couldn't load challenge snapshots."),
                    Error = AppLanguage.Text("Couldn't load challenge snapshots. Try again later."),
                });
            }
        }
        finally
        {
            if (ReferenceEquals(active, linked))
            {
                active = null;
            }
            linked.Dispose();
        }
    }

    private static Guid? Resolve(
        IEnumerable<Guid> available,
        Guid? preferred)
    {
        Guid[] ids = available.ToArray();
        if (preferred is Guid wanted && ids.Contains(wanted))
        {
            return wanted;
        }
        return ids.FirstOrDefault() is Guid first && first != Guid.Empty
            ? first
            : null;
    }

    private void CancelActive()
    {
        CancellationTokenSource? current = active;
        if (current is null)
        {
            return;
        }
        try
        {
            current.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void Set(ChallengeHistorySnapshot snapshot) => Snapshot = snapshot;
}
