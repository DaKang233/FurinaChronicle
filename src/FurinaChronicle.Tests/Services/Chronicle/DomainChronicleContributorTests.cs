// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.Chronicle;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Services.Chronicle;

public sealed class DomainChronicleContributorTests
{
    private static readonly Guid AccountId =
        Guid.Parse("11111111-1111-4111-8111-111111111111");

    [Fact]
    public void PartialInventoryAbsence_DoesNotCreateRemoval()
    {
        ItemStateObservation before = Observation(
            1, DataCompleteness.Complete,
            [Item("character-a", 1, InventoryFieldCoverage.Level)]);
        ItemStateObservation after = Observation(
            2, DataCompleteness.Partial, []);

        IReadOnlyList<ChronicleEntry> result =
            new InventoryChronicleContributor().Project(AccountId, [before, after]);

        Assert.DoesNotContain(result, item => item.Kind == ChronicleEntryKind.StateChange);
    }

    [Fact]
    public void CoveredFieldDifference_CreatesUncertainIntervalChange()
    {
        ItemStateObservation before = Observation(
            1, DataCompleteness.Partial,
            [Item("character-a", 1, InventoryFieldCoverage.Level)]);
        ItemStateObservation after = Observation(
            2, DataCompleteness.Partial,
            [Item("character-a", 2, InventoryFieldCoverage.Level)]);

        ChronicleEntry change = new InventoryChronicleContributor()
            .Project(AccountId, [before, after])
            .Single(item => item.Kind == ChronicleEntryKind.StateChange);

        Assert.Equal(OccurrenceTimeKind.UncertainInterval, change.Time.Occurred!.Kind);
        Assert.False(ChronicleProfileRules.IsVisible(change,
            new ChronicleProfileRequest(ChronicleTimeline.Character)));
        Assert.True(ChronicleProfileRules.IsVisible(change,
            new ChronicleProfileRequest(ChronicleTimeline.Character,
                ChronicleGranularity.Detailed, IncludeStateChanges: true)));
    }

    [Fact]
    public void SpiralAbyss_TargetPresenceCreatesOneStableCompletionPerSeason()
    {
        ChallengeObservation laterEvidence = CompletedAbyssFixture.Create(AccountId, "season-1", Time(3), Provenance(20));
        ChallengeObservation earlierEvidence = CompletedAbyssFixture.Create(AccountId, "season-1", Time(2), Provenance(10));

        IReadOnlyList<ChronicleEntry> result =
            new ChallengeChronicleContributor().Project(
                AccountId, [laterEvidence, earlierEvidence]);

        ChronicleEntry completion = Assert.Single(result, item =>
            item.Kind == ChronicleEntryKind.ChallengeCompleted);
        Assert.Equal("2", completion.Time.Occurred!.UtcStart!.Value.Second.ToString());
        Assert.Equal("SpiralAbyss", completion.SummaryArguments["mode"]);
        Assert.True(completion.Timelines.HasFlag(ChronicleTimeline.Main));
    }

    [Fact]
    public void UndatedCompletionUsesObservationTimeOnlyWhenNoReliableCompletionTimeExists()
    {
        var undated = CompletedAbyssFixture.Create(AccountId, "season-1", Time(3), Provenance(10),
            hasCompletionTime: false);
        var dated = CompletedAbyssFixture.Create(AccountId, "season-1", Time(2), Provenance(20));
        var contributor = new ChallengeChronicleContributor();
        var fallback = Assert.Single(contributor.Project(AccountId, [undated]),
            entry => entry.Kind == ChronicleEntryKind.ChallengeCompleted);
        Assert.Null(fallback.Time.Occurred);
        Assert.Equal(ChronicleSortBasis.Observed, fallback.Time.SortBasis);
        Assert.Equal(Time(10), fallback.Time.SortAtUtc);

        var known = Assert.Single(contributor.Project(AccountId, [undated, dated]),
            entry => entry.Kind == ChronicleEntryKind.ChallengeCompleted);
        Assert.Equal(fallback.EntryId, known.EntryId);
        Assert.Equal(Time(2), known.Time.Occurred!.UtcStart);
    }

    [Fact]
    public void CompleteObservationWithoutTarget_DoesNotInventCompletion()
    {
        ChallengeObservation value = CompleteChallengeFixture.Observation(
            ChallengeMode.SpiralAbyss, AccountId, "season-1", Provenance(1));

        IReadOnlyList<ChronicleEntry> result =
            new ChallengeChronicleContributor().Project(AccountId, [value]);

        Assert.Equal(ChronicleEntryKind.ChallengeObservation, Assert.Single(result).Kind);
    }

    [Theory]
    [InlineData(DataCompleteness.Complete)]
    [InlineData(DataCompleteness.Partial)]
    [InlineData(DataCompleteness.Unknown)]
    public void MissingFloorsCannotCreateAnObservationOrPreemptAValidCompletion(DataCompleteness label)
    {
        ChallengeObservation complete = CompletedAbyssFixture.Create(AccountId, "season-1", Time(3), Provenance(20));
        ChallengeObservation earlier = CompletedAbyssFixture.Create(AccountId, "season-1", Time(1), Provenance(10));
        ChallengeObservation truncated = new(
            earlier.ObservationId, AccountId, earlier.Mode, earlier.SeasonId, null, null,
            label, [earlier.SpiralAbyssFloors.Single(floor => floor.Floor == 12)], earlier.Provenance,
            spiralAbyssStatistics: earlier.SpiralAbyssStatistics);

        var contributor = new ChallengeChronicleContributor();
        Assert.Empty(contributor.Project(AccountId, [truncated]));
        var result = contributor.Project(AccountId, [truncated, complete]);
        Assert.Equal(2, result.Count);
        var completion = Assert.Single(result, item => item.Kind == ChronicleEntryKind.ChallengeCompleted);
        Assert.Equal(Time(3), completion.Time.Occurred!.UtcStart);
    }

    [Fact]
    public void CompleteLabelAloneCannotPublishASeasonSummary()
    {
        var summary = new ChallengeObservation(
            ChallengeObservationId.New(), AccountId, ChallengeMode.SpiralAbyss, "season-1", null, null,
            DataCompleteness.Complete, [], Provenance(1),
            spiralAbyssStatistics: new(12, 12, "12-3", 36));
        Assert.Empty(new ChallengeChronicleContributor().Project(AccountId, [summary]));
    }

    [Fact]
    public void TheaterAndStygian_DoNotCreateCompletionNodes()
    {
        ChallengeObservation theater = CompleteChallengeFixture.Observation(
            ChallengeMode.ImaginariumTheater, AccountId, "31", Provenance(31));
        ChallengeObservation stygian = CompleteChallengeFixture.Observation(
            ChallengeMode.StygianOnslaught, AccountId, "5269013", Provenance(32));

        IReadOnlyList<ChronicleEntry> result =
            new ChallengeChronicleContributor().Project(
                AccountId, [theater, stygian]);

        Assert.Equal(2, result.Count);
        Assert.DoesNotContain(result, item =>
            item.Kind == ChronicleEntryKind.ChallengeCompleted);
        Assert.All(result, item =>
            Assert.True(ChronicleProfileRules.IsVisible(item,
                new ChronicleProfileRequest(ChronicleTimeline.Main))));
        Assert.Contains(result, item =>
            item.SummaryArguments["mode"] == "ImaginariumTheater");
        Assert.Contains(result, item =>
            item.SummaryArguments["mode"] == "StygianOnslaught");
    }

    [Fact]
    public void OnlyCatalogMarkedAchievementsEnterMainTimeline()
    {
        var facts = new[]
        {
            new ChronicleAchievementFact(AccountId, "important", null, Provenance(1)),
            new ChronicleAchievementFact(AccountId, "ordinary", null, Provenance(2)),
        };
        var catalog = new Dictionary<string, ChronicleAchievementDescriptor>
        {
            ["important"] = new("important", true),
            ["ordinary"] = new("ordinary", false),
        };

        ChronicleEntry entry = Assert.Single(
            new AchievementChronicleContributor().Project(AccountId, facts, catalog));

        Assert.Equal(ChronicleSortBasis.Observed, entry.Time.SortBasis);
        Assert.Equal("important", entry.SourceEntityId);
    }

    private static ItemStateObservation Observation(
        int suffix,
        DataCompleteness completeness,
        IReadOnlyList<InventoryStateEntry> entries) => new(
            new ItemObservationId(Guid.Parse($"00000000-0000-4000-8000-{suffix:D12}")),
            AccountId, InventoryItemKind.Character, completeness, entries,
            Provenance(suffix));

    private static InventoryStateEntry Item(
        string id,
        int level,
        InventoryFieldCoverage coverage) => new(
            InventoryItemKind.Character, id, null, null, level, null,
            coverage, DataCompleteness.Partial);

    private static RecordProvenance Provenance(int second) => new(
        DataOrigin.OfficialApi,
        new RecordTimestamps(ObservedAt: Time(second)));

    private static DateTimeOffset Time(int second) =>
        new(2026, 1, 1, 0, 0, second, TimeSpan.FromHours(8));
}
