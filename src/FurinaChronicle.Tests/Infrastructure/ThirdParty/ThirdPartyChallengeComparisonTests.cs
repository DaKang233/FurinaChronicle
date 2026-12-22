// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.ThirdParty;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;
using static FurinaChronicle.Infrastructure.ThirdParty.ThirdPartyImporter;

namespace FurinaChronicle.Tests.Infrastructure.ThirdParty;

public sealed class ThirdPartyChallengeComparisonTests
{
    private static ChallengeObservation Season(string provider, string id = "17", bool? tarot = null,
        int? serial = null, int? link = null, int rent = 2, string description = "效果", int level = 90,
        bool late = false, DataOrigin origin = DataOrigin.StandardImport)
    {
        IReadOnlyList<TheaterBuffLink>? links = link switch
        {
            null => null,
            0 => [],
            _ => [new(link.Value, "词条", "说明")]
        };
        var round = new TheaterRoundDetails(tarot, serial,
            [new TheaterBuff(TheaterBuffKind.Splendour, "祝福", 2, level: 1,
                effectDetails: [new("标题", null, description, links)])]);
        var stage = new ChallengeStageResult("1", 1, OccurrenceTime.Unknown,
            [new("10000001", "角色", null, level, 5)], theaterRound: round);
        var start = DateTimeOffset.FromUnixTimeSeconds(1756670400);
        var observation = new ChallengeObservation(ChallengeObservationId.New(), Guid.NewGuid(),
            ChallengeMode.ImaginariumTheater, id, start, start.AddDays(late ? 60 : 29), DataCompleteness.Complete,
            [], new RecordProvenance(origin, new RecordTimestamps(ImportedAt: start.AddDays(90)),
                new DataSourceReference(provider)), [stage], 4, 1, theaterStatistics:
            new TheaterStatistics(maxRoundId: 1, rentCount: rent, tarotFinishedCount: 0, medalRounds: [1]));
        Assert.True(ChallengeSeasonCoverage.IsComplete(observation));
        return observation;
    }

    [Fact]
    public void OrdinaryDefaultsRequireBothHistoricalDateAndSeasonAndTheExactPair()
    {
        var old = Season("hutao");
        var explicitDefaults = Season("starward", tarot: false, serial: 0);
        Assert.Equal(TheaterMatch.Equivalent, CompareTheater(old, explicitDefaults));
        Assert.Equal(TheaterMatch.Equivalent, CompareTheater(explicitDefaults, old));
        Assert.Equal(TheaterMatch.Different, CompareTheater(old, Season("starward", tarot: false)));
        Assert.Equal(TheaterMatch.Different, CompareTheater(old, Season("starward", tarot: false, serial: 1)));
        Assert.Equal(TheaterMatch.Different, CompareTheater(Season("hutao", "18"), Season("starward", "18", false, 0)));
        Assert.Equal(TheaterMatch.Different, CompareTheater(Season("hutao", late: true),
            Season("starward", tarot: false, serial: 0, late: true)));
        Assert.Equal(TheaterMatch.Different, CompareTheater(Season("hutao", origin: DataOrigin.OfficialApi), explicitDefaults));
        Assert.Equal(TheaterMatch.Different, CompareTheater(Season("starward"), explicitDefaults));
    }

    [Theory]
    [InlineData("hutao")]
    [InlineData("fufulauncher")]
    public void MissingLinksAreDirectionalAndNeverMaskOtherDifferences(string provider)
    {
        var saved = Season(provider, "31", false, 0, 7, late: true);
        var sparse = Season("starward", "31", false, 0, late: true);
        var empty = Season(provider, "31", false, 0, 0, late: true);
        Assert.Equal(TheaterMatch.Equivalent, CompareTheater(empty, sparse));
        Assert.Equal(TheaterMatch.Equivalent, CompareTheater(sparse, empty));
        Assert.Equal(TheaterMatch.Covered, CompareTheater(saved, sparse));
        Assert.Equal(TheaterMatch.Different, CompareTheater(sparse, saved));
        Assert.Contains("来源另有", ExplainDifference(sparse, saved));
        Assert.Equal(TheaterMatch.Different, CompareTheater(saved, Season("starward", "31", false, 0, 8, late: true)));
        Assert.Equal(TheaterMatch.Different, CompareTheater(saved, Season("starward", "31", false, 0, description: "变化", late: true)));
        Assert.Equal(TheaterMatch.Different, CompareTheater(saved, Season("starward", "31", false, 0, level: 80, late: true)));
        var changed = Season("starward", "31", false, 0, rent: 3, late: true);
        Assert.Equal(TheaterMatch.Different, CompareTheater(saved, changed));
        Assert.Contains("助演次数 2 → 3", ExplainDifference(saved, changed));
    }

    [Fact]
    public async Task ReimportKeepsExistingRichSnapshotAndReportsSubstantiveDifferences()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var archive = SqliteRepositoryTestContext.CreateArchive();
        await db.Archives.AddAsync(archive);
        var target = SqliteRepositoryTestContext.CreateAccount(archive.Id);
        await db.Accounts.AddAsync(target);
        var importer = new ThirdPartyImporter(db.Database, db.AtomicGacha);
        async Task<ThirdPartyPlan> Preview(ThirdPartySource source, ChallengeObservation item)
        {
            var group = new ThirdPartyGroup("fixture", "合成样本", target.Uid);
            group.Seasons.Add(item);
            var scan = new ThirdPartyScan(new(source, "fixture.db"), [group], new Dictionary<string, int>());
            return Assert.Single(await importer.PreviewAsync(scan, [new(group, target, ThirdPartyDomain.Challenges)]));
        }

        var first = await Preview(ThirdPartySource.Hutao, Season("hutao", link: 7));
        Assert.Equal(1, (await first.ApplyAsync()).Written);
        async Task<string> SavedDigest() => ArchiveRestoreSemanticDigest.ForChallenge(
            Assert.Single(await db.AtomicGacha.GetChallengeObservationsAsync(target.Id, cancellationToken: default)));
        string before = await SavedDigest();
        var retry = await Preview(ThirdPartySource.Starward, Season("starward", tarot: false, serial: 0));
        Assert.Equal((0, 1, 0), (retry.Changes, retry.Duplicates, retry.Conflicts));
        Assert.Contains("1 期本地另有", retry.Note);
        Assert.Equal(0, (await retry.ApplyAsync()).Written);
        var conflict = await Preview(ThirdPartySource.Starward, Season("starward", tarot: false, serial: 0, rent: 4));
        Assert.Equal((0, 0, 1), (conflict.Changes, conflict.Duplicates, conflict.Conflicts));
        Assert.Contains("助演次数 2 → 4", conflict.Note);
        Assert.Equal(0, (await conflict.ApplyAsync()).Written);
        Assert.Equal(before, await SavedDigest());
    }
}
