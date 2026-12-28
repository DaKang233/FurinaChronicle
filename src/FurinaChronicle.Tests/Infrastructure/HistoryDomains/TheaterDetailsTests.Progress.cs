// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json.Nodes;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Infrastructure.HistoryDomains;

public sealed partial class TheaterDetailsTests
{
    [Theory]
    [InlineData(10, 2, 9, 1)]
    [InlineData(10, 0, 9, 1)]
    [InlineData(8, 0, 10, 2)]
    [InlineData(9, 1, 9, 1)]
    [InlineData(1, 0, 1, 0)]
    public async Task OneResponseCanCoverTwoDifferentPerformances(
        int overviewAct, int overviewTarot, int detailAct, int detailTarot)
    {
        var root = TheaterDetailFixture.IndependentProgressWindow(overviewAct, overviewTarot, detailAct, detailTarot);
        var result = await Read(root.ToJsonString());
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        var snapshot = result.Snapshot!;
        var stats = snapshot.TheaterStatistics!;
        Assert.Equal(overviewAct, stats.MaxRoundId);
        Assert.Equal(overviewTarot, stats.TarotFinishedCount);
        Assert.Equal(5, stats.Heraldry);
        Assert.Equal(overviewAct - 1, snapshot.MedalCount);
        Assert.Equal(Enumerable.Range(1, overviewAct - 1), stats.MedalRounds);
        Assert.Equal(overviewAct - 1 + overviewTarot, stats.OverviewMedalFlags!.Sum());
        var detail = Assert.IsType<TheaterDetailProgress>(stats.DetailProgress);
        Assert.Equal(detailAct, detail.MaxRoundId);
        Assert.Equal(detailTarot, detail.TarotFinishedCount);
        Assert.Equal(4, detail.Heraldry);
        Assert.Equal(detailAct + detailTarot, stats.DetailCounters!.MedalCount);
        Assert.Equal(detailAct + detailTarot, snapshot.Stages.Count);
        Assert.Equal(snapshot.Stages.Select(stage => stage.StageId).Order(StringComparer.Ordinal), detail.MedalStageIds);
        Assert.True(TheaterCoverage.IsComplete(snapshot.Stages, stats, snapshot.Difficulty, snapshot.MedalCount));
        Assert.False(TheaterCoverage.IsComplete(snapshot.Stages.Skip(1).ToArray(), stats, snapshot.Difficulty, snapshot.MedalCount));
        Assert.Single(result.AdditionalSnapshots);
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(1, 10)]
    [InlineData(2, 6)]
    [InlineData(2, 12)]
    [InlineData(3, 8)]
    [InlineData(3, 10)]
    [InlineData(4, 10)]
    [InlineData(4, 12)]
    [InlineData(5, 10)]
    [InlineData(5, 12)]
    public async Task UnplayedMedalPositionsAreAllowedAtEveryDifficulty(int difficulty, int capacity)
    {
        var root = TheaterDetailFixture.LunarWindow(1, 0);
        var entry = root["data"]!["data"]![0]!;
        var summary = entry["stat"]!;
        summary["difficulty_id"] = difficulty;
        summary["medal_num"] = 0;
        var flags = new JsonArray();
        for (int i = 0; i < capacity; ++i) flags.Add(0);
        summary["get_medal_round_list"] = flags;
        entry["detail"]!["detail_stat"] = summary.DeepClone();
        entry["detail"]!["rounds_data"]![0]!["is_get_medal"] = false;
        var result = await Read(root.ToJsonString());
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        Assert.Null(result.Snapshot!.TheaterStatistics!.DetailProgress);
        Assert.Equal(0, Assert.Single(result.Snapshot.Stages).Score);

        flags[1] = 1;
        entry["detail"]!["detail_stat"] = summary.DeepClone();
        Assert.Null((await Read(root.ToJsonString())).Snapshot);
    }

    [Fact]
    public async Task DifferentAwardPositionsAloneCanDistinguishTheOverviewFromThePerformance()
    {
        var root = TheaterDetailFixture.LunarWindow();
        var entry = root["data"]!["data"]![0]!;
        entry["stat"]!["get_medal_round_list"]![10] = 0;
        var result = await Read(root.ToJsonString());
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        var snapshot = result.Snapshot!;
        var stats = snapshot.TheaterStatistics!;
        Assert.Equal(0, stats.OverviewMedalFlags![10]);
        Assert.Contains("tarot:9:1", stats.DetailProgress!.MedalStageIds!);

        var swapped = snapshot.Stages.Select(s => s.StageId == "tarot:9:1"
            ? new ChallengeStageResult(s.StageId, 0, s.CompletedAt, s.Participants, theaterRound: s.TheaterRound)
            : s).ToArray();
        Assert.False(TheaterCoverage.IsComplete(swapped, stats, snapshot.Difficulty, snapshot.MedalCount));
    }

    [Fact]
    public async Task IndependentPerformancesDoNotBorrowEachOthersMedalsOrDifficulty()
    {
        var root = TheaterDetailFixture.IndependentProgressWindow(detailAct: 3, detailTarot: 0);
        var entry = root["data"]!["data"]![0]!;
        var detail = entry["detail"]!["detail_stat"]!;
        detail["difficulty_id"] = 2;
        detail["get_medal_round_list"] = new JsonArray(1, 1, 1, 0, 0, 0);
        entry["stat"]!.AsObject().Remove("get_medal_round_list");
        var result = await Read(root.ToJsonString());
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        var snapshot = result.Snapshot!;
        Assert.Equal(5, snapshot.Difficulty);
        Assert.Equal(9, snapshot.MedalCount);
        Assert.Empty(snapshot.TheaterStatistics!.MedalRounds);
        Assert.Null(snapshot.TheaterStatistics.OverviewMedalFlags);
        Assert.Equal(2, snapshot.TheaterStatistics.DetailProgress!.Difficulty);
        Assert.Equal(new[] { "1", "2", "3" }, snapshot.TheaterStatistics.DetailProgress.MedalStageIds);
    }

    [Fact]
    public async Task ASeasonMarkedEmptyCannotHideIndependentProgress()
    {
        var root = TheaterDetailFixture.IndependentProgressWindow();
        var entry = root["data"]!["data"]![0]!;
        entry["has_data"] = false;
        entry["has_detail_data"] = false;
        entry["stat"] = null;
        entry["detail"]!["rounds_data"] = new JsonArray();
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse, (await Read(root.ToJsonString())).Status);
        entry["detail"]!["detail_stat"] = null;
        var previous = await Read(root.ToJsonString());
        Assert.Equal("36", previous.Snapshot!.SeasonId);
        Assert.Empty(previous.AdditionalSnapshots);
    }

    [Theory]
    [InlineData("missing_act")]
    [InlineData("missing_tarot")]
    [InlineData("missing_team")]
    [InlineData("wrong_performance_flag")]
    [InlineData("unplayed_performance_slot")]
    [InlineData("wrong_overview_total")]
    [InlineData("invalid_overview_flag")]
    [InlineData("missing_detail_boundary")]
    [InlineData("missing_detail_tarot_count")]
    [InlineData("missing_detail_stat")]
    [InlineData("missing_overview_tarot_count")]
    [InlineData("unplayed_overview_slot")]
    [InlineData("second_season")]
    public async Task IndependentProgressCannotHideAnIncompleteOrContradictorySeason(string defect)
    {
        var root = TheaterDetailFixture.IndependentProgressWindow();
        var periods = root["data"]!["data"]!;
        var entry = periods[0]!;
        var summary = entry["stat"]!;
        var performance = entry["detail"]!;
        var detail = performance["detail_stat"]!;
        var rounds = performance["rounds_data"]!.AsArray();
        switch (defect)
        {
            case "missing_act": rounds.RemoveAt(9); break;
            case "missing_tarot": rounds.RemoveAt(8); break;
            case "missing_team": rounds[0]!["avatars"] = new JsonArray(); break;
            case "wrong_performance_flag": detail["get_medal_round_list"]![10] = 0; break;
            case "unplayed_performance_slot": detail["get_medal_round_list"]![9] = 1; break;
            case "wrong_overview_total": summary["medal_num"] = 10; break;
            case "invalid_overview_flag": summary["get_medal_round_list"]![9] = 2; break;
            case "missing_detail_boundary": detail.AsObject().Remove("max_round_id"); break;
            case "missing_detail_tarot_count": detail.AsObject().Remove("tarot_finished_cnt"); break;
            case "missing_detail_stat": performance.AsObject().Remove("detail_stat"); break;
            case "missing_overview_tarot_count": summary.AsObject().Remove("tarot_finished_cnt"); break;
            case "unplayed_overview_slot": summary["tarot_finished_cnt"] = 1; break;
            case "second_season": periods[1]!["detail"]!["rounds_data"] = new JsonArray(); break;
        }
        var result = await Read(root.ToJsonString());
        Assert.True(result.Status is SpiralAbyssCollectionStatus.InvalidResponse or SpiralAbyssCollectionStatus.IncompleteSeason);
        Assert.Null(result.Snapshot);
        Assert.Empty(result.AdditionalSnapshots);
    }
}
