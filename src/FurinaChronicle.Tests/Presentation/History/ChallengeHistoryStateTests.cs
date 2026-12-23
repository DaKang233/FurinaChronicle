// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.HistoryDomains;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Presentation.History;

public sealed class ChallengeHistoryStateTests
{
    private static readonly DateTimeOffset Time =
        new(2026, 10, 1, 12, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public async Task NoArchives_ReportsNoArchiveEmptyState()
    {
        await using SqliteRepositoryTestContext context =
            SqliteRepositoryTestContext.Create();
        var state = CreateState(context);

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
        var state = CreateState(context);

        await state.EnterAsync();

        Assert.Empty(state.Snapshot.Accounts);
        Assert.Contains("Add a game account", state.Snapshot.EmptyMessage);
    }

    [Fact]
    public async Task SeasonsAndObservations_FollowLatestFirstAndModeSwitch()
    {
        await using SqliteRepositoryTestContext context =
            SqliteRepositoryTestContext.Create();
        (_, GameAccount account) = await Parents(context);
        await CommitChallengeAsync(
            context,
            Abyss(account.Id, "season-0", Time.AddDays(-10), 3));
        await CommitChallengeAsync(
            context,
            Abyss(account.Id, "season-1", Time, 3));
        await CommitChallengeAsync(
            context,
            Theater(account.Id, "31", Time.AddDays(-1)));
        var state = CreateState(context);

        await state.EnterAsync();

        Assert.Equal(ChallengeMode.SpiralAbyss, state.Snapshot.Mode);
        Assert.Equal(new[] { "season-1", "season-0" }, state.Snapshot.Seasons);
        Assert.Equal("season-1", state.Snapshot.SelectedSeasonId);
        Assert.Single(state.Snapshot.Observations);
        Assert.StartsWith("Occurred", state.Snapshot.Observations[0].OccurredText);

        await state.SetSeasonAsync("season-0");

        Assert.Equal("season-0", state.Snapshot.SelectedSeasonId);
        Assert.Single(state.Snapshot.Observations);

        await state.SetModeAsync(ChallengeMode.ImaginariumTheater);

        Assert.Equal(ChallengeMode.ImaginariumTheater, state.Snapshot.Mode);
        Assert.Equal(new[] { "31" }, state.Snapshot.Seasons);
        Assert.Single(state.Snapshot.Observations);
        Assert.Contains("Imaginarium Theater", state.Snapshot.Observations[0].Title);

        await state.SetModeAsync(ChallengeMode.StygianOnslaught);

        Assert.Empty(state.Snapshot.Seasons);
        Assert.Empty(state.Snapshot.Observations);
        Assert.Contains("Stygian Onslaught", state.Snapshot.EmptyMessage);
    }

    [Fact]
    public async Task Paging_UsesOffsetAndTotalCount()
    {
        await using SqliteRepositoryTestContext context =
            SqliteRepositoryTestContext.Create();
        (_, GameAccount account) = await Parents(context);
        for (int index = 1; index <= 25; index++)
        {
            await CommitChallengeAsync(
                context,
                Abyss(account.Id, "season-1", Time.AddMinutes(-index), 3),
                commitAt: Time);
        }
        var state = CreateState(context);

        await state.EnterAsync();

        Assert.Equal(20, state.Snapshot.Observations.Count);
        Assert.Equal(25, state.Snapshot.TotalCount);
        Assert.True(state.Snapshot.HasNext);

        await state.NextPageAsync();

        Assert.Equal(5, state.Snapshot.Observations.Count);
        Assert.Equal(20, state.Snapshot.Offset);
        Assert.True(state.Snapshot.HasPrevious);

        await state.PreviousPageAsync();

        Assert.Equal(20, state.Snapshot.Observations.Count);
        Assert.Equal(0, state.Snapshot.Offset);
    }

    [Theory]
    [InlineData(ChallengeMode.SpiralAbyss)]
    [InlineData(ChallengeMode.ImaginariumTheater)]
    [InlineData(ChallengeMode.StygianOnslaught)]
    public async Task ArchiveKeepsUnsupportedObservationsButEveryVisiblePageUsesTheLastQualifiedSnapshot(ChallengeMode mode)
    {
        await using var context = SqliteRepositoryTestContext.Create();
        (_, var account) = await Parents(context);
        RecordProvenance At(int minutes) => new(DataOrigin.OfficialApi,
            new RecordTimestamps(ObservedAt: Time.AddMinutes(minutes)));
        var good = CompleteChallengeFixture.Observation(mode, account.Id, "current", At(0));
        await CommitChallengeAsync(context, good);
        await CommitChallengeAsync(context, new ChallengeObservation(ChallengeObservationId.New(), account.Id, mode,
            "current", good.PeriodStart, good.PeriodEnd, DataCompleteness.Partial, good.SpiralAbyssFloors, At(1),
            good.Stages, good.Difficulty, good.MedalCount, good.SpiralAbyssStatistics,
            good.TheaterStatistics, good.StygianStatistics, good.MultiplayerStages));
        foreach (string season in new[] { "current", "summary-only" })
            await CommitChallengeAsync(context, new ChallengeObservation(ChallengeObservationId.New(), account.Id,
                mode, season, null, null, DataCompleteness.Complete, [], At(2),
                difficulty: good.Difficulty, medalCount: good.MedalCount,
                spiralAbyssStatistics: good.SpiralAbyssStatistics, theaterStatistics: good.TheaterStatistics,
                stygianStatistics: good.StygianStatistics));

        var store = context.AtomicGacha;
        var raw = await store.GetChallengeObservationPageAsync(new(account.Id, mode, Limit: 1));
        Assert.Equal(4, raw.TotalCount);
        var visible = await store.GetChallengeObservationPageAsync(new(account.Id, mode, Limit: 1, CompleteSeasonsOnly: true));
        Assert.Equal(1, visible.TotalCount);
        Assert.Equal(good.ObservationId, Assert.Single(visible.Items).ObservationId);
        Assert.Empty((await store.GetChallengeObservationPageAsync(
            new(account.Id, mode, Offset: 1, Limit: 1, CompleteSeasonsOnly: true))).Items);
        Assert.Equal(good.ObservationId, (await store.GetCurrentChallengeEvidenceAsync(account.Id, mode, "current"))?.ObservationId);
        Assert.Null(await store.GetCurrentChallengeEvidenceAsync(account.Id, mode, "summary-only"));

        var state = CreateState(context);
        await state.EnterAsync();
        await state.SetModeAsync(mode);
        Assert.Equal("current", Assert.Single(state.Snapshot.Seasons));
        Assert.Equal(1, state.Snapshot.TotalCount);
        var view = Assert.Single(state.Snapshot.Observations);
        Assert.Equal(good.ObservationId.Value, view.ObservationId);
        Assert.Contains(Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), view.CollectionTimeText);
        Assert.Contains(view.DetailSections, section => section.PlainText.Length > 0);
    }

    [Fact]
    public async Task NewSelection_CancelsPreviousQueryAndKeepsLatestSelection()
    {
        await using SqliteRepositoryTestContext context =
            SqliteRepositoryTestContext.Create();
        (PlayerArchive archive, GameAccount first) = await Parents(context);
        GameAccount second = SqliteRepositoryTestContext.CreateAccount(
            archive.Id, uid: "800000099", displayName: "第二账号");
        await context.Accounts.AddAsync(second);
        await CommitChallengeAsync(
            context,
            Abyss(first.Id, "season-1", Time, 3));
        var slow = new FirstPageSlowChallengeStore(context.AtomicGacha);
        var state = new ChallengeHistoryState(
            slow,
            new GetPlayerArchives(context.Archives),
            new GetGameAccounts(context.Archives, context.Accounts));

        Task entering = state.EnterAsync();
        await slow.FirstPageStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Task selecting = state.SelectAccountAsync(second.Id);
        await Task.WhenAll(entering, selecting);

        Assert.Equal(second.Id, state.Snapshot.SelectedAccountId);
        Assert.False(state.Snapshot.IsBusy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecentSeasonIsDefaultEvenWhenPreviousIsFetchedAtTheSameTimeOrLater(bool sameTime)
    {
        await using var context = SqliteRepositoryTestContext.Create();
        (_, var account) = await Parents(context);
        ChallengeObservation ForPeriod(string id, DateTimeOffset start, DateTimeOffset fetched) => new(
            ChallengeObservationId.New(), account.Id, ChallengeMode.SpiralAbyss, id, start, start.AddDays(30),
            DataCompleteness.Complete, Abyss(account.Id, id, start.AddDays(1), 3).SpiralAbyssFloors,
            new RecordProvenance(DataOrigin.OfficialApi, new RecordTimestamps(ObservedAt: fetched, FetchedAt: fetched)),
            spiralAbyssStatistics: new(1, 1, "9-1", 3));
        await CommitChallengeAsync(context, ForPeriod("current", Time.AddDays(-5), Time));
        await CommitChallengeAsync(context, ForPeriod("previous", Time.AddDays(-35), sameTime ? Time : Time.AddSeconds(2)));
        var state = CreateState(context);
        await state.EnterAsync();
        Assert.Equal(new[] { "current", "previous" }, state.Snapshot.Seasons);
        Assert.Equal("current", state.Snapshot.SelectedSeasonId);
        await state.SetSeasonAsync("previous");
        await state.ReloadAsync();
        Assert.Equal("previous", state.Snapshot.SelectedSeasonId);
    }

    private static ChallengeHistoryState CreateState(
        SqliteRepositoryTestContext context) => new(
        context.AtomicGacha,
        new GetPlayerArchives(context.Archives),
        new GetGameAccounts(context.Archives, context.Accounts));

    private static async Task<(PlayerArchive, GameAccount)> Parents(
        SqliteRepositoryTestContext context)
    {
        PlayerArchive archive = SqliteRepositoryTestContext.CreateArchive();
        GameAccount account = SqliteRepositoryTestContext.CreateAccount(archive.Id);
        await context.Archives.AddAsync(archive);
        await context.Accounts.AddAsync(account);
        return (archive, account);
    }

    private static async Task CommitChallengeAsync(
        SqliteRepositoryTestContext context,
        ChallengeObservation observation,
        DateTimeOffset? commitAt = null)
    {
        DateTimeOffset commit = commitAt ??
            observation.Provenance.Timestamps.ObservedAt ??
            Time;
        ArchiveOperationResult result =
            await context.AtomicGacha.CommitChallengeObservationsAsync(
                new ChallengeObservationCommitRequest(
                    OperationId.New(),
                    DataChangeOperationKind.Refresh,
                    DataOrigin.OfficialApi,
                    "synthetic challenge observation",
                    commit,
                    commit,
                    [observation]));
        Assert.Equal(ChangeExecutionStatus.Applied, result.Status);
    }

    private static ChallengeObservation Abyss(
        Guid accountId, string seasonId, DateTimeOffset occurredAt, int stars)
    {
        var time = OccurrenceTime.At(occurredAt, TimePrecision.Second);
        SpiralAbyssBattleResult Half(int index) => new(index, time,
            [new ChallengeParticipant(index.ToString(), "角色", null, 90, 5)], []);
        return new(ChallengeObservationId.New(), accountId, ChallengeMode.SpiralAbyss, seasonId, null, null,
            DataCompleteness.Complete, [new SpiralAbyssFloorResult(9, DataCompleteness.Complete,
                [new SpiralAbyssChamberResult(1, stars, time, [Half(1), Half(2)])])],
            new RecordProvenance(DataOrigin.OfficialApi, new RecordTimestamps(ObservedAt: occurredAt.AddMinutes(5))),
            spiralAbyssStatistics: new(1, 1, "9-1", stars));
    }

    private static ChallengeObservation Theater(
        Guid accountId, string seasonId, DateTimeOffset occurredAt) =>
        CompleteChallengeFixture.Observation(ChallengeMode.ImaginariumTheater, accountId, seasonId,
            new RecordProvenance(DataOrigin.OfficialApi, new RecordTimestamps(ObservedAt: occurredAt.AddMinutes(5))));

    private sealed class FirstPageSlowChallengeStore(
        IArchiveDomainHistoryStore inner) : IArchiveDomainHistoryStore
    {
        private int pageCalls;

        public TaskCompletionSource FirstPageStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ArchiveDomainPage<ChallengeObservation>>
            GetChallengeObservationPageAsync(
                ChallengeObservationPageQuery query,
                CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref pageCalls) == 1)
            {
                FirstPageStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            return await inner.GetChallengeObservationPageAsync(
                query,
                cancellationToken);
        }

        public Task<ArchiveOperationResult> CommitItemObservationsAsync(
            ItemObservationCommitRequest request,
            CancellationToken cancellationToken = default) =>
            inner.CommitItemObservationsAsync(request, cancellationToken);

        public Task<ArchiveOperationResult> CommitManualAcquisitionsAsync(
            ManualAcquisitionCommitRequest request,
            CancellationToken cancellationToken = default) =>
            inner.CommitManualAcquisitionsAsync(request, cancellationToken);

        public Task<ArchiveOperationResult> CommitChallengeObservationsAsync(
            ChallengeObservationCommitRequest request,
            CancellationToken cancellationToken = default) =>
            inner.CommitChallengeObservationsAsync(request, cancellationToken);

        public Task<IReadOnlyList<ItemStateObservation>> GetItemObservationsAsync(
            Guid gameAccountId,
            InventoryItemKind? kind = null,
            CancellationToken cancellationToken = default) =>
            inner.GetItemObservationsAsync(gameAccountId, kind, cancellationToken);

        public Task<ArchiveDomainPage<ItemStateObservation>>
            GetItemObservationPageAsync(
                ItemObservationPageQuery query,
                CancellationToken cancellationToken = default) =>
            inner.GetItemObservationPageAsync(query, cancellationToken);

        public Task<IReadOnlyList<ManualAcquisitionState>>
            GetManualAcquisitionsAsync(
                Guid gameAccountId,
                bool includeDeleted = false,
                CancellationToken cancellationToken = default) =>
            inner.GetManualAcquisitionsAsync(
                gameAccountId,
                includeDeleted,
                cancellationToken);

        public Task<ArchiveDomainPage<ManualAcquisitionState>>
            GetManualAcquisitionPageAsync(
                ManualAcquisitionPageQuery query,
                CancellationToken cancellationToken = default) =>
            inner.GetManualAcquisitionPageAsync(query, cancellationToken);

        public Task<IReadOnlyList<ChallengeObservation>>
            GetChallengeObservationsAsync(
                Guid gameAccountId,
                ChallengeMode? mode = null,
                CancellationToken cancellationToken = default) =>
            inner.GetChallengeObservationsAsync(
                gameAccountId,
                mode,
                cancellationToken);

        public Task<ChallengeObservation?> GetCurrentChallengeEvidenceAsync(
            Guid gameAccountId,
            ChallengeMode mode,
            string seasonId,
            CancellationToken cancellationToken = default) =>
            inner.GetCurrentChallengeEvidenceAsync(
                gameAccountId,
                mode,
                seasonId,
                cancellationToken);

        public Task<IReadOnlyList<DomainRevisionItem>> GetDomainRevisionsAsync(
            Guid changeSetId,
            CancellationToken cancellationToken = default) =>
            inner.GetDomainRevisionsAsync(changeSetId, cancellationToken);

        public Task<IReadOnlyList<ManualAcquisitionRevisionItem>>
            GetManualAcquisitionRevisionsAsync(
                Guid gameAccountId,
                CancellationToken cancellationToken = default) =>
            inner.GetManualAcquisitionRevisionsAsync(
                gameAccountId,
                cancellationToken);
    }
}
