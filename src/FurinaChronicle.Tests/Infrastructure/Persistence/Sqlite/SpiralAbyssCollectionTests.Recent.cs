// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.HistoryDomains.Collecting;

namespace FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

public sealed partial class SpiralAbyssCollectionTests
{
    [Fact]
    public async Task FirstAbyssCollectionCreatesOneCopyWithBothPeriodsAndReusesIt()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var other = await AddAccountAsync(context, "other");
        var target = await FirstCollectionFixture.PrepareAsync(context);
        var account = target.Account;
        using var source = new TestSource();
        source.FetchOverride = (period, _) => Task.FromResult(RecentSnapshot(period, source.Time));
        var collector = CreateCollector(context, source, account);
        var passport = CreatePassport();

        var result = await collector.ExecuteRecentAsync(account.PlayerArchiveId, account.Id, passport, target: target);
        var next = await FirstCollectionFixture.AssertCreatedAsync(context, target, result.Commit);
        var replay = await collector.ExecuteRecentAsync(account.PlayerArchiveId, account.Id, passport, target: next);
        Assert.Equal(ChangeExecutionStatus.NoOp, replay.Commit?.Status);
        await FirstCollectionFixture.AssertSeasonsAfterReopenAsync(
            context, target, ChallengeMode.SpiralAbyss, other.Id, "900", "901");
    }

    [Fact]
    public async Task SameRoleAddedDuringFirstAbyssCollectionRejectsStaleTargetUntilRetry()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await FirstCollectionFixture.PrepareAsync(context);
        var account = target.Account;
        var prepare = new PrepareCollectionTarget(context.Archives, context.Accounts);
        var identity = account.RoleIdentity!.NaturalIdentity;
        var competing = await prepare.ExecuteAsync(account.PlayerArchiveId, identity);
        Assert.True(competing.CreateAccount);
        Assert.NotEqual(account.Id, competing.Account.Id);
        using var source = new TestSource();
        source.FetchOverride = async (period, _) =>
        {
            if (period == SpiralAbyssPeriod.Previous)
            {
                await FirstCollectionFixture.AssertEmptyAsync(context, target);
                await context.Accounts.AddAsync(competing.Account);
            }
            return RecentSnapshot(period, source.Time);
        };
        var collector = CreateCollector(context, source, account);
        var passport = CreatePassport();
        var lost = await collector.ExecuteRecentAsync(account.PlayerArchiveId, account.Id, passport, target: target);
        Assert.Equal(ChangeExecutionStatus.Conflict, lost.Commit?.Status);
        Assert.Null(await context.Accounts.GetByIdAsync(account.Id));
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(account.Id));
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(competing.Account.Id));

        source.FetchOverride = (period, _) => Task.FromResult(RecentSnapshot(period, source.Time));
        var next = await prepare.ExecuteAsync(account.PlayerArchiveId, identity);
        Assert.False(next.CreateAccount);
        Assert.Equal(competing.Account.Id, next.Account.Id);
        var retry = await collector.ExecuteRecentAsync(account.PlayerArchiveId, next.Account.Id, passport, target: next);
        Assert.Equal(ChangeExecutionStatus.Applied, retry.Commit?.Status);
        Assert.Single(await context.Accounts.GetByArchiveIdAsync(account.PlayerArchiveId));
        Assert.Equal(2, (await context.AtomicGacha.GetChallengeObservationsAsync(next.Account.Id)).Count);
    }

    [Theory]
    [InlineData(SpiralAbyssCollectionStatus.NotUnlocked)]
    [InlineData(SpiralAbyssCollectionStatus.VerificationCanceled)]
    [InlineData(SpiralAbyssCollectionStatus.AuthenticationRequired)]
    public async Task NoValidFirstAbyssBatchLeavesNoAccount(SpiralAbyssCollectionStatus expected)
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await FirstCollectionFixture.PrepareAsync(context);
        using var source = new TestSource();
        source.FetchOverride = (period, _) => Task.FromResult(
            period == SpiralAbyssPeriod.Current && expected != SpiralAbyssCollectionStatus.NotUnlocked
                ? RecentSnapshot(period, source.Time) : new SpiralAbyssSourceResult(expected));
        var result = await CreateCollector(context, source, target.Account).ExecuteRecentAsync(
            target.Account.PlayerArchiveId, target.Account.Id, CreatePassport(), target: target);
        Assert.Equal(expected, result.Status);
        Assert.Null(result.Commit);
        await FirstCollectionFixture.AssertEmptyAsync(context, target);
    }

    [Fact]
    public async Task BothPeriodsShareOneCommitAndUndoWithoutCreatingReplayObservations()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await AddAccountAsync(context, "recent-abyss");
        using var source = new TestSource();
        source.FetchOverride = (period, _) => Task.FromResult(RecentSnapshot(period, source.Time));
        var collector = CreateCollector(context, source, target);
        var passport = CreatePassport();
        var first = await collector.ExecuteRecentAsync(target.PlayerArchiveId, target.Id, passport,
            verificationPrompt: (_, _) => throw new InvalidOperationException("No challenge in this fixture"));
        Assert.Equal(ChangeExecutionStatus.Applied, first.Commit?.Status);
        Assert.Equal(new[] { SpiralAbyssPeriod.Current, SpiralAbyssPeriod.Previous }, source.RequestedPeriods);
        Assert.All(source.PromptAvailable, Assert.True);
        var stored = await context.AtomicGacha.GetChallengeObservationsAsync(target.Id);
        Assert.Equal(2, stored.Count);
        Assert.All(stored, item => Assert.Equal(DataCompleteness.Complete, item.Completeness));
        Assert.Single(stored.Select(item => item.Provenance.AcquisitionBatchId).Distinct());
        Assert.Equal(ChangeExecutionStatus.NoOp,
            (await collector.ExecuteRecentAsync(target.PlayerArchiveId, target.Id, passport)).Commit?.Status);
        Assert.Equal(ChangeExecutionStatus.Applied, (await ((IArchiveOperationHistoryStore)context.AtomicGacha).UndoLatestAsync(
            new ArchiveUndoRequest(OperationId.New(), target.PlayerArchiveId, source.Time.Now, source.Time.Now))).Status);
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
    }

    [Theory]
    [InlineData(SpiralAbyssCollectionStatus.Empty)]
    [InlineData(SpiralAbyssCollectionStatus.NotUnlocked)]
    public async Task EmptyPreviousPeriodDoesNotPreventSavingCurrent(SpiralAbyssCollectionStatus empty)
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await AddAccountAsync(context, "empty-previous");
        using var source = new TestSource();
        source.FetchOverride = (period, _) => Task.FromResult(period == SpiralAbyssPeriod.Current
            ? RecentSnapshot(period, source.Time) : new SpiralAbyssSourceResult(empty)
            {
                EmptySeason = empty == SpiralAbyssCollectionStatus.Empty
                    ? new("900", DateTimeOffset.FromUnixTimeSeconds(1793000000),
                        DateTimeOffset.FromUnixTimeSeconds(1793999999), source.Time.Now) : null,
            });
        var result = await CreateCollector(context, source, target).ExecuteRecentAsync(target.PlayerArchiveId, target.Id, CreatePassport());
        Assert.Equal(ChangeExecutionStatus.Applied, result.Commit?.Status);
        Assert.Single(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
    }

    [Theory]
    [InlineData(SpiralAbyssCollectionStatus.AuthenticationRequired)]
    [InlineData(SpiralAbyssCollectionStatus.RateLimited)]
    [InlineData(SpiralAbyssCollectionStatus.InvalidResponse)]
    [InlineData(SpiralAbyssCollectionStatus.IncompleteSeason)]
    [InlineData(SpiralAbyssCollectionStatus.VerificationCanceled)]
    public async Task FailedPreviousPeriodDoesNotLeaveCurrentPartiallySaved(SpiralAbyssCollectionStatus failure)
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await AddAccountAsync(context, "failed-previous");
        using var source = new TestSource();
        source.FetchOverride = (period, _) => Task.FromResult(period == SpiralAbyssPeriod.Current
            ? RecentSnapshot(period, source.Time) : new SpiralAbyssSourceResult(failure, ProviderCode: -100));
        var result = await CreateCollector(context, source, target).ExecuteRecentAsync(target.PlayerArchiveId, target.Id, CreatePassport());
        Assert.Equal(failure, result.Status);
        Assert.Equal(-100, result.ProviderCode);
        Assert.Null(result.Commit);
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
    }

    [Fact]
    public async Task DuplicatePeriodIdentityCannotBeSavedAsTwoDifferentObservations()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await AddAccountAsync(context, "duplicate-period");
        using var source = new TestSource();
        source.FetchOverride = (_, _) => Task.FromResult(RecentSnapshot(SpiralAbyssPeriod.Current, source.Time));
        var result = await CreateCollector(context, source, target).ExecuteRecentAsync(target.PlayerArchiveId, target.Id, CreatePassport());
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse, result.Status);
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
    }

    [Fact]
    public async Task RepeatedSeasonIdWithEmptyPreviousPeriodRejectsBoth()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await AddAccountAsync(context, "duplicate-empty-period");
        using var source = new TestSource();
        source.FetchOverride = (period, _) => Task.FromResult(period == SpiralAbyssPeriod.Current
            ? RecentSnapshot(period, source.Time) : new SpiralAbyssSourceResult(SpiralAbyssCollectionStatus.Empty)
            {
                EmptySeason = new("901", DateTimeOffset.FromUnixTimeSeconds(1793000000),
                    DateTimeOffset.FromUnixTimeSeconds(1793999999), source.Time.Now),
            });
        var result = await CreateCollector(context, source, target)
            .ExecuteRecentAsync(target.PlayerArchiveId, target.Id, CreatePassport());
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse, result.Status);
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationBetweenRequestsLeavesNoPartialHistory(bool firstCollection)
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var prepared = firstCollection ? await FirstCollectionFixture.PrepareAsync(context) : null;
        var target = prepared?.Account ?? await AddAccountAsync(context, "cancel-between-periods");
        using var source = new TestSource();
        using var cancel = new CancellationTokenSource();
        source.FetchOverride = (period, token) =>
        {
            if (period == SpiralAbyssPeriod.Previous) { cancel.Cancel(); token.ThrowIfCancellationRequested(); }
            return Task.FromResult(RecentSnapshot(period, source.Time));
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateCollector(context, source, target)
            .ExecuteRecentAsync(target.PlayerArchiveId, target.Id, CreatePassport(), cancel.Token, target: prepared));
        if (prepared is not null) await FirstCollectionFixture.AssertEmptyAsync(context, prepared);
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
    }

    [Fact]
    public async Task EarlierSeasonMissingOneHalfInvalidatesTheEntireWindow()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await AddAccountAsync(context, "missing-half");
        using var source = new TestSource();
        source.FetchOverride = (period, _) => Task.FromResult(RecentSnapshot(period, source.Time,
            missingHalf: period == SpiralAbyssPeriod.Previous));
        var result = await CreateCollector(context, source, target)
            .ExecuteRecentAsync(target.PlayerArchiveId, target.Id, CreatePassport());
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, result.Status);
        Assert.Null(result.Commit);
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
    }

    private static SpiralAbyssSourceResult RecentSnapshot(
        SpiralAbyssPeriod period, TestTime time, bool missingHalf = false)
    {
        var upper = new SpiralAbyssBattleResult(1, OccurrenceTime.Unknown,
            [new ChallengeParticipant("10000089", null, null, 90, 5)]);
        var lower = new SpiralAbyssBattleResult(2, OccurrenceTime.Unknown,
            [new ChallengeParticipant("10000093", null, null, 90, 5)]);
        var chamber = new SpiralAbyssChamberResult(1, 2, OccurrenceTime.Unknown,
            missingHalf ? [upper] : [upper, lower]);
        bool current = period == SpiralAbyssPeriod.Current;
        var start = DateTimeOffset.FromUnixTimeSeconds(current ? 1794000000 : 1793000000);
        return new(SpiralAbyssCollectionStatus.Received,
            new(current ? "901" : "900", start, start.AddSeconds(999999),
                [new SpiralAbyssFloorResult(9, DataCompleteness.Complete, [chamber])], time.Now,
                new SpiralAbyssStatistics(1, 1, "9-1", 2)));
    }
}
