// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

public sealed partial class SpiralAbyssCollectionTests
{
    [Fact]
    public async Task SyntheticHttp_StoresScopedHistoryAndPreservesReturnToEarlierContent()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "target");
        GameAccount other = await AddAccountAsync(context, "other");
        using var source = new TestSource();
        var collect = CreateCollector(context, source, target);
        PassportAccount passport = CreatePassport();

        Assert.Equal(ChangeExecutionStatus.Applied,
            (await collect.ExecuteAsync(target.PlayerArchiveId, target.Id, passport)).Commit?.Status);
        DateTimeOffset firstFetch = source.Time.Now;

        source.Time.Now = firstFetch.AddMinutes(1);
        Assert.Equal(ChangeExecutionStatus.NoOp,
            (await collect.ExecuteAsync(target.PlayerArchiveId, target.Id, passport)).Commit?.Status);

        source.Time.Now = firstFetch.AddMinutes(3);
        source.Stars = 3;
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await collect.ExecuteAsync(target.PlayerArchiveId, target.Id, passport)).Commit?.Status);

        source.Stars = 2;
        Assert.Equal(ChangeExecutionStatus.Conflict,
            (await collect.ExecuteAsync(target.PlayerArchiveId, target.Id, passport)).Commit?.Status);

        source.Time.Now = firstFetch.AddMinutes(4);
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await collect.ExecuteAsync(target.PlayerArchiveId, target.Id, passport)).Commit?.Status);

        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
        var store = new SqliteGachaAtomicChangeStore(reopened);
        var observations = (await store.GetChallengeObservationsAsync(target.Id))
            .OrderBy(row => row.Provenance.Timestamps.ObservedAt).ToArray();

        Assert.Equal([2, 3, 2], observations.Select(row => row.SpiralAbyssFloors.Single().Stars));
        Assert.Empty(await store.GetChallengeObservationsAsync(other.Id));
        Assert.All(observations, row =>
        {
            Assert.Equal("901", row.SeasonId);
            Assert.Equal(DataOrigin.OfficialApi, row.Provenance.Origin);
            Assert.Equal("miyoushe", row.Provenance.Source?.Provider);
            Assert.Null(row.Provenance.Source?.SourceRecordId);
            Assert.NotNull(row.Provenance.AcquisitionBatchId);
            Assert.Equal(row.Provenance.Timestamps.ObservedAt, row.Provenance.Timestamps.FetchedAt);
            Assert.Null(row.Provenance.Timestamps.ImportedAt);
            Assert.Equal(DataCompleteness.Complete, row.Completeness);
            Assert.All(row.SpiralAbyssFloors, floor => Assert.Equal(DataCompleteness.Complete, floor.Completeness));
            Assert.Equal(OccurrenceTime.Unknown, row.SpiralAbyssFloors.Single().Chambers.Single().CompletedAt);
        });
        Assert.Equal(firstFetch, observations[0].Provenance.Timestamps.FetchedAt);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1794000000), observations[0].PeriodStart);
        Assert.Equal(3, observations.Select(row => row.Provenance.AcquisitionBatchId).Distinct().Count());
    }

    [Fact]
    public async Task RoleAndArchiveMismatchStopBeforeRequest()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "target");
        using var source = new TestSource();
        var collect = CreateCollector(context, source, target, "cn_qd01");

        Assert.Equal(SpiralAbyssCollectionStatus.TargetUnavailable,
            (await collect.ExecuteAsync(Guid.NewGuid(), target.Id, CreatePassport())).Status);
        Assert.Equal(SpiralAbyssCollectionStatus.RoleNotBound,
            (await collect.ExecuteAsync(target.PlayerArchiveId, target.Id, CreatePassport())).Status);
        Assert.Equal(0, source.RequestCount);
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
    }

    [Fact]
    public async Task AccountDeletedDuringResponseIsRejectedInsideCommit()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "target");
        using var source = new TestSource();
        source.BeforeResponse = async () =>
        {
            IArchiveOperationHistoryStore history = context.AtomicGacha;
            var purged = await history.PurgeAccountAsync(new ArchiveScopePurgeRequest(
                OperationId.New(), target.Id, source.Time.Now, source.Time.Now, "test purge"));
            Assert.Equal(ChangeExecutionStatus.Applied, purged.Status);
        };

        var collect = CreateCollector(context, source, target);
        var result = await collect.ExecuteAsync(target.PlayerArchiveId, target.Id, CreatePassport());

        Assert.Equal(ChangeExecutionStatus.Conflict, result.Commit?.Status);
        Assert.Null(await context.Accounts.GetByIdAsync(target.Id));
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
    }

    [Fact]
    public async Task NewObservationIdDoesNotBypassPurgeInSameArchive()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "target");
        GameAccount other = await AddAccountAsync(context, "other");
        using var source = new TestSource();
        var collect = CreateCollector(context, source, target);
        PassportAccount passport = CreatePassport();
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await collect.ExecuteAsync(target.PlayerArchiveId, target.Id, passport)).Commit?.Status);
        IArchiveOperationHistoryStore history = context.AtomicGacha;
        Assert.Equal(ChangeExecutionStatus.Applied, (await history.PurgeAccountAsync(
            new ArchiveScopePurgeRequest(
                OperationId.New(), target.Id, source.Time.Now, source.Time.Now, "test purge"))).Status);

        GameAccount replacement = target with { Id = Guid.NewGuid() };
        await context.Accounts.AddAsync(replacement);
        source.Time.Now = source.Time.Now.AddMinutes(1);

        Assert.Equal(ChangeExecutionStatus.Conflict,
            (await collect.ExecuteAsync(replacement.PlayerArchiveId, replacement.Id, passport)).Commit?.Status);
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(replacement.Id));
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await collect.ExecuteAsync(other.PlayerArchiveId, other.Id, passport)).Commit?.Status);
    }

    [Fact]
    public async Task ZeroStarSlotDoesNotBecomeACompletedChamberWithoutEvidence()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "target");
        using var source = new TestSource
        {
            Body = """
                {"retcode":0,"data":{"schedule_id":901,"start_time":1794000000,"end_time":1795000000,
                    "max_floor":"0-0","total_star":0,
                    "floors":[{"index":9,"levels":[{"index":1,"star":0,"battles":[]}]}]}}
                """,
        };
        var collect = CreateCollector(context, source, target);

        var result = await collect.ExecuteAsync(target.PlayerArchiveId, target.Id, CreatePassport());

        Assert.Equal(SpiralAbyssCollectionStatus.Empty, result.Status);
        Assert.Null(result.Commit);
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "{\"retcode\":0,\"data\":{\"schedule_id\":901,\"floors\":[]}}",
        SpiralAbyssCollectionStatus.InvalidResponse)]
    [InlineData(HttpStatusCode.OK, """{"retcode":0,"data":{"schedule_id":901,"start_time":1794000000,"end_time":1795000000,"floors":[]}}""",
        SpiralAbyssCollectionStatus.IncompleteSeason)]
    [InlineData(HttpStatusCode.OK, "{\"retcode\":0,\"data\":{\"floors\":[]}}",
        SpiralAbyssCollectionStatus.InvalidResponse)]
    [InlineData(HttpStatusCode.OK, "{\"retcode\":123,\"message\":\"ignored\"}",
        SpiralAbyssCollectionStatus.SourceRejected)]
    [InlineData(HttpStatusCode.OK, "{", SpiralAbyssCollectionStatus.InvalidResponse)]
    [InlineData(HttpStatusCode.OK, "{\"retcode\":0,\"data\":{\"uid\":100000002,\"schedule_id\":901,\"floors\":[]}}",
        SpiralAbyssCollectionStatus.ResponseRoleMismatch)]
    [InlineData(HttpStatusCode.OK, """{"retcode":5003,"data":null}""",
        SpiralAbyssCollectionStatus.AccessDenied)]
    [InlineData(HttpStatusCode.OK, """{"retcode":0,"data":{"is_unlock":false}}""",
        SpiralAbyssCollectionStatus.NotUnlocked)]
    [InlineData(HttpStatusCode.Unauthorized, "", SpiralAbyssCollectionStatus.AuthenticationRequired)]
    [InlineData(HttpStatusCode.Forbidden, "", SpiralAbyssCollectionStatus.AccessDenied)]
    [InlineData(HttpStatusCode.TooManyRequests, "", SpiralAbyssCollectionStatus.RateLimited)]
    [InlineData(HttpStatusCode.ServiceUnavailable, "", SpiralAbyssCollectionStatus.Unavailable)]
    public async Task EmptyAndFailedResponsesDoNotWrite(
        HttpStatusCode httpStatus, string content, SpiralAbyssCollectionStatus expected)
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "target");
        using var source = new TestSource { Status = httpStatus, Body = content };
        var collect = CreateCollector(context, source, target);

        var result = await collect.ExecuteAsync(target.PlayerArchiveId, target.Id, CreatePassport());

        Assert.Equal(expected, result.Status);
        Assert.Null(result.Commit);
        if (httpStatus == HttpStatusCode.TooManyRequests)
        {
            Assert.Equal(TimeSpan.FromSeconds(25), result.RetryAfter);
        }
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
    }

    [Theory]
    [InlineData("""[{"index":2,"timestamp":"1794000039","avatars":[{"id":10000093}]},{"index":1,"timestamp":1794000010,"avatars":[{"id":10000089}]}]""", 0, 1794000039L)]
    [InlineData("""[{"index":1,"timestamp":1794000010,"avatars":[{"id":10000089}]},{"index":2,"timestamp":1794000039,"avatars":[{"id":10000093}]}]""", 3, 1794000039L)]
    [InlineData("""[{"index":1,"timestamp":1794000010,"avatars":[{"id":10000089,"level":90,"rarity":5}]},{"index":2,"settle_date_time":{"year":2026,"month":11,"day":7,"hour":9,"minute":4,"second":18},"avatars":[{"id":10000093}]}]""", 3, null)]
    [InlineData("""[{"index":1,"timestamp":1794000040,"avatars":[{"id":10000089}]},{"index":2,"timestamp":1794000039,"avatars":[{"id":10000093}]}]""", 3, null)]
    public async Task OfficialBattleCompletionSurvivesReopen(string battles, int stars, long? expectedSeconds)
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "completion");
        using var source = new TestSource
        {
            Body = $$$"""
                {"retcode":0,"data":{"schedule_id":901,"start_time":1794000000,"end_time":1795000000,
                    "max_floor":"9-1","total_star":{{{stars}}},"floors":[
                    {"index":9,"levels":[{"index":1,"star":{{{stars}}},"battles":{{{battles}}},
                    "bottom_half_floor_monster":[{"name":"Fixture enemy","level":99,"icon":"https://example.invalid/enemy.png"}]}]}
                ]}}
                """,
        };

        var result = await CreateCollector(context, source, target)
            .ExecuteAsync(target.PlayerArchiveId, target.Id, CreatePassport());
        Assert.Equal(ChangeExecutionStatus.Applied, result.Commit?.Status);

        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
        var observations = await new SqliteGachaAtomicChangeStore(reopened)
            .GetChallengeObservationsAsync(target.Id);
        var chamber = Assert.Single(Assert.Single(Assert.Single(observations).SpiralAbyssFloors).Chambers);
        Assert.Equal(stars, chamber.Stars);
        Assert.Equal(expectedSeconds is long seconds
            ? OccurrenceTime.At(DateTimeOffset.FromUnixTimeSeconds(seconds), TimePrecision.Second)
            : OccurrenceTime.Unknown, chamber.CompletedAt);
        var bottom = Assert.Single(chamber.Battles, battle => battle.Half == 2);
        ChallengeEnemy enemy = Assert.Single(bottom.Enemies);
        Assert.Equal("Fixture enemy", enemy.Name);
        Assert.Equal(99, enemy.Level);
        Assert.Equal("https://example.invalid/enemy.png", enemy.IconUrl);
        if (battles.Contains("level", StringComparison.Ordinal))
        {
            var top = Assert.Single(chamber.Battles, battle => battle.Half == 1);
            ChallengeParticipant participant = Assert.Single(top.Participants);
            Assert.Equal("10000089", participant.Id);
            Assert.Equal(90, participant.Level);
            Assert.Equal(5, participant.Rarity);
            Assert.Equal(OccurrenceTime.Unknown, bottom.CompletedAt);
            Assert.Equal("2026-11-07T09:04:18", bottom.SettleDateTime);
        }
    }

    [Fact]
    public async Task OfficialStatisticsAndLongRankValuesSurviveCollectionAndReopen()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "statistics");
        using var source = new TestSource
        {
            Body = """
                {"retcode":0,"data":{"schedule_id":901,"start_time":1794000000,"end_time":1795000000,
                  "total_battle_times":17,"total_win_times":12,"max_floor":"9-1","total_star":3,
                  "reveal_rank":[{"avatar_id":10000089,"value":"12","rarity":5}],
                  "defeat_rank":[{"avatar_id":10000089,"value":27,"rarity":5}],
                  "damage_rank":[{"avatar_id":10000089,"value":"3000000000","rarity":5}],
                  "take_damage_rank":[{"avatar_id":10000089,"value":999,"rarity":5}],
                  "normal_skill_rank":[{"avatar_id":10000089,"value":24,"rarity":5}],
                  "energy_skill_rank":[{"avatar_id":10000089,"value":8,"rarity":5}],
                  "floors":[{"index":9,"levels":[{"index":1,"star":3,"battles":[
                    {"index":1,"avatars":[{"id":10000089}]},{"index":2,"avatars":[{"id":10000093}]}]}]}]}}
                """,
        };
        var collector = CreateCollector(context, source, target);
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, CreatePassport())).Commit?.Status);
        source.Time.Now = source.Time.Now.AddMinutes(1);
        Assert.Equal(ChangeExecutionStatus.NoOp,
            (await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, CreatePassport())).Commit?.Status);

        source.Time.Now = source.Time.Now.AddMinutes(1);
        source.Body = source.Body!.Replace("3000000000", "3000000001", StringComparison.Ordinal);
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, CreatePassport())).Commit?.Status);
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
        var history = await new SqliteGachaAtomicChangeStore(reopened).GetChallengeObservationsAsync(target.Id);
        Assert.Equal(2, history.Count);
        Assert.Contains(history, item => item.SpiralAbyssStatistics?.DamageRank[0].Value == 3_000_000_001);
        var observation = Assert.Single(history, item => item.SpiralAbyssStatistics?.DamageRank[0].Value == 3_000_000_000);
        SpiralAbyssStatistics statistics = Assert.IsType<SpiralAbyssStatistics>(observation.SpiralAbyssStatistics);
        Assert.Equal(17, statistics.TotalBattleTimes);
        Assert.Equal(12, statistics.TotalWinTimes);
        Assert.Equal(3, statistics.TotalStars);
        Assert.Equal("9-1", statistics.MaxFloor);
        Assert.Equal(3_000_000_000, Assert.Single(statistics.DamageRank).Value);
        Assert.Single(statistics.RevealRank);
        Assert.Single(statistics.DefeatRank);
        Assert.Single(statistics.TakeDamageRank);
        Assert.Single(statistics.NormalSkillRank);
        Assert.Single(statistics.EnergySkillRank);
        Assert.Equal(OccurrenceTime.Unknown, observation.SpiralAbyssFloors[0].Chambers[0].CompletedAt);
    }

    [Theory]
    [InlineData("\"total_battle_times\":-1")]
    [InlineData("\"reveal_rank\":[null]")]
    [InlineData("\"damage_rank\":[{\"avatar_id\":10000089,\"value\":-1}]")]
    public async Task InvalidStatisticsAreRejectedWithoutWritingHistory(string statistics)
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "invalid statistics");
        using var source = new TestSource
        {
            Body = "{\"retcode\":0,\"data\":{\"schedule_id\":901," + statistics +
                ",\"floors\":[{\"index\":12,\"levels\":[{\"index\":3,\"star\":3}]}]}}",
        };
        var result = await CreateCollector(context, source, target)
            .ExecuteAsync(target.PlayerArchiveId, target.Id, CreatePassport());
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse, result.Status);
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
    }

    [Fact]
    public async Task SkippedFloorsAndPlayedFloorsRemainDistinctAfterReopen()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "skipped-floors");
        using var source = new TestSource();
        source.FetchOverride = async (period, token) =>
        {
            using var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(SkippedSeason(period).ToJsonString()),
            };
            return await new MiYouSheSpiralAbyssResponseReader(source.Time)
                .ReadAsync(response, target.RoleIdentity!.NaturalIdentity, token);
        };
        var collector = CreateCollector(context, source, target);
        var result = await collector.ExecuteRecentAsync(target.PlayerArchiveId, target.Id, CreatePassport());
        Assert.Equal(ChangeExecutionStatus.Applied, result.Commit?.Status);

        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
        var history = await new SqliteGachaAtomicChangeStore(reopened).GetChallengeObservationsAsync(target.Id);
        Assert.Equal(2, history.Count);
        var current = Assert.Single(history, item => item.SeasonId == "901");
        Assert.Empty(current.SpiralAbyssFloors);
        Assert.True(current.SpiralAbyssStatistics?.IsJustSkippedFloor);
        Assert.Equal(18, current.SpiralAbyssStatistics?.TotalStars);
        var previous = Assert.Single(history, item => item.SeasonId == "900");
        Assert.Equal([11, 12], previous.SpiralAbyssFloors.Select(floor => floor.Floor));
        Assert.All(previous.SpiralAbyssFloors, floor => Assert.Equal(0L, floor.Details?.SettleTime));
        Assert.False(previous.SpiralAbyssStatistics?.IsJustSkippedFloor);
        Assert.Equal(36, previous.SpiralAbyssStatistics?.TotalStars);
        Assert.All(history, item =>
        {
            Assert.Equal("10-3", item.SpiralAbyssStatistics?.SkippedFloor);
            Assert.True(SpiralAbyssCoverage.IsComplete(item.SpiralAbyssFloors, item.SpiralAbyssStatistics));
        });
    }

    [Theory]
    [InlineData("floor")]
    [InlineData("chamber")]
    [InlineData("half")]
    [InlineData("party")]
    [InlineData("stars")]
    [InlineData("progress")]
    [InlineData("skip")]
    public async Task MissingPlayedDetailOrConflictingProgressRejectsTheSeason(string defect)
    {
        var body = SkippedSeason(SpiralAbyssPeriod.Previous);
        var data = body["data"]!;
        var floors = data["floors"]!.AsArray();
        var chambers = floors[0]!["levels"]!.AsArray();
        var halves = chambers[0]!["battles"]!.AsArray();
        switch (defect)
        {
            case "floor": floors.RemoveAt(0); break;
            case "chamber": chambers.RemoveAt(1); break;
            case "half": halves.RemoveAt(0); break;
            case "party": halves[0]!["avatars"] = new JsonArray(); break;
            case "stars": data["total_star"] = 35; break;
            case "progress": data["max_floor"] = "12-2"; break;
            case "skip": data.AsObject().Remove("skipped_floor"); break;
        }
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body.ToJsonString()),
        };
        var result = await new MiYouSheSpiralAbyssResponseReader(new TestTime())
            .ReadAsync(response, new GameRoleNaturalIdentity("hk4e_cn", "cn_gf01", "100000001"));
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, result.Status);
        Assert.Null(result.Snapshot);
    }

    private static JsonNode SkippedSeason(SpiralAbyssPeriod period)
    {
        bool skippedOnly = period == SpiralAbyssPeriod.Current;
        JsonNode response = JsonNode.Parse(CompleteChallengeFixture.Response(
            ChallengeMode.SpiralAbyss, previous: !skippedOnly))!;
        var data = response["data"]!;
        data["is_just_skipped_floor"] = skippedOnly;
        data["skipped_floor"] = "10-3";
        data["max_floor"] = skippedOnly ? "10-3" : "12-3";
        data["total_star"] = skippedOnly ? 18 : 36;
        data["total_battle_times"] = skippedOnly ? 0 : 6;
        data["total_win_times"] = skippedOnly ? 0 : 6;
        var floors = data["floors"]!.AsArray();
        var floorTemplate = floors[0]!;
        floors.Clear();
        if (skippedOnly)
        {
            data["damage_rank"] = new JsonArray();
            return response;
        }

        for (int floorNumber = 11; floorNumber <= 12; floorNumber++)
        {
            var floor = floorTemplate.DeepClone();
            floor["index"] = floorNumber;
            floor["star"] = 9;
            floor["settle_time"] = "0";
            floor["settle_date_time"] = null;
            var levels = floor["levels"]!.AsArray();
            var chamberTemplate = levels[0]!;
            levels.Clear();
            for (int index = 1; index <= 3; index++)
            {
                var chamber = chamberTemplate.DeepClone();
                chamber["index"] = index;
                chamber["star"] = 3;
                levels.Add(chamber);
            }
            floors.Add(floor);
        }
        return response;
    }

    [Fact]
    public async Task OutOfPeriodBattleCannotBeBorrowedFromAnotherSeason()
    {
        var body = JsonNode.Parse(CompleteChallengeFixture.AbyssResponse)!;
        var battle = body["data"]!["floors"]![0]!["levels"]![0]!["battles"]![0]!;
        battle["timestamp"] = 1793999999;
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body.ToJsonString()),
        };
        var result = await new MiYouSheSpiralAbyssResponseReader(new TestTime())
            .ReadAsync(response, new GameRoleNaturalIdentity("hk4e_cn", "cn_gf01", "100000001"));
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse, result.Status);
        Assert.Null(result.Snapshot);
    }

    [Fact]
    public async Task ReaderRejectsOversizeAndHonorsCancellation()
    {
        var expectedRole = new GameRoleNaturalIdentity("hk4e_cn", "cn_gf01", "100000001");
        var reader = new MiYouSheSpiralAbyssResponseReader(TimeProvider.System);
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(new string(' ', 2 * 1024 * 1024 + 1)),
        };
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse,
            (await reader.ReadAsync(response, expectedRole)).Status);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => reader.ReadAsync(response, expectedRole, new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task ValidationOfPreviousPeriodReopensOnlyTheTemporaryStore()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "target");
        using var source = new TestSource
        {
            Body = CompleteChallengeFixture.Response(ChallengeMode.SpiralAbyss, previous: true),
        };
        var profile = new TestProfile(new PassportGameRole(
            "hk4e_cn", "cn_gf01", target.Uid, "fixture", 60, "fixture"));
        var validation = new ValidateSpiralAbyssCollection(profile, source, TimeProvider.System);

        SpiralAbyssValidationResult result = await validation.ExecuteAsync(
            target, CreatePassport(), SpiralAbyssPeriod.Previous,
            verificationPrompt: (_, _) => throw new InvalidOperationException("The fake source does not prompt."));

        Assert.Equal(ChangeExecutionStatus.Applied, result.First.Commit?.Status);
        Assert.Equal(ChangeExecutionStatus.NoOp, result.Repeated?.Commit?.Status);
        Assert.Equal("900", Assert.Single(result.ReopenedObservations).SeasonId);
        Assert.Equal([SpiralAbyssPeriod.Previous, SpiralAbyssPeriod.Previous], source.RequestedPeriods);
        Assert.Equal([true, false], source.PromptAvailable);
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(target.Id));
    }

    [Fact]
    public async Task OverseasCollectsIntoTheBoundCopyWithHoYoLabProvenance()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        PlayerArchive archive = SqliteRepositoryTestContext.CreateArchive("oversea");
        await context.Archives.AddAsync(archive);
        GameAccount account = SqliteRepositoryTestContext.CreateAccount(
            archive.Id, "800000001", GameServerRegion.Asia);
        await context.Accounts.AddAsync(account);
        using var source = new TestSource();
        var collect = new CollectSpiralAbyss(context.Accounts,
            new TestProfile(new PassportGameRole("hk4e_global", "os_asia", account.Uid, "fixture", 60, "fixture")),
            source, context.AtomicGacha, source.Time);

        Assert.Equal(SpiralAbyssCollectionStatus.UnsupportedRealm,
            (await collect.ExecuteAsync(archive.Id, account.Id, CreatePassport())).Status);
        Assert.Equal(0, source.RequestCount);

        var passport = new PassportAccount(Guid.NewGuid(), "1111", null, null,
            PassportLoginMethod.OverseaPassword,
            new PassportCredentials(null, "fixture", null, null, null, null, null),
            PassportDeviceIdentity.Create(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
            PassportRealm.Oversea);
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await collect.ExecuteAsync(archive.Id, account.Id, passport)).Commit?.Status);
        Assert.Equal(ChangeExecutionStatus.NoOp,
            (await collect.ExecuteAsync(archive.Id, account.Id, passport)).Commit?.Status);

        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
        var observation = Assert.Single(await new SqliteGachaAtomicChangeStore(reopened)
            .GetChallengeObservationsAsync(account.Id));
        Assert.Equal("hoyolab", observation.Provenance.Source?.Provider);
        Assert.Equal(account.Id, observation.GameAccountId);
    }

    private static CollectSpiralAbyss CreateCollector(
        SqliteRepositoryTestContext context, TestSource source, GameAccount target,
        string region = "cn_gf01") =>
        new(context.Accounts,
            new TestProfile(new PassportGameRole("hk4e_cn", region, target.Uid, "fixture", 60, "fixture")),
            source, context.AtomicGacha, source.Time);

    private static async Task<GameAccount> AddAccountAsync(SqliteRepositoryTestContext context, string name)
    {
        PlayerArchive archive = SqliteRepositoryTestContext.CreateArchive(name);
        await context.Archives.AddAsync(archive);
        GameAccount account = SqliteRepositoryTestContext.CreateAccount(
            archive.Id, "100000001", GameServerRegion.ChinaOfficial);
        await context.Accounts.AddAsync(account);
        return account;
    }

    private static PassportAccount CreatePassport() =>
        new(Guid.NewGuid(), "fixture", null, null, PassportLoginMethod.ManualCookie,
            new PassportCredentials(null, null, "fixture", null, null, null, null),
            PassportDeviceIdentity.Create(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

    private sealed class TestProfile(PassportGameRole role) : IMiHoYoAccountProfileClient
    {
        public Task<PassportAccountProfile> GetAsync(
            PassportAccount account, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PassportAccountProfile("fixture", null, [role]));
    }

    private sealed class TestTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.FromUnixTimeSeconds(1794100000);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class TestSource : HttpMessageHandler, ISpiralAbyssSource
    {
        private readonly HttpClient client;

        public TestSource() => client = new HttpClient(this, disposeHandler: false);

        public TestTime Time { get; } = new();
        public List<SpiralAbyssPeriod> RequestedPeriods { get; } = [];
        public List<bool> PromptAvailable { get; } = [];
        public int Stars { get; set; } = 2;
        public int RequestCount { get; private set; }
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public string? Body { get; set; }
        public Func<Task>? BeforeResponse { get; set; }
        public Func<SpiralAbyssPeriod, CancellationToken, Task<SpiralAbyssSourceResult>>? FetchOverride { get; set; }

        public async Task<SpiralAbyssSourceResult> FetchAsync(
            PassportAccount passport, GameRoleNaturalIdentity role,
            SpiralAbyssPeriod period, CancellationToken cancellationToken,
            GameRecordVerificationPrompt? verificationPrompt = null)
        {
            RequestedPeriods.Add(period);
            PromptAvailable.Add(verificationPrompt is not null);
            if (FetchOverride is { } custom) return await custom(period, cancellationToken);
            using HttpResponseMessage response = await client.GetAsync(
                "https://fixture.invalid/current-season", HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            return await new MiYouSheSpiralAbyssResponseReader(Time).ReadAsync(response, role, cancellationToken);
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequestCount++;
            if (BeforeResponse is not null)
            {
                await BeforeResponse();
            }
            var response = new HttpResponseMessage(Status)
            {
                Content = new StringContent(Body ?? $$"""
                    {
                        "retcode": 0,
                        "data": {
                            "schedule_id": 901,
                            "start_time": "1794000000",
                            "end_time": 1795000000,
                            "max_floor": "9-1",
                            "total_star": {{Stars}},
                            "floors": [
                                { "index": 9, "levels": [ { "index": 1, "star": {{Stars}}, "battles": [
                                    { "index": 1, "avatars": [ { "id": 10000089 } ] },
                                    { "index": 2, "avatars": [ { "id": 10000093 } ] }
                                ] } ] }
                            ]
                        }
                    }
                    """),
            };
            if (Status == HttpStatusCode.TooManyRequests)
            {
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(25));
            }
            return response;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                client.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
