// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Runtime.CompilerServices;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.HistoryDomains;

internal sealed class SyntheticArchiveSnapshot(
    ArchiveCatalog catalog,
    ArchivePortableSettings settings,
    DateTimeOffset generatedAt) : IArchiveExportSnapshot
{
    private readonly Dictionary<Guid, List<GachaRecord>> gacha = [];
    private readonly Dictionary<Guid, List<GachaRevisionItem>> gachaRevisions = [];
    private readonly Dictionary<Guid, List<ItemStateObservation>> observations = [];
    private readonly Dictionary<Guid, List<ManualAcquisitionState>> acquisitions = [];
    private readonly Dictionary<Guid, List<ManualAcquisitionRevisionItem>>
        acquisitionRevisions = [];
    private readonly Dictionary<Guid, List<ChallengeObservation>> challenges = [];
    private readonly Dictionary<Guid, List<DiaryMonth>> diary = [];
    private readonly Dictionary<Guid, List<AchievementRecord>> achievements = [];
    private readonly Dictionary<Guid, List<ArchiveBagSnapshot>> bags = [];

    public DateTimeOffset GeneratedAt { get; } = generatedAt;

    public ArchiveExportScope Scope { get; } = ArchiveExportScope.All();

    public ArchiveCatalog Catalog { get; } = catalog;

    public ArchivePortableSettings Settings { get; } = settings;

    public static SyntheticArchiveSnapshot Create(string origin)
    {
        bool android = origin == "android";
        int baseId = android ? 0x100000 : 0;
        DateTimeOffset created = new(
            2026,
            10,
            android ? 2 : 1,
            8,
            0,
            0,
            TimeSpan.FromHours(8));
        DateTimeOffset observed = new(
            2026,
            10,
            android ? 22 : 20,
            20,
            30,
            0,
            TimeSpan.FromHours(8));
        Guid mainArchive = Id(baseId + 0x0101);
        Guid copyArchive = Id(baseId + 0x0102);
        Guid emptyArchive = Id(baseId + 0x0103);
        Guid unresolvedArchive = Id(baseId + 0x0104);
        Guid mainAccount = Id(baseId + 0x0201);
        Guid copyAccount = Id(baseId + 0x0202);
        Guid emptyAccount = Id(baseId + 0x0203);
        Guid unresolvedAccount = Id(baseId + 0x0204);
        string uid = android ? "800000101" : "800000001";
        string otherUid = android ? "800000102" : "800000002";
        GameRoleIdentity shared = GenshinGameRoleIdentity.CreateIdentity(
            uid,
            GameServerRegion.Asia);
        GameRoleIdentity other = GenshinGameRoleIdentity.CreateIdentity(
            otherUid,
            GameServerRegion.Asia);

        var snapshot = new SyntheticArchiveSnapshot(
            new ArchiveCatalog(
                [Identity(shared), Identity(other)],
                [
                    new ArchiveCatalogArchive(
                        mainArchive,
                        android ? "Android 主档案" : "Windows 主档案",
                        created,
                        created.AddDays(20),
                        [
                            Account(
                                mainAccount,
                                shared,
                                android ? "Android 旅行者" : "Windows 旅行者",
                                created),
                            Account(emptyAccount, other, "空账号", created),
                        ]),
                    new ArchiveCatalogArchive(
                        copyArchive,
                        "同 UID 独立副本",
                        created.AddMinutes(1),
                        created.AddDays(20),
                        [Account(copyAccount, shared, "旅行者副本", created)]),
                    new ArchiveCatalogArchive(
                        emptyArchive,
                        "空档案",
                        created.AddMinutes(2),
                        created.AddMinutes(2),
                        []),
                    new ArchiveCatalogArchive(
                        unresolvedArchive,
                        "待修复",
                        created.AddMinutes(3),
                        created.AddDays(1),
                        [new ArchiveCatalogAccount(
                            unresolvedAccount,
                            null,
                            "未解析账号",
                            "placeholder",
                            GameServerRegion.Unknown,
                            true,
                            "phase8c6_synthetic_unresolved",
                            created,
                            created.AddDays(1))]),
                ]),
            new ArchivePortableSettings(
                true,
                [
                    new ArchivePortableArchiveSetting(mainArchive, 3),
                    new ArchivePortableArchiveSetting(copyArchive, 5),
                    new ArchivePortableArchiveSetting(emptyArchive, 0),
                    new ArchivePortableArchiveSetting(unresolvedArchive, 9),
                ]),
            created);

        string firstExternalId = android
            ? "8100000000000000001"
            : "8000000000000000001";
        string secondExternalId = android
            ? "8100000000000000002"
            : "8000000000000000002";
        GachaRecord current = Gacha(
            mainAccount,
            firstExternalId,
            android ? "纳西妲" : "芙宁娜",
            observed,
            android ? "10000073" : "10000089");
        // The two systems can return the same decimal ID for unrelated records.
        var ode = new GachaRecord(mainAccount,
            GachaSystems.RecordId(GachaSystem.Ode, firstExternalId), "合成活动装扮", 5,
            observed.AddSeconds(1))
        {
            ItemId = android ? "502" : "501",
            ItemType = "装扮",
            GachaType = "20022",
            UigfGachaType = "2000",
            ScheduleId = android ? "72" : "53",
            IsUp = 1,
            Provenance = new RecordProvenance(DataOrigin.FurinaImport,
                new RecordTimestamps(ImportedAt: observed.AddMinutes(1)),
                new DataSourceReference("phase8c6-synthetic", sourceRecordId: firstExternalId)),
        };
        snapshot.gacha[mainAccount] = [current, ode];
        snapshot.gachaRevisions[mainAccount] =
        [
            new GachaRevisionItem(
                Id(baseId + 0x0301),
                Id(baseId + 0x0302),
                new GachaFactReference(mainAccount, firstExternalId),
                EntityChangeKind.Update,
                new FactVersion(1),
                new FactVersion(2),
                current with { ItemName = "修订前名称" },
                current,
                observed.AddMinutes(1)),
            new GachaRevisionItem(
                Id(baseId + 0x0303), Id(baseId + 0x0304),
                new GachaFactReference(mainAccount, ode.ExternalRecordId),
                EntityChangeKind.Update, new FactVersion(1), new FactVersion(2),
                ode with { ScheduleId = android ? "71" : "52", IsUp = 0 },
                ode, observed.AddMinutes(2)),
        ];
        snapshot.gacha[copyAccount] =
        [
            Gacha(
                copyAccount,
                secondExternalId,
                android ? "钟离" : "那维莱特",
                observed.AddMinutes(2),
                android ? "10000030" : "10000087"),
        ];
        snapshot.gacha[unresolvedAccount] =
        [
            new GachaRecord(
                unresolvedAccount,
                $"incomplete-{origin}-0001",
                "历史未知物品",
                5,
                observed.AddMinutes(3))
            {
                GachaType = "301",
                Provenance = new RecordProvenance(
                    DataOrigin.FurinaImport,
                    new RecordTimestamps(
                        ImportedAt: observed.AddMinutes(4))),
            },
        ];

        snapshot.observations[mainAccount] =
        [
            Observation(mainAccount, baseId + 0x0401, 1, observed),
            Observation(
                mainAccount,
                baseId + 0x0402,
                2,
                observed.AddHours(1)),
            Observation(
                mainAccount,
                baseId + 0x0403,
                1,
                observed.AddHours(2)),
        ];

        OccurrenceTime acquisitionTime = OccurrenceTime.Within(
            new DateTimeOffset(
                2026,
                10,
                19,
                0,
                0,
                0,
                TimeSpan.FromHours(8)),
            new DateTimeOffset(
                2026,
                10,
                26,
                0,
                0,
                0,
                TimeSpan.FromHours(8)),
            TimePrecision.Week);
        var acquisition = new ManualAcquisition(
            new ManualAcquisitionId(Id(baseId + 0x0501)),
            mainAccount,
            InventoryItemKind.Character,
            android ? "CHAR_ANDROID_SYNTHETIC" : "CHAR_10000089",
            acquisitionTime,
            ManualAcquisitionReason.EventSelection,
            "Phase 8C.6 合成活动",
            new RecordProvenance(
                DataOrigin.UserEntered,
                new RecordTimestamps(ImportedAt: observed)));
        snapshot.acquisitions[mainAccount] =
        [
            new ManualAcquisitionState(
                acquisition,
                new FactVersion(2),
                mainArchive),
        ];
        snapshot.acquisitionRevisions[mainAccount] =
        [
            new ManualAcquisitionRevisionItem(
                Id(baseId + 0x0502),
                Id(baseId + 0x0503),
                EntityChangeKind.Update,
                new FactVersion(1),
                new FactVersion(2),
                new ManualAcquisition(
                    acquisition.AcquisitionId,
                    acquisition.GameAccountId,
                    acquisition.Kind,
                    acquisition.TypeId,
                    acquisition.OccurredAt,
                    acquisition.Reason,
                    "修订前",
                    acquisition.Provenance),
                acquisition,
                observed.AddMinutes(5)),
        ];
        snapshot.challenges[mainAccount] =
        [
            new ChallengeObservation(
                new ChallengeObservationId(Id(baseId + 0x0601)),
                mainAccount,
                ChallengeMode.SpiralAbyss,
                android ? "2026-10-Android" : "2026-10-Windows",
                observed.AddDays(-15),
                observed.AddDays(1),
                DataCompleteness.Partial,
                [new SpiralAbyssFloorResult(
                    12,
                    DataCompleteness.Partial,
                    [new SpiralAbyssChamberResult(
                        1,
                        3,
                        OccurrenceTime.Unknown)])],
                new RecordProvenance(
                    DataOrigin.OfficialApi,
                    new RecordTimestamps(
                        ObservedAt: observed,
                        FetchedAt: observed.AddSeconds(2)),
                    new DataSourceReference(
                        "phase8c6-synthetic",
                        sourceSnapshotId: $"challenge-{origin}"))),
            .. CompleteChallenges(mainAccount, baseId, origin, observed),
        ];
        var reward = new DiaryEntry(DiaryCurrency.Mora, 3, "地脉之花", 60000, observed.DateTime);
        snapshot.diary[mainAccount] =
        [
            new DiaryMonth(2026, 10, DateOnly.FromDateTime(observed.DateTime),
                new(10, 125000), new(20, 100000), new(10, 125000), new(0, 0), 1, -50, 25,
                [new(1, "每日委托", 10, 100)],
                [new(DiaryCurrency.Primogems, 1, "每日委托", 10, observed.DateTime),
                    reward, reward, reward with { Action = "探索奖励", Amount = 5000 }],
                observed.AddTicks(7)),
            DiaryMonth.FromStarward(2026, 9, new(30, 0), new(15, 0), 1, 100, 0,
                [new(6, "探索", 30, 100)],
                [new(DiaryCurrency.Primogems, 6, "探索奖励", 30, observed.DateTime.AddMonths(-1))],
                observed.AddHours(1)),
        ];
        snapshot.achievements[mainAccount] =
        [
            new(84575, 1, AchievementStatus.RewardTaken, observed.AddDays(-1), observed, DataOrigin.StandardImport),
            new(84576, 1, AchievementStatus.Finished, null, observed, DataOrigin.UserEntered),
            new(84577, 1, AchievementStatus.Finished, observed.AddHours(-1), observed, DataOrigin.LocalCollector,
                CollectorVersion: "0.1.0", GameVersion: "6.0.0"),
        ];
        snapshot.achievements[copyAccount] =
        [
            new(84575, 0, AchievementStatus.Unfinished, null, observed, DataOrigin.StandardImport),
        ];

        var materials = BagMaterials.Scope.DeclaredItemIds
            .Select((item, index) => new ArchiveBagQuantity(item.Value, 11 + index * 200)).ToArray();
        var scope = materials.Select(item => item.ItemId).ToArray();
        var later = observed.AddHours(1);
        snapshot.bags[mainAccount] =
        [
            new(Id(baseId + 0x0701), BagItemCategory.Material, scope, DataOrigin.LocalCollector,
                DataCompleteness.Complete, observed, observed.AddSeconds(1), materials),
            new(Id(baseId + 0x0702), BagItemCategory.Material, scope, DataOrigin.LocalCollector,
                DataCompleteness.Partial, later, later.AddSeconds(1),
                materials.Take(7).Select(item => item with { Quantity = item.Quantity + 7 }).ToArray()),
        ];
        return snapshot;
    }

    private static ChallengeObservation[] CompleteChallenges(
        Guid account, int baseId, string origin, DateTimeOffset observed)
    {
        var player = new ChallengeParticipant("10000089", "芙宁娜", null, 90, 5,
            ChallengeParticipantOrigin.Owned, constellation: 2);
        var support = new ChallengeParticipant("10000073", "纳西妲", null, 90, 5,
            ChallengeParticipantOrigin.Support);
        OccurrenceTime battleTime = OccurrenceTime.At(observed.AddMinutes(-12), TimePrecision.Minute);
        OccurrenceTime completed = OccurrenceTime.At(observed.AddMinutes(-10), TimePrecision.Second);
        DateTimeOffset start = observed.AddDays(-5);
        DateTimeOffset end = observed.AddDays(8);
        RecordProvenance Source(ChallengeMode mode) => new(DataOrigin.OfficialApi,
            new RecordTimestamps(ObservedAt: observed, FetchedAt: observed.AddSeconds(2)),
            new DataSourceReference("phase8c6-synthetic", sourceSnapshotId: $"{mode}-{origin}"));

        ChallengeStageResult[] StygianStages(int firstSeconds, ChallengeParticipant participant) =>
            Enumerable.Range(0, 3).Select(index =>
            {
                string monster = (501 + index).ToString(CultureInfo.InvariantCulture);
                return new ChallengeStageResult(monster, firstSeconds + index, completed, [participant],
                    enemies: [new($"合成敌人 {monster}", 100, null)],
                    stygianDetails: new StygianStageDetails(monsterId: monster));
            }).ToArray();

        // The detailed portions cover the actual progress, not every possible floor or act.
        return
        [
            new ChallengeObservation(new(Id(baseId + 0x0602)), account, ChallengeMode.SpiralAbyss,
                $"abyss-{origin}", start, end, DataCompleteness.Complete,
                [new SpiralAbyssFloorResult(11, DataCompleteness.Complete,
                    [new SpiralAbyssChamberResult(1, 3, completed,
                        [new(1, battleTime, [player]), new(2, completed, [support])])])],
                Source(ChallengeMode.SpiralAbyss),
                spiralAbyssStatistics: new(2, 2, "11-1", 21, isJustSkippedFloor: false, skippedFloor: "10-3")),
            new ChallengeObservation(new(Id(baseId + 0x0603)), account, ChallengeMode.ImaginariumTheater,
                $"theater-{origin}", start, end, DataCompleteness.Complete, [],
                Source(ChallengeMode.ImaginariumTheater),
                stages:
                [
                    new("1", 1, battleTime, [player]),
                    new("tarot:1:2", 0, completed, [support], theaterRound: new(true, 2)),
                ], difficulty: 3, medalCount: 1,
                theaterStatistics: new(maxRoundId: 1, tarotFinishedCount: 1, medalRounds: [1])),
            new ChallengeObservation(new(Id(baseId + 0x0604)), account, ChallengeMode.StygianOnslaught,
                $"stygian-{origin}", start, end, DataCompleteness.Complete, [],
                Source(ChallengeMode.StygianOnslaught), stages: StygianStages(40, player),
                stygianStatistics: new(new(true, 5, 123), new(true, 4, 153)),
                multiplayerStages: StygianStages(50, support)),
        ];
    }

    public IAsyncEnumerable<GachaRecord> ReadGachaRecordsAsync(
        Guid accountReference,
        CancellationToken cancellationToken = default) =>
        ReadAsync(gacha, accountReference, cancellationToken);

    public IAsyncEnumerable<GachaRevisionItem> ReadGachaRevisionsAsync(
        Guid accountReference,
        CancellationToken cancellationToken = default) =>
        ReadAsync(gachaRevisions, accountReference, cancellationToken);

    public IAsyncEnumerable<ItemStateObservation> ReadItemObservationsAsync(
        Guid accountReference,
        CancellationToken cancellationToken = default) =>
        ReadAsync(observations, accountReference, cancellationToken);

    public IAsyncEnumerable<ManualAcquisitionState> ReadManualAcquisitionsAsync(
        Guid accountReference,
        CancellationToken cancellationToken = default) =>
        ReadAsync(acquisitions, accountReference, cancellationToken);

    public IAsyncEnumerable<ManualAcquisitionRevisionItem>
        ReadManualAcquisitionRevisionsAsync(
            Guid accountReference,
            CancellationToken cancellationToken = default) =>
        ReadAsync(acquisitionRevisions, accountReference, cancellationToken);

    public IAsyncEnumerable<ChallengeObservation> ReadChallengeObservationsAsync(
        Guid accountReference,
        CancellationToken cancellationToken = default) =>
        ReadAsync(challenges, accountReference, cancellationToken);

    public IAsyncEnumerable<DiaryMonth> ReadDiaryMonthsAsync(
        Guid accountReference, CancellationToken cancellationToken = default) =>
        ReadAsync(diary, accountReference, cancellationToken);

    public IAsyncEnumerable<ArchiveBagSnapshot> ReadBagSnapshotsAsync(
        Guid accountReference, CancellationToken cancellationToken = default) =>
        ReadAsync(bags, accountReference, cancellationToken);

    public IAsyncEnumerable<AchievementRecord> ReadAchievementsAsync(
        Guid accountReference, CancellationToken cancellationToken = default) =>
        ReadAsync(achievements, accountReference, cancellationToken);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static async IAsyncEnumerable<T> ReadAsync<T>(
        IReadOnlyDictionary<Guid, List<T>> source,
        Guid accountReference,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (T value in source.GetValueOrDefault(accountReference) ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return value;
            await Task.Yield();
        }
    }

    private static ArchiveCatalogRoleIdentity Identity(
        GameRoleIdentity identity) => new(
        identity.Id.Value,
        identity.Id.Value,
        identity.NaturalIdentity);

    private static ArchiveCatalogAccount Account(
        Guid reference,
        GameRoleIdentity identity,
        string displayName,
        DateTimeOffset created) => new(
        reference,
        identity.Id.Value,
        displayName,
        identity.NaturalIdentity.Uid,
        GameServerRegion.Asia,
        false,
        null,
        created,
        created.AddDays(20));

    private static GachaRecord Gacha(
        Guid account,
        string externalId,
        string name,
        DateTimeOffset time,
        string itemId) => new(
        account,
        externalId,
        name,
        5,
        time)
    {
        ItemId = itemId,
        ItemType = "Character",
        GachaType = "301",
        UigfGachaType = "301",
        Provenance = new RecordProvenance(
            DataOrigin.StandardImport,
            new RecordTimestamps(ImportedAt: time.AddMinutes(1)),
            new DataSourceReference(
                "uigf",
                sourceRecordId: externalId)),
    };

    private static ItemStateObservation Observation(
        Guid account,
        int id,
        int progression,
        DateTimeOffset observedAt) => new(
        new ItemObservationId(Id(id)),
        account,
        InventoryItemKind.Character,
        DataCompleteness.Complete,
        [new InventoryStateEntry(
            InventoryItemKind.Character,
            "CHAR_PHASE8C6",
            null,
            1,
            90,
            progression,
            InventoryFieldCoverage.Quantity |
                InventoryFieldCoverage.Level |
                InventoryFieldCoverage.Progression,
            DataCompleteness.Complete)],
        new RecordProvenance(
            DataOrigin.OfficialApi,
            new RecordTimestamps(
                ObservedAt: observedAt,
                FetchedAt: observedAt.AddSeconds(1)),
            new DataSourceReference(
                "phase8c6-synthetic",
                sourceSnapshotId: $"item-{id}")));

    private static Guid Id(int suffix) =>
        Guid.Parse($"00000000-0000-0000-0000-{suffix:X12}");
}
