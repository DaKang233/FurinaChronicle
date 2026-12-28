// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.History;
using FurinaChronicle.Services.HistoryDomains.Portable;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Infrastructure.HistoryDomains;

public sealed partial class ArchiveDomainPortableFileServiceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheaterBuffsSurvivePortableApplyReexportAndMarkdownWithoutDowngrading(bool withEffectReference)
    {
        await using var source = await PortableContext.CreateAsync();
        var archive = await source.AddArchiveAndAccountAsync();
        var account = Assert.Single(await source.Accounts.GetByArchiveIdAsync(archive.Id));
        string body = withEffectReference ? TheaterBuffFixture.WithEffectReference() : TheaterBuffFixture.Response;
        var expected = TheaterBuffFixture.Observation(account.Id, (await TheaterBuffFixture.ReadAsync(body)).Snapshot!);
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await source.Store.CommitChallengeObservationsAsync(ChallengeRequest([expected]))).Status);
        using var output = new MemoryStream();
        await source.Files.ExportAsync(archive.Id, ArchiveDomainDatasetKind.ChallengeHistory, output, TestTime());
        output.Position = 0;
        var package = await source.Files.ReadAsync(output);
        Assert.Equal(2, package.FormatMajor);
        Assert.Equal(withEffectReference ? 4 : 3, package.FormatMinor);
        Assert.Equal(!withEffectReference, (package with { FormatMinor = 3 }).SupportsVersion());
        Assert.True((package with { FormatMinor = 4 }).SupportsVersion());
        Assert.True((package with { FormatMinor = 5 }).SupportsVersion());
        foreach (int minor in new[] { 0, 1, 2, 6 })
            Assert.False((package with { FormatMinor = minor }).SupportsVersion());
        await using var target = await PortableContext.CreateAsync();
        var plan = await target.Files.PlanAsync(package);
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await target.Store.ApplyArchiveDomainPortableAsync(ApplyRequest(package, plan))).Status);
        var targetAccount = Assert.Single(await target.Accounts.GetByArchiveIdAsync(plan.TargetArchiveId));
        var actual = Assert.Single(await target.Store.GetChallengeObservationsAsync(targetAccount.Id));
        Assert.True(ChallengeSeasonCoverage.IsComplete(actual));
        var round = Assert.Single(actual.Stages, stage => stage.StageId == "10").TheaterRound!;
        Assert.Equal(new long?[] { 101, 102, null }, round.BuffDetails!.Select(buff => buff.SourceId));
        Assert.Equal("合成祝福总览", round.BuffSummary);
        var blessing = Assert.Single(round.BuffDetails!, buff => buff.Kind == TheaterBuffKind.Splendour);
        if (withEffectReference)
        {
            Assert.Equal(2, blessing.EffectDetails!.Count);
            Assert.Null(blessing.EffectDetails[0].Links);
            Assert.Equal(new TheaterBuffLink(11, "效果引用", "合成效果说明"),
                Assert.Single(blessing.EffectDetails[1].Links!));
        }
        else Assert.Null(blessing.EffectDetails);
        using var reexport = new MemoryStream();
        await target.Files.ExportAsync(plan.TargetArchiveId, ArchiveDomainDatasetKind.ChallengeHistory, reexport, TestTime());
        reexport.Position = 0;
        Assert.True(ArchiveDomainPortableSemanticComparer.Compare(package, await target.Files.ReadAsync(reexport)).Equivalent);
        Assert.Equal(0, (await target.Files.PlanAsync(package, plan.TargetArchiveId)).AddCount);
        using var markdown = new StringWriter();
        await target.Files.ExportMarkdownAsync(plan.TargetArchiveId, ArchiveDomainDatasetKind.ChallengeHistory, markdown);
        Assert.Contains("来源 ID 101", markdown.ToString());
        Assert.Contains("已强化", markdown.ToString());
        Assert.Contains("未强化", markdown.ToString());
        Assert.Contains("Lv.3", markdown.ToString());
        Assert.Contains("效果乙", markdown.ToString());
    }
}
