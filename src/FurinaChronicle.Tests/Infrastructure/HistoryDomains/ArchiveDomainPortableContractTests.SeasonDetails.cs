// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Infrastructure.HistoryDomains.Portable;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Infrastructure.HistoryDomains;

public sealed partial class ArchiveDomainPortableContractTests
{
    [Fact]
    public async Task SeasonDetailsExampleRequiresVersionTwoPointFourAndRetainsNestedEvidence()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var files = new ArchiveDomainPortableFileService(context.Archives, context.Accounts, context.AtomicGacha);
        var package = await ReadAsync(files, "challenge-history-v2-4-season-details.json");
        Assert.Equal((2, 4), (package.FormatMajor, package.FormatMinor));
        Assert.True(package.SupportsVersion());
        Assert.False((package with { FormatMajor = 1, FormatMinor = 1 }).SupportsVersion());
        foreach (int minor in new[] { 0, 1, 2, 3, 5 })
            Assert.False((package with { FormatMinor = minor }).SupportsVersion());

        var observation = Assert.Single(Assert.Single(package.Accounts).ChallengeObservations);
        Assert.True(ChallengeSeasonCoverage.IsComplete(observation));
        Assert.Equal(1, observation.MedalCount);
        Assert.Equal(new TheaterDetailCounters(0, 0, 0, 0), observation.TheaterStatistics!.DetailCounters);
        var stage = Assert.Single(observation.Stages);
        Assert.Equal("Hydro", Assert.Single(stage.Participants).Element);
        Assert.Equal(2, stage.TheaterRound!.SplendourTotalLevel);
        var blessing = Assert.Single(stage.TheaterRound.BuffDetails!);
        Assert.Equal(TheaterBuffKind.Splendour, blessing.Kind);
        var effect = Assert.Single(blessing.EffectDetails!);
        Assert.Equal("Level two effect", effect.Description);
        Assert.Equal(new TheaterBuffLink(11, "Reference", "Synthetic reference"), Assert.Single(effect.Links!));
    }
}
