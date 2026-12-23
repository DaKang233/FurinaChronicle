// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Presentation.History;

namespace FurinaChronicle.Tests.Presentation.History;

public sealed class HistoryObservationViewTests
{
    private static readonly Guid AccountId =
        Guid.Parse("11111111-1111-4111-8111-111111111111");

    private static readonly DateTimeOffset Time =
        new(2026, 10, 1, 12, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public async Task CharacterObservation_KeepsTimeAndMissingFieldsExplicit()
    {
        var observation = new ItemStateObservation(
            new ItemObservationId(Guid.NewGuid()),
            AccountId,
            InventoryItemKind.Character,
            DataCompleteness.Partial,
            [
                new InventoryStateEntry(
                    InventoryItemKind.Character,
                    "10000002",
                    null,
                    null,
                    level: null,
                    progression: null,
                    InventoryFieldCoverage.None,
                    DataCompleteness.Unknown),
            ],
            new RecordProvenance(
                DataOrigin.UserEntered,
                new RecordTimestamps(ObservedAt: Time)));

        CharacterWeaponObservationView view =
            await HistoryObservationViewBuilder.CharacterWeaponAsync(
                observation,
                NullDomainMetadataService.Instance,
                "UID 800000001");

        Assert.Contains("Character", view.Title);
        Assert.Contains("Observed", view.ObservedText);
        Assert.Contains("not applicable", view.OccurredText);
        Assert.Contains("Partial", view.CompletenessText);
        Assert.Contains("Manual entry", view.SourceText);
        Assert.Contains("without levels", view.MissingFieldsNote);
        Assert.Contains("10000002", view.Detail);
        Assert.Equal("Character", view.KindLabel);
        Assert.Contains("UID 800000001", view.DetailText);
    }

    [Fact]
    public async Task AbyssObservation_UsesLastChamberOccurrenceAndStarCount()
    {
        ChallengeObservation observation = Abyss(
            "12",
            Time,
            stars3: (3, 3, 3));

        ChallengeObservationView view =
            await HistoryObservationViewBuilder.ChallengeAsync(
                observation,
                NullDomainMetadataService.Instance,
                "UID 800000001");

        Assert.StartsWith("Occurred", view.OccurredText, StringComparison.Ordinal);
        Assert.Equal(view.OccurredText, view.ListTimeText);
        Assert.Equal("Stars: 9", view.StarsText);
        Assert.Equal("Difficulty unknown", view.DifficultyText);
        Assert.Equal("Medals unknown", view.MedalText);
        Assert.Equal("Clear time not applicable", view.SecondsText);
        Assert.Contains("Floor 12", view.Detail);
        Assert.Contains("Spiral Abyss", view.Title);
    }

    [Fact]
    public async Task AbyssShowsOfficialCountersAndAllSixRankings()
    {
        var statistics = new SpiralAbyssStatistics(17, 12, "12-3", 34,
                    [new SpiralAbyssRankEntry("10000089", 12, null, 5)],
                    [new SpiralAbyssRankEntry("10000089", 27, null, 5)],
                    [new SpiralAbyssRankEntry("10000089", 3_000_000_000, null, 5)],
                    [new SpiralAbyssRankEntry("10000089", 999, null, 5)],
                    [new SpiralAbyssRankEntry("10000089", 24, null, 5)],
                    [new SpiralAbyssRankEntry("10000089", 8, null, 5)]);
        var observation = new ChallengeObservation(
            ChallengeObservationId.New(), AccountId, ChallengeMode.SpiralAbyss,
            "124", null, null, DataCompleteness.Partial, [], RecordProvenance.Unknown,
            spiralAbyssStatistics: statistics);
        var view = await HistoryObservationViewBuilder.ChallengeAsync(
            observation, NullDomainMetadataService.Instance, "合成账号");
        Assert.Contains("34 stars", view.Title);
        Assert.Equal("Stars: 34", view.StarsText);
        Assert.Equal(7, view.DetailSections.Count);
        Assert.Contains("Battles: 17", view.DetailSections[0].Lines);
        Assert.Contains("Victories: 12", view.DetailSections[0].Lines);
        Assert.Contains("Deepest chamber: 12-3", view.DetailSections[0].Lines);
        Assert.Equal(new[] { "Appearances", "Defeats", "Strongest single strike", "Damage taken", "Elemental Skills used", "Elemental Bursts used" },
            view.DetailSections.Skip(1).Select(section => section.Title));
        var damage = Assert.Single(view.DetailSections, section => section.Title == "Strongest single strike");
        Assert.Equal("10000089 · 3000000000", damage.Battles[0].Groups[0].Portraits[0].Label);
        Assert.Contains("unknown", view.OccurredText);
    }

    [Fact]
    public async Task TheaterObservation_ShowsStageLineupBuffsAndEnemies()
    {
        ChallengeObservation observation = new(
            ChallengeObservationId.New(),
            AccountId,
            ChallengeMode.ImaginariumTheater,
            "31",
            null,
            null,
            DataCompleteness.Partial,
            [],
            new RecordProvenance(
                DataOrigin.OfficialApi,
                new RecordTimestamps(ObservedAt: Time)),
            [
                new ChallengeStageResult(
                    "第一幕",
                    score: 1,
                    OccurrenceTime.At(Time, TimePrecision.Second),
                    participants:
                    [
                        new ChallengeParticipant("10000002", null,
                            "https://act-webstatic.mihoyo.com/portrait.png", 90, 5),
                    ],
                    buffs: ["攻击提升"],
                    enemies:
                    [
                        new ChallengeEnemy(null, 95, "https://example.invalid/probe.png"),
                    ]),
            ],
            difficulty: 4,
            medalCount: 9);

        ChallengeObservationView view =
            await HistoryObservationViewBuilder.ChallengeAsync(
                observation,
                NullDomainMetadataService.Instance,
                "UID 800000001");

        Assert.StartsWith("Occurred", view.OccurredText, StringComparison.Ordinal);
        Assert.Equal(view.OccurredText, view.ListTimeText);
        Assert.Equal("Difficulty: Visionary Mode", view.DifficultyText);
        Assert.Equal("Medals: 9", view.MedalText);
        Assert.Contains("10000002", view.Detail);
        Assert.Contains("攻击提升", view.Detail);
        Assert.Contains("Unknown", view.Detail);
        var section = Assert.Single(view.DetailSections);
        Assert.Contains("攻击提升", section.Lines);
        var battle = Assert.Single(section.Battles);
        var character = Assert.Single(battle.Groups[0].Portraits);
        Assert.Equal("10000002(Lv.90)", character.Label);
        Assert.Equal("act-webstatic.mihoyo.com", character.Icon?.Host);
        var enemy = Assert.Single(battle.Groups[1].Portraits);
        Assert.Equal("Unknown enemy(Lv.95)", enemy.Label);
        Assert.Null(enemy.Icon);
    }

    [Fact]
    public async Task StygianObservation_HasNoOccurrenceAndReportsBestSeconds()
    {
        ChallengeObservation observation = new(
            ChallengeObservationId.New(),
            AccountId,
            ChallengeMode.StygianOnslaught,
            "5269013",
            null,
            null,
            DataCompleteness.Partial,
            [],
            new RecordProvenance(
                DataOrigin.OfficialApi,
                new RecordTimestamps(ObservedAt: Time, FetchedAt: Time)),
            [
                new ChallengeStageResult(
                    "怪物A",
                    score: 60,
                    OccurrenceTime.Unknown),
            ],
            difficulty: 6,
            medalCount: null);

        ChallengeObservationView view =
            await HistoryObservationViewBuilder.ChallengeAsync(
                observation,
                NullDomainMetadataService.Instance,
                "UID 800000001");

        Assert.Contains("In-game event time unknown. Sorted by observation or collection time.", view.OccurredText);
        Assert.Contains("Fastest local stage: 60 s", view.SecondsText);
        Assert.Contains("Observed", view.ObservedText);
        Assert.Contains("Stygian Onslaught", view.Title);
        Assert.Equal("Difficulty: 6", view.DifficultyText);
        Assert.Equal("Medals unknown", view.MedalText);
    }

    private static ChallengeObservation Abyss(
        string seasonId,
        DateTimeOffset completedAt,
        (int Chamber, int Stars, int StarsB) stars3) => new(
        ChallengeObservationId.New(),
        AccountId,
        ChallengeMode.SpiralAbyss,
        seasonId,
        null,
        null,
        DataCompleteness.Partial,
        [
            new SpiralAbyssFloorResult(
                12,
                DataCompleteness.Partial,
                [
                    new SpiralAbyssChamberResult(
                        1,
                        stars3.Stars,
                        OccurrenceTime.At(completedAt, TimePrecision.Second)),
                    new SpiralAbyssChamberResult(
                        2,
                        stars3.StarsB,
                        OccurrenceTime.At(
                            completedAt.AddMinutes(1),
                            TimePrecision.Second)),
                    new SpiralAbyssChamberResult(
                        3,
                        stars3.Chamber,
                        OccurrenceTime.At(
                            completedAt.AddMinutes(2),
                            TimePrecision.Second)),
                ]),
        ],
        new RecordProvenance(
            DataOrigin.OfficialApi,
            new RecordTimestamps(ObservedAt: completedAt.AddMinutes(5))));
}
