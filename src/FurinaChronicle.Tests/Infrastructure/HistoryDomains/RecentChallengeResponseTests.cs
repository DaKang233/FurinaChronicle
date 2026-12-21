// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json.Nodes;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Infrastructure.HistoryDomains;

public sealed class RecentChallengeResponseTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothSeasonsRemainSeparateEvenIfResponseOrderIsReversed(bool stygian)
    {
        var root = Body(stygian);
        var entries = root["data"]!["data"]!.AsArray();
        var previous = Previous(entries[0]!);
        entries.Insert(0, previous);
        var result = await Read(root, stygian);
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        Assert.Equal(0, result.ProviderCode);
        Assert.Equal(200, result.HttpStatus);
        Assert.Equal("900001", result.Snapshot!.SeasonId);
        var second = Assert.Single(result.AdditionalSnapshots);
        Assert.NotEqual(second.SeasonId, result.Snapshot.SeasonId);
        Assert.Equal(second.FetchedAt, result.Snapshot.FetchedAt);
        Assert.Equal(DataCompleteness.Complete, result.Snapshot.Completeness);
        Assert.Equal(DataCompleteness.Complete, second.Completeness);
        if (stygian)
        {
            Assert.Equal(result.Snapshot.Stages[0].StygianDetails!.MonsterDescriptions,
                second.Stages[0].StygianDetails!.MonsterDescriptions);
            Assert.Equal(3, second.MultiplayerStages!.Count);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyCurrentSeasonDoesNotHidePreviousData(bool stygian)
    {
        var root = Body(stygian);
        var entries = root["data"]!["data"]!.AsArray();
        var current = entries[0]!;
        entries.Add(Previous(current));
        if (stygian)
        {
            current["single"] = new JsonObject { ["has_data"] = false };
            current["mp"] = new JsonObject { ["has_data"] = false };
            current["blings"] = new JsonArray();
        }
        else
        {
            current["has_data"] = false;
            current["has_detail_data"] = false;
            current["detail"] = null;
            current["stat"] = null;
        }
        var result = await Read(root, stygian);
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        Assert.Equal("900001", result.Snapshot!.SeasonId);
        Assert.Empty(result.AdditionalSnapshots);
    }

    [Theory]
    [InlineData(false, "duplicate")]
    [InlineData(true, "duplicate")]
    [InlineData(false, "invalid")]
    [InlineData(true, "invalid")]
    [InlineData(false, "too_many")]
    [InlineData(true, "too_many")]
    [InlineData(false, "overlap")]
    [InlineData(true, "overlap")]
    public async Task InvalidSecondSeasonDoesNotExposePartialSuccess(bool stygian, string defect)
    {
        var root = Body(stygian);
        var entries = root["data"]!["data"]!.AsArray();
        var previous = Previous(entries[0]!);
        if (defect == "duplicate") previous["schedule"]!["schedule_id"] = entries[0]!["schedule"]!["schedule_id"]!.DeepClone();
        if (defect == "invalid") previous["schedule"]!["schedule_id"] = 0;
        if (defect == "overlap") previous["schedule"]!["end_time"] = 1794000001;
        entries.Add(previous);
        if (defect == "too_many")
        {
            var third = previous.DeepClone(); third["schedule"]!["schedule_id"] = 900002; entries.Add(third);
        }
        var result = await Read(root, stygian);
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse, result.Status);
        Assert.Null(result.Snapshot);
        Assert.Empty(result.AdditionalSnapshots);
        Assert.Equal(0, result.ProviderCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingDetailsInOneSeasonRejectTheEntireWindow(bool stygian)
    {
        var root = Body(stygian);
        var entries = root["data"]!["data"]!.AsArray();
        var previous = Previous(entries[0]!);
        if (stygian) previous["single"]!["challenge"]!.AsArray().RemoveAt(1);
        else previous["has_detail_data"] = false;
        entries.Add(previous);

        var result = await Read(root, stygian);
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, result.Status);
        Assert.Null(result.Snapshot);
        Assert.Empty(result.AdditionalSnapshots);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LockedEmptyAndMalformedAreDistinct(bool stygian)
    {
        var root = Body(stygian);
        var data = root["data"]!;
        data["is_unlock"] = false;
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse, (await Read(root, stygian)).Status);
        data["data"] = new JsonArray();
        Assert.Equal(SpiralAbyssCollectionStatus.NotUnlocked, (await Read(root, stygian)).Status);
        data["is_unlock"] = true;
        Assert.Equal(SpiralAbyssCollectionStatus.Empty, (await Read(root, stygian)).Status);
        data.AsObject().Remove("data");
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse, (await Read(root, stygian)).Status);
        root = Body(stygian);
        root["data"]!["data"]![0]!["schedule"]!["unsupported_field"] = 1;
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse, (await Read(root, stygian)).Status);
    }

    private static JsonNode Previous(JsonNode current)
    {
        var previous = current.DeepClone();
        previous["schedule"]!["schedule_id"] = 900001;
        previous["schedule"]!["start_time"] = 1793000000;
        previous["schedule"]!["end_time"] = 1793999999;
        if (previous["detail"]?["rounds_data"] is JsonArray rounds)
            foreach (var round in rounds)
                round!["finish_time"] = round["finish_time"]!.GetValue<long>() - 1000000;
        return previous;
    }

    private static JsonNode Body(bool stygian) => JsonNode.Parse(stygian ? StygianDetailFixture.Response : TheaterDetailFixture.Response)!;
    private static async Task<ChallengeModeSourceResult> Read(JsonNode root, bool stygian)
    {
        using var message = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(root.ToJsonString()) };
        return stygian ? await new MiYouSheHardChallengeResponseReader(TimeProvider.System).ReadAsync(message)
            : await new MiYouSheRoleCombatResponseReader(TimeProvider.System).ReadAsync(message);
    }
}
