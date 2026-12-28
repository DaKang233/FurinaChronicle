// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json.Nodes;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.History;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

public sealed partial class ChallengeModeCollectionTests
{
    [Fact]
    public async Task TheaterTracksOverviewOnlyChangesAndNeverCombinesPerformancesAcrossRefreshes()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await AddAccountAsync(context, "theater-progress");
        var clock = new TestTime();
        var handler = new TheaterProgressHandler();
        using var client = new HttpClient(handler);
        using var source = new HoYoGameRecordChallengeModeSource(clock, client);
        var profile = new TestProfile(new PassportGameRole("hk4e_cn", "cn_gf01", target.Uid, "fixture", 60, "fixture"));
        var collector = new CollectChallengeMode(context.Accounts, profile, source, context.AtomicGacha, clock);
        var passport = CreatePassport();
        const ChallengeMode mode = ChallengeMode.ImaginariumTheater;

        async Task<ChallengeModeCollectionResult> Collect(JsonNode response)
        {
            clock.Now = clock.Now.AddMinutes(1);
            handler.Body = response.ToJsonString();
            return await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, passport, mode);
        }

        var first = TheaterDetailFixture.LunarWindow();
        var second = TheaterDetailFixture.IndependentProgressWindow();
        Assert.Equal(ChangeExecutionStatus.Applied, (await Collect(first)).Commit?.Status);
        Assert.Equal(ChangeExecutionStatus.Applied, (await Collect(second)).Commit?.Status);
        Assert.Equal(ChangeExecutionStatus.NoOp, (await Collect(second)).Commit?.Status);

        var changedAward = second.DeepClone();
        changedAward["data"]!["data"]![0]!["stat"]!["get_medal_round_list"]![11] = 0;
        Assert.Equal(ChangeExecutionStatus.Applied, (await Collect(changedAward)).Commit?.Status);
        var saved = await context.AtomicGacha.GetCurrentChallengeEvidenceAsync(target.Id, mode, "37");
        Assert.Equal(10, TheaterCoverage.CountOverviewMedals(saved!));
        Assert.Equal(9, saved!.TheaterStatistics!.DetailProgress!.MaxRoundId);

        var truncated = TheaterDetailFixture.LunarWindow(10, 2);
        truncated["data"]!["data"]![1]!["detail"]!["rounds_data"] = new JsonArray();
        var rejected = await Collect(truncated);
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, rejected.Status);
        Assert.Null(rejected.Commit);
        Assert.Equal(saved.ObservationId,
            (await context.AtomicGacha.GetCurrentChallengeEvidenceAsync(target.Id, mode, "37"))!.ObservationId);

        Assert.Equal(ChangeExecutionStatus.Applied, (await Collect(second)).Commit?.Status);
        Assert.Equal(ChangeExecutionStatus.Applied, (await Collect(TheaterDetailFixture.LunarWindow(10, 2))).Commit?.Status);
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
        var store = new SqliteGachaAtomicChangeStore(reopened);
        var all = await store.GetChallengeObservationsAsync(target.Id, mode);
        Assert.Single(all, observation => observation.SeasonId == "36");
        var seasons = all.Where(o => o.SeasonId == "37").OrderBy(o => o.Provenance.Timestamps.FetchedAt).ToArray();
        Assert.Equal(new int?[] { 10, 11, 10, 11, 12 }, seasons.Select(TheaterCoverage.CountOverviewMedals));
        Assert.Equal(new[] { 10, 10, 10, 10, 12 }, seasons.Select(o => o.Stages.Count));
        Assert.Null(seasons[^1].TheaterStatistics!.DetailProgress);
        Assert.Equal(seasons[^1].ObservationId,
            (await store.GetCurrentChallengeEvidenceAsync(target.Id, mode, "37"))!.ObservationId);
    }

    private sealed class TheaterProgressHandler : HttpMessageHandler
    {
        public string Body { get; set; } = "";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Body) });
    }
}
