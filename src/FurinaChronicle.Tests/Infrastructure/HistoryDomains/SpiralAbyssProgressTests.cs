// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json.Nodes;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Infrastructure.HistoryDomains;

public sealed class SpiralAbyssProgressTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(10)]
    public async Task EveryReachableChamberCanEndTheSnapshotAtAnyStarCount(int skippedThrough)
    {
        for (int floor = skippedThrough + 1; floor <= 12; floor++)
        for (int chamber = 1; chamber <= 3; chamber++)
        {
            var body = Progress(floor, chamber);
            var data = body["data"]!;
            var floors = data["floors"]!.AsArray();
            if (skippedThrough > 0)
            {
                data["skipped_floor"] = $"{skippedThrough}-3";
                while (floors[0]!["index"]!.GetValue<int>() <= skippedThrough) floors.RemoveAt(0);
            }

            int priorStars = data["total_star"]!.GetValue<int>();
            var last = floors.Last()!;
            var played = last["levels"]!.AsArray().Last()!;
            for (int stars = 0; stars <= 3; stars++)
            {
                played["star"] = stars;
                last["star"] = stars;
                data["total_star"] = priorStars + stars;
                var result = await Read(body);
                Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
                Assert.Equal(stars, result.Snapshot!.Floors.Last().Chambers.Last().Stars);
                Assert.Equal(priorStars + stars, result.Snapshot.Statistics!.TotalStars);
            }
            // The reported stars cannot substitute for the last team's data.
            played["battles"]!.AsArray().Last()!["avatars"] = new JsonArray();
            Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, (await Read(body)).Status);
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 2)]
    [InlineData(5, 1)]
    [InlineData(8, 3)]
    [InlineData(9, 1)]
    [InlineData(10, 2)]
    [InlineData(11, 1)]
    [InlineData(12, 2)]
    [InlineData(12, 3)]
    public async Task ZeroStarsRequireExactlyTheApplicableBattlesAndTheirTimes(int floor, int chamber)
    {
        var body = Progress(floor, chamber);
        var last = body["data"]!["floors"]!.AsArray().Last()!["levels"]!.AsArray().Last()!;
        var battles = last["battles"]!.AsArray();
        var result = await Read(body);
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        var saved = result.Snapshot!.Floors.Last().Chambers.Last();
        Assert.Equal(0, saved.Stars);
        Assert.Equal(floor <= 4 ? 1 : 2, saved.Battles.Count);
        Assert.Equal(OccurrenceTimeKind.Instant, saved.CompletedAt.Kind);
        Assert.Equal(saved.Battles[^1].CompletedAt, saved.CompletedAt);

        battles.Last()!.AsObject().Remove("timestamp");
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, (await Read(body)).Status);
        battles.RemoveAt(0);
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, (await Read(body)).Status);
    }

    [Theory]
    [InlineData("reveal_rank")]
    [InlineData("defeat_rank")]
    [InlineData("damage_rank")]
    [InlineData("take_damage_rank")]
    [InlineData("normal_skill_rank")]
    [InlineData("energy_skill_rank")]
    public async Task ZeroIdRankingSlotsDoNotInvalidateAPlayedSeasonOrCreateEmptySeasonScores(string key)
    {
        var body = JsonNode.Parse(CompleteChallengeFixture.AbyssResponse)!;
        var data = body["data"]!;
        var placeholder = new JsonObject { ["avatar_id"] = 0, ["value"] = "0", ["rarity"] = 0 };
        var ranking = data["damage_rank"]!.AsArray();
        var actual = ranking[0]!.DeepClone();
        ranking.Clear();
        data[key] = new JsonArray(placeholder, actual);
        var received = await Read(body);
        Assert.Equal(SpiralAbyssCollectionStatus.Received, received.Status);
        var stats = received.Snapshot!.Statistics!;
        var ranked = new[] { stats.RevealRank, stats.DefeatRank, stats.DamageRank, stats.TakeDamageRank,
            stats.NormalSkillRank, stats.EnergySkillRank }.SelectMany(values => values);
        Assert.Equal(3_000_000_000L, Assert.Single(ranked).Value);

        data[key]!.AsArray().RemoveAt(1);
        data["max_floor"] = "0-0";
        data["total_star"] = 0;
        data["total_battle_times"] = 0;
        data["total_win_times"] = 0;
        data["floors"] = new JsonArray();
        Assert.Equal(SpiralAbyssCollectionStatus.Empty, (await Read(body)).Status);
        placeholder["value"] = 1;
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse, (await Read(body)).Status);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(10)]
    public async Task OnlyAutomaticProgressIsProvenEvenWithoutFloorRowsOrASecondCopyOfTheBoundary(int floor)
    {
        var body = Progress(floor, 3);
        var data = body["data"]!;
        data["is_just_skipped_floor"] = true;
        data.AsObject().Remove("skipped_floor");
        data["total_star"] = (floor - 8) * 9;
        data["total_battle_times"] = 0;
        data["total_win_times"] = 0;
        data["floors"] = null;
        var result = await Read(body);
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        Assert.Empty(result.Snapshot!.Floors);
        Assert.Null(result.Snapshot.Statistics!.SkippedFloor);
        Assert.True(SpiralAbyssCoverage.IsComplete(result.Snapshot.Floors, result.Snapshot.Statistics));

        data["floors"] = new JsonArray();
        data["is_just_skipped_floor"] = false;
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, (await Read(body)).Status);
        data["is_just_skipped_floor"] = true;
        data["skipped_floor"] = floor == 9 ? "10-3" : "9-3";
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, (await Read(body)).Status);
    }

    [Theory]
    [InlineData(9, 1)]
    [InlineData(10, 2)]
    public async Task AutomaticFloorSummaryAndLockedFutureFloorDoNotChangePlayedChamberRequirements(int skip, int played)
    {
        var body = Progress(skip + 1, played);
        var data = body["data"]!;
        var floors = data["floors"]!.AsArray();
        while (floors.Count > 1) floors.RemoveAt(0);
        data["skipped_floor"] = $"{skip}-3";
        data["total_star"] = 9 * (skip - 8);
        floors.Insert(0, new JsonObject { ["index"] = skip, ["star"] = 9, ["levels"] = new JsonArray() });
        floors.Add(new JsonObject { ["index"] = 12, ["is_unlock"] = false, ["star"] = 0, ["levels"] = null });
        var result = await Read(body);
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        Assert.Equal(played, result.Snapshot!.Floors.Sum(f => f.Chambers.Count));
        Assert.Equal(9 * (skip - 8), result.Snapshot.Statistics!.TotalStars);
        floors[0]!["star"] = 8;
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, (await Read(body)).Status);
        floors[0]!["star"] = 9;
        floors[1]!["levels"]!.AsArray().RemoveAt(0);
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, (await Read(body)).Status);
    }

    [Fact]
    public async Task ExplicitEmptyProgressRequiresZeroCountersAndDoesNotMaskMissingProgress()
    {
        var body = Progress(9, 1);
        var data = body["data"]!;
        data["floors"] = new JsonArray();
        data["max_floor"] = "";
        data["total_win_times"] = 0;
        data["total_battle_times"] = 0;
        Assert.Equal(SpiralAbyssCollectionStatus.Empty, (await Read(body)).Status);
        data.AsObject().Remove("max_floor");
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, (await Read(body)).Status);
        data["max_floor"] = "";
        data["total_battle_times"] = 1;
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, (await Read(body)).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BattleRecordsOnACreditedFloorMustBeCompleteAndNeverDoubleCountStars(bool beyondSkip)
    {
        var body = Progress(10, 1);
        var data = body["data"]!;
        var floors = data["floors"]!.AsArray();
        var levels = floors[0]!["levels"]!.AsArray();
        levels[0]!["battles"] = new JsonArray();
        if (!beyondSkip)
        {
            floors.RemoveAt(1);
            data["max_floor"] = "9-3";
        }
        data["skipped_floor"] = "9";
        var result = await Read(body);
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        Assert.Equal(9, result.Snapshot!.Statistics!.TotalStars);
        Assert.Equal(2, result.Snapshot.Floors[0].Chambers[1].Battles.Count);
        data["total_star"] = 18;
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, (await Read(body)).Status);
        data["total_star"] = 9;
        levels[1]!["battles"]!.AsArray().RemoveAt(0);
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, (await Read(body)).Status);
    }

    [Fact]
    public async Task ExplicitSkipAndZeroCountersCanProveAutomaticProgressButRealRankingsContradictIt()
    {
        var data = JsonNode.Parse("""
            {"retcode":0,"data":{"schedule_id":901,"start_time":1794000000,"end_time":1795000000,
            "is_unlock":true,"max_floor":"9-3","skipped_floor":9,"total_star":9,
            "total_win_times":0,"total_battle_times":0,"floors":[]}}
            """)!;
        Assert.Equal(SpiralAbyssCollectionStatus.Received, (await Read(data)).Status);
        data["data"]!["floors"] = null;
        Assert.Equal(SpiralAbyssCollectionStatus.Received, (await Read(data)).Status);
        data["data"]!["total_battle_times"] = 1;
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, (await Read(data)).Status);
        data["data"]!["total_battle_times"] = 0;
        data["data"]!["damage_rank"] = new JsonArray(new JsonObject { ["avatar_id"] = 10000001, ["value"] = 10 });
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, (await Read(data)).Status);
    }

    [Fact]
    public async Task EmptyCalendarAndEmptyHalfPlaceholdersNeverStandInForAnActualBattle()
    {
        var body = Progress(9, 1);
        var floor = body["data"]!["floors"]![0]!;
        floor["settle_time"] = "0";
        floor["settle_date_time"] = JsonNode.Parse("""{"year":0,"month":0,"day":0,"hour":0,"minute":0,"second":0}""");
        var empty = JsonNode.Parse("""{"index":2,"star":0,"battles":[{"index":1,"timestamp":0,"avatars":[]}]}""")!;
        floor["levels"]!.AsArray().Add(empty);
        var result = await Read(body);
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        Assert.Single(Assert.Single(result.Snapshot!.Floors).Chambers);
        Assert.Null(result.Snapshot.Floors[0].Details!.SettleDateTime);
        body["data"]!["max_floor"] = "9-2";
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, (await Read(body)).Status);
        floor["settle_date_time"]!["month"] = 1;
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse, (await Read(body)).Status);
    }

    private static JsonNode Progress(int lastFloor, int lastChamber)
    {
        var body = JsonNode.Parse(CompleteChallengeFixture.AbyssResponse)!;
        var data = body["data"]!;
        data["max_floor"] = $"{lastFloor}-{lastChamber}";
        data["damage_rank"] = new JsonArray();
        int first = lastFloor < 9 ? 1 : 9;
        data["total_star"] = (lastFloor - first) * 9;
        int count = (lastFloor - first) * 3 + lastChamber;
        data["total_battle_times"] = count + 5;
        data["total_win_times"] = count;
        var floors = data["floors"]!.AsArray();
        var template = floors[0]!["levels"]![0]!;
        floors.Clear();
        for (int number = first; number <= lastFloor; number++)
        {
            var levels = new JsonArray();
            for (int index = 1; index <= (number == lastFloor ? lastChamber : 3); index++)
            {
                var chamber = template.DeepClone();
                chamber["index"] = index;
                chamber["star"] = number == lastFloor ? 0 : 3;
                if (number <= 4) chamber["battles"]!.AsArray().RemoveAt(1);
                levels.Add(chamber);
            }
            floors.Add(new JsonObject { ["index"] = number, ["star"] = number == lastFloor ? 0 : 9, ["levels"] = levels });
        }
        return body;
    }

    private static async Task<SpiralAbyssSourceResult> Read(JsonNode body)
    {
        using var response = new HttpResponseMessage { Content = new StringContent(body.ToJsonString()) };
        return await new MiYouSheSpiralAbyssResponseReader(TimeProvider.System)
            .ReadAsync(response, new GameRoleNaturalIdentity("hk4e_cn", "cn_gf01", "100000001"));
    }
}
