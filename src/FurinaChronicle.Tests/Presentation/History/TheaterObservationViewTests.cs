// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Metadata;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Presentation.History;

public sealed class TheaterObservationViewTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ShowsScopedMetadataRostersAndNumericRoundOrderAndHonorsStatVisibility(bool showStats)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(TheaterDetailFixture.Response.Replace(
                "\"is_show_battle_stats\":true", $"\"is_show_battle_stats\":{showStats.ToString().ToLowerInvariant()}", StringComparison.Ordinal)),
        };
        var snapshot = (await new MiYouSheRoleCombatResponseReader(TimeProvider.System).ReadAsync(response)).Snapshot!;
        var observation = new ChallengeObservation(ChallengeObservationId.New(), Guid.NewGuid(),
            snapshot.Mode, snapshot.SeasonId, snapshot.PeriodStart, snapshot.PeriodEnd, snapshot.Completeness,
            [], RecordProvenance.Unknown, snapshot.Stages, snapshot.Difficulty, snapshot.MedalCount,
            theaterStatistics: snapshot.TheaterStatistics);
        var service = new Metadata();
        var view = await HistoryObservationViewBuilder.ChallengeAsync(observation, service, "合成账号");
        Assert.Equal(Enumerable.Range(1, 10).Select(index => $"Act {index}").Append("Arcana Challenge 1"),
            view.DetailSections.Where(section => section.Kind == ChallengeSectionKind.TheaterRound)
                .Select(section => section.Title));
        var summary = Assert.Single(view.DetailSections, section => section.Title == "Performance overview");
        Assert.Contains("Total performance time: 90761 sec (25:12:41)", summary.Lines);
        Assert.Contains("Eligible elements: Pyro, Hydro, Dendro, Electro, Cryo, Unknown element (6), Anemo, Geo", view.DetailSections[0].Lines);
        var backup = Assert.Single(view.DetailSections, section => section.Title == "Alternate cast");
        var people = backup.Battles[0].Groups[0].Portraits;
        Assert.Contains(people, person => person.Label.Contains("Trial", StringComparison.Ordinal));
        Assert.Contains(people, person => person.Label.Contains("Supporting", StringComparison.Ordinal));
        var initial = Assert.Single(view.DetailSections, section => section.Title == "Opening cast (season setup)");
        Assert.DoesNotContain("Owned", initial.Battles[0].Groups[0].Portraits[0].Label);
        Assert.Equal(showStats, view.DetailSections.Any(section => section.Title == "Strongest single strike"));
        Assert.All(view.DetailSections.Where(section => section.Kind == ChallengeSectionKind.Metric).SelectMany(section => section.Metrics), metric => Assert.False(metric.Portrait!.UseRarityBackground));
        Assert.All(observation.Stages, stage => Assert.Equal(TimePrecision.Second, stage.CompletedAt.Precision));
    }

    private sealed class Metadata : IDomainMetadataService
    {
        public ValueTask<DomainItemMetadata?> ResolveItemAsync(
            FurinaChronicle.Core.Inventory.InventoryItemKind kind, string typeId,
            CancellationToken cancellationToken = default) => ValueTask.FromResult<DomainItemMetadata?>(null);

        public ValueTask<ChallengeScheduleMetadata?> ResolveScheduleAsync(
            ChallengeMode mode, string seasonId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ChallengeScheduleMetadata?>(new(mode, seasonId, null, null, null, "fixture",
                Theater: new TheaterScheduleMetadata([1, 2, 3, 4, 5, 6, 7, 8], ["10000016"], ["10000089"])));
    }
}
