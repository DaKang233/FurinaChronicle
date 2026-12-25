// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Infrastructure.Archives.Portable;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.Windows.Composition;

internal static class WindowsArchiveTransferServices
{
    public static ArchiveTransferServiceSet Create(
        FurinaDatabase database,
        IArchiveAtomicRestorer restorer,
        IArchiveTransferWorkspace workspace)
    {
        var limits = new ArchivePortableLimits();
        var reader = new ArchivePackageReader(limits);
        var writer = new ArchivePackageWriter(limits);
        var snapshots = new SqliteArchiveExportSnapshotFactory(
            database,
            TimeProvider.System,
            new ArchiveSnapshotStorageOptions(
                Path.Combine(workspace.TemporaryDirectory, "archive-export-snapshots")));
        var stager = new SqliteArchiveRestoreInputStager(
            reader,
            new ArchiveRestoreStorageOptions(
                Path.Combine(workspace.TemporaryDirectory, "archive-restore-sessions")),
            limits);
        var targetSnapshots = new SqliteArchiveRestoreTargetSnapshotFactory(snapshots);
        var planner = new PlanArchiveRestore(targetSnapshots, TimeProvider.System);
        return new ArchiveTransferServiceSet(
            new ArchiveLogicalExporter(snapshots, writer, reader), stager, planner, restorer, workspace);
    }
}
