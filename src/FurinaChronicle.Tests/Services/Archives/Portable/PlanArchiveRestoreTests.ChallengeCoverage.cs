// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Net;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Archives.Portable;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Infrastructure.HistoryDomains.Portable;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Services.HistoryDomains.Portable;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Services.Archives.Portable;

public sealed partial class PlanArchiveRestoreTests
{
    [Theory]
    [InlineData(ChallengeMode.SpiralAbyss, "901", "900")]
    [InlineData(ChallengeMode.ImaginariumTheater, "37", "36")]
    [InlineData(ChallengeMode.ImaginariumTheater, "37", "36", true)]
    [InlineData(ChallengeMode.StygianOnslaught, "5269007", "5269006")]
    public async Task CollectedSeasonsRemainCompleteAfterReopenPortableAndArchiveRestore(
        ChallengeMode mode, string current, string previous, bool independentProgress = false)
    {
        string root = CreateRestoreSnapshotRoot();
        try
        {
            var source = new SqliteDatabaseOptions(Path.Combine(root, "collected.db3"));
            var imported = new SqliteDatabaseOptions(Path.Combine(root, "imported.db3"));
            var restored = new SqliteDatabaseOptions(Path.Combine(root, "restored.db3"));
            await CollectSeasonsAsync(mode, source, independentProgress);
            var original = await ReadSeasonsAsync(source, SourceAccountId);
            Assert.Equal(new[] { previous, current }, original.Select(item => item.SeasonId));
            Assert.All(original, item => Assert.Equal(mode, item.Mode));
            Assert.NotNull(Assert.Single(original.Select(item => item.Provenance.AcquisitionBatchId).Distinct()));

            var account = await ImportSeasonsAsync(source, imported, mode, independentProgress);
            var afterImport = await ReadSeasonsAsync(imported, account);
            var actual = await RestoreSeasonsAsync(imported, restored, root, independentProgress);
            var afterRestore = await ReadSeasonsAsync(restored, actual);
            string[] expected = original.Select(ArchiveRestoreSemanticDigest.ForChallenge).ToArray();
            Assert.Equal(expected, afterImport.Select(ArchiveRestoreSemanticDigest.ForChallenge));
            Assert.Equal(expected, afterRestore.Select(ArchiveRestoreSemanticDigest.ForChallenge));
            var season = afterRestore.Single(item => item.SeasonId == current);
            var view = await HistoryObservationViewBuilder.ChallengeAsync(season, NullDomainMetadataService.Instance, "fixture");
            if (mode == ChallengeMode.SpiralAbyss)
            {
                Assert.Equal("Stars: 18", view.StarsText);
                Assert.Contains("Skipped to 10-3", view.Detail);
                Assert.DoesNotContain(view.DetailSections, section => section.Kind == ChallengeSectionKind.AbyssFloor);
            }
            else if (mode == ChallengeMode.StygianOnslaught)
            {
                var stages = view.DetailSections.Where(section => section.Kind == ChallengeSectionKind.StygianStage);
                Assert.Single(stages, section => section.StygianRun == StygianRunKind.Solo);
                Assert.Equal(2, stages.Count(section => section.StygianRun == StygianRunKind.CoOp));
                Assert.Contains("75 sec", view.SecondsText);
                Assert.Contains("225 sec", view.SecondsText);
            }
            else
            {
                Assert.Equal(independentProgress, season.TheaterStatistics!.DetailProgress is not null);
                Assert.Equal(Enumerable.Range(1, 9).Select(i => $"Act {i}").Append("Arcana Challenge 1"),
                    view.DetailSections.Where(s => s.Kind == ChallengeSectionKind.TheaterRound).Select(s => s.Title));
                var summary = Assert.Single(view.DetailSections, s => s.Kind == ChallengeSectionKind.TheaterSummary);
                Assert.Equal("Regular act medals: 9", view.MedalText);
                Assert.Contains(independentProgress ? "Medals including Arcana Challenges: 11" :
                    "Medals including Arcana Challenges: 10", summary.Lines);
                if (independentProgress)
                {
                    Assert.Contains("Season overview · Act 10 · Arcana Challenges 2", summary.Lines);
                    Assert.Contains("Battle details · Act 9 · Arcana Challenges 1", summary.Lines);
                }
            }
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }

    private static async Task CollectSeasonsAsync(ChallengeMode mode, SqliteDatabaseOptions options, bool independentProgress)
    {
        await using var database = new FurinaDatabase(options);
        await new SqlitePlayerArchiveRepository(database).AddAsync(
            SqliteRepositoryTestContext.CreateArchive("Challenges", SourceArchiveId));
        var accounts = new SqliteGameAccountRepository(database);
        await accounts.AddAsync(SqliteRepositoryTestContext.CreateAccount(
            SourceArchiveId, Role.NaturalIdentity.Uid, GameServerRegion.ChinaOfficial,
            id: SourceAccountId, roleIdentity: Role));
        var store = new SqliteGachaAtomicChangeStore(database);
        var clock = new ChallengeClock();
        var profile = new ChallengeProfile();
        var passport = new PassportAccount(Guid.NewGuid(), "1111", null, null, PassportLoginMethod.ManualCookie,
            new PassportCredentials(null, "fixture", "fixture", null, null, null, null),
            PassportDeviceIdentity.Create(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        using var client = new HttpClient(new SeasonResponseHandler(mode, independentProgress));
        if (mode == ChallengeMode.SpiralAbyss)
        {
            using var source = new HoYoGameRecordSpiralAbyssSource(clock, client);
            var collector = new CollectSpiralAbyss(accounts, profile, source, store, clock);
            var result = await collector.ExecuteRecentAsync(SourceArchiveId, SourceAccountId, passport);
            Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
            Assert.Equal(ChangeExecutionStatus.Applied, result.Commit?.Status);
        }
        else
        {
            using var source = new HoYoGameRecordChallengeModeSource(clock, client);
            var collector = new CollectChallengeMode(accounts, profile, source, store, clock);
            var result = await collector.ExecuteAsync(SourceArchiveId, SourceAccountId, passport, mode);
            Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
            Assert.Equal(ChangeExecutionStatus.Applied, result.Commit?.Status);
        }
    }

    private static async Task<ChallengeObservation[]> ReadSeasonsAsync(SqliteDatabaseOptions options, Guid account)
    {
        await using var database = new FurinaDatabase(options);
        var store = new SqliteGachaAtomicChangeStore(database);
        var observations = await store.GetChallengeObservationsAsync(account);
        Assert.Equal(2, observations.Count);
        foreach (ChallengeObservation item in observations)
        {
            Assert.Equal(account, item.GameAccountId);
            Assert.Equal(DataOrigin.OfficialApi, item.Provenance.Origin);
            Assert.True(ChallengeSeasonCoverage.IsComplete(item));
            var current = await store.GetCurrentChallengeEvidenceAsync(account, item.Mode, item.SeasonId);
            Assert.Equal(item.ObservationId, current?.ObservationId);
            AssertSeasonDetails(item);
        }
        return observations.OrderBy(item => item.PeriodStart).ToArray();
    }

    private static void AssertSeasonDetails(ChallengeObservation item)
    {
        switch (item.Mode)
        {
            case ChallengeMode.SpiralAbyss when item.SeasonId == "901":
                Assert.True(item.SpiralAbyssStatistics!.IsJustSkippedFloor);
                Assert.Null(item.SpiralAbyssStatistics.SkippedFloor);
                Assert.Equal("10-3", item.SpiralAbyssStatistics.MaxFloor);
                Assert.Empty(item.SpiralAbyssStatistics.DamageRank);
                Assert.Empty(Assert.Single(item.SpiralAbyssFloors).Chambers);
                break;
            case ChallengeMode.SpiralAbyss:
                var floor = Assert.Single(item.SpiralAbyssFloors);
                var room = Assert.Single(floor.Chambers);
                Assert.Equal(2, room.Stars);
                Assert.Equal(2, room.Battles.Count);
                Assert.Equal(3_000_000_000L, Assert.Single(item.SpiralAbyssStatistics!.DamageRank).Value);
                Assert.False(item.SpiralAbyssStatistics.IsJustSkippedFloor);
                Assert.Equal("0", item.SpiralAbyssStatistics.SkippedFloor);
                var settledAt = item.PeriodStart!.Value.AddSeconds(90).ToOffset(TimeSpan.FromHours(8));
                string text = settledAt.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
                Assert.True(floor.Details!.IsUnlocked);
                Assert.Equal(settledAt.ToUnixTimeSeconds(), floor.Details.SettleTime);
                Assert.Equal(text, floor.Details.SettleDateTime);
                Assert.Equal(text, room.Battles[1].SettleDateTime);
                Assert.Equal("异常", Assert.Single(floor.Details.LeyLineDisorder!));
                Assert.Equal("上半", Assert.Single(floor.Details.LeyLineDisorderUpper!));
                Assert.Equal("下半", Assert.Single(floor.Details.LeyLineDisorderLower!));
                break;
            case ChallengeMode.ImaginariumTheater:
                var round = Assert.Single(item.Stages, stage => stage.StageId == "1");
                Assert.Equal("3000000000", item.TheaterStatistics!.MaxDamage!.Value);
                if (item.SeasonId == "37")
                {
                    Assert.Equal(10, item.Stages.Count);
                    if (item.TheaterStatistics.DetailProgress is { } detail)
                    {
                        Assert.Equal(10, item.TheaterStatistics.MaxRoundId);
                        Assert.Equal(2, item.TheaterStatistics.TarotFinishedCount);
                        Assert.Equal(9, detail.MaxRoundId);
                        Assert.Equal(1, detail.TarotFinishedCount);
                        Assert.Equal(10, detail.MedalStageIds!.Count);
                        Assert.Equal(new[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 1, 1 }, item.TheaterStatistics.OverviewMedalFlags);
                    }
                    else
                    {
                        Assert.Equal(9, item.TheaterStatistics.MaxRoundId);
                        Assert.Equal(1, item.TheaterStatistics.TarotFinishedCount);
                        Assert.Null(item.TheaterStatistics.OverviewMedalFlags);
                    }
                    Assert.Equal(9, item.MedalCount);
                    Assert.Equal(10, item.TheaterStatistics.DetailCounters!.MedalCount);
                    Assert.Equal(1, Assert.Single(item.Stages, stage => stage.StageId == "tarot:9:1").Score);
                }
                else
                {
                    Assert.Single(item.Stages);
                    Assert.Equal(1, item.MedalCount);
                    Assert.Equal(new TheaterDetailCounters(0, 0, 0, 0), item.TheaterStatistics.DetailCounters);
                }
                Assert.Equal("Hydro", Assert.Single(item.TheaterStatistics.BackupAvatars).Element);
                Assert.Equal("Hydro", Assert.Single(round.Participants).Element);
                Assert.Equal(2, round.TheaterRound!.SplendourTotalLevel);
                Assert.Equal("合成摘要", round.TheaterRound.BuffSummary);
                var buffs = round.TheaterRound.BuffDetails!;
                Assert.Equal(102L, Assert.Single(buffs, buff => buff.Kind == TheaterBuffKind.Buff).SourceId);
                var blessing = Assert.Single(buffs, buff => buff.Kind == TheaterBuffKind.Splendour);
                var effect = Assert.Single(blessing.EffectDetails!);
                Assert.Equal("效果名", effect.Name);
                Assert.Equal("效果说明", effect.Description);
                Assert.Equal("icon.png", effect.IconUrl);
                Assert.Equal(new TheaterBuffLink(11, "效果引用", "其他内容"), Assert.Single(effect.Links!));
                break;
            case ChallengeMode.StygianOnslaught when item.SeasonId == "5269007":
                Assert.Equal(75, item.StygianStatistics!.SinglePlayer!.Seconds);
                Assert.Equal(225, item.StygianStatistics.Multiplayer!.Seconds);
                Assert.Equal("123456", Assert.Single(item.Stages).StageId);
                Assert.Equal(new[] { "123456", "123457" }, item.MultiplayerStages.Select(stage => stage.StageId));
                Assert.Equal(9_000_000_000L, Assert.Single(item.MultiplayerStages[0].StygianDetails!.BestAvatars).Value);
                break;
            case ChallengeMode.StygianOnslaught:
                Assert.False(item.StygianStatistics!.Multiplayer!.HasData);
                Assert.Equal(180, item.StygianStatistics.SinglePlayer!.Seconds);
                Assert.Equal(new[] { "123456", "123457", "123458" }, item.Stages.Select(stage => stage.StageId));
                Assert.Equal("甲", item.Stages[0].StygianDetails!.StageName);
                Assert.Equal("Hydro", Assert.Single(item.Stages[0].Participants).Element);
                Assert.Equal(3_000_000_000L, Assert.Single(item.Stages[0].StygianDetails!.BestAvatars).Value);
                break;
        }
    }

    private static async Task<Guid> ImportSeasonsAsync(SqliteDatabaseOptions source, SqliteDatabaseOptions target,
        ChallengeMode mode, bool independentProgress)
    {
        await using var origin = new FurinaDatabase(source);
        await using var destination = new FurinaDatabase(target);
        var store = new SqliteGachaAtomicChangeStore(destination);
        var exporter = new ArchiveDomainPortableFileService(new SqlitePlayerArchiveRepository(origin),
            new SqliteGameAccountRepository(origin), new SqliteGachaAtomicChangeStore(origin));
        var importer = new ArchiveDomainPortableFileService(new SqlitePlayerArchiveRepository(destination),
            new SqliteGameAccountRepository(destination), store);
        using var file = new MemoryStream();
        await exporter.ExportAsync(SourceArchiveId, ArchiveDomainDatasetKind.ChallengeHistory, file, DateTimeOffset.UtcNow);
        file.Position = 0;
        var package = await importer.ReadAsync(file);
        Assert.Equal((2, independentProgress ? 5 : 4), (package.FormatMajor, package.FormatMinor));
        Assert.False((package with { FormatMinor = package.FormatMinor - 1 }).SupportsVersion());
        var plan = await importer.PlanAsync(package);
        Assert.Equal(2, plan.AddCount);
        var applied = await store.ApplyArchiveDomainPortableAsync(new ArchiveDomainPortableApplyRequest(
            OperationId.New(), package, plan, DateTimeOffset.UtcNow, "Import synthetic seasons"));
        Assert.Equal(ChangeExecutionStatus.Applied, applied.Status);
        Assert.Equal(0, (await importer.PlanAsync(package, plan.TargetArchiveId)).AddCount);
        using var markdown = new StringWriter();
        await importer.ExportMarkdownAsync(plan.TargetArchiveId, ArchiveDomainDatasetKind.ChallengeHistory, markdown);
        if (mode == ChallengeMode.SpiralAbyss)
        {
            Assert.Contains("免打至 10-3", markdown.ToString());
            Assert.Contains("官方总星数：18", markdown.ToString());
            Assert.DoesNotContain("第 10 层：0 星", markdown.ToString());
        }
        else if (mode == ChallengeMode.StygianOnslaught)
        {
            Assert.Contains("单人最佳难度：6，总成绩：75 秒", markdown.ToString());
            Assert.Contains("多人最佳难度：5，总成绩：225 秒", markdown.ToString());
        }
        else if (independentProgress)
        {
            Assert.Contains("含圣牌的奖章总数 11", markdown.ToString());
            Assert.Contains("逐幕记录 · 第 9 幕 · 圣牌 1", markdown.ToString());
        }
        return Assert.Single(plan.Accounts).TargetAccountId;
    }

    private static async Task<Guid> RestoreSeasonsAsync(
        SqliteDatabaseOptions source, SqliteDatabaseOptions target, string root, bool independentProgress)
    {
        await using var origin = new FurinaDatabase(source);
        await using var destination = new FurinaDatabase(target);
        var snapshots = new ArchiveSnapshotStorageOptions(root);
        var reader = new ArchivePackageReader();
        var exporter = new ArchiveLogicalExporter(
            new SqliteArchiveExportSnapshotFactory(origin, TimeProvider.System, snapshots),
            new ArchivePackageWriter(), reader);
        using var file = new MemoryStream();
        await exporter.ExportAsync(file, ArchiveExportScope.All(),
            new ArchiveGeneratorInfo("FurinaChronicle", "0.10.0", "10.0", "fixture", "test"));
        if (independentProgress)
            await AssertChallengeDowngradeRejectedAsync(file, "1.6", "1.5");
        file.Position = 0;
        var stager = new SqliteArchiveRestoreInputStager(reader, new ArchiveRestoreStorageOptions(root));
        await using var staged = await stager.StageAsync(file);
        var descriptor = Assert.Single(staged.Summary.Manifest.Datasets, item => item.Kind == "challenge-history");
        Assert.Equal(independentProgress ? "1.6" : "1.5", descriptor.FormatVersion);
        Assert.True(descriptor.Required);
        var planner = new PlanArchiveRestore(new SqliteArchiveRestoreTargetSnapshotFactory(
            new SqliteArchiveExportSnapshotFactory(destination, TimeProvider.System, snapshots)), TimeProvider.System);
        var request = new ArchiveRestorePlanRequest(staged);
        var preview = await planner.PlanAsync(request);
        var plan = await planner.PlanAsync(request with
        {
            Confirmations = preview.Confirmations.Where(item => !item.Satisfied)
                .Select(item => new ArchiveRestoreConfirmation(item.Kind, item.Reference, item.MarkerKey, item.MarkerVersion))
                .ToArray(),
        });
        Assert.True(plan.CanApply);
        var now = DateTimeOffset.UtcNow;
        var result = await new SqliteGachaAtomicChangeStore(destination).ApplyAsync(
            new ArchiveRestoreApplyRequest(staged, plan, OperationId.New(), now, now));
        Assert.Equal(ChangeExecutionStatus.Applied, result.Status);
        return Assert.Single(result.Receipt!.Accounts).TargetAccountId;
    }

    private sealed class ChallengeClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(1794200000);
    }

    private sealed class ChallengeProfile : IMiHoYoAccountProfileClient
    {
        public Task<PassportAccountProfile> GetAsync(PassportAccount account, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PassportAccountProfile("fixture", null,
                [new PassportGameRole("hk4e_cn", "cn_gf01", Role.NaturalIdentity.Uid, "fixture", 60, "fixture")]));
    }

    private sealed class SeasonResponseHandler(ChallengeMode mode, bool independentProgress) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            bool previous = request.RequestUri!.Query.Contains("schedule_type=2", StringComparison.Ordinal);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(mode switch
                {
                    ChallengeMode.SpiralAbyss when !previous => """
                        {"retcode":0,"data":{"schedule_id":901,"start_time":1794000000,"end_time":1795000000,
                        "is_unlock":true,"max_floor":"10-3","total_star":18,"is_just_skipped_floor":true,
                        "total_win_times":0,"total_battle_times":0,"damage_rank":[{"avatar_id":0,"value":0}],
                        "floors":[{"index":10,"star":9,"levels":[]}]}}
                        """,
                    ChallengeMode.StygianOnslaught => StygianDetailFixture.ProgressWindow(1, 2).ToJsonString(),
                    ChallengeMode.ImaginariumTheater => (independentProgress ? TheaterDetailFixture.IndependentProgressWindow() :
                        TheaterDetailFixture.LunarWindow()).ToJsonString(),
                    _ => CompleteChallengeFixture.Response(mode, previous),
                }),
            });
        }
    }
}
