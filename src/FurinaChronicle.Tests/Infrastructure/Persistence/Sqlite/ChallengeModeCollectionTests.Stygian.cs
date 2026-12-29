// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Nodes;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

public sealed partial class ChallengeModeCollectionTests
{
    [Fact]
    public async Task StygianProgressIsAtomicAndNeverBorrowsEncountersFromOtherRunsOrSeasons()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await AddAccountAsync(context, "stygian-progress");
        var clock = new TestTime();
        var handler = new ProgressHandler();
        using var client = new HttpClient(handler);
        using var source = new HoYoGameRecordChallengeModeSource(clock, client);
        var profile = new TestProfile(new PassportGameRole("hk4e_cn", "cn_gf01", target.Uid, "fixture", 60, "fixture"));
        var collector = new CollectChallengeMode(context.Accounts, profile, source, context.AtomicGacha, clock);
        var passport = CreatePassport();
        const ChallengeMode mode = ChallengeMode.StygianOnslaught;

        async Task<ChallengeModeCollectionResult> Collect(JsonNode window)
        {
            clock.Now = clock.Now.AddMinutes(1);
            handler.Body = window.ToJsonString();
            return await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, passport, mode);
        }

        var coOpOnly = StygianDetailFixture.ProgressWindow(0, 1);
        var both = StygianDetailFixture.ProgressWindow(1, 2);
        Assert.Equal(ChangeExecutionStatus.Applied, (await Collect(coOpOnly)).Commit?.Status);
        Assert.Equal(ChangeExecutionStatus.Applied, (await Collect(both)).Commit?.Status);
        Assert.Equal(ChangeExecutionStatus.NoOp, (await Collect(both)).Commit?.Status);
        var saved = await context.AtomicGacha.GetCurrentChallengeEvidenceAsync(target.Id, mode, "5269007");
        Assert.Single(saved!.Stages);
        Assert.Equal(2, saved.MultiplayerStages.Count);

        var truncated = StygianDetailFixture.ProgressWindow(2, 3);
        truncated["data"]!["data"]![1]!["single"]!["challenge"]!.AsArray().RemoveAt(1);
        var rejected = await Collect(truncated);
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, rejected.Status);
        Assert.Null(rejected.Commit);
        Assert.Equal(saved.ObservationId,
            (await context.AtomicGacha.GetCurrentChallengeEvidenceAsync(target.Id, mode, "5269007"))!.ObservationId);

        Assert.Equal(ChangeExecutionStatus.Applied, (await Collect(coOpOnly)).Commit?.Status);
        Assert.Equal(ChangeExecutionStatus.Applied, (await Collect(StygianDetailFixture.ProgressWindow(3, 3))).Commit?.Status);
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
        var store = new SqliteGachaAtomicChangeStore(reopened);
        var history = await store.GetChallengeObservationsAsync(target.Id, mode);
        Assert.Single(history, item => item.SeasonId == "5269006");
        var ordered = history.Where(item => item.SeasonId == "5269007").OrderBy(item => item.Provenance.Timestamps.FetchedAt);
        Assert.Equal(new[] { (0, 1), (1, 2), (0, 1), (3, 3) },
            ordered.Select(item => (item.Stages.Count, item.MultiplayerStages.Count)));
        Assert.All(history, item => Assert.True(ChallengeSeasonCoverage.IsComplete(item)));
    }

    [Fact]
    public async Task StygianBothRunsSurviveActualCollectorReopenAndMultiplayerOnlyChanges()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await AddAccountAsync(context, "stygian-details");
        var snapshot = (await StygianDetailFixture.ReadAsync()).Snapshot!;
        var source = new TestSource { OverrideSnapshot = snapshot };
        var collector = CreateCollector(context, source, target);
        var passport = CreatePassport();
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, passport, ChallengeMode.StygianOnslaught)).Commit?.Status);
        Assert.Equal(ChangeExecutionStatus.NoOp,
            (await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, passport, ChallengeMode.StygianOnslaught)).Commit?.Status);
        source.OverrideSnapshot = (await StygianDetailFixture.ReadAsync(
            StygianDetailFixture.Response.Replace("\"second\":240", "\"second\":241", StringComparison.Ordinal)
                .Replace("\"second\":200", "\"second\":201", StringComparison.Ordinal))).Snapshot!;
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, passport, ChallengeMode.StygianOnslaught)).Commit?.Status);
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
        var history = await new SqliteGachaAtomicChangeStore(reopened).GetChallengeObservationsAsync(target.Id);
        Assert.Equal(2, history.Count);
        Assert.Contains(history, item => item.StygianStatistics?.Multiplayer?.Seconds == 240);
        Assert.Contains(history, item => item.StygianStatistics?.Multiplayer?.Seconds == 241);
        Assert.All(history, item =>
        {
            Assert.Equal(DataOrigin.OfficialApi, item.Provenance.Origin);
            Assert.Equal(6, item.Stages[0].Participants[0].Constellation);
            Assert.Equal(9_000_000_000, item.MultiplayerStages[0].StygianDetails!.BestAvatars[0].Value);
            Assert.Equal("合成多人标签", item.MultiplayerStages[0].StygianDetails!.MonsterTags[0].Description);
            Assert.All(item.Stages.Concat(item.MultiplayerStages), stage => Assert.Equal(OccurrenceTime.Unknown, stage.CompletedAt));
        });
    }

    [Fact]
    public async Task UnknownConstellationDoesNotAddFieldsToLegacyEmbeddedTheaterParticipants()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var account = await AddAccountAsync(context, "legacy-theater");
        var source = new TestSource { Statistics = TheaterDetailFixture.Statistics() };
        var collector = CreateCollector(context, source, account);
        await collector.ExecuteAsync(account.PlayerArchiveId, account.Id, CreatePassport(), ChallengeMode.ImaginariumTheater);
        string raw = await context.Database.Connection.ExecuteScalarAsync<string>("SELECT SnapshotJson FROM ArchiveDomainFacts LIMIT 1");
        using var json = JsonDocument.Parse(raw);
        var participant = json.RootElement.GetProperty("theaterStatistics").GetProperty("maxDamage").GetProperty("participant");
        Assert.Equal(new[] { "id", "name", "iconUrl", "level", "rarity", "origin" }, participant.EnumerateObject().Select(property => property.Name));
        Assert.Equal(JsonValueKind.Null, participant.GetProperty("origin").ValueKind);
        Assert.DoesNotContain("constellation", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stygianStatistics", raw);
        Assert.DoesNotContain("multiplayerStages", raw);
        Assert.Equal(ChangeExecutionStatus.NoOp,
            (await collector.ExecuteAsync(account.PlayerArchiveId, account.Id, CreatePassport(), ChallengeMode.ImaginariumTheater)).Commit?.Status);
    }
}
