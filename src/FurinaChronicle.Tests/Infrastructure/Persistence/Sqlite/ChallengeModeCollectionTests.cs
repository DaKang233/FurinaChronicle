// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

public sealed partial class ChallengeModeCollectionTests
{
    [Fact]
    public async Task TheaterCollectionStoresStagesAndRepeatsAreNoOp()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "theater");
        var source = new TestSource();
        CollectChallengeMode collect = CreateCollector(context, source, target);
        PassportAccount passport = CreatePassport();

        Assert.Equal(
            ChangeExecutionStatus.Applied,
            (await collect.ExecuteAsync(
                target.PlayerArchiveId, target.Id, passport,
                ChallengeMode.ImaginariumTheater)).Commit?.Status);
        Assert.Equal(
            ChangeExecutionStatus.NoOp,
            (await collect.ExecuteAsync(
                target.PlayerArchiveId, target.Id, passport,
                ChallengeMode.ImaginariumTheater)).Commit?.Status);

        await using var reopened = new FurinaDatabase(
            new SqliteDatabaseOptions(context.DatabasePath));
        var observations = await new SqliteGachaAtomicChangeStore(reopened)
            .GetChallengeObservationsAsync(
                target.Id, ChallengeMode.ImaginariumTheater);
        ChallengeObservation observation = Assert.Single(observations);
        Assert.Equal("37", observation.SeasonId);
        Assert.Empty(observation.SpiralAbyssFloors);
        Assert.Equal(2, observation.Stages.Count);
        Assert.Equal(1, observation.Stages[0].Score);
        Assert.Equal(4, observation.Difficulty);
        Assert.Equal(1, observation.MedalCount);
        ChallengeStageResult detailed = observation.Stages[0];
        Assert.Equal("10000093", Assert.Single(detailed.Participants).Id);
        Assert.Equal("闲云", Assert.Single(detailed.Participants).Name);
        Assert.Equal(["元素战技强化"], detailed.Buffs);
        Assert.Equal("深渊法师", Assert.Single(detailed.Enemies).Name);
        Assert.Equal(DataCompleteness.Complete, observation.Completeness);
        Assert.Equal(DataOrigin.OfficialApi, observation.Provenance.Origin);
        Assert.Equal("miyoushe", observation.Provenance.Source?.Provider);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheaterStatisticsSurviveCollectionReopenAndStatsOnlyChanges(bool summaryOnly)
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "theater-details");
        var source = new TestSource { Statistics = FurinaChronicle.Tests.TestDoubles.TheaterDetailFixture.Statistics(), SummaryOnly = summaryOnly };
        var collector = CreateCollector(context, source, target);
        var passport = CreatePassport();
        if (summaryOnly)
        {
            var rejected = await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, passport, ChallengeMode.ImaginariumTheater);
            Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, rejected.Status);
            Assert.Null(rejected.Commit);
            Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
            return;
        }
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, passport, ChallengeMode.ImaginariumTheater)).Commit?.Status);
        Assert.Equal(ChangeExecutionStatus.NoOp,
            (await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, passport, ChallengeMode.ImaginariumTheater)).Commit?.Status);
        source.Statistics = FurinaChronicle.Tests.TestDoubles.TheaterDetailFixture.Statistics(1251);
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, passport, ChallengeMode.ImaginariumTheater)).Commit?.Status);
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
        var history = await new SqliteGachaAtomicChangeStore(reopened).GetChallengeObservationsAsync(target.Id);
        Assert.Equal(2, history.Count);
        Assert.Contains(history, item => item.TheaterStatistics?.CoinCount == 1250);
        Assert.Contains(history, item => item.TheaterStatistics?.CoinCount == 1251);
        Assert.All(history, item =>
        {
            Assert.Equal(DataCompleteness.Complete, item.Completeness);
            Assert.Equal(90761, item.TheaterStatistics!.TotalUseTime);
            Assert.Equal("3000000000", item.TheaterStatistics.MaxDamage!.Value);
            Assert.Equal(ChallengeParticipantOrigin.Support, item.TheaterStatistics.BackupAvatars[2].Origin);
            Assert.True(ChallengeSeasonCoverage.IsComplete(item));
        });
    }

    [Fact]
    public async Task StygianCollectionStoresMonsterSeconds()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "stygian");
        var source = new TestSource();
        CollectChallengeMode collect = CreateCollector(context, source, target);

        Assert.Equal(
            ChangeExecutionStatus.Applied,
            (await collect.ExecuteAsync(
                target.PlayerArchiveId, target.Id, CreatePassport(),
                ChallengeMode.StygianOnslaught)).Commit?.Status);

        var observation = Assert.Single(
            await context.AtomicGacha.GetChallengeObservationsAsync(
                target.Id, ChallengeMode.StygianOnslaught));
        Assert.Equal(DataCompleteness.Complete, observation.Completeness);
        Assert.Equal("5", observation.SeasonId);
        Assert.Equal(6, observation.Difficulty);
        Assert.Null(observation.MedalCount);
        Assert.Equal(
            ["101", "102", "103"],
            observation.Stages.Select(stage => stage.StageId));
        Assert.Equal([60, 90, 30], observation.Stages.Select(stage => stage.Score));
        Assert.All(
            observation.Stages,
            stage => Assert.Equal(OccurrenceTime.Unknown, stage.CompletedAt));
    }

    [Theory]
    [InlineData(ChallengeMode.ImaginariumTheater)]
    [InlineData(ChallengeMode.StygianOnslaught)]
    public async Task PartialSecondSeasonDoesNotAdvanceTheLastGoodObservation(ChallengeMode mode)
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await AddAccountAsync(context, "partial-second");
        var source = new TestSource();
        var collector = CreateCollector(context, source, target);
        var passport = CreatePassport();
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, passport, mode)).Commit?.Status);
        var before = Assert.Single(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
        source.IncludePrevious = source.IncompletePrevious = true;
        var failed = await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, passport, mode);
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, failed.Status);
        Assert.Null(failed.Commit);
        var after = Assert.Single(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
        Assert.Equal(before.ObservationId, after.ObservationId);
        Assert.Equal(before.Provenance.Timestamps, after.Provenance.Timestamps);
    }

    [Fact]
    public async Task CanceledVerificationPreservesSavedChallenge()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await AddAccountAsync(context, "verification-canceled");
        var source = new TestSource();
        var collector = CreateCollector(context, source, target);
        var passport = CreatePassport();
        const ChallengeMode mode = ChallengeMode.StygianOnslaught;
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, passport, mode)).Commit?.Status);
        var before = Assert.Single(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));

        source.FailureStatus = SpiralAbyssCollectionStatus.VerificationCanceled;
        GameRecordVerificationPrompt prompt = (_, _) => Task.FromResult<PassportGeetestResult?>(null);
        ChallengeModeCollectionResult canceled = await collector.ExecuteAsync(
            target.PlayerArchiveId, target.Id, passport, mode, verificationPrompt: prompt);

        Assert.Same(prompt, source.ReceivedPrompt);
        Assert.Equal(SpiralAbyssCollectionStatus.VerificationCanceled, canceled.Status);
        Assert.Null(canceled.Commit);
        var after = Assert.Single(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
        Assert.Equal(before.ObservationId, after.ObservationId);
        Assert.Equal(before.Provenance.Timestamps, after.Provenance.Timestamps);
    }

    [Fact]
    public async Task RoleMismatchStopsBeforeRequest()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "mismatch");
        var source = new TestSource();
        CollectChallengeMode collect = CreateCollector(
            context, source, target, region: "cn_qd01");

        Assert.Equal(
            SpiralAbyssCollectionStatus.RoleNotBound,
            (await collect.ExecuteAsync(
                target.PlayerArchiveId, target.Id, CreatePassport(),
                ChallengeMode.ImaginariumTheater)).Status);
        Assert.Equal(0, source.RequestCount);
    }

    [Fact]
    public async Task IsolatedValidationWritesOnlyTheTemporaryStore()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "validation");
        var source = new TestSource();
        var validation = new ValidateChallengeModeCollection(
            new TestProfile(new PassportGameRole(
                "hk4e_cn", "cn_gf01", target.Uid, "fixture", 60, "fixture")),
            source,
            source.Time);

        ChallengeModeValidationResult result = await validation.ExecuteAsync(
            target, CreatePassport(), ChallengeMode.ImaginariumTheater);

        Assert.Equal(ChangeExecutionStatus.Applied, result.First.Commit?.Status);
        Assert.Equal(ChangeExecutionStatus.NoOp, result.Repeated?.Commit?.Status);
        Assert.Equal("37", Assert.Single(result.ReopenedObservations).SeasonId);
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(
            target.Id));
    }

    private static CollectChallengeMode CreateCollector(
        SqliteRepositoryTestContext context,
        TestSource source,
        GameAccount target,
        string region = "cn_gf01") =>
        new(
            context.Accounts,
            new TestProfile(new PassportGameRole(
                "hk4e_cn", region, target.Uid, "fixture", 60, "fixture")),
            source,
            context.AtomicGacha,
            source.Time);

    private static async Task<GameAccount> AddAccountAsync(
        SqliteRepositoryTestContext context,
        string name)
    {
        PlayerArchive archive = SqliteRepositoryTestContext.CreateArchive(name);
        await context.Archives.AddAsync(archive);
        GameAccount account = SqliteRepositoryTestContext.CreateAccount(
            archive.Id, "100000001", GameServerRegion.ChinaOfficial);
        await context.Accounts.AddAsync(account);
        return account;
    }

    private static PassportAccount CreatePassport() =>
        new(
            Guid.NewGuid(), "fixture", null, null,
            PassportLoginMethod.ManualCookie,
            new PassportCredentials(
                null, "fixture", "fixture", null, null, null, null),
            PassportDeviceIdentity.Create(),
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch);

    private sealed class TestProfile(PassportGameRole role)
        : IMiHoYoAccountProfileClient
    {
        public Task<PassportAccountProfile> GetAsync(
            PassportAccount account,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new PassportAccountProfile("fixture", null, [role]));
    }

    private sealed class TestSource : IChallengeModeSource
    {
        public TheaterStatistics? Statistics { get; set; }
        public ChallengeModeSnapshot? OverrideSnapshot { get; set; }
        public bool SummaryOnly { get; set; }
        public bool IncludePrevious { get; set; }
        public bool IncompletePrevious { get; set; }
        public bool DuplicateSeason { get; set; }
        public int? PreviousDifficulty { get; set; }
        public ChallengeMode? PreviousMode { get; set; }
        public SpiralAbyssCollectionStatus? FailureStatus { get; set; }
        public GameRecordVerificationPrompt? ReceivedPrompt { get; private set; }
        public TestTime Time { get; } = new();
        public int RequestCount { get; private set; }

        private static ChallengeStageResult Encounter(string id, int seconds) =>
            new(id, seconds, OccurrenceTime.Unknown, [new ChallengeParticipant("10000093", null, null, 90, 5)],
                enemies: [new ChallengeEnemy("怪物" + id, 100, null)], stygianDetails: new(id, stageName: "关卡" + id));

        private static IEnumerable<ChallengeStageResult> ExtraRounds(TheaterStatistics? statistics)
        {
            if (statistics is null) yield break;
            ChallengeParticipant[] participants = [statistics.BackupAvatars[0]];
            for (int i = 3; i <= 10; i++)
                yield return new(i.ToString(System.Globalization.CultureInfo.InvariantCulture), i == 10 ? 1 : 0,
                    OccurrenceTime.Unknown, participants);
            yield return new("tarot:11:1", 0, OccurrenceTime.Unknown, participants, theaterRound: new(true, 1));
        }

        public Task<ChallengeModeSourceResult> FetchAsync(
            ChallengeMode mode,
            PassportAccount passport,
            GameRoleNaturalIdentity role,
            CancellationToken cancellationToken = default,
            GameRecordVerificationPrompt? verificationPrompt = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequestCount++;
            Time.Now = Time.Now.AddMinutes(1);
            ReceivedPrompt = verificationPrompt;
            if (FailureStatus is { } failure)
                return Task.FromResult(new ChallengeModeSourceResult(failure));
            if (OverrideSnapshot is { } supplied)
                return Task.FromResult(new ChallengeModeSourceResult(SpiralAbyssCollectionStatus.Received, supplied with { FetchedAt = Time.Now }));
            ChallengeModeSnapshot snapshot = mode switch
            {
                ChallengeMode.ImaginariumTheater => new(
                    mode, "37",
                    DateTimeOffset.FromUnixTimeSeconds(1794000000),
                    DateTimeOffset.FromUnixTimeSeconds(1795000000),
                    DataCompleteness.Complete,
                    SummaryOnly ? [] :
                    [
                        new ChallengeStageResult(
                            "1", 1,
                            OccurrenceTime.At(
                                DateTimeOffset.FromUnixTimeSeconds(1794100000),
                                TimePrecision.Second),
                            [new ChallengeParticipant(
                                "10000093", "闲云",
                                "https://example.invalid/avatar.png", 90, 5)],
                            ["元素战技强化"],
                            [new ChallengeEnemy(
                                "深渊法师", 90,
                                "https://example.invalid/enemy.png")]),
                        new ChallengeStageResult("2", Statistics is null ? 0 : 1, OccurrenceTime.Unknown,
                            [new ChallengeParticipant("10000089", null, null, 80, 5)]),
                        .. ExtraRounds(Statistics),
                    ],
                    4, Statistics is null ? 1 : 3, Time.Now, Statistics ?? new TheaterStatistics(maxRoundId: 2, tarotFinishedCount: 0)),
                ChallengeMode.StygianOnslaught => new(
                    mode, "5",
                    DateTimeOffset.FromUnixTimeSeconds(1794000000),
                    DateTimeOffset.FromUnixTimeSeconds(1795000000),
                    DataCompleteness.Complete,
                    [
                        Encounter("101", 60), Encounter("102", 90), Encounter("103", 30),
                    ],
                    6, null, Time.Now, StygianStatistics: new(new(true, 6, 180), new(false))),
                _ => throw new ArgumentOutOfRangeException(nameof(mode)),
            };
            return Task.FromResult(new ChallengeModeSourceResult(
                SpiralAbyssCollectionStatus.Received, snapshot, HttpStatus: 200)
            {
                AdditionalSnapshots = IncludePrevious ? [snapshot with
                {
                    SeasonId = DuplicateSeason ? snapshot.SeasonId : "previous-season",
                    PeriodStart = snapshot.PeriodStart?.AddDays(-15),
                    PeriodEnd = snapshot.PeriodEnd?.AddDays(-15),
                    Completeness = IncompletePrevious ? DataCompleteness.Partial : snapshot.Completeness,
                    Difficulty = PreviousDifficulty ?? snapshot.Difficulty,
                    StygianStatistics = mode == ChallengeMode.StygianOnslaught
                        ? new(new(true, PreviousDifficulty ?? 6, 180), new(false)) : null,
                    Mode = PreviousMode ?? mode,
                }] : [],
            });
        }
    }

    private sealed class ProgressHandler : HttpMessageHandler
    {
        public string Body { get; set; } = "";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage { Content = new StringContent(Body) });
    }

    private sealed class TestTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } =
            DateTimeOffset.FromUnixTimeSeconds(1794100000);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
