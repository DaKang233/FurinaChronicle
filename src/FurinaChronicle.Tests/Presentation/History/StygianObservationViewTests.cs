// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Metadata;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Presentation.History;

public sealed class StygianObservationViewTests
{
    [Fact]
    public async Task ShowsSeparateOfficialTotalsConstellationsEnemyMechanicsAndPerformanceTypes()
    {
        var snapshot = (await StygianDetailFixture.ReadAsync()).Snapshot!;
        var observation = StygianDetailFixture.Observation(Guid.NewGuid(), snapshot);
        var view = await HistoryObservationViewBuilder.ChallengeAsync(observation, new Metadata(), "合成账号");
        Assert.Contains("Solo total time: 180 sec", view.SecondsText);
        Assert.Contains("Co-op total time: 240 sec", view.SecondsText);
        Assert.Contains("Dire (6)", view.DifficultyText);
        Assert.Contains("Fearless (5)", view.DifficultyText);
        var summaries = view.DetailSections.Where(section => section.Kind == ChallengeSectionKind.StygianSummary).ToArray();
        Assert.Equal(2, summaries.Length);
        Assert.All(summaries, section =>
        {
            Assert.Equal("Challenge difficulty", section.Metrics[0].Name);
            Assert.Equal("挑战难度", AppLanguage.Text(section.Metrics[0].Name, CultureInfo.GetCultureInfo("zh-Hans")));
        });
        Assert.Contains("unknown", view.OccurredText);
        var single = Assert.Single(view.DetailSections, section => section.Title == "Solo · 合成关卡");
        var multiplayer = Assert.Single(view.DetailSections, section => section.Title == "Co-op · 合成关卡");
        Assert.Equal(StygianRunKind.Solo, single.StygianRun);
        Assert.Equal(StygianRunKind.CoOp, multiplayer.StygianRun);
        Assert.Equal(2, single.Metrics.Count);
        Assert.All(single.Metrics, metric => Assert.False(metric.Portrait!.UseRarityBackground));
        Assert.All(single.Battles.SelectMany(battle => battle.Groups).Where(group => group.Title == "Team").SelectMany(group => group.Portraits), portrait => Assert.True(portrait.UseRarityBackground));
        Assert.Contains(single.Lines, line => line == "Enemy description: 合成敌人说明\n合成机制第二行");
        Assert.Contains("Enemy tag: 合成元素抗性", single.Lines);
        Assert.Contains("Enemy tag: 合成多人标签", multiplayer.Lines);
        var portraits = single.Battles.SelectMany(battle => battle.Groups).SelectMany(group => group.Portraits).ToArray();
        Assert.Contains(portraits, portrait => portrait.Label.Contains("C6", StringComparison.Ordinal));
        Assert.Contains(portraits, portrait => portrait.Label.Contains("C0", StringComparison.Ordinal));
        Assert.Contains(portraits, portrait => portrait.Label.Contains("Strongest single strike: 3000000000", StringComparison.Ordinal));
        Assert.Contains(portraits, portrait => portrait.Label.Contains("Highest total damage: 6000000000", StringComparison.Ordinal));
        var blings = Assert.Single(view.DetailSections, section => section.Title == "Radiant characters");
        Assert.Contains(blings.Battles[0].Groups[0].Portraits, portrait => portrait.Label.Contains("Ranking unknown", StringComparison.Ordinal));
        Assert.DoesNotContain("DPS", view.Detail);
        Assert.All(portraits.Where(portrait => portrait.IsCharacter), portrait => Assert.Equal(5, portrait.Rarity));
        Assert.Contains(portraits, portrait => !portrait.IsCharacter && portrait.Rarity is null);
    }

    [Fact]
    public async Task EnemyDescriptionsAndTagsUseReadableProjectionWithoutRewritingSavedContent()
    {
        string response = StygianDetailFixture.Response
            .Replace("合成元素抗性", "<b>抗性</b> &amp; 元素<br/>下一行")
            .Replace("合成敌人说明", "<size=20>敌人说明</size> &amp; 机制");
        var snapshot = (await StygianDetailFixture.ReadAsync(response)).Snapshot!;
        var observation = StygianDetailFixture.Observation(Guid.NewGuid(), snapshot);
        string before = JsonSerializer.Serialize(observation);
        var view = await HistoryObservationViewBuilder.ChallengeAsync(observation, new Metadata(), "合成");
        var single = Assert.Single(view.DetailSections, section => section.Title == "Solo · 合成关卡");
        Assert.Contains("Enemy description: 敌人说明 & 机制\n合成机制第二行", single.Lines);
        Assert.Contains("Enemy tag: 抗性 & 元素\n下一行", single.Lines);
        Assert.Contains(single.RichLines, line => line.Contains("<size=20>"));
        Assert.Equal(before, JsonSerializer.Serialize(observation));
        Assert.Contains("<size=20>", observation.Stages[0].StygianDetails!.MonsterDescriptions[0]);
        Assert.Contains("unknown", view.OccurredText);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("https://act-webstatic.mihoyo.com/single-difficulty.png", true)]
    [InlineData("https://untrusted.invalid/difficulty.png", false)]
    [InlineData("https://act-webstatic.mihoyo.com/difficulty.png?credential=fixture", false)]
    public async Task DifficultyArtworkUsesOnlyEachRunStoredTrustedSource(string? singleIcon, bool visible)
    {
        const string multiplayerIcon = "https://act-webstatic.mihoyo.com/multiplayer-difficulty.png";
        var statistics = new StygianStatistics(new(true, 6, 180, singleIcon), new(true, 5, 240, multiplayerIcon));
        var observation = new ChallengeObservation(ChallengeObservationId.New(), Guid.NewGuid(),
            ChallengeMode.StygianOnslaught, "900010", null, null,
            DataCompleteness.Partial, [],
            RecordProvenance.Unknown, difficulty: 6, stygianStatistics: statistics);
        var view = await HistoryObservationViewBuilder.ChallengeAsync(observation, new Metadata(), "合成账号");
        var single = Assert.Single(view.DetailSections, section => section.Title == "Solo challenge");
        var multiplayer = Assert.Single(view.DetailSections, section => section.Title == "Co-op challenge");
        Assert.Equal(visible, single.HasHeaderArtwork);
        if (visible)
        {
            Assert.Equal(singleIcon, single.HeaderArtwork!.Icon!.AbsoluteUri);
            Assert.Equal("Solo challenge · Dire (6)", single.HeaderArtwork.Label);
        }
        Assert.Equal(multiplayerIcon, multiplayer.HeaderArtwork!.Icon!.AbsoluteUri);
        Assert.Equal("Co-op challenge · Fearless (5)", multiplayer.HeaderArtwork.Label);
        Assert.Contains("Total time: 180 sec", single.Lines);
        Assert.Contains("Total time: 240 sec", multiplayer.Lines);
        Assert.Equal(singleIcon, statistics.SinglePlayer!.IconUrl);
        Assert.Contains("unknown", view.OccurredText);
    }

    [Fact]
    public async Task NoDataAndMissingIconsDoNotInventDifficultyArtwork()
    {
        var observation = new ChallengeObservation(ChallengeObservationId.New(), Guid.NewGuid(),
            ChallengeMode.StygianOnslaught, "900010", null, null,
            DataCompleteness.Partial, [],
            RecordProvenance.Unknown,
            stygianStatistics: new StygianStatistics(new(false), new(true, 5, 240)));
        var view = await HistoryObservationViewBuilder.ChallengeAsync(observation, new Metadata(), "合成账号");
        Assert.All(view.DetailSections, section => Assert.False(section.HasHeaderArtwork));
        Assert.Contains("No official records yet.", view.DetailSections[0].Lines);
    }

    [Theory]
    [InlineData("UI_LeyLineChallenge_Medal_0", "UI_LeyLineChallenge_Medal_0")]
    [InlineData("UI_LeyLineChallenge_Medal_1", "UI_LeyLineChallenge_Medal_1")]
    [InlineData("UI_LeyLineChallenge_Medal_2", "UI_LeyLineChallenge_Medal_2")]
    [InlineData("UI_LeyLineChallenge_Medal_3", "UI_LeyLineChallenge_Medal_3")]
    [InlineData("UI_LeyLineChallenge_Medal_4", "UI_LeyLineChallenge_Medal_4")]
    [InlineData("UI_LeyLineChallenge_Medal_5", "UI_LeyLineChallenge_Medal_5")]
    [InlineData("UI_LeyLineChallenge_Medal_6", "UI_LeyLineChallenge_Medal_6")]
    [InlineData("UI_LeyLineChallenge_Medal_7", "UI_LeyLineChallenge_Medal_7")]
    [InlineData("UI_LeyLineChallenge_Medal_4, UI_LeyLineChallenge_Medal_5", "UI_LeyLineChallenge_Medal_5")]
    public void ExactKnownSourceNamesResolveToBundledAssets(string source, string expected)
    {
        var picture = StygianDifficultyArtwork.FromSource(source, "源提供的难度");
        Assert.NotNull(picture);
        Assert.Equal(expected, picture.ResourceKey);
        Assert.Null(picture.Icon);
        Assert.False(picture.IsCharacter);
    }

    [Theory]
    [InlineData("")]
    [InlineData("UI_LeyLineChallenge_Medal_8")]
    [InlineData("UI_LeyLineChallenge_Medal_00")]
    [InlineData("../UI_LeyLineChallenge_Medal_4")]
    [InlineData("UI_LeyLineChallenge_Medal_4.png")]
    [InlineData("unknown")]
    [InlineData("file:///UI_LeyLineChallenge_Medal_4")]
    public void UnknownResourceNamesDoNotBecomeLocalFilePaths(string source) =>
        Assert.Null(StygianDifficultyArtwork.FromSource(source, "未知"));

    [Fact]
    public async Task ResourceNameIsNotReplacedByTheNumericDifficultyAndSingleAndMultiplayerStaySeparate()
    {
        var observation = new ChallengeObservation(ChallengeObservationId.New(), Guid.NewGuid(),
            ChallengeMode.StygianOnslaught, "900010", null, null, DataCompleteness.Partial, [], RecordProvenance.Unknown,
            difficulty: 6, stygianStatistics: new StygianStatistics(
                new(true, 6, 180, "UI_LeyLineChallenge_Medal_4"),
                new(true, 5, 240, "UI_LeyLineChallenge_Medal_3,UI_LeyLineChallenge_Medal_5")));
        var view = await HistoryObservationViewBuilder.ChallengeAsync(observation, new Metadata(), "合成账号");
        Assert.Equal("UI_LeyLineChallenge_Medal_4",
            Assert.Single(view.DetailSections, section => section.Title == "Solo challenge").HeaderArtwork!.ResourceKey);
        Assert.Equal("UI_LeyLineChallenge_Medal_5",
            Assert.Single(view.DetailSections, section => section.Title == "Co-op challenge").HeaderArtwork!.ResourceKey);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnknownOccurrenceListShowsTheAvailableObservedOrFetchedTimeWithItsActualBasis(bool observed)
    {
        var stamp = new DateTimeOffset(2026, 11, 19, 12, 34, 56, TimeSpan.FromHours(8));
        var observation = new ChallengeObservation(ChallengeObservationId.New(), Guid.NewGuid(),
            ChallengeMode.StygianOnslaught, "900010", null, null, DataCompleteness.Partial, [],
            new RecordProvenance(DataOrigin.OfficialApi,
                new RecordTimestamps(ObservedAt: observed ? stamp : null, FetchedAt: stamp)));
        var view = await HistoryObservationViewBuilder.ChallengeAsync(observation, new Metadata(), "合成账号");
        Assert.StartsWith(observed ? "Observed" : "Collected", view.ListTimeText, StringComparison.Ordinal);
        Assert.Contains(stamp.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), view.ListTimeText);
        Assert.Contains("Event time unknown", view.ListTimeText);
        Assert.DoesNotContain("Occurred", view.ListTimeText);
        Assert.Contains("unknown", view.OccurredText);
        Assert.Empty(observation.Stages);
        Assert.Equal(stamp, observation.Provenance.Timestamps.FetchedAt);
    }

    [Fact]
    public async Task MechanismsRenderEveryNonemptyParagraphAndTagWithoutFlatteningOrChangingSource()
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(StygianDetailFixture.Response)!;
        string[] descriptions = ["<color=#FFD780FF>第一阶段</color>", "", "  ",
            "{LINK#N211101}<b>电涌</b>{/LINK}\\n第二行", "<u>后续机制</u>", "<u>后续机制</u>"];
        root["data"]!["data"]![0]!["single"]!["challenge"]![0]!["monster"]!["desc"] =
            new System.Text.Json.Nodes.JsonArray(descriptions.Select(text => (System.Text.Json.Nodes.JsonNode?)System.Text.Json.Nodes.JsonValue.Create(text)).ToArray());
        var snapshot = (await StygianDetailFixture.ReadAsync(root.ToJsonString())).Snapshot!;
        var observation = StygianDetailFixture.Observation(Guid.NewGuid(), snapshot);
        string before = JsonSerializer.Serialize(observation);
        var view = await HistoryObservationViewBuilder.ChallengeAsync(observation, new Metadata(), "合成");
        var single = Assert.Single(view.DetailSections, section => section.Title == "Solo · 合成关卡");
        var text = Assert.IsType<StygianStageText>(single.StygianText);
        Assert.Equal(descriptions.Where(value => !string.IsNullOrWhiteSpace(value)), text.Descriptions);
        Assert.Equal(new[] { "合成元素抗性", "合成机制标签" }, text.Tags);
        Assert.Equal(new[] { "75 sec" }, text.Summary);
        Assert.Contains(HoYoRichText.Parse(text.Descriptions[1]), run => run.Underline && run.Bold && run.GameTermId == "N211101" && run.Text == "电涌");
        Assert.Contains(HoYoRichText.Parse(text.Descriptions[0]), run => run.Color == "#FFD780FF");
        Assert.Equal(before, JsonSerializer.Serialize(observation));
        var multiplayer = Assert.Single(view.DetailSections, section => section.Title == "Co-op · 合成关卡");
        Assert.Equal(new[] { "合成多人机制" }, multiplayer.StygianText!.Descriptions);
    }

    [Fact]
    public async Task OlderObservationDoesNotBorrowMechanismsFromAnotherSnapshot()
    {
        var snapshot = (await StygianDetailFixture.ReadAsync()).Snapshot!;
        var stage = snapshot.Stages[0];
        var old = snapshot with { Stages = [new ChallengeStageResult(stage.StageId, stage.Score, stage.CompletedAt, stage.Participants, stage.Buffs, stage.Enemies)] };
        var view = await HistoryObservationViewBuilder.ChallengeAsync(StygianDetailFixture.Observation(Guid.NewGuid(), old), new Metadata(), "合成");
        var section = Assert.Single(view.DetailSections, value => value.Kind == ChallengeSectionKind.StygianStage && value.StygianRun == StygianRunKind.Solo);
        Assert.Empty(section.StygianText!.Descriptions);
        Assert.Empty(section.StygianText.Tags);
    }

    private sealed class Metadata : IDomainMetadataService
    {
        public ValueTask<DomainItemMetadata?> ResolveItemAsync(InventoryItemKind kind, string typeId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<DomainItemMetadata?>(new(kind, typeId, "合成指标角色", 5, null, "fixture"));
        public ValueTask<ChallengeScheduleMetadata?> ResolveScheduleAsync(ChallengeMode mode, string seasonId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ChallengeScheduleMetadata?>(null);
    }
}
