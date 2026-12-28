// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Presentation.Chronicle;
using FurinaChronicle.Services.Chronicle;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Presentation;

public sealed class ChronicleCardTests
{
    private const string Portrait = "https://act-webstatic.mihoyo.com/side.png";
    private const string Medal = "UI_LeyLineChallenge_Medal_4";

    [Fact]
    public void ChallengeRankingsLocalizeStoredNamesWithoutReplacingOfficialIcons()
    {
        var summary = Summary(ChallengeMode.SpiralAbyss) with
        {
            Abyss = new(6, null, "12-3", 36, revealRank: [new("10000089", 6, Portrait, 5)]),
            AvatarNames = new Dictionary<string, string> { ["10000089"] = "芙宁娜" }
        };
        var entry = ChronicleTestEntries.Create(ChronicleKeyCatalog.ChallengeObservationTitle,
            ChronicleEntryKind.ChallengeObservation, ChronicleDomain.Challenge) with { Challenge = summary };
        var context = new ChronicleDisplayContext
        {
            ItemLocalizations = new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["10000089"] = new Dictionary<string, string> { ["chs"] = "芙宁娜", ["en"] = "Furina" }
            }
        };
        var row = Assert.Single(ChronicleEntryDisplay.FromEntry(entry, context).Card.Appearances);
        Assert.Equal("Furina", row.Portrait!.Label);
        Assert.Equal(Portrait, row.Portrait.Icon!.AbsoluteUri);
        Assert.Equal("芙宁娜", Assert.Single(ChronicleEntryDisplay.FromEntry(entry).Card.Appearances).Portrait!.Label);
    }

    [Fact]
    public void AbyssShowsOnlyRecordedCountersAndKeepsSourcePortraitsAndLongValues()
    {
        SpiralAbyssRankEntry avatar = new("10000089", 6, Portrait, 5);
        var stats = new SpiralAbyssStatistics(6, null, "12-3", 36, revealRank: [avatar],
            defeatRank: [avatar], takeDamageRank: [avatar], normalSkillRank: [avatar],
            damageRank: [new("10000089", 3000000000, Portrait, 5)], energySkillRank: [avatar]);
        var display = Display(Summary(ChallengeMode.SpiralAbyss) with { Abyss = stats });
        Assert.Equal("Spiral Abyss · Reached 12-3", display.Title);
        Assert.Equal("Season dates: 2026.01.01 – 2026.02.01", display.Card.Subtitle);
        Assert.Equal("36", Assert.Single(display.Card.Metrics, row => row.IsStar).Value);
        Assert.False(Assert.Single(display.Card.Appearances).Portrait!.IsSidePortrait);
        Assert.Equal(["Most defeats", "Most damage taken", "Elemental Skills used", "Strongest single strike", "Elemental Bursts used"],
            display.Card.Rankings.Select(row => row.Label));
        Assert.Equal("3000000000", display.Card.Rankings[3].Value);
        Assert.Contains(display.Time.PrimaryText, display.DetailsText);
        Assert.Contains("Strongest single strike  Character 10000089  3000000000", ChronicleMarkdownReport.Write([display]));
        Assert.All(display.Card.Rankings, row =>
        {
            Assert.True(row.Portrait!.IsSidePortrait);
            Assert.Equal(Portrait, row.Portrait.Icon!.AbsoluteUri);
        });
    }

    [Fact]
    public void TheaterUsesHeraldryForIconAndDoesNotInventMissingCounters()
    {
        var summary = Summary(ChallengeMode.ImaginariumTheater) with
        {
            Difficulty = 5, MedalCount = 10,
            Theater = new(maxRoundId: 10, tarotFinishedCount: 2, heraldry: 4, coinCount: 1380),
        };
        var display = Display(summary);
        Assert.Equal("Imaginarium Theater · Act 10 · 2 Arcana cards", display.Title);
        Assert.Equal(4, display.Card.Difficulty);
        Assert.Equal(["Lunar Mode", "10", "1380"], display.Card.Metrics.Select(row => row.Value));
    }

    [Fact]
    public void TheaterOverviewNeverFillsMissingValuesFromAnotherPerformance()
    {
        var summary = Summary(ChallengeMode.ImaginariumTheater) with
        {
            Difficulty = 5, MedalCount = 9,
            Theater = new(maxRoundId: 10, tarotFinishedCount: 2, heraldry: 5,
                detailCounters: new(10, 1200, 4, 1), detailProgress: new(5, 9, 1, 4, null)),
        };
        var display = Display(summary);
        Assert.Equal("Imaginarium Theater · Act 10 · 2 Arcana cards", display.Title);
        Assert.Equal(5, display.Card.Difficulty);
        Assert.Equal(["Lunar Mode", "9"], display.Card.Metrics.Select(row => row.Value));
    }

    [Fact]
    public void StygianKeepsBothModesAndUsesExplicitMedalInsteadOfInferringItFromDifficulty()
    {
        var avatar = new ChallengeParticipant("10000089", "芙宁娜", Portrait, 90, 5);
        var summary = Summary(ChallengeMode.StygianOnslaught) with
        {
            SinglePlayer = new(true, 6, 180, Medal),
            Multiplayer = new(true, 4, 225, "https://example.com/untrusted.png"),
            Stages = [
                new("单人敌人", 95, false, [new(avatar, 228085, 1), new(avatar, 3138304, 2)]),
                new("联机敌人", 85, true, []),
            ],
        };
        var display = Display(summary);
        Assert.Equal("Stygian Onslaught · Solo · Dire · 180s", display.Title);
        Assert.Equal("Menacing · 225s", Assert.Single(display.Card.Metrics).Value);
        Assert.Equal(Medal, display.Card.Artwork!.ResourceKey);
        Assert.Equal(["Strongest single strike", "Highest total damage"], display.Card.Groups[0].Rows.Select(row => row.Label));
        Assert.StartsWith("Co-op", display.Card.Groups[1].Title);
        var multi = Display(summary with { SinglePlayer = new(false), Stages = [summary.Stages[1]] });
        Assert.Equal("Stygian Onslaught · Co-op · Menacing · 225s", multi.Title);
        Assert.Null(multi.Card.Artwork);
    }

    [Theory]
    [InlineData(ChallengeMode.SpiralAbyss)]
    [InlineData(ChallengeMode.ImaginariumTheater)]
    [InlineData(ChallengeMode.StygianOnslaught)]
    public void OnlyOneRecapPerSeasonAndModeRegardlessOfInputOrder(ChallengeMode mode)
    {
        Guid accountId = ChronicleTestEntries.AccountId;
        var earlier = Observation(1);
        var latest = Observation(2);
        foreach (ChallengeObservation[] order in new[] { new[] { earlier, latest }, [latest, earlier] })
        {
            var entries = new ChallengeChronicleContributor().Project(accountId, order);
            var main = Assert.Single(entries, item => item.Timelines.HasFlag(ChronicleTimeline.Main));
            Assert.Equal(latest.ObservationId.ToString(), main.SourceEntityId);
            Assert.Equal(ChronicleEntryKind.ChallengeObservation, main.Kind);
            Assert.Equal(2, entries.Count);
            Assert.Null(main.Time.Occurred);
        }

        ChallengeObservation Observation(int minute) => CompleteChallengeFixture.Observation(
            mode, accountId, "1", new RecordProvenance(DataOrigin.OfficialApi,
                new RecordTimestamps(ObservedAt: ChronicleTestEntries.SampleTime.AddMinutes(minute))));
    }

    private static ChronicleChallengeSummary Summary(ChallengeMode mode) =>
        new(mode, ChronicleTestEntries.SampleTime, ChronicleTestEntries.SampleTime.AddMonths(1),
            null, null, null, null, null, null, []);

    private static ChronicleEntryDisplay Display(ChronicleChallengeSummary summary) =>
        ChronicleEntryDisplay.FromEntry(ChronicleTestEntries.Create(
            ChronicleKeyCatalog.ChallengeObservationTitle,
            ChronicleEntryKind.ChallengeObservation, ChronicleDomain.Challenge) with { Challenge = summary });
}
