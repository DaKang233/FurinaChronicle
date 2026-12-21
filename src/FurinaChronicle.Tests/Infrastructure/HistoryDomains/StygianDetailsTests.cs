// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json.Nodes;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Infrastructure.HistoryDomains;

public sealed class StygianDetailsTests
{
    [Fact]
    public async Task ReadsBothRunsConstellationsMonsterDetailsAndLargeMetricsWithoutInventingTime()
    {
        var result = await StygianDetailFixture.ReadAsync();
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        var snapshot = result.Snapshot!;
        Assert.Equal(180, snapshot.StygianStatistics!.SinglePlayer!.Seconds);
        Assert.Equal(240, snapshot.StygianStatistics.Multiplayer!.Seconds);
        Assert.Equal(6, snapshot.Difficulty);
        Assert.Equal(3, snapshot.Stages.Count);
        Assert.Equal(3, snapshot.MultiplayerStages!.Count);
        var single = snapshot.Stages[0];
        var multiplayer = snapshot.MultiplayerStages[0];
        Assert.Equal("123456", single.StageId);
        Assert.Equal("合成关卡", single.StygianDetails!.StageName);
        Assert.Equal(single.StageId, multiplayer.StageId); // Separate run scopes; no accidental merge.
        Assert.Equal(75, single.Score);
        Assert.Equal(200, multiplayer.Score);
        Assert.Equal(new int?[] { 6, 0 }, single.Participants.Select(avatar => avatar.Constellation));
        Assert.Equal(2, multiplayer.Participants[0].Constellation);
        Assert.Equal(OccurrenceTime.Unknown, single.CompletedAt);
        Assert.Equal(OccurrenceTime.Unknown, multiplayer.CompletedAt);
        Assert.Equal("123456", single.StygianDetails!.MonsterId);
        Assert.Equal(2, single.StygianDetails.MonsterTags.Count);
        Assert.Equal(6_000_000_000, single.StygianDetails.BestAvatars[1].Value);
        Assert.Equal(9_000_000_000, multiplayer.StygianDetails!.BestAvatars[0].Value);
        Assert.Equal(new bool?[] { true, false, null }, snapshot.StygianStatistics.BlingAvatars.Select(avatar => avatar.IsPlus));
        Assert.Equal(DataCompleteness.Complete, snapshot.Completeness);
    }

    [Fact]
    public async Task MultiplayerOnlyRequiresAnExplicitNoDataFlagForTheSinglePlayerBranch()
    {
        var root = JsonNode.Parse(StygianDetailFixture.Response)!;
        var entry = root["data"]!["data"]![0]!;
        entry["single"] = new JsonObject { ["has_data"] = false, ["best"] = new JsonObject { ["difficulty"] = 0, ["second"] = 0 } };
        var snapshot = (await StygianDetailFixture.ReadAsync(root.ToJsonString())).Snapshot!;
        Assert.Equal(DataCompleteness.Complete, snapshot.Completeness);
        Assert.Empty(snapshot.Stages);
        Assert.Null(snapshot.Difficulty);
        Assert.False(snapshot.StygianStatistics!.SinglePlayer!.HasData);
        Assert.Null(snapshot.StygianStatistics.SinglePlayer.Seconds);
        Assert.Equal(3, snapshot.MultiplayerStages!.Count);
        entry["single"] = new JsonObject();
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse,
            (await StygianDetailFixture.ReadAsync(root.ToJsonString())).Status);
    }

    [Fact]
    public async Task MissingPerformanceValuesRemainUnknownWhileUnrecognizedCodesAreRetained()
    {
        var root = JsonNode.Parse(StygianDetailFixture.Response)!;
        var entry = root["data"]!["data"]![0]!;
        var metric = entry["single"]!["challenge"]![0]!["best_avatar"]![0]!.AsObject();
        metric.Remove("dps");
        metric["type"] = 99;
        var snapshot = (await StygianDetailFixture.ReadAsync(root.ToJsonString())).Snapshot!;
        Assert.Null(snapshot.Stages[0].StygianDetails!.BestAvatars[0].Value);
        Assert.Equal(99, snapshot.Stages[0].StygianDetails!.BestAvatars[0].Type);
    }

    [Theory]
    [InlineData("mp")]
    [InlineData("single")]
    [InlineData("best")]
    [InlineData("challenge")]
    [InlineData("monster")]
    [InlineData("teams")]
    [InlineData("missing_stage")]
    [InlineData("mismatched_seconds")]
    [InlineData("unknown_progress")]
    public async Task PartialEvidenceInEitherBranchRejectsTheWholeSeason(string defect)
    {
        var root = JsonNode.Parse(StygianDetailFixture.Response)!;
        var entry = root["data"]!["data"]![0]!;
        var run = entry["mp"]!;
        switch (defect)
        {
            case "mp" or "single": entry.AsObject().Remove(defect); break;
            case "monster" or "teams": run["challenge"]![1]!.AsObject().Remove(defect); break;
            case "missing_stage": run["challenge"]!.AsArray().RemoveAt(2); break;
            case "mismatched_seconds": run["best"]!["second"] = 239; break;
            case "unknown_progress":
                run["best"] = new JsonObject { ["difficulty"] = 0, ["second"] = 0 };
                run["challenge"]!.AsArray().RemoveAt(2);
                break;
            default: run.AsObject().Remove(defect); break;
        }
        var result = await StygianDetailFixture.ReadAsync(root.ToJsonString());
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, result.Status);
        Assert.Null(result.Snapshot);
    }

    [Fact]
    public async Task BlingRosterAloneDoesNotCreateAnObservation()
    {
        var root = JsonNode.Parse(StygianDetailFixture.Response)!;
        var entry = root["data"]!["data"]![0]!;
        entry["single"] = new JsonObject { ["has_data"] = false };
        entry["mp"] = new JsonObject { ["has_data"] = false };
        var result = await StygianDetailFixture.ReadAsync(root.ToJsonString());
        Assert.Equal(SpiralAbyssCollectionStatus.Empty, result.Status);
        Assert.Null(result.Snapshot);
    }

    [Fact]
    public async Task LocalizedNamesNeverEstablishEncounterIdentity()
    {
        var root = JsonNode.Parse(StygianDetailFixture.Response)!;
        var stages = root["data"]!["data"]![0]!["single"]!["challenge"]!.AsArray();
        stages[1]!["name"] = "合成关卡";
        var result = await StygianDetailFixture.ReadAsync(root.ToJsonString());
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        Assert.Equal("123457", result.Snapshot!.Stages[1].StageId);
        stages[1]!["monster"]!["monster_id"] = 123456;
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse,
            (await StygianDetailFixture.ReadAsync(root.ToJsonString())).Status);
    }

    [Fact]
    public async Task OfflineCoverageRechecksElapsedTimeAndEveryApplicableBranch()
    {
        var snapshot = (await StygianDetailFixture.ReadAsync()).Snapshot!;
        var single = snapshot.Stages;
        var multiplayer = snapshot.MultiplayerStages!;
        var statistics = snapshot.StygianStatistics!;
        Assert.True(StygianCoverage.IsComplete(single, multiplayer, statistics));
        Assert.False(StygianCoverage.IsComplete(single, [], statistics));
        Assert.False(StygianCoverage.IsComplete(single, multiplayer, new(statistics.SinglePlayer, new(true, 5, 241))));
        Assert.False(StygianCoverage.IsComplete(single, [], new(statistics.SinglePlayer)));
    }

    [Theory]
    [InlineData("seconds")]
    [InlineData("constellation")]
    [InlineData("metric")]
    [InlineData("monster_id")]
    [InlineData("tag")]
    [InlineData("bling")]
    [InlineData("missing_flag")]
    public async Task InvalidDetailsAreRejectedBeforeCollection(string invalid)
    {
        var root = JsonNode.Parse(StygianDetailFixture.Response)!;
        var entry = root["data"]!["data"]![0]!;
        var stage = entry["single"]!["challenge"]![0]!;
        switch (invalid)
        {
            case "seconds": entry["mp"]!["best"]!["second"] = -1; break;
            case "constellation": stage["teams"]![0]!["rank"] = 7; break;
            case "metric": stage["best_avatar"]![0]!["dps"] = -1; break;
            case "monster_id": stage["monster"]!["monster_id"] = -1; break;
            case "tag": stage["monster"]!["tags"]![0] = null; break;
            case "bling": entry["blings"]![0] = null; break;
            case "missing_flag": entry["mp"]!.AsObject().Remove("has_data"); break;
        }
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse,
            (await StygianDetailFixture.ReadAsync(root.ToJsonString())).Status);
    }
}
