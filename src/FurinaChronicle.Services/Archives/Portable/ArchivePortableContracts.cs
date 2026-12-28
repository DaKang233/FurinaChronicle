// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.HistoryDomains;

namespace FurinaChronicle.Services.Archives.Portable;

public interface IArchiveExportSnapshot : IAsyncDisposable
{
    DateTimeOffset GeneratedAt { get; }

    ArchiveExportScope Scope { get; }

    ArchiveCatalog Catalog { get; }

    ArchivePortableSettings Settings { get; }

    IAsyncEnumerable<GachaRecord> ReadGachaRecordsAsync(
        Guid accountReference,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<GachaRevisionItem> ReadGachaRevisionsAsync(
        Guid accountReference,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<ItemStateObservation> ReadItemObservationsAsync(
        Guid accountReference,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<ManualAcquisitionState> ReadManualAcquisitionsAsync(
        Guid accountReference,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<ManualAcquisitionRevisionItem>
        ReadManualAcquisitionRevisionsAsync(
            Guid accountReference,
            CancellationToken cancellationToken = default);

    IAsyncEnumerable<ChallengeObservation> ReadChallengeObservationsAsync(
        Guid accountReference,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<DiaryMonth> ReadDiaryMonthsAsync(
        Guid accountReference,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<AchievementRecord> ReadAchievementsAsync(
        Guid accountReference,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<ArchiveBagSnapshot> ReadBagSnapshotsAsync(
        Guid accountReference,
        CancellationToken cancellationToken = default);
}

public interface IArchiveExportSnapshotFactory
{
    Task<IArchiveExportSnapshot> OpenAsync(
        ArchiveExportScope scope,
        CancellationToken cancellationToken = default);
}

public interface IArchivePackageWriter
{
    Task<ArchiveWriteResult> WriteAsync(
        Stream destination,
        IArchiveExportSnapshot snapshot,
        ArchiveGeneratorInfo generator,
        CancellationToken cancellationToken = default);
}

public interface IArchivePackageReader
{
    Task<ArchivePackageSummary> ReadAndValidateAsync(
        Stream source,
        CancellationToken cancellationToken = default);
}

public interface IArchiveLogicalExporter
{
    Task<ArchiveWriteResult> ExportAsync(
        Stream destination,
        ArchiveExportScope scope,
        ArchiveGeneratorInfo generator,
        CancellationToken cancellationToken = default);
}

public interface IArchiveRestoreInputStager
{
    Task<IArchiveRestoreStagedPackage> StageAsync(
        Stream source,
        CancellationToken cancellationToken = default);
}

public interface IArchiveRestoreTargetSnapshotFactory
{
    Task<IArchiveRestoreTargetSnapshot> OpenAsync(
        CancellationToken cancellationToken = default);
}

public interface IArchiveRestorePlanner
{
    Task<ArchiveRestorePlan> PlanAsync(
        ArchiveRestorePlanRequest request,
        CancellationToken cancellationToken = default);

    Task<ArchiveRestorePlanFreshness> CheckFreshnessAsync(
        ArchiveRestorePlan plan,
        CancellationToken cancellationToken = default);
}

public interface IArchiveAtomicRestorer
{
    Task<ArchiveRestoreApplyResult> ApplyAsync(
        ArchiveRestoreApplyRequest request,
        CancellationToken cancellationToken = default);

    Task<ArchiveRestoreReceipt?> FindReceiptAsync(
        OperationId operationId,
        CancellationToken cancellationToken = default);

    Task<ArchiveReplaceRecoveryPoint?> FindCurrentRecoveryPointAsync(
        CancellationToken cancellationToken = default);

    Task<int> CleanupOrphanedRecoveryPointsAsync(
        CancellationToken cancellationToken = default);
}
