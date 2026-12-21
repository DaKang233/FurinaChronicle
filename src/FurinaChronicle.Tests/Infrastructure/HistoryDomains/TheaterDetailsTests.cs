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

public sealed class TheaterDetailsTests
{
    [Fact]
    public async Task ReadsSourceCountersBackupOriginsAndExactRoundTimeWithoutTruncatingValues()
    {
        var snapshot = (await Read(TheaterDetailFixture.Response)).Snapshot!;
        Assert.Equal(11, snapshot.Stages.Count);
        Assert.Equal(ChallengeParticipantOrigin.Support, snapshot.Stages[0].Participants[0].Origin);
        Assert.Equal(TimePrecision.Second, snapshot.Stages[0].CompletedAt.Precision);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1794100010), snapshot.Stages[0].CompletedAt.Start);
        Assert.True(snapshot.Stages[3].TheaterRound!.IsTarot);
        Assert.Equal(1, snapshot.Stages[3].TheaterRound!.TarotSerialNumber);
        var stats = Assert.IsType<TheaterStatistics>(snapshot.TheaterStatistics);
        Assert.Equal(10, stats.MaxRoundId);
        Assert.Equal(1250, stats.CoinCount);
        Assert.Equal(2, stats.AvatarBonusCount);
        Assert.Equal(3, stats.RentCount);
        Assert.Equal(90761, stats.TotalUseTime);
        Assert.Equal(new[] { 1, 2, 10 }, stats.MedalRounds);
        Assert.Equal(new[] { ChallengeParticipantOrigin.Owned, ChallengeParticipantOrigin.Trial, ChallengeParticipantOrigin.Support },
            stats.BackupAvatars.Select(avatar => avatar.Origin!.Value));
        Assert.Equal("3000000000", stats.MaxDamage!.Value);
        Assert.Equal("0", stats.MaxTakeDamage!.Value);
        Assert.Equal("1250", stats.TotalCoinsConsumed);
        Assert.Equal("27", Assert.Single(stats.ShortestAvatars).Value);
    }

    [Theory]
    [InlineData("\"avatar_type\":3", "\"avatar_type\":99")]
    [InlineData("\"coin_num\":1250", "\"coin_num\":-1")]
    [InlineData("\"tarot_serial_no\":1", "\"tarot_serial_no\":-1")]
    [InlineData("\"backup_avatars\":[", "\"backup_avatars\":[null,")]
    [InlineData("\"value\":3000000000", "\"value\":[]")]
    [InlineData("\"avatar_id\":0,\"value\":\"1250\"", "\"avatar_id\":17,\"value\":\"1250\"")]
    [InlineData("\"avatar_id\":0,\"value\":\"1250\"", "\"avatar_id\":0,\"rarity\":5,\"value\":\"1250\"")]
    [InlineData("\"max_damage_avatar\":{\"avatar_id\":10000089", "\"max_damage_avatar\":{\"avatar_id\":0")]
    public async Task RejectsInvalidExtendedFieldsBeforeWriting(string before, string after)
    {
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse,
            (await Read(TheaterDetailFixture.Response.Replace(before, after, StringComparison.Ordinal))).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task NonTarotMinusOneSerialIsNotApplicableAndDoesNotDiscardTheObservation(bool? isTarot)
    {
        string ordinary = isTarot is null ? "\"tarot_serial_no\":-1" : "\"is_tarot\":false,\"tarot_serial_no\":-1";
        string response = TheaterDetailFixture.Response.Replace("\"is_tarot\":false", ordinary, StringComparison.Ordinal);
        var result = await Read(response);
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        Assert.Equal(200, result.HttpStatus); Assert.Equal(0, result.ProviderCode);
        Assert.Equal(11, result.Snapshot!.Stages.Count);
        Assert.All(result.Snapshot.Stages.Where(stage => stage.TheaterRound?.IsTarot != true), stage => Assert.Null(stage.TheaterRound?.TarotSerialNumber));
        Assert.Equal(1, result.Snapshot.Stages.Single(stage => stage.TheaterRound?.IsTarot == true).TheaterRound!.TarotSerialNumber);
    }

    [Fact]
    public async Task RealNegativeOrdinalStillReportsInvalidResponseWithSafeResponseCodes()
    {
        var result = await Read(TheaterDetailFixture.Response.Replace("\"tarot_serial_no\":1", "\"tarot_serial_no\":-2", StringComparison.Ordinal));
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse, result.Status);
        Assert.Equal(200, result.HttpStatus); Assert.Equal(0, result.ProviderCode);
        Assert.Null(result.Snapshot);
    }

    [Fact]
    public async Task MissingValuesAndOriginRemainUnknownAndNumericRepresentationNormalizes()
    {
        string response = TheaterDetailFixture.Response
            .Replace("\"value\":3000000000", "\"value\":\"3000000000\"", StringComparison.Ordinal)
            .Replace("\"avatar_type\":3,", string.Empty, StringComparison.Ordinal)
            .Replace("\"coin_num\":1250,", string.Empty, StringComparison.Ordinal)
            .Replace("\"value\":\"\"", "\"value\":null", StringComparison.Ordinal);
        var snapshot = (await Read(response)).Snapshot!;
        Assert.Null(snapshot.Stages[0].Participants[0].Origin);
        Assert.Null(snapshot.TheaterStatistics!.CoinCount);
        Assert.Null(snapshot.TheaterStatistics.MaxTakeDamage!.Value);
        Assert.Equal("3000000000", snapshot.TheaterStatistics.MaxDamage!.Value);
    }

    [Fact]
    public async Task SharedRoundNumbersKeepOrdinaryAndDistinctTarotChallengesWithStableKeys()
    {
        var root = JsonNode.Parse(TheaterDetailFixture.Response)!;
        var rounds = root["data"]!["data"]![0]!["detail"]!["rounds_data"]!.AsArray();
        rounds[3]!["round_id"] = 10;
        var secondTarot = rounds[3]!.DeepClone();
        secondTarot["tarot_serial_no"] = 2;
        rounds.Insert(0, secondTarot);
        var stats = root["data"]!["data"]![0]!["stat"]!;
        stats["tarot_finished_cnt"] = 2;
        stats["get_medal_round_list"]!.AsArray().Insert(0, 0);
        var result = await Read(root.ToJsonString());
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        Assert.Equal(12, result.Snapshot!.Stages.Count);
        Assert.Contains(result.Snapshot.Stages, stage => stage.StageId == "10");
        Assert.Equal(new[] { "tarot:10:1", "tarot:10:2" }, result.Snapshot.Stages
            .Where(stage => stage.TheaterRound?.IsTarot == true).Select(stage => stage.StageId).Order(StringComparer.Ordinal));
        var tarot = result.Snapshot.Stages.Single(stage => stage.StageId == "tarot:10:1");
        Assert.True(tarot.TheaterRound!.IsTarot);
        Assert.Equal(1, tarot.TheaterRound.TarotSerialNumber);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1794100011), tarot.CompletedAt.Start);
        rounds.RemoveAt(1); // The shared Tarot number cannot substitute for an ordinary round.
        var withoutOrdinary = await Read(root.ToJsonString());
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, withoutOrdinary.Status);
        Assert.Null(withoutOrdinary.Snapshot);
    }

    [Fact]
    public async Task DetailCountersAreIndependentOfSummaryWhileProgressMustMatch()
    {
        var root = JsonNode.Parse(TheaterDetailFixture.Response)!;
        var entry = root["data"]!["data"]![0]!;
        var detailStat = entry["stat"]!.DeepClone();
        detailStat["medal_num"] = 0;
        detailStat["coin_num"] = 321;
        detailStat["avatar_bonus_num"] = 0;
        detailStat["rent_cnt"] = 1;
        entry["detail"]!["detail_stat"] = detailStat;
        var result = await Read(root.ToJsonString());
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        Assert.Equal(3, result.Snapshot!.MedalCount);
        Assert.Equal(1250, result.Snapshot.TheaterStatistics!.CoinCount);
        Assert.Equal(new TheaterDetailCounters(0, 321, 0, 1), result.Snapshot.TheaterStatistics.DetailCounters);
        detailStat["max_round_id"] = 9;
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse, (await Read(root.ToJsonString())).Status);
    }

    [Theory]
    [InlineData("has_detail_data")]
    [InlineData("detail")]
    [InlineData("stat")]
    [InlineData("avatars")]
    [InlineData("medal_num")]
    [InlineData("tarot_finished_cnt")]
    [InlineData("tarot")]
    [InlineData("ordinary")]
    public async Task MissingRequiredEvidenceCannotCreateATheaterObservation(string field)
    {
        var root = JsonNode.Parse(TheaterDetailFixture.Response)!;
        var entry = root["data"]!["data"]![0]!;
        var rounds = entry["detail"]!["rounds_data"]!.AsArray();
        switch (field)
        {
            case "avatars": rounds[0]!.AsObject().Remove(field); break;
            case "medal_num": entry["stat"]![field] = 2; break;
            case "tarot_finished_cnt": entry["stat"]!.AsObject().Remove(field); break;
            case "tarot": rounds.RemoveAt(3); break;
            case "ordinary": rounds.RemoveAt(1); break;
            default: entry.AsObject().Remove(field); break;
        }
        var result = await Read(root.ToJsonString());
        Assert.Equal(SpiralAbyssCollectionStatus.IncompleteSeason, result.Status);
        Assert.Null(result.Snapshot);
    }

    [Fact]
    public async Task OnePlayedActWithAnExplicitlyHiddenBattleReportIsACompletePerformance()
    {
        var root = JsonNode.Parse(CompleteChallengeFixture.TheaterResponse)!;
        root["data"]!["data"]![0]!["detail"]!["fight_statisic"] = new JsonObject { ["is_show_battle_stats"] = false };
        var result = await Read(root.ToJsonString());
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        var snapshot = result.Snapshot!;
        Assert.Single(snapshot.Stages);
        Assert.False(snapshot.TheaterStatistics!.ShowBattleStats);
        Assert.True(TheaterCoverage.IsComplete(snapshot.Stages, snapshot.TheaterStatistics,
            snapshot.Difficulty, snapshot.MedalCount));
    }

    [Fact]
    public async Task OfflineCoverageRequiresEveryOrdinaryAndTarotAct()
    {
        var snapshot = (await Read(TheaterDetailFixture.Response)).Snapshot!;
        bool Covers(IReadOnlyList<ChallengeStageResult> stages) => TheaterCoverage.IsComplete(
            stages, snapshot.TheaterStatistics, snapshot.Difficulty, snapshot.MedalCount);
        Assert.True(Covers(snapshot.Stages));
        Assert.False(Covers(snapshot.Stages.Where(s => s.StageId != "7").ToArray()));
        Assert.False(Covers(snapshot.Stages.Where(s => s.TheaterRound?.IsTarot != true).ToArray()));
        var ordinary = snapshot.Stages.Where(s => s.TheaterRound?.IsTarot != true).ToArray();
        Assert.False(TheaterCoverage.IsComplete(ordinary, new(maxRoundId: 10), snapshot.Difficulty, snapshot.MedalCount));
        Assert.True(TheaterCoverage.IsComplete(ordinary, new(maxRoundId: 10, tarotFinishedCount: 0),
            snapshot.Difficulty, snapshot.MedalCount));
    }

    [Fact]
    public async Task ExactDuplicateTarotKeyIsRejectedRatherThanDroppingAStage()
    {
        var root = JsonNode.Parse(TheaterDetailFixture.Response)!;
        var rounds = root["data"]!["data"]![0]!["detail"]!["rounds_data"]!.AsArray();
        rounds.Add(rounds[3]!.DeepClone());
        var result = await Read(root.ToJsonString());
        Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse, result.Status);
        Assert.Null(result.Snapshot);
        Assert.Equal(0, result.ProviderCode);
    }

    private static async Task<ChallengeModeSourceResult> Read(string json)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
        return await new MiYouSheRoleCombatResponseReader(TimeProvider.System).ReadAsync(response);
    }
}
