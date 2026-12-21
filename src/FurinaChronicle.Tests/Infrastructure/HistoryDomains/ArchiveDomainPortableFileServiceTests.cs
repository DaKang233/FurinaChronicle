// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.HistoryDomains.Portable;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.HistoryDomains;
using FurinaChronicle.Services.HistoryDomains.Portable;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Infrastructure.HistoryDomains;

public sealed partial class ArchiveDomainPortableFileServiceTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CharacterWeaponDataset_RoundTripsIntoNewDatabase(bool includeDetails, bool includeEnhancements)
    {
        await using PortableContext source = await PortableContext.CreateAsync();
        PlayerArchive archive = await source.AddArchiveAndAccountAsync();
        GameAccount account = Assert.Single(
            await source.Accounts.GetByArchiveIdAsync(archive.Id));
        ItemStateObservation observation = CharacterObservation(account.Id, includeDetails, includeEnhancements);
        ManualAcquisition acquisition = Manual(account.Id);
        Assert.Equal(
            ChangeExecutionStatus.Applied,
            (await source.Store.CommitItemObservationsAsync(
                ItemRequest([observation]))).Status);
        Assert.Equal(
            ChangeExecutionStatus.Applied,
            (await source.Store.CommitManualAcquisitionsAsync(
                ManualRequest(acquisition))).Status);
        ManualAcquisitionState first = Assert.Single(
            await source.Store.GetManualAcquisitionsAsync(account.Id));
        var corrected = new ManualAcquisition(
            acquisition.AcquisitionId,
            account.Id,
            acquisition.Kind,
            acquisition.TypeId,
            acquisition.OccurredAt,
            acquisition.Reason,
            "周年庆自选",
            acquisition.Provenance);
        Assert.Equal(
            ChangeExecutionStatus.Applied,
            (await source.Store.CommitManualAcquisitionsAsync(
                new ManualAcquisitionCommitRequest(
                    OperationId.New(),
                    DataChangeOperationKind.Correction,
                    "correct manual acquisition",
                    TestTime().AddMinutes(2),
                    TestTime().AddMinutes(3),
                    [new ManualAcquisitionMutation(
                        corrected.AcquisitionId,
                        account.Id,
                        corrected,
                        first.Version)]))).Status);

        using var exported = new MemoryStream();
        await source.Files.ExportAsync(
            archive.Id,
            ArchiveDomainDatasetKind.CharacterWeaponHistory,
            exported,
            TestTime());
        Assert.DoesNotContain(
            "\"change_set_id\"",
            Encoding.UTF8.GetString(exported.ToArray()));
        exported.Position = 0;
        ArchiveDomainPortablePackage package =
            await source.Files.ReadAsync(exported);
        Assert.Equal(includeDetails ? 2 : 1, package.FormatMajor);
        if (includeDetails) Assert.False((package with { FormatMajor = 1 }).SupportsVersion());
        if (includeEnhancements)
        {
            Assert.Equal(1, package.FormatMinor);
            Assert.False((package with { FormatMinor = 0 }).SupportsVersion());
        }

        await using PortableContext target = await PortableContext.CreateAsync();
        ArchiveDomainPortablePlan plan = await target.Files.PlanAsync(package);
        Assert.Equal(2, plan.AddCount);
        Assert.Equal(0, plan.ConflictCount);
        ArchiveOperationResult applied =
            await target.Store.ApplyArchiveDomainPortableAsync(
                ApplyRequest(package, plan));

        Assert.Equal(ChangeExecutionStatus.Applied, applied.Status);
        GameAccount importedAccount = Assert.Single(
            await target.Accounts.GetByArchiveIdAsync(plan.TargetArchiveId));
        var reopenedObservation = Assert.Single(await target.Store.GetItemObservationsAsync(importedAccount.Id));
        var reopenedCharacter = Assert.Single(reopenedObservation.Entries);
        if (includeDetails)
        {
            Assert.Equal(3, reopenedCharacter.CharacterDetail?.Artifacts?.Single().SubStats?.Single().Hits);
            Assert.Equal("暴击率", reopenedObservation.CharacterMetadata?.Properties?["20"].Name);
            if (includeEnhancements)
            {
                var talent = Assert.Single(reopenedCharacter.CharacterDetail!.Talents!);
                Assert.True(talent.Enhancement!.IsEnhanced);
                Assert.Equal(0, Assert.Single(talent.AfterEnhancementIndexes!));
            }
        }
        else
        {
            Assert.Null(reopenedCharacter.CharacterDetail);
            Assert.Null(reopenedObservation.CharacterMetadata);
        }
        Assert.Single(await target.Store.GetManualAcquisitionsAsync(
            importedAccount.Id));
        Assert.Equal(
            2,
            (await target.Store.GetManualAcquisitionRevisionsAsync(
                importedAccount.Id)).Count);

        using var reexported = new MemoryStream();
        await target.Files.ExportAsync(
            plan.TargetArchiveId,
            ArchiveDomainDatasetKind.CharacterWeaponHistory,
            reexported,
            TestTime().AddMinutes(4));
        reexported.Position = 0;
        ArchiveDomainPortablePackage roundTripped =
            await target.Files.ReadAsync(reexported);
        ArchiveDomainPortableSemanticComparison semanticComparison =
            ArchiveDomainPortableSemanticComparer.Compare(
                package,
                roundTripped);
        Assert.True(
            semanticComparison.Equivalent,
            string.Join(Environment.NewLine, semanticComparison.Differences));
        Assert.Equal(
            package.Accounts.Single().ManualRevisions
                .Select(item => item.RevisionId),
            roundTripped.Accounts.Single().ManualRevisions
                .Select(item => item.RevisionId));

        ArchiveDomainPortablePlan repeat = await target.Files.PlanAsync(
            package,
            plan.TargetArchiveId);
        Assert.Equal(0, repeat.AddCount);
        Assert.Equal(2, repeat.SkipCount);
        Assert.Equal(
            ChangeExecutionStatus.NoOp,
            (await target.Store.ApplyArchiveDomainPortableAsync(
                ApplyRequest(package, repeat))).Status);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ChallengeDataset_RoundTripsWithoutInventingCompletionTime(bool includeBattle, bool includeStatistics)
    {
        await using PortableContext source = await PortableContext.CreateAsync();
        PlayerArchive archive = await source.AddArchiveAndAccountAsync();
        GameAccount account = Assert.Single(
            await source.Accounts.GetByArchiveIdAsync(archive.Id));
        ChallengeObservation challenge = Challenge(account.Id, includeBattle, includeStatistics);
        Assert.Equal(
            ChangeExecutionStatus.Applied,
            (await source.Store.CommitChallengeObservationsAsync(
                ChallengeRequest([challenge]))).Status);
        using var exported = new MemoryStream();
        await source.Files.ExportAsync(
            archive.Id,
            ArchiveDomainDatasetKind.ChallengeHistory,
            exported,
            TestTime());
        exported.Position = 0;
        ArchiveDomainPortablePackage package =
            await source.Files.ReadAsync(exported);

        await using PortableContext target = await PortableContext.CreateAsync();
        ArchiveDomainPortablePlan plan = await target.Files.PlanAsync(package);
        ArchiveOperationResult result =
            await target.Store.ApplyArchiveDomainPortableAsync(
                ApplyRequest(package, plan));

        Assert.Equal(ChangeExecutionStatus.Applied, result.Status);
        GameAccount imported = Assert.Single(
            await target.Accounts.GetByArchiveIdAsync(plan.TargetArchiveId));
        ChallengeObservation saved = Assert.Single(
            await target.Store.GetChallengeObservationsAsync(imported.Id));
        Assert.Equal(OccurrenceTimeKind.Unknown,
            Assert.Single(Assert.Single(saved.SpiralAbyssFloors).Chambers)
                .CompletedAt.Kind);
        Assert.Equal(challenge.Provenance, saved.Provenance);
        Assert.Equal(includeBattle || includeStatistics ? 2 : 1, package.FormatMajor);
        Assert.Equal(includeBattle || includeStatistics ? 0 : 1, package.FormatMinor);
        if (includeStatistics)
        {
            SpiralAbyssStatistics statistics = Assert.IsType<SpiralAbyssStatistics>(saved.SpiralAbyssStatistics);
            Assert.False((package with { FormatMajor = 1, FormatMinor = 99 }).SupportsVersion());
            Assert.Equal(17, statistics.TotalBattleTimes);
            Assert.Equal(3_000_000_000, Assert.Single(statistics.DamageRank).Value);
            Assert.Single(statistics.RevealRank);
            Assert.Single(statistics.DefeatRank);
            Assert.Single(statistics.TakeDamageRank);
            Assert.Single(statistics.NormalSkillRank);
            Assert.Single(statistics.EnergySkillRank);
        }
        else Assert.Null(saved.SpiralAbyssStatistics);
        Assert.False(ChallengeSeasonCoverage.IsComplete(saved));
        using var markdown = new StringWriter();
        await target.Files.ExportMarkdownAsync(plan.TargetArchiveId,
            ArchiveDomainDatasetKind.ChallengeHistory, markdown);
        Assert.Contains("1 份观察缺少整期明细", markdown.ToString());
        Assert.DoesNotContain(saved.SeasonId, markdown.ToString());
        Assert.DoesNotContain("战斗次数", markdown.ToString());
        Assert.DoesNotContain("3000000000", markdown.ToString());
        var battles = Assert.Single(Assert.Single(saved.SpiralAbyssFloors).Chambers).Battles;
        if (includeBattle)
        {
            SpiralAbyssBattleResult battle = Assert.Single(battles);
            Assert.Equal(1, battle.Half);
            Assert.Equal(OccurrenceTime.At(TestTime(), TimePrecision.Second), battle.CompletedAt);
            Assert.Equal("10000089", Assert.Single(battle.Participants).Id);
            Assert.Equal("Fixture enemy", Assert.Single(battle.Enemies).Name);
        }
        else
        {
            Assert.Empty(battles);
        }

        using var reexported = new MemoryStream();
        await target.Files.ExportAsync(
            plan.TargetArchiveId,
            ArchiveDomainDatasetKind.ChallengeHistory,
            reexported,
            TestTime().AddMinutes(2));
        reexported.Position = 0;
        ArchiveDomainPortablePackage roundTripped =
            await target.Files.ReadAsync(reexported);
        ArchiveDomainPortableSemanticComparison semanticComparison =
            ArchiveDomainPortableSemanticComparer.Compare(
                package,
                roundTripped);
        Assert.True(
            semanticComparison.Equivalent,
            string.Join(Environment.NewLine, semanticComparison.Differences));

        ArchiveDomainPortablePlan repeat = await target.Files.PlanAsync(
            package,
            plan.TargetArchiveId);
        Assert.Equal(0, repeat.AddCount);
        Assert.Equal(1, repeat.SkipCount);
        Assert.Equal(
            ChangeExecutionStatus.NoOp,
            (await target.Store.ApplyArchiveDomainPortableAsync(
                ApplyRequest(package, repeat))).Status);
    }

    [Fact]
    public async Task ChallengeMarkdownIncludesCompleteAbyssProgressAndDoesNotInventMissingBattleTimes()
    {
        await using var source = await PortableContext.CreateAsync();
        var archive = await source.AddArchiveAndAccountAsync();
        var account = Assert.Single(await source.Accounts.GetByArchiveIdAsync(archive.Id));
        var observation = new ChallengeObservation(ChallengeObservationId.New(), account.Id,
            ChallengeMode.SpiralAbyss, "901", null, null, DataCompleteness.Complete,
            [new SpiralAbyssFloorResult(9, DataCompleteness.Complete,
                [new SpiralAbyssChamberResult(1, 2, OccurrenceTime.Unknown,
                    [new SpiralAbyssBattleResult(1, OccurrenceTime.Unknown,
                        [new ChallengeParticipant("10000089", null, null, 90, 5)]),
                     new SpiralAbyssBattleResult(2, OccurrenceTime.Unknown,
                        [new ChallengeParticipant("10000093", null, null, 90, 5)])])])],
            new RecordProvenance(DataOrigin.OfficialApi, new RecordTimestamps(ObservedAt: TestTime())),
            spiralAbyssStatistics: new(17, 1, "9-1", 2,
                damageRank: [new SpiralAbyssRankEntry("10000089", 3_000_000_000, null, 5)]));
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await source.Store.CommitChallengeObservationsAsync(ChallengeRequest([observation]))).Status);
        using var markdown = new StringWriter();
        await source.Files.ExportMarkdownAsync(archive.Id, ArchiveDomainDatasetKind.ChallengeHistory, markdown);
        string text = markdown.ToString();
        Assert.Contains("第 9 层", text);
        Assert.Contains("发生时间未知", text);
        Assert.Contains("战斗次数：17", text);
        Assert.Contains("最强一击：角色 10000089 = 3000000000", text);
        Assert.DoesNotContain("缺少整期明细", text);
    }

    [Fact]
    public async Task ChallengeDataset_CarriesTheaterAndStygianStageDetails()
    {
        await using PortableContext source = await PortableContext.CreateAsync();
        PlayerArchive archive = await source.AddArchiveAndAccountAsync();
        GameAccount account = Assert.Single(
            await source.Accounts.GetByArchiveIdAsync(archive.Id));
        ChallengeObservation theater = Challenge(
            account.Id,
            ChallengeMode.ImaginariumTheater,
            "31",
            [new ChallengeStageResult(
                "1",
                1,
                OccurrenceTime.Unknown,
                [new ChallengeParticipant(
                    "10000093", "闲云", "https://example.invalid/a.png", 90, 5)],
                ["元素战技强化"],
                [new ChallengeEnemy(
                    "深渊法师", 90, "https://example.invalid/e.png")])],
            difficulty: 4,
            medalCount: 9);
        ChallengeObservation stygian = Challenge(
            account.Id,
            ChallengeMode.StygianOnslaught,
            "5269013",
            [new ChallengeStageResult(
                "怪物A",
                60,
                OccurrenceTime.Unknown,
                [new ChallengeParticipant("10000093", null, "side", 90, null)],
                [],
                [new ChallengeEnemy("怪物A", 90, "monster")])],
            difficulty: 6,
            medalCount: null);
        Assert.Equal(
            ChangeExecutionStatus.Applied,
            (await source.Store.CommitChallengeObservationsAsync(
                ChallengeRequest([theater, stygian]))).Status);

        using var exported = new MemoryStream();
        await source.Files.ExportAsync(
            archive.Id,
            ArchiveDomainDatasetKind.ChallengeHistory,
            exported,
            TestTime());
        exported.Position = 0;
        ArchiveDomainPortablePackage package =
            await source.Files.ReadAsync(exported);

        Assert.Equal(1, package.FormatMinor);
        ArchiveDomainPortableAccount exportedAccount =
            Assert.Single(package.Accounts);
        Assert.Equal(2, exportedAccount.ChallengeObservations.Count);
        ChallengeObservation exportedTheater =
            Assert.Single(exportedAccount.ChallengeObservations,
                item => item.Mode == ChallengeMode.ImaginariumTheater);
        ChallengeStageResult theaterStage = Assert.Single(
            exportedTheater.Stages);
        Assert.Equal("闲云", Assert.Single(theaterStage.Participants).Name);
        Assert.Equal(["元素战技强化"], theaterStage.Buffs);
        Assert.Equal(9, exportedTheater.MedalCount);
        Assert.Equal(4, exportedTheater.Difficulty);

        await using PortableContext target = await PortableContext.CreateAsync();
        ArchiveDomainPortablePlan plan = await target.Files.PlanAsync(package);
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await target.Store.ApplyArchiveDomainPortableAsync(
                ApplyRequest(package, plan))).Status);
        GameAccount imported = Assert.Single(
            await target.Accounts.GetByArchiveIdAsync(plan.TargetArchiveId));
        ChallengeObservation importedStygian = Assert.Single(
            await target.Store.GetChallengeObservationsAsync(imported.Id),
            item => item.Mode == ChallengeMode.StygianOnslaught);
        Assert.Equal(60, Assert.Single(importedStygian.Stages).Score);
        Assert.Equal("怪物A", Assert.Single(
            importedStygian.Stages[0].Enemies).Name);

        using var legacy = new StringWriter();
        await target.Files.ExportMarkdownAsync(plan.TargetArchiveId,
            ArchiveDomainDatasetKind.ChallengeHistory, legacy);
        Assert.Contains("2 份观察缺少整期明细", legacy.ToString());
        Assert.DoesNotContain("闲云", legacy.ToString());
        Assert.DoesNotContain("怪物A", legacy.ToString());

        var complete = new ChallengeObservation(ChallengeObservationId.New(), account.Id,
            theater.Mode, theater.SeasonId, theater.PeriodStart, theater.PeriodEnd, DataCompleteness.Complete,
            [], new RecordProvenance(DataOrigin.OfficialApi,
                new RecordTimestamps(ObservedAt: TestTime().AddSeconds(1)), new DataSourceReference("miyoushe")),
            [theaterStage], difficulty: 4, medalCount: 1,
            theaterStatistics: new(maxRoundId: 1, tarotFinishedCount: 0, medalRounds: [1]));
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await source.Store.CommitChallengeObservationsAsync(ChallengeRequest([complete]))).Status);
        using var markdown = new StringWriter();
        await source.Files.ExportMarkdownAsync(
            archive.Id,
            ArchiveDomainDatasetKind.ChallengeHistory,
            markdown);
        string text = markdown.ToString();
        Assert.Contains(complete.ObservationId.ToString(), text);
        Assert.DoesNotContain(theater.ObservationId.ToString(), text);
        Assert.DoesNotContain(stygian.ObservationId.ToString(), text);
        Assert.Contains("ImaginariumTheater", text);
        Assert.Contains("闲云", text);
        Assert.Contains("元素战技强化", text);
        Assert.Contains("深渊法师", text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheaterDetailsRoundTripPortableAndReadableExport(bool complete)
    {
        await using PortableContext source = await PortableContext.CreateAsync();
        var archive = await source.AddArchiveAndAccountAsync();
        var account = Assert.Single(await source.Accounts.GetByArchiveIdAsync(archive.Id));
        var expected = complete
            ? TheaterBuffFixture.Observation(account.Id,
                (await TheaterBuffFixture.ReadAsync(TheaterDetailFixture.Response)).Snapshot!)
            : new ChallengeObservation(ChallengeObservationId.New(), account.Id,
                ChallengeMode.ImaginariumTheater, "37", null, null, DataCompleteness.Partial, [],
                new RecordProvenance(DataOrigin.OfficialApi, new RecordTimestamps(ObservedAt: TestTime())),
                [new ChallengeStageResult("11", 1, OccurrenceTime.At(TestTime(), TimePrecision.Second),
                    [new ChallengeParticipant("10000089", "合成试用角色", null, 80, 5, ChallengeParticipantOrigin.Trial)],
                    ["合成增益"], [], new TheaterRoundDetails(true, 1))],
                4, 3, theaterStatistics: TheaterDetailFixture.Statistics());
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await source.Store.CommitChallengeObservationsAsync(ChallengeRequest([expected]))).Status);
        using var file = new MemoryStream();
        await source.Files.ExportAsync(archive.Id, ArchiveDomainDatasetKind.ChallengeHistory, file, TestTime());
        file.Position = 0;
        var package = await source.Files.ReadAsync(file);
        Assert.Equal(2, package.FormatMajor);
        Assert.Equal(1, package.FormatMinor);
        Assert.False((package with { FormatMajor = 2, FormatMinor = 0 }).SupportsVersion());
        Assert.False((package with { FormatMajor = 1, FormatMinor = 99 }).SupportsVersion());
        await using PortableContext target = await PortableContext.CreateAsync();
        var plan = await target.Files.PlanAsync(package);
        Assert.Equal(ChangeExecutionStatus.Applied,
            (await target.Store.ApplyArchiveDomainPortableAsync(ApplyRequest(package, plan))).Status);
        var imported = Assert.Single(await target.Accounts.GetByArchiveIdAsync(plan.TargetArchiveId));
        var actual = Assert.Single(await target.Store.GetChallengeObservationsAsync(imported.Id));
        Assert.Equal(expected.TheaterStatistics!.TotalUseTime, actual.TheaterStatistics!.TotalUseTime);
        Assert.Equal("3000000000", actual.TheaterStatistics.MaxDamage!.Value);
        Assert.Contains(actual.Stages.SelectMany(stage => stage.Participants),
            participant => participant.Origin == ChallengeParticipantOrigin.Trial);
        Assert.Contains(actual.Stages, stage => stage.TheaterRound?.IsTarot == true);
        Assert.Equal(complete, ChallengeSeasonCoverage.IsComplete(actual));
        using var second = new MemoryStream();
        await target.Files.ExportAsync(plan.TargetArchiveId, ArchiveDomainDatasetKind.ChallengeHistory, second, TestTime());
        second.Position = 0;
        Assert.True(ArchiveDomainPortableSemanticComparer.Compare(package, await target.Files.ReadAsync(second)).Equivalent);
        Assert.Equal(0, (await target.Files.PlanAsync(package, plan.TargetArchiveId)).AddCount);
        using var markdown = new StringWriter();
        await target.Files.ExportMarkdownAsync(plan.TargetArchiveId, ArchiveDomainDatasetKind.ChallengeHistory, markdown);
        if (!complete)
        {
            Assert.Contains("1 份观察缺少整期明细", markdown.ToString());
            Assert.DoesNotContain("演出总时长", markdown.ToString());
            Assert.DoesNotContain("3000000000", markdown.ToString());
            return;
        }
        Assert.Contains("演出总时长：90761 秒", markdown.ToString());
        Assert.Contains("3000000000", markdown.ToString());
        Assert.Contains("试用", markdown.ToString());
        Assert.Contains("助演", markdown.ToString());
        Assert.Contains("塔罗标记：True", markdown.ToString());
    }

    [Fact]
    public async Task Apply_WhenTargetChangesAfterPlan_RollsBackNewParents()
    {
        await using PortableContext source = await PortableContext.CreateAsync();
        PlayerArchive archive = await source.AddArchiveAndAccountAsync();
        GameAccount account = Assert.Single(
            await source.Accounts.GetByArchiveIdAsync(archive.Id));
        ItemStateObservation observation = CharacterObservation(account.Id);
        await source.Store.CommitItemObservationsAsync(ItemRequest([observation]));
        using var stream = new MemoryStream();
        await source.Files.ExportAsync(
            archive.Id,
            ArchiveDomainDatasetKind.CharacterWeaponHistory,
            stream,
            TestTime());
        stream.Position = 0;
        ArchiveDomainPortablePackage package = await source.Files.ReadAsync(stream);

        await using PortableContext target = await PortableContext.CreateAsync();
        ArchiveDomainPortablePlan plan = await target.Files.PlanAsync(package);
        ArchiveDomainPortablePlan stale = plan with { AddCount = 0, SkipCount = 1 };
        ArchiveOperationResult result =
            await target.Store.ApplyArchiveDomainPortableAsync(
                ApplyRequest(package, stale));

        Assert.Equal(ChangeExecutionStatus.Conflict, result.Status);
        Assert.Null(await target.Archives.GetByIdAsync(plan.TargetArchiveId));
        Assert.Empty(await target.Accounts.GetByArchiveIdAsync(
            plan.TargetArchiveId));
    }

    [Fact]
    public async Task Read_RejectsFutureMajorAndTamperedContent()
    {
        await using PortableContext context = await PortableContext.CreateAsync();
        PlayerArchive archive = await context.AddArchiveAndAccountAsync();
        using var stream = new MemoryStream();
        await context.Files.ExportAsync(
            archive.Id,
            ArchiveDomainDatasetKind.CharacterWeaponHistory,
            stream,
            TestTime());
        string json = Encoding.UTF8.GetString(stream.ToArray());

        string future = json.Replace(
            "\"format_major\": 1",
            "\"format_major\": 2",
            StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            context.Files.ReadAsync(new MemoryStream(
                Encoding.UTF8.GetBytes(future))));
        string tampered = json.Replace(
            "800000001",
            "800000002",
            StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            context.Files.ReadAsync(new MemoryStream(
                Encoding.UTF8.GetBytes(tampered))));
    }

    private static ArchiveDomainPortableApplyRequest ApplyRequest(
        ArchiveDomainPortablePackage package,
        ArchiveDomainPortablePlan plan) =>
        new(
            OperationId.New(),
            package,
            plan,
            TestTime().AddMinutes(1),
            "import Portable domain history");

    private static ItemObservationCommitRequest ItemRequest(
        IEnumerable<ItemStateObservation> observations) =>
        new(
            OperationId.New(),
            DataChangeOperationKind.Refresh,
            DataOrigin.OfficialApi,
            "save item state",
            TestTime(),
            TestTime().AddSeconds(1),
            observations);

    private static ManualAcquisitionCommitRequest ManualRequest(
        ManualAcquisition acquisition) =>
        new(
            OperationId.New(),
            DataChangeOperationKind.Import,
            "save manual acquisition",
            TestTime(),
            TestTime().AddSeconds(1),
            [new ManualAcquisitionMutation(
                acquisition.AcquisitionId,
                acquisition.GameAccountId,
                acquisition)]);

    private static ChallengeObservationCommitRequest ChallengeRequest(
        IEnumerable<ChallengeObservation> observations) =>
        new(
            OperationId.New(),
            DataChangeOperationKind.Refresh,
            DataOrigin.OfficialApi,
            "save challenge observation",
            TestTime(),
            TestTime().AddSeconds(1),
            observations);

    private static ItemStateObservation CharacterObservation(Guid accountId, bool includeDetails = false, bool includeEnhancements = false) =>
        new(
            ItemObservationId.New(),
            accountId,
            InventoryItemKind.Character,
            DataCompleteness.Complete,
            [new InventoryStateEntry(
                InventoryItemKind.Character,
                "CHAR_10000089",
                null,
                1,
                90,
                2,
                InventoryFieldCoverage.Quantity |
                    InventoryFieldCoverage.Level |
                    InventoryFieldCoverage.Progression,
                DataCompleteness.Complete,
                includeDetails ? new CharacterDetail(
                    "Fixture", "Hydro", 5, 10, 6, null, null, null, null, null, null, null,
                    [], includeEnhancements
                        ? [new(2, 1, 10, "Fixture talent", null, true, null, null, new(true, true, "Enhanced"), [], [0])]
                        : [], [], [], [], [],
                    [new CharacterArtifact(15001, 1, "花", "Fixture relic", null, 5, 20, null, null,
                        [new CharacterArtifactStat(20, "10.5%", 3)])],
                    [], null, null, null) : null)],
            new RecordProvenance(
                DataOrigin.OfficialApi,
                new RecordTimestamps(
                    ObservedAt: TestTime(),
                    FetchedAt: TestTime().AddSeconds(1)),
                new DataSourceReference(
                    "miyoushe",
                    sourceSnapshotId: "snapshot-1"),
                AcquisitionBatchId.New()),
            includeDetails ? new CharacterResponseMetadata(
                new Dictionary<string, CharacterPropertyMetadata> { ["20"] = new(20, "暴击率", null, null) },
                null, null, null, null) : null);

    private static ManualAcquisition Manual(Guid accountId) =>
        new(
            ManualAcquisitionId.New(),
            accountId,
            InventoryItemKind.Character,
            "CHAR_10000089",
            OccurrenceTime.Within(
                new DateTimeOffset(2026, 10, 12, 0, 0, 0,
                    TimeSpan.FromHours(8)),
                new DateTimeOffset(2026, 10, 19, 0, 0, 0,
                    TimeSpan.FromHours(8)),
                TimePrecision.Week),
            ManualAcquisitionReason.EventSelection,
            "砺行修远",
            new RecordProvenance(DataOrigin.UserEntered));

    private static ChallengeObservation Challenge(Guid accountId, bool includeBattle, bool includeStatistics = false) =>
        new(
            ChallengeObservationId.New(),
            accountId,
            ChallengeMode.SpiralAbyss,
            "2026-10-upper",
            TestTime().AddDays(-2),
            TestTime().AddDays(14),
            DataCompleteness.Partial,
            [new SpiralAbyssFloorResult(
                12,
                DataCompleteness.Partial,
                [new SpiralAbyssChamberResult(
                    1,
                    3,
                    OccurrenceTime.Unknown,
                    includeBattle
                        ? [new SpiralAbyssBattleResult(1, OccurrenceTime.At(TestTime(), TimePrecision.Second),
                            [new ChallengeParticipant("10000089", null, null, 90, 5)],
                            [new ChallengeEnemy("Fixture enemy", 99, null)])]
                        : [])])],
            new RecordProvenance(
                DataOrigin.OfficialApi,
                new RecordTimestamps(ObservedAt: TestTime()),
                new DataSourceReference(
                    "miyoushe",
                    sourceRecordId: "abyss-2026-10-upper")),
            spiralAbyssStatistics: includeStatistics ? new SpiralAbyssStatistics(17, 12, "12-3", 34,
                    [new SpiralAbyssRankEntry("10000089", 12, null, 5)],
                    [new SpiralAbyssRankEntry("10000089", 27, null, 5)],
                    [new SpiralAbyssRankEntry("10000089", 3_000_000_000, null, 5)],
                    [new SpiralAbyssRankEntry("10000089", 999, null, 5)],
                    [new SpiralAbyssRankEntry("10000089", 24, null, 5)],
                    [new SpiralAbyssRankEntry("10000089", 8, null, 5)]) : null);

    private static ChallengeObservation Challenge(
        Guid accountId,
        ChallengeMode mode,
        string seasonId,
        IReadOnlyList<ChallengeStageResult> stages,
        int? difficulty,
        int? medalCount) =>
        new(
            ChallengeObservationId.New(),
            accountId,
            mode,
            seasonId,
            TestTime().AddDays(-2),
            TestTime().AddDays(14),
            DataCompleteness.Partial,
            [],
            new RecordProvenance(
                DataOrigin.OfficialApi,
                new RecordTimestamps(ObservedAt: TestTime()),
                new DataSourceReference("miyoushe", sourceRecordId: seasonId)),
            stages,
            difficulty,
            medalCount);

    private static DateTimeOffset TestTime() =>
        new(2026, 10, 18, 10, 0, 0, TimeSpan.FromHours(8));

    private sealed class PortableContext : IAsyncDisposable
    {
        private readonly string directory;

        private PortableContext(string directory, FurinaDatabase database)
        {
            this.directory = directory;
            Database = database;
            Archives = new SqlitePlayerArchiveRepository(database);
            Accounts = new SqliteGameAccountRepository(database);
            Store = new SqliteGachaAtomicChangeStore(database);
            Files = new ArchiveDomainPortableFileService(
                Archives,
                Accounts,
                Store);
        }

        public FurinaDatabase Database { get; }
        public SqlitePlayerArchiveRepository Archives { get; }
        public SqliteGameAccountRepository Accounts { get; }
        public SqliteGachaAtomicChangeStore Store { get; }
        public ArchiveDomainPortableFileService Files { get; }

        public static async Task<PortableContext> CreateAsync()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "FurinaChronicleTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var database = new FurinaDatabase(new SqliteDatabaseOptions(
                Path.Combine(directory, "portable.db3")));
            await database.InitializeAsync();
            return new PortableContext(directory, database);
        }

        public async Task<PlayerArchive> AddArchiveAndAccountAsync()
        {
            DateTimeOffset now = TestTime();
            var archive = new PlayerArchive(
                Guid.NewGuid(),
                "测试档案",
                now,
                now);
            await Archives.AddAsync(archive);
            GameRoleNaturalIdentity natural =
                GenshinGameRoleIdentity.Create(
                    "800000001",
                    GameServerRegion.Asia);
            var identity = new GameRoleIdentity(
                GameRoleIdentityId.FromNaturalIdentity(natural),
                natural);
            var account = new GameAccount(
                Guid.NewGuid(),
                archive.Id,
                "800000001",
                GameServerRegion.Asia,
                "测试账号",
                false,
                now,
                now,
                identity);
            await Accounts.AddAsync(account);
            return archive;
        }

        public async ValueTask DisposeAsync()
        {
            await Database.DisposeAsync();
            Directory.Delete(directory, recursive: true);
        }
    }
}
