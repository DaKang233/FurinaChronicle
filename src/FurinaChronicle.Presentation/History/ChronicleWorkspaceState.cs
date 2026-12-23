// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Metadata;
using FurinaChronicle.Presentation.Chronicle;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Chronicle;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.History;

public sealed record ChronicleWorkspaceSnapshot
{
    public IReadOnlyList<HistoryChoice> Archives { get; init; } = [];
    public Guid? SelectedArchiveId { get; init; }
    public IReadOnlyList<HistoryChoice> Accounts { get; init; } = [];
    public Guid? SelectedAccountId { get; init; }
    public ChronicleTimeline Timeline { get; init; } = ChronicleTimeline.Main;
    public ChronicleGranularity Granularity { get; init; } =
        ChronicleGranularity.Default;
    public ChronicleTimeRangePreset TimeRange { get; init; } =
        ChronicleTimeRangePreset.All;
    public ChronicleDomain? Domain { get; init; }
    public int? Rank { get; init; }
    public bool IncludeStateChanges { get; init; }
    public bool IncludeUndated { get; init; } = true;
    public IReadOnlyList<ChronicleEntryDisplay> Entries { get; init; } = [];
    public string? SelectedEntryId { get; init; }
    public bool IsBusy { get; init; }
    public bool HasMore { get; init; }
    public string Status { get; init; } = AppLanguage.Text("Timeline has not loaded yet.");
    public string? StaleMessage { get; init; }
    public string? Error { get; init; }
    public string? EmptyMessage { get; init; }
    public string GenerationId { get; init; } = string.Empty;

    public IReadOnlyList<HistoryChoice> AccountChoices =>
    [
        new HistoryChoice(Guid.Empty, AppLanguage.Text("All accounts in archive")),
        .. Accounts,
    ];

    public ChronicleEntryDisplay? SelectedEntry =>
        Entries.FirstOrDefault(entry =>
            string.Equals(entry.EntryId, SelectedEntryId, StringComparison.Ordinal));

    public string ScopeLabel => SelectedArchiveId is null
        ? AppLanguage.Text("No archive selected")
        : Archives.FirstOrDefault(item =>
            item.Id == SelectedArchiveId)?.Label ?? AppLanguage.Text("Selected archive");
}

/// <summary>
/// Page-local Chronicle workspace shared by WinUI and MAUI. It composes the
/// existing shared query controller (cancellation, cursor paging, generation
/// invalidation) with page-local archive/account selection and filter options.
/// Nothing here resolves a global "current account".
/// </summary>
public sealed class ChronicleWorkspaceState
{
    private const int DefaultPageSize = 30;

    private readonly GetPlayerArchives archives;
    private readonly GetGameAccounts accounts;
    private readonly IDomainMetadataService metadata;
    private readonly AchievementCatalog? achievements;
    private readonly ChronicleQueryController controller;
    private Guid? preferredArchiveId;
    private Guid? preferredAccountId;
    private string? preferredEntryId;
    private CancellationTokenSource? activeLoad;

    public bool SelectAllAccountsByDefault { get; init; }

    public ChronicleWorkspaceState(
        IChronicleQueryService chronicleQueryService,
        GetPlayerArchives archives,
        GetGameAccounts accounts,
        IDomainMetadataService metadata,
        AchievementCatalog? achievements = null)
    {
        ArgumentNullException.ThrowIfNull(chronicleQueryService);
        this.archives = archives ?? throw new ArgumentNullException(nameof(archives));
        this.accounts = accounts ?? throw new ArgumentNullException(nameof(accounts));
        this.metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        this.achievements = achievements;
        controller = new ChronicleQueryController(chronicleQueryService);
    }

    public ChronicleWorkspaceState(
        IChronicleQueryService chronicleQueryService,
        GetPlayerArchives archives,
        GetGameAccounts accounts)
        : this(
            chronicleQueryService,
            archives,
            accounts,
            NullDomainMetadataService.Instance)
    {
    }

    public ChronicleWorkspaceSnapshot Snapshot { get; private set; } = new();

    public IReadOnlyList<HistoryOption<ChronicleTimeline>> TimelineOptions { get; } =
        ChronicleProfileOptions.Timelines
            .Select(value => new HistoryOption<ChronicleTimeline>(
                value,
                ChronicleDisplayText.Timeline(value)))
            .ToArray();

    public IReadOnlyList<HistoryOption<ChronicleGranularity>> GranularityOptions
    {
        get;
    } = ChronicleProfileOptions.Granularities
        .Select(value => new HistoryOption<ChronicleGranularity>(
            value,
            ChronicleDisplayText.Granularity(value)))
        .ToArray();

    public IReadOnlyList<HistoryOption<ChronicleTimeRangePreset>> TimeRangeOptions
    {
        get;
    } = ChronicleTimeRangeOptions.Presets
        .Select(value => new HistoryOption<ChronicleTimeRangePreset>(
            value,
            ChronicleTimeRangeOptions.Name(value)))
        .ToArray();

    public IReadOnlyList<HistoryOption<ChronicleDomain?>> DomainOptions { get; } =
    [
        new HistoryOption<ChronicleDomain?>(null, AppLanguage.Text("All categories")),
        .. ChronicleFilterOptions.Domains.Select(value =>
            new HistoryOption<ChronicleDomain?>(
                value,
                ChronicleDisplayText.Domain(value))),
    ];

    public IReadOnlyList<HistoryOption<int?>> RankOptions { get; } =
    [
        new HistoryOption<int?>(null, AppLanguage.Text("All rarities")),
        new HistoryOption<int?>(5, AppLanguage.Text("5-star")),
        new HistoryOption<int?>(4, AppLanguage.Text("4-star")),
        new HistoryOption<int?>(3, AppLanguage.Text("3-star")),
    ];

    public Task EnterAsync(CancellationToken cancellationToken = default) =>
        ReloadAsync(cancellationToken);

    public Task SelectArchiveAsync(
        Guid archiveId,
        CancellationToken cancellationToken = default)
    {
        preferredArchiveId = archiveId;
        preferredAccountId = null;
        preferredEntryId = null;
        return ReloadAsync(cancellationToken);
    }

    public Task SelectAccountAsync(
        Guid? accountId,
        CancellationToken cancellationToken = default)
    {
        // Guid.Empty records an explicit choice of the whole archive, even on reload.
        preferredAccountId = accountId ?? Guid.Empty;
        preferredEntryId = null;
        return ReloadAsync(cancellationToken);
    }

    public Task SetTimelineAsync(
        ChronicleTimeline value,
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.Timeline == value)
        {
            return Task.CompletedTask;
        }
        Set(Snapshot with { Timeline = value, SelectedEntryId = null });
        return ReloadAsync(cancellationToken);
    }

    public Task SetGranularityAsync(
        ChronicleGranularity value,
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.Granularity == value)
        {
            return Task.CompletedTask;
        }
        Set(Snapshot with { Granularity = value, SelectedEntryId = null });
        return ReloadAsync(cancellationToken);
    }

    public Task SetTimeRangeAsync(
        ChronicleTimeRangePreset value,
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.TimeRange == value)
        {
            return Task.CompletedTask;
        }
        Set(Snapshot with { TimeRange = value, SelectedEntryId = null });
        return ReloadAsync(cancellationToken);
    }

    public Task SetDomainAsync(
        ChronicleDomain? value,
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.Domain == value)
        {
            return Task.CompletedTask;
        }
        Set(Snapshot with { Domain = value, SelectedEntryId = null });
        return ReloadAsync(cancellationToken);
    }

    public Task SetRankAsync(
        int? value,
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.Rank == value)
        {
            return Task.CompletedTask;
        }
        Set(Snapshot with { Rank = value, SelectedEntryId = null });
        return ReloadAsync(cancellationToken);
    }

    public Task SetIncludeStateChangesAsync(
        bool value,
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.IncludeStateChanges == value)
        {
            return Task.CompletedTask;
        }
        Set(Snapshot with { IncludeStateChanges = value, SelectedEntryId = null });
        return ReloadAsync(cancellationToken);
    }

    public Task SetIncludeUndatedAsync(
        bool value,
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.IncludeUndated == value)
        {
            return Task.CompletedTask;
        }
        Set(Snapshot with { IncludeUndated = value, SelectedEntryId = null });
        return ReloadAsync(cancellationToken);
    }

    public Task ReloadAsync(CancellationToken cancellationToken = default) =>
        LoadAsync(append: false, cancellationToken);

    public Task LoadMoreAsync(CancellationToken cancellationToken = default) =>
        Snapshot.IsBusy || !Snapshot.HasMore
            ? Task.CompletedTask
            : LoadAsync(append: true, cancellationToken);

    private async Task LoadAsync(bool append, CancellationToken cancellationToken)
    {
        Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        activeLoad = request;
        CancellationToken token = request.Token;
        try
        {
            if (append)
            {
                Set(Snapshot with { IsBusy = true, Status = AppLanguage.Text("Loading earlier entries…") });
                await controller.LoadMoreAsync(token);
            }
            else
            {
                // A new first page can have the same size and entirely different entries.
                controller.Reset();
                Set(Snapshot with
                {
                    IsBusy = true,
                    HasMore = false,
                    GenerationId = string.Empty,
                    Entries = [],
                    SelectedEntryId = null,
                    Error = null,
                    StaleMessage = null,
                    EmptyMessage = null,
                    Status = AppLanguage.Text("Loading timeline…"),
                });
                if (!await LoadContextAsync(token)) return;
                await controller.LoadFirstPageAsync(BuildQuery(Snapshot.SelectedArchiveId!.Value), token);
            }
            token.ThrowIfCancellationRequested();
            await ApplyAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer selection or navigation has superseded this request.
        }
        finally
        {
            if (ReferenceEquals(activeLoad, request))
            {
                activeLoad = null;
                if (Snapshot.IsBusy) Set(Snapshot with { IsBusy = false });
            }
        }
    }

    public void SelectEntry(string? entryId)
    {
        preferredEntryId = entryId;
        Set(Snapshot with { SelectedEntryId = entryId });
    }

    public void Cancel()
    {
        activeLoad?.Cancel();
        if (Snapshot.IsBusy)
        {
            Set(Snapshot with { IsBusy = false });
        }
    }

    public string BuildMarkdownReport() =>
        ChronicleMarkdownReport.Write(
            Snapshot.Entries,
            Snapshot.ScopeLabel,
            DateTimeOffset.Now);

    private async Task<bool> LoadContextAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<PlayerArchive> loaded;
        try
        {
            loaded = await archives.ExecuteAsync(cancellationToken);
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Set(Snapshot with { Archives = [], SelectedArchiveId = null, Accounts = [], SelectedAccountId = null });
            ShowError(AppLanguage.Text("Couldn't load local archives. Try again later."));
            return false;
        }
        cancellationToken.ThrowIfCancellationRequested();
        PlayerArchive? archive = loaded.FirstOrDefault(item => item.Id == preferredArchiveId) ??
            loaded.FirstOrDefault();
        if (archive?.Id != preferredArchiveId) preferredAccountId = null;
        preferredArchiveId = archive?.Id;
        Set(Snapshot with
        {
            Archives = loaded.Select(item => new HistoryChoice(item.Id, item.Name)).ToArray(),
            SelectedArchiveId = archive?.Id,
            Accounts = [],
            SelectedAccountId = null,
        });
        if (archive is null)
        {
            ShowEmpty(ChronicleEmptyReason.NoArchive);
            return false;
        }

        IReadOnlyList<GameAccount> loadedAccounts;
        try
        {
            loadedAccounts = await accounts.ExecuteAsync(archive.Id, cancellationToken);
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ShowError(AppLanguage.Text("Couldn't load game accounts. Try again later."));
            return false;
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (loadedAccounts.Count == 0)
        {
            ShowEmpty(ChronicleEmptyReason.NoAccount);
            return false;
        }

        Guid? accountId = loadedAccounts.FirstOrDefault(item => item.Id == preferredAccountId)?.Id;
        if (accountId is null && preferredAccountId != Guid.Empty && !SelectAllAccountsByDefault)
        {
            accountId = loadedAccounts[0].Id;
        }
        preferredAccountId = accountId ?? Guid.Empty;
        Set(Snapshot with
        {
            Accounts = loadedAccounts
                .Select(item => new HistoryChoice(item.Id, ChronicleAccountLabel.Build(item)))
                .ToArray(),
            SelectedAccountId = accountId,
        });
        return true;
    }

    private ChronicleQuery BuildQuery(Guid archiveId)
    {
        ChronicleScope scope = Snapshot.SelectedAccountId is Guid accountId
            ? new ChronicleScope(ChronicleScopeKind.Account, accountId)
            : new ChronicleScope(ChronicleScopeKind.Archive, archiveId);
        bool includeStateChanges = Snapshot.IncludeStateChanges &&
            Snapshot.Timeline is ChronicleTimeline.Character or
                ChronicleTimeline.Weapon;
        ChronicleProfileRequest profile = ChronicleProfileOptions.Build(
            Snapshot.Timeline,
            Snapshot.Granularity,
            includeStateChanges);
        ChronicleTimeRange range = ChronicleTimeRangeOptions.Resolve(
            Snapshot.TimeRange,
            DateTimeOffset.Now,
            TimeZoneInfo.Local);
        ChronicleFilter filter = ChronicleFilterOptions.Build(
            range,
            Snapshot.IncludeUndated,
            Snapshot.Domain,
            Snapshot.Rank);
        return new ChronicleQuery(scope, profile, filter, DefaultPageSize);
    }

    private async Task ApplyAsync(CancellationToken cancellationToken)
    {
        ChroniclePageState state = controller.State;
        IReadOnlyList<ChronicleEntryDisplay> entries = Snapshot.Entries;
        if (state.LoadedCount < entries.Count)
        {
            entries = [];
            preferredEntryId = null;
        }
        if (state.LoadedCount > entries.Count)
        {
            ChronicleEntry[] pending = state.Entries
                .Skip(entries.Count)
                .ToArray();
            ChronicleDisplayContext context = await BuildContextAsync(pending, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var merged = entries.ToList();
            foreach (ChronicleEntry entry in pending)
            {
                merged.Add(ChronicleEntryDisplay.FromEntry(entry, context));
            }
            entries = merged;
        }

        string? selectedEntryId = entries.Any(entry =>
                string.Equals(entry.EntryId, preferredEntryId, StringComparison.Ordinal))
            ? preferredEntryId
            : entries.FirstOrDefault()?.EntryId;
        preferredEntryId = selectedEntryId;

        Snapshot = Snapshot with
        {
            Entries = entries,
            SelectedEntryId = selectedEntryId,
            IsBusy = false,
            HasMore = state.HasMore,
            GenerationId = state.GenerationId ?? string.Empty,
            Status = state.LoadState switch
            {
                ChronicleLoadState.LoadingFirstPage => AppLanguage.Text("Loading timeline…"),
                ChronicleLoadState.LoadingMore => AppLanguage.Text("Loading earlier entries…"),
                _ => ChronicleStatusText.DescribeLoadState(
                    state.LoadState,
                    state.LoadedCount),
            },
            StaleMessage = state.RequiresReload ? state.ErrorMessage : null,
            Error = state.RequiresReload
                ? null
                : state.LoadState == ChronicleLoadState.Error
                    ? state.ErrorMessage
                    : null,
            EmptyMessage = state.LoadState == ChronicleLoadState.Empty
                ? ChronicleEmptyStateText.Describe(DetermineEmptyReason())
                : null,
        };
    }

    private async Task<ChronicleDisplayContext> BuildContextAsync(
        IReadOnlyList<ChronicleEntry> entries,
        CancellationToken cancellationToken)
    {
        var itemNames = new Dictionary<string, string>(StringComparer.Ordinal);
        var itemIcons = new Dictionary<string, string>(StringComparer.Ordinal);
        var localizations = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        var resolved = new Dictionary<(InventoryItemKind, string), DomainItemMetadata?>();
        // Share one deadline across the page, including unavailable or uncached metadata.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(2));
        foreach (ChronicleEntry entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (entry.Challenge is { } challenge)
            {
                foreach (string id in challenge.RankedAvatarIds().Distinct(StringComparer.Ordinal))
                    if (metadata.GetDisplayNames(DisplayNameKind.Character, id) is { } avatars)
                        localizations[id] = avatars;
                continue;
            }

            InventoryItemKind kind;
            string typeId;
            string key;
            if (entry.SummaryArguments.TryGetValue("item_key", out string? stableKey) &&
                ChronicleItemKey.TryParse(stableKey, out kind, out typeId))
            {
                key = stableKey;
            }
            else if (entry.ItemId is { Length: > 0 } itemId &&
                (entry.Timelines & (ChronicleTimeline.Character | ChronicleTimeline.Weapon)) != 0)
            {
                kind = (entry.Timelines & ChronicleTimeline.Character) != 0
                    ? InventoryItemKind.Character
                    : InventoryItemKind.Weapon;
                key = typeId = itemId;
            }
            else continue;

            var category = kind == InventoryItemKind.Character ? DisplayNameKind.Character : DisplayNameKind.Weapon;
            var names = metadata.GetDisplayNames(category, typeId);
            if (names is not null) localizations[key] = names;
            if (budget.IsCancellationRequested ||
                (names is not null || !string.IsNullOrWhiteSpace(entry.ItemName)) && !string.IsNullOrWhiteSpace(entry.ItemIconUrl))
                continue;

            if (!resolved.TryGetValue((kind, typeId), out DomainItemMetadata? item))
            {
                try
                {
                    item = await metadata.ResolveItemAsync(kind, typeId, budget.Token)
                        .AsTask().WaitAsync(budget.Token);
                }
                catch (Exception)
                {
                    // Metadata is optional, including when a provider times out.
                    cancellationToken.ThrowIfCancellationRequested();
                }
                resolved[(kind, typeId)] = item;
            }
            if (string.IsNullOrWhiteSpace(entry.ItemName) && !string.IsNullOrWhiteSpace(item?.Name))
                itemNames[key] = item.Name;
            if (string.IsNullOrWhiteSpace(entry.ItemIconUrl) && !string.IsNullOrWhiteSpace(item?.IconUrl))
                itemIcons[key] = item.IconUrl;
        }
        return new ChronicleDisplayContext
        {
            ItemNames = itemNames,
            ItemIcons = itemIcons,
            ItemLocalizations = localizations,
            Achievements = achievements,
            AccountLabels = Snapshot.Accounts.ToDictionary(item => item.Id, item => item.Label),
            DisplayTimeZone = TimeZoneInfo.Local,
        };
    }

    private ChronicleEmptyReason DetermineEmptyReason()
    {
        bool filtered = Snapshot.TimeRange != ChronicleTimeRangePreset.All ||
            Snapshot.Domain is not null ||
            Snapshot.Rank is not null ||
            !Snapshot.IncludeUndated;
        return filtered
            ? ChronicleEmptyReason.FilteredOut
            : ChronicleEmptyReason.NoData;
    }

    private void ShowEmpty(ChronicleEmptyReason reason)
    {
        controller.Reset();
        Set(Snapshot with
        {
            Entries = [],
            SelectedEntryId = null,
            IsBusy = false,
            HasMore = false,
            StaleMessage = null,
            Error = null,
            EmptyMessage = ChronicleEmptyStateText.Describe(reason),
            Status = AppLanguage.Text("No timeline entries match the current selection."),
        });
    }

    private void ShowError(string message)
    {
        controller.Reset();
        Set(Snapshot with
        {
            Entries = [],
            SelectedEntryId = null,
            IsBusy = false,
            HasMore = false,
            StaleMessage = null,
            EmptyMessage = null,
            Error = message,
            Status = AppLanguage.Text("Couldn't load the timeline."),
        });
    }

    private void Set(ChronicleWorkspaceSnapshot snapshot) => Snapshot = snapshot;
}
