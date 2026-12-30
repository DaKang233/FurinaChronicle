// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Metadata;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Chronicle;
using FurinaChronicle.Infrastructure.Metadata;
using FurinaChronicle.Presentation.Chronicle;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Chronicle;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Presentation.History;

public sealed class ChronicleWorkspaceStateTests
{
    private static readonly DateTimeOffset Time =
        new(2026, 10, 1, 12, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public async Task Enter_LoadsLocalizedMainTimelineEntries()
    {
        await using SqliteRepositoryTestContext context =
            SqliteRepositoryTestContext.Create();
        (_, GameAccount account) = await Parents(context);
        await CommitGachaAsync(context, account.Id, "1", Time, rank: 5);
        ChronicleWorkspaceState state = CreateState(context);

        await state.EnterAsync();

        Assert.NotEmpty(state.Snapshot.Entries);
        Assert.Contains(
            state.Snapshot.Entries,
            entry => entry.Title.Contains("Acquired 5-star Character", StringComparison.Ordinal));
        Assert.NotNull(state.Snapshot.SelectedEntry);
        Assert.Contains("Loaded", state.Snapshot.Status);
        string markdown = state.BuildMarkdownReport();
        Assert.Contains("# Chronicle", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("chronicle.", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CachedEntriesLocalizeByIdAndKeepCustomNamesForTheSameItem()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        (_, GameAccount account) = await Parents(context);
        await CommitGachaAsync(context, account.Id, "1", Time, id: "10000089", name: "芙宁娜");
        await CommitGachaAsync(context, account.Id, "2", Time.AddMinutes(1), id: "10000089", name: "自定义");
        var state = new ChronicleWorkspaceState(Service(context), new GetPlayerArchives(context.Archives),
            new GetGameAccounts(context.Archives, context.Accounts), new EmbeddedDisplayNames());
        await state.EnterAsync();
        Assert.Contains(state.Snapshot.Entries, item => item.Title.Contains("Furina", StringComparison.Ordinal));
        Assert.Contains(state.Snapshot.Entries, item => item.Title.Contains("自定义", StringComparison.Ordinal));
        var generation = state.Snapshot.GenerationId;
        await state.ReloadAsync();
        Assert.Equal(generation, state.Snapshot.GenerationId);
        Assert.Contains(state.Snapshot.Entries, item => item.Title.Contains("Furina", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MissingArtwork_ResolvesOncePerPageWithoutReplacingRecordedNames()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        (_, GameAccount account) = await Parents(context);
        await CommitGachaAsync(context, account.Id, "1", Time);
        await CommitGachaAsync(context, account.Id, "2", Time.AddMinutes(1));
        var metadata = new ItemMetadata();
        var state = new ChronicleWorkspaceState(
            Service(context),
            new GetPlayerArchives(context.Archives),
            new GetGameAccounts(context.Archives, context.Accounts), metadata);

        await state.EnterAsync();

        Assert.Equal(1, metadata.Calls);
        Assert.Equal(2, state.Snapshot.Entries.Count);
        Assert.All(state.Snapshot.Entries, entry =>
        {
            Assert.Contains("Synthetic", entry.Title);
            Assert.Equal(ItemMetadata.Artwork, entry.Card.Artwork?.Icon?.AbsoluteUri);
        });
    }

    [Fact]
    public async Task NoArchives_ReportsNoArchiveEmptyState()
    {
        await using SqliteRepositoryTestContext context =
            SqliteRepositoryTestContext.Create();
        ChronicleWorkspaceState state = CreateState(context);

        await state.EnterAsync();

        Assert.Empty(state.Snapshot.Archives);
        Assert.Contains("Create a local archive", state.Snapshot.EmptyMessage);
        Assert.False(state.Snapshot.IsBusy);
    }

    [Fact]
    public async Task ArchiveWithoutAccounts_ReportsNoAccountEmptyState()
    {
        await using SqliteRepositoryTestContext context =
            SqliteRepositoryTestContext.Create();
        await context.Archives.AddAsync(
            SqliteRepositoryTestContext.CreateArchive("空档案"));
        ChronicleWorkspaceState state = CreateState(context);

        await state.EnterAsync();

        Assert.Empty(state.Snapshot.Accounts);
        Assert.Contains("Add a game account", state.Snapshot.EmptyMessage);
    }

    [Fact]
    public async Task EmptyDomainData_ReportsNoDataEmptyState()
    {
        await using SqliteRepositoryTestContext context =
            SqliteRepositoryTestContext.Create();
        await Parents(context);
        ChronicleWorkspaceState state = CreateState(context);

        await state.EnterAsync();

        Assert.Empty(state.Snapshot.Entries);
        Assert.Contains("Import or refresh", state.Snapshot.EmptyMessage);
    }

    [Fact]
    public async Task LoadMore_AppendsWithoutDuplicates()
    {
        await using SqliteRepositoryTestContext context =
            SqliteRepositoryTestContext.Create();
        (_, GameAccount account) = await Parents(context);
        for (int index = 1; index <= 35; index++)
        {
            await CommitGachaAsync(
                context,
                account.Id,
                index.ToString("D4"),
                Time.AddMinutes(index),
                rank: 5);
        }
        ChronicleWorkspaceState state = CreateState(context);
        await state.EnterAsync();

        Assert.Equal(30, state.Snapshot.Entries.Count);
        Assert.True(state.Snapshot.HasMore);

        await state.LoadMoreAsync();

        Assert.Equal(35, state.Snapshot.Entries.Count);
        Assert.False(state.Snapshot.HasMore);
        Assert.Equal(
            state.Snapshot.Entries.Count,
            state.Snapshot.Entries
                .Select(entry => entry.EntryId)
                .Distinct(StringComparer.Ordinal)
                .Count());
    }

    [Fact]
    public async Task Correction_InvalidatesCursorAndShowsStaleMessage()
    {
        await using SqliteRepositoryTestContext context =
            SqliteRepositoryTestContext.Create();
        (_, GameAccount account) = await Parents(context);
        for (int index = 1; index <= 35; index++)
        {
            await CommitGachaAsync(
                context,
                account.Id,
                index.ToString("D4"),
                Time.AddMinutes(index),
                rank: 5);
        }
        ChronicleWorkspaceState state = CreateState(context);
        await state.EnterAsync();
        Assert.True(state.Snapshot.HasMore);

        await CommitGachaAsync(
            context,
            account.Id,
            "0001",
            Time.AddMinutes(2),
            rank: 4,
            kind: DataChangeOperationKind.Correction,
            expectedVersion: 1);

        await state.LoadMoreAsync();

        Assert.Contains("Timeline records changed", state.Snapshot.StaleMessage);
        Assert.Empty(state.Snapshot.Entries);
        Assert.False(state.Snapshot.HasMore);
    }

    [Fact]
    public async Task ClearedCache_ExpiresContinuationAndKeepsLoadedEntries()
    {
        await using SqliteRepositoryTestContext context =
            SqliteRepositoryTestContext.Create();
        (_, GameAccount account) = await Parents(context);
        for (int index = 1; index <= 35; index++)
        {
            await CommitGachaAsync(
                context,
                account.Id,
                index.ToString("D4"),
                Time.AddMinutes(index),
                rank: 5);
        }
        var service = Service(context);
        var state = new ChronicleWorkspaceState(
            service,
            new GetPlayerArchives(context.Archives),
            new GetGameAccounts(context.Archives, context.Accounts));
        await state.EnterAsync();
        await service.ClearCacheAsync(
            new ChronicleScope(ChronicleScopeKind.Account, account.Id));

        await state.LoadMoreAsync();

        Assert.Contains("snapshot expired", state.Snapshot.StaleMessage);
        Assert.NotEmpty(state.Snapshot.Entries);
        Assert.False(state.Snapshot.HasMore);

        await CommitGachaAsync(context, account.Id, "0036", Time.AddMinutes(36));
        string previousFirst = state.Snapshot.Entries[0].EntryId;
        await state.ReloadAsync();

        Assert.Null(state.Snapshot.StaleMessage);
        Assert.True(state.Snapshot.HasMore);
        Assert.Equal(30, state.Snapshot.Entries.Count);
        Assert.NotEqual(previousFirst, state.Snapshot.Entries[0].EntryId);
        await state.LoadMoreAsync();
        Assert.Equal(36, state.Snapshot.Entries.Count);
    }

    [Fact]
    public async Task AccountSelection_ReplacesSameSizePageAndRetainsExplicitArchiveScope()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        (PlayerArchive archive, GameAccount first) = await Parents(context);
        GameAccount second = SqliteRepositoryTestContext.CreateAccount(archive.Id, "800000002");
        await context.Accounts.AddAsync(second);
        await CommitGachaAsync(context, first.Id, "1", Time);
        await CommitGachaAsync(context, second.Id, "2", Time.AddMinutes(1));

        var state = CreateState(context);
        await state.EnterAsync();
        await state.SelectAccountAsync(first.Id);
        var original = Assert.Single(state.Snapshot.Entries);
        Assert.Contains(first.Uid, original.AccountText);

        await state.SelectAccountAsync(second.Id);
        Assert.Equal(second.Id, state.Snapshot.SelectedAccountId);
        var current = Assert.Single(state.Snapshot.Entries);
        Assert.Contains(second.Uid, current.AccountText);
        Assert.NotEqual(original.EntryId, current.EntryId);
        Assert.DoesNotContain(first.Uid, state.BuildMarkdownReport());

        await state.SelectAccountAsync(Guid.Empty);
        Assert.Equal(2, state.Snapshot.Entries.Count);
        await state.ReloadAsync();
        Assert.Null(state.Snapshot.SelectedAccountId);
        Assert.Equal(2, state.Snapshot.Entries.Count);
    }

    [Fact]
    public async Task Reload_RetriesArchiveReadAndDiscoversNewAccounts()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        (PlayerArchive archive, _) = await Parents(context);
        var repo = new DeferredArchiveRepository(context.Archives) { FailOnce = true };
        var state = new ChronicleWorkspaceState(
            Service(context),
            new GetPlayerArchives(repo),
            new GetGameAccounts(context.Archives, context.Accounts)) { SelectAllAccountsByDefault = true };

        await state.EnterAsync();
        Assert.NotNull(state.Snapshot.Error);
        await state.ReloadAsync();
        Assert.Null(state.Snapshot.Error);
        Assert.Single(state.Snapshot.Accounts);
        GameAccount another = SqliteRepositoryTestContext.CreateAccount(archive.Id, "800000002");
        await context.Accounts.AddAsync(another);
        await CommitGachaAsync(context, another.Id, "2", Time);

        await state.ReloadAsync();
        Assert.Null(state.Snapshot.SelectedAccountId);
        Assert.Equal(2, state.Snapshot.Accounts.Count);
        Assert.Contains(another.Uid, Assert.Single(state.Snapshot.Entries).AccountText);
    }

    [Fact]
    public async Task DelayedAccountList_CannotOverwriteANewerArchiveSelection()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        (PlayerArchive first, _) = await Parents(context);
        (PlayerArchive second, GameAccount target) = await Parents(context);
        await CommitGachaAsync(context, target.Id, "2", Time);
        var repo = new DeferredArchiveRepository(context.Archives) { PauseFor = first.Id };
        var state = new ChronicleWorkspaceState(
            Service(context),
            new GetPlayerArchives(context.Archives),
            new GetGameAccounts(repo, context.Accounts));

        Task pending = state.SelectArchiveAsync(first.Id);
        await repo.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await state.SelectArchiveAsync(second.Id);
        repo.Release.SetResult();
        await pending;

        Assert.Equal(second.Id, state.Snapshot.SelectedArchiveId);
        Assert.Equal(target.Id, state.Snapshot.SelectedAccountId);
        Assert.Equal(target.Id, Assert.Single(state.Snapshot.Accounts).Id);
        Assert.Single(state.Snapshot.Entries);
        Assert.False(state.Snapshot.IsBusy);
        Assert.Null(state.Snapshot.Error);
    }

    [Fact]
    public async Task FilterToEmptyDomain_ReportsFilteredOutEmptyState()
    {
        await using SqliteRepositoryTestContext context =
            SqliteRepositoryTestContext.Create();
        (_, GameAccount account) = await Parents(context);
        await CommitGachaAsync(context, account.Id, "1", Time, rank: 5);
        ChronicleWorkspaceState state = CreateState(context);
        await state.EnterAsync();
        Assert.NotEmpty(state.Snapshot.Entries);

        await state.SetDomainAsync(ChronicleDomain.Achievement);

        Assert.Empty(state.Snapshot.Entries);
        Assert.Contains("filters", state.Snapshot.EmptyMessage);
    }

    [Fact]
    public async Task ApplyFilters_ReloadsOnceAndPreservesTimelineAndAccount()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        (_, GameAccount account) = await Parents(context);
        await CommitGachaAsync(context, account.Id, "1", Time);
        var service = new TrackingChronicleService(Service(context));
        var state = new ChronicleWorkspaceState(service, new GetPlayerArchives(context.Archives),
            new GetGameAccounts(context.Archives, context.Accounts));
        await state.EnterAsync();
        await state.SetTimelineAsync(ChronicleTimeline.Character);
        var original = state.Snapshot.Entries.Select(item => item.EntryId).ToArray();
        Assert.NotEmpty(original);
        int before = service.Calls;

        Task FilterAsync() => state.ApplyFiltersAsync(ChronicleGranularity.Detailed,
            ChronicleTimeRangePreset.Last30Days, ChronicleDomain.Gacha, 4,
            includeStateChanges: true, includeUndated: false);
        await FilterAsync();
        await FilterAsync();

        Assert.Equal(before + 1, service.Calls);
        ChronicleQuery query = Assert.IsType<ChronicleQuery>(service.LastQuery);
        Assert.Equal(new ChronicleScope(ChronicleScopeKind.Account, account.Id), query.Scope);
        Assert.Equal(new ChronicleProfileRequest(ChronicleTimeline.Character,
            ChronicleGranularity.Detailed, IncludeStateChanges: true), query.Profile);
        Assert.NotNull(query.Filter.From);
        Assert.Equal(ChronicleDomain.Gacha, Assert.Single(query.Filter.Domains!));
        Assert.Equal(4, Assert.Single(query.Filter.Ranks!));
        Assert.False(query.Filter.IncludeUndated);
        Assert.Empty(state.Snapshot.Entries);

        await state.ApplyFiltersAsync(ChronicleGranularity.Default, ChronicleTimeRangePreset.All,
            null, null, includeStateChanges: false, includeUndated: true);
        Assert.Equal(before + 2, service.Calls);
        Assert.Equal(original, state.Snapshot.Entries.Select(item => item.EntryId));
        Assert.Equal(ChronicleTimeline.Character, state.Snapshot.Timeline);
        Assert.Equal(account.Id, state.Snapshot.SelectedAccountId);
    }

    [Fact]
    public async Task Cancel_StopsInFlightQueryWithoutThrowing()
    {
        await using SqliteRepositoryTestContext context =
            SqliteRepositoryTestContext.Create();
        (_, GameAccount account) = await Parents(context);
        await CommitGachaAsync(context, account.Id, "1", Time, rank: 5);
        var slow = new TrackingChronicleService(Service(context), pauseFirstQuery: true);
        var state = new ChronicleWorkspaceState(
            slow,
            new GetPlayerArchives(context.Archives),
            new GetGameAccounts(context.Archives, context.Accounts));

        Task entering = state.EnterAsync();
        await slow.FirstQueryStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        state.Cancel();
        await entering;

        Assert.False(state.Snapshot.IsBusy);
    }

    private static ChronicleWorkspaceState CreateState(
        SqliteRepositoryTestContext context) => new(
        Service(context),
        new GetPlayerArchives(context.Archives),
        new GetGameAccounts(context.Archives, context.Accounts));

    private static SqliteChronicleQueryService Service(
        SqliteRepositoryTestContext context) => new(
        context.Database,
        context.Gacha,
        context.Accounts,
        context.AtomicGacha);

    private static async Task<(PlayerArchive, GameAccount)> Parents(
        SqliteRepositoryTestContext context)
    {
        PlayerArchive archive = SqliteRepositoryTestContext.CreateArchive();
        GameAccount account = SqliteRepositoryTestContext.CreateAccount(archive.Id);
        await context.Archives.AddAsync(archive);
        await context.Accounts.AddAsync(account);
        return (archive, account);
    }

    private static async Task CommitGachaAsync(
        SqliteRepositoryTestContext context,
        Guid accountId,
        string externalId,
        DateTimeOffset time,
        int rank = 5,
        DataChangeOperationKind kind = DataChangeOperationKind.Import,
        long? expectedVersion = null,
        string id = "synthetic-five",
        string name = "Synthetic")
    {
        var record = new GachaRecord(
            accountId,
            externalId,
            name,
            rank,
            time)
        {
            ItemId = id,
            ItemType = "Character",
            UigfGachaType = "301",
            Provenance = new RecordProvenance(DataOrigin.StandardImport),
        };
        var mutation = new GachaFactMutation(
            new GachaFactReference(accountId, externalId),
            record,
            expectedVersion is null ? null : new FactVersion(expectedVersion.Value));
        var request = new GachaAtomicChangeRequest(
            OperationId.New(),
            kind,
            DataOrigin.StandardImport,
            "synthetic chronicle workspace test",
            time,
            time,
            [mutation],
            captureUndo: true);
        GachaAtomicChangeResult result = await context.AtomicGacha.CommitAsync(
            request);
        Assert.Equal(ChangeExecutionStatus.Applied, result.Status);
    }

    private sealed class ItemMetadata : IDomainMetadataService
    {
        public const string Artwork = "https://enka.network/ui/UI_AvatarIcon_Synthetic.png";
        public int Calls { get; private set; }

        public ValueTask<DomainItemMetadata?> ResolveItemAsync(
            InventoryItemKind kind, string typeId, CancellationToken cancellationToken = default)
        {
            Calls++;
            return ValueTask.FromResult<DomainItemMetadata?>(
                new(kind, typeId, "后备名称", 5, Artwork, "Synthetic"));
        }

        public ValueTask<ChallengeScheduleMetadata?> ResolveScheduleAsync(
            ChallengeMode mode, string seasonId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ChallengeScheduleMetadata?>(null);
    }

    private sealed class DeferredArchiveRepository(IPlayerArchiveRepository inner) : IPlayerArchiveRepository
    {
        public Guid? PauseFor { get; init; }
        public bool FailOnce { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IReadOnlyList<PlayerArchive>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            if (!FailOnce) return inner.GetAllAsync(cancellationToken);
            FailOnce = false;
            throw new IOException("Synthetic read failure");
        }

        public async Task<PlayerArchive?> GetByIdAsync(Guid archiveId, CancellationToken cancellationToken = default)
        {
            var archive = await inner.GetByIdAsync(archiveId, cancellationToken);
            if (archiveId == PauseFor)
            {
                Started.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            return archive;
        }

        public Task AddAsync(PlayerArchive archive, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task UpdateAsync(PlayerArchive archive, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class TrackingChronicleService(
        IChronicleQueryService inner, bool pauseFirstQuery = false) : IChronicleQueryService
    {
        private int calls;

        public int Calls => calls;
        public ChronicleQuery? LastQuery { get; private set; }

        public TaskCompletionSource FirstQueryStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ChroniclePage> QueryAsync(
            ChronicleQuery query,
            CancellationToken cancellationToken = default)
        {
            LastQuery = query;
            if (Interlocked.Increment(ref calls) == 1 && pauseFirstQuery)
            {
                FirstQueryStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            return await inner.QueryAsync(query, cancellationToken);
        }

        public Task RebuildAsync(
            ChronicleScope scope,
            IChronicleItemCatalogSnapshot itemCatalog,
            CancellationToken cancellationToken = default) =>
            inner.RebuildAsync(scope, itemCatalog, cancellationToken);

        public Task ClearCacheAsync(
            ChronicleScope scope,
            CancellationToken cancellationToken = default) =>
            inner.ClearCacheAsync(scope, cancellationToken);

        public Task ExportMarkdownAsync(
            ChronicleQuery query,
            TextWriter destination,
            CancellationToken cancellationToken = default) =>
            inner.ExportMarkdownAsync(query, destination, cancellationToken);
    }
}
