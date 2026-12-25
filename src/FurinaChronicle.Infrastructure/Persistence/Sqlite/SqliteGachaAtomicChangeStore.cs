// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using System.Text;
using FurinaChronicle.Services.Ai;
using System.Text.Json;
using System.Security.Cryptography;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.Gacha.Portable;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.HistoryDomains.Portable;
using SQLite;

namespace FurinaChronicle.Infrastructure.Persistence.Sqlite;

public sealed partial class SqliteGachaAtomicChangeStore
    : IGachaAtomicChangeStore,
      IGachaPortableImportApplier,
      IArchiveOperationHistoryStore,
      FurinaChronicle.Services.HistoryDomains.IArchiveDomainHistoryStore,
      IArchiveDomainPortableApplier
{
    internal const int SnapshotFormatVersion = 1;
    internal const string EntityKind = "gacha_record";
    private const long FixedWriteReserveBytes = 8192;
    private const long PerMutationWriteReserveBytes = 1024;

    private readonly IAiConversationCopyCoordinator? chatCopies;
    private readonly FurinaDatabase database;
    private readonly IHistoryStorageCapacityProvider capacityProvider;
    private readonly IArchiveRestoreFailureInjector archiveRestoreFailureInjector;
    private readonly string? archiveRestoreScratchDirectory;

    public SqliteGachaAtomicChangeStore(FurinaDatabase database)
        : this(database, UnknownStorageCapacityProvider.Instance)
    {
    }

    public SqliteGachaAtomicChangeStore(
        FurinaDatabase database,
        IHistoryStorageCapacityProvider capacityProvider)
        : this(
            database,
            capacityProvider,
            NoArchiveRestoreFailureInjector.Instance)
    {
    }

    public SqliteGachaAtomicChangeStore(
        FurinaDatabase database,
        IHistoryStorageCapacityProvider? capacityProvider,
        IAiConversationCopyCoordinator chatCopies)
        : this(database, capacityProvider, chatCopies, archiveRestoreScratchDirectory: null)
    {
    }

    public SqliteGachaAtomicChangeStore(
        FurinaDatabase database,
        IHistoryStorageCapacityProvider? capacityProvider,
        IAiConversationCopyCoordinator? chatCopies,
        string? archiveRestoreScratchDirectory)
        : this(
            database,
            capacityProvider ?? UnknownStorageCapacityProvider.Instance,
            NoArchiveRestoreFailureInjector.Instance)
    {
        this.chatCopies = chatCopies;
        this.archiveRestoreScratchDirectory = archiveRestoreScratchDirectory;
    }

    internal SqliteGachaAtomicChangeStore(
        FurinaDatabase database,
        IHistoryStorageCapacityProvider capacityProvider,
        IArchiveRestoreFailureInjector archiveRestoreFailureInjector)
    {
        this.database =
            database ?? throw new ArgumentNullException(nameof(database));
        this.capacityProvider =
            capacityProvider ??
            throw new ArgumentNullException(nameof(capacityProvider));
        this.archiveRestoreFailureInjector =
            archiveRestoreFailureInjector ??
            throw new ArgumentNullException(nameof(archiveRestoreFailureInjector));
    }

    public async Task<GachaFactState?> GetCurrentAsync(
        GachaFactReference reference,
        CancellationToken cancellationToken = default)
    {
        await database.InitializeAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        List<GachaFactReadRow> rows =
            await database.Connection.QueryAsync<GachaFactReadRow>(
                """
                SELECT g.*, a.PlayerArchiveId AS ArchiveId
                FROM GachaRecords g
                INNER JOIN GameAccounts a ON a.Id = g.GameAccountId
                WHERE g.GameAccountId = ? AND g.ExternalRecordId = ?;
                """,
                reference.GameAccountId.ToString("D"),
                reference.ExternalRecordId);
        GachaFactReadRow? row = rows.SingleOrDefault();
        return row is null
            ? null
            : new GachaFactState(
                row.ToGachaRow().ToDomain(),
                new FactVersion(row.Version),
                ParseRequiredGuid(row.ArchiveId, "archive"));
    }

    public async Task<IReadOnlyList<TombstoneReintroductionWarning>>
        FindActiveTombstonesAsync(
            IReadOnlyCollection<GachaFactReference> references,
            CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(references);
        await database.InitializeAsync(cancellationToken);
        var warnings = new List<TombstoneReintroductionWarning>();
        await database.Connection.RunInTransactionAsync(connection =>
        {
            foreach (GachaFactReference reference in references.Distinct())
            {
                cancellationToken.ThrowIfCancellationRequested();
                Guid archiveId = ReadArchiveId(
                    connection,
                    reference.GameAccountId);
                ActiveTombstone? tombstone = ReadActiveTombstone(
                    connection,
                    archiveId,
                    reference);
                if (tombstone is not null)
                {
                    warnings.Add(new TombstoneReintroductionWarning(
                        tombstone.TombstoneKey,
                        tombstone.TombstoneVersion,
                        reference,
                        archiveId));
                }
            }
        });

        return warnings;
    }

    public async Task<GachaAtomicChangeResult?> FindCommittedAsync(
        OperationId operationId,
        CancellationToken cancellationToken = default)
    {
        await database.InitializeAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        CommitResultRow? committed = await database.Connection.FindWithQueryAsync<CommitResultRow>(
            CommitResultQuery, operationId.ToString());
        return committed is null ? null : ToAlreadyCommittedResult(committed);
    }

    public async Task<GachaAtomicChangeResult> CommitAsync(
        GachaAtomicChangeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await database.InitializeAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        GachaAtomicChangeResult? result = null;
        await database.Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            CommitResultRow? committed = ReadCommitResult(connection, request.OperationId);
            if (committed is not null)
            {
                result = ToAlreadyCommittedResult(committed);
                return;
            }

            if (request.ExpectedTarget is { } target &&
                (request.Mutations.Any(m => m.Reference.GameAccountId != target.Id) ||
                 target.RoleIdentity is not { NaturalIdentity: var role } ||
                 connection.ExecuteScalar<int>("""
                     SELECT count(*) FROM GameAccounts a JOIN GameRoleIdentities r ON a.GameRoleIdentityId = r.Id
                     WHERE a.Id = ? AND a.PlayerArchiveId = ? AND r.GameBiz = ? AND r.Server = ? AND r.Uid = ?
                     """, target.Id.ToString("D"), target.PlayerArchiveId.ToString("D"),
                     role.GameBiz, role.Server, role.Uid) != 1))
            {
                result = new GachaAtomicChangeResult(ChangeExecutionStatus.Conflict, null, 0,
                    "The target account changed after preview.");
                return;
            }

            if (!TryValidateProposedParents(
                    connection,
                    request,
                    out Dictionary<Guid, GameAccount> proposedAccounts,
                    out string? parentConflict))
            {
                result = new GachaAtomicChangeResult(
                    ChangeExecutionStatus.Conflict,
                    ChangeSetId: null,
                    AffectedRecordCount: 0,
                    parentConflict);
                return;
            }

            var prepared = new List<PreparedMutation>(
                request.Mutations.Count);
            foreach (GachaFactMutation mutation in request.Mutations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                GachaFactReadRow? current = ReadCurrent(
                    connection,
                    mutation.Reference);
                if (mutation.ExpectedVersion is FactVersion expected)
                {
                    if (current is null || current.Version != expected.Value)
                    {
                        result = new GachaAtomicChangeResult(
                            ChangeExecutionStatus.Conflict,
                            ChangeSetId: null,
                            AffectedRecordCount: 0,
                            $"Gacha fact {mutation.Reference} no longer has expected version {expected.Value}.");
                        return;
                    }
                }
                else if (current is not null)
                {
                    result = new GachaAtomicChangeResult(
                        ChangeExecutionStatus.Conflict,
                        ChangeSetId: null,
                        AffectedRecordCount: 0,
                        $"Gacha fact {mutation.Reference} already exists; an expected version is required to change it.");
                    return;
                }

                proposedAccounts.TryGetValue(
                    mutation.Reference.GameAccountId,
                    out GameAccount? proposedAccount);
                Guid archiveId = current is null
                    ? proposedAccount?.PlayerArchiveId ?? ReadArchiveId(
                        connection,
                        mutation.Reference.GameAccountId)
                    : ParseRequiredGuid(current.ArchiveId, "archive");
                PreparedMutation? item = PrepareMutation(
                    connection,
                    mutation,
                    current,
                    archiveId,
                    proposedAccount?.GameRoleIdentityId);
                if (item is not null)
                {
                    prepared.Add(item);
                }
            }

            if (result?.Status == ChangeExecutionStatus.Conflict)
            {
                return;
            }

            var confirmedReintroductions =
                new List<ActiveTombstone>();
            foreach (PreparedMutation mutation in prepared.Where(
                         item => item.EntityChangeKind ==
                             EntityChangeKind.Insert))
            {
                ActiveTombstone? tombstone = ReadActiveTombstone(
                    connection,
                    mutation.ArchiveId,
                    mutation.Reference,
                    proposedAccounts.TryGetValue(
                        mutation.Reference.GameAccountId,
                        out GameAccount? proposedAccount)
                        ? proposedAccount.GameRoleIdentityId
                        : null);
                if (tombstone is null)
                {
                    continue;
                }

                bool confirmed = request.ReintroductionConfirmations.Any(
                    confirmation =>
                        confirmation.TombstoneKey ==
                            tombstone.TombstoneKey &&
                        confirmation.TombstoneVersion ==
                            tombstone.TombstoneVersion &&
                        confirmation.Reference == mutation.Reference);
                if (!confirmed)
                {
                    result = new GachaAtomicChangeResult(
                        ChangeExecutionStatus.Suppressed,
                        ChangeSetId: null,
                        AffectedRecordCount: 0,
                        ConflictReason:
                            "The Gacha fact was irreversibly deleted on this device.",
                        ReintroductionWarning:
                            new TombstoneReintroductionWarning(
                                tombstone.TombstoneKey,
                                tombstone.TombstoneVersion,
                                mutation.Reference,
                                mutation.ArchiveId));
                    return;
                }

                confirmedReintroductions.Add(tombstone);
            }

            if (prepared.Count == 0)
            {
                InsertCommitResult(
                    connection,
                    request,
                    changeSetId: null,
                    ChangeExecutionStatus.NoOp,
                    affectedRecordCount: 0);
                result = new GachaAtomicChangeResult(
                    ChangeExecutionStatus.NoOp,
                    ChangeSetId: null,
                    AffectedRecordCount: 0);
                return;
            }

            PreparedMutation[] substantive = prepared
                .Where(mutation =>
                    mutation.ChangeKind !=
                    GachaRecordChangeKind.AcquisitionMetadataOnly)
                .ToArray();
            if (substantive.Length > 0)
            {
                HistoryCleanupPlan? cleanupPlan = BuildCleanupPlan(
                    connection,
                    request.OperationId,
                    request.CaptureUndo,
                    substantive);
                if (cleanupPlan is not null)
                {
                    if (cleanupPlan.Candidates.Count == 0 ||
                        cleanupPlan.AvailableBytes +
                        cleanupPlan.ReclaimableBytes <
                        cleanupPlan.RequiredBytes)
                    {
                        throw new IOException(
                            "There is not enough storage for the atomic Gacha change, even after eligible undo material cleanup.");
                    }
                    if (request.CleanupConfirmationId !=
                        cleanupPlan.ConfirmationId)
                    {
                        result = new GachaAtomicChangeResult(
                            ChangeExecutionStatus.NeedsConfirmation,
                            ChangeSetId: null,
                            AffectedRecordCount: 0,
                            CleanupPlan: cleanupPlan);
                        return;
                    }

                    EvictChangeSets(
                        connection,
                        cleanupPlan.Candidates.Select(
                            candidate => candidate.ChangeSetId));
                }
            }

            foreach (PreparedMutation mutation in prepared)
            {
                if (proposedAccounts.TryGetValue(
                        mutation.Reference.GameAccountId,
                        out GameAccount? proposedAccount))
                {
                    InsertProposedParentsIfNeeded(
                        connection,
                        request.ArchiveToCreate,
                        proposedAccount);
                    proposedAccounts.Remove(proposedAccount.Id);
                }
                ApplyBusinessMutation(connection, mutation);
            }

            if (substantive.Length == 0)
            {
                InsertCommitResult(
                    connection,
                    request,
                    changeSetId: null,
                    ChangeExecutionStatus.Applied,
                    prepared.Count);
                result = new GachaAtomicChangeResult(
                    ChangeExecutionStatus.Applied,
                    ChangeSetId: null,
                    prepared.Count);
                return;
            }

            Guid changeSetId = Guid.NewGuid();
            Guid[] archiveIds = substantive
                .Select(mutation => mutation.ArchiveId)
                .Distinct()
                .ToArray();
            InsertChangeSet(
                connection,
                request,
                changeSetId,
                archiveIds,
                prepared.Count);

            bool undoEligible =
                request.CaptureUndo &&
                request.OperationKind is not DataChangeOperationKind.Undo and
                    not DataChangeOperationKind.IrreversibleDelete &&
                UndoRetentionPolicy.ShouldCaptureNewMaterial(
                    archiveIds.Select(
                        archiveId => ReadUndoLimit(
                            connection,
                            archiveId)));
            UndoIneligibilityReason reason = undoEligible
                ? UndoIneligibilityReason.None
                : request.OperationKind ==
                    DataChangeOperationKind.IrreversibleDelete
                    ? UndoIneligibilityReason.IrreversibleDeletion
                    : request.OperationKind ==
                        DataChangeOperationKind.Undo
                        ? UndoIneligibilityReason.InverseOperation
                        : UndoIneligibilityReason.Disabled;
            long materialBytes = 0;

            foreach (PreparedMutation mutation in substantive)
            {
                InsertEntityChangeAndRevision(
                    connection,
                    changeSetId,
                    request.CommittedAt,
                    mutation);
                if (undoEligible)
                {
                    materialBytes += InsertUndoMaterial(
                        connection,
                        changeSetId,
                        mutation);
                }
            }

            connection.Execute(
                """
                INSERT INTO OperationHistory
                    (ChangeSetId, IsUndoEligible, IneligibilityReason,
                     UndoneByChangeSetId, MaterialBytes)
                VALUES (?, ?, ?, NULL, ?);
                """,
                changeSetId.ToString("D"),
                undoEligible,
                (int)reason,
                materialBytes);

            InsertCommitResult(
                connection,
                request,
                changeSetId,
                ChangeExecutionStatus.Applied,
                prepared.Count);

            foreach (ActiveTombstone tombstone in
                     confirmedReintroductions)
            {
                connection.Execute(
                    """
                    UPDATE LocalOnlyTombstones
                    SET IsActive = 0, ReintroducedByChangeSetId = ?
                    WHERE TombstoneKey = ? AND TombstoneVersion = ?
                        AND IsActive = 1;
                    """,
                    changeSetId.ToString("D"),
                    tombstone.TombstoneKey,
                    tombstone.TombstoneVersion);
            }

            if (undoEligible)
            {
                ApplyCapacityLimits(connection, archiveIds);
            }

            result = new GachaAtomicChangeResult(
                ChangeExecutionStatus.Applied,
                changeSetId,
                prepared.Count);
        });

        return result ?? throw new InvalidOperationException(
            "The Gacha atomic transaction did not produce a result.");
    }

    public async Task<GachaAtomicChangeResult> UndoLatestAsync(
        GachaUndoRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await database.InitializeAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        GachaAtomicChangeResult? result = null;
        await database.Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            CommitResultRow? committed = ReadCommitResult(
                connection,
                request.OperationId);
            if (committed is not null)
            {
                result = ToAlreadyCommittedResult(committed);
                return;
            }

            string? originalChangeSetId = connection.ExecuteScalar<string?>(
                """
                SELECT d.ChangeSetId
                FROM DataChangeSets d
                INNER JOIN DataChangeSetArchives a
                    ON a.ChangeSetId = d.ChangeSetId
                INNER JOIN OperationHistory h
                    ON h.ChangeSetId = d.ChangeSetId
                WHERE a.ArchiveId = ? AND h.IsUndoEligible = 1
                ORDER BY d.rowid DESC
                LIMIT 1;
                """,
                request.ArchiveId.ToString("D"));
            if (originalChangeSetId is null)
            {
                result = new GachaAtomicChangeResult(
                    ChangeExecutionStatus.Conflict,
                    ChangeSetId: null,
                    AffectedRecordCount: 0,
                    "The archive has no eligible Gacha operation to undo.");
                return;
            }

            Guid[] archiveIds = connection.Query<ArchiveIdRow>(
                    """
                    SELECT ArchiveId
                    FROM DataChangeSetArchives
                    WHERE ChangeSetId = ?;
                    """,
                    originalChangeSetId)
                .Select(row => ParseRequiredGuid(row.ArchiveId, "archive"))
                .ToArray();
            foreach (Guid archiveId in archiveIds)
            {
                string? latest = connection.ExecuteScalar<string?>(
                    """
                    SELECT d.ChangeSetId
                    FROM DataChangeSets d
                    INNER JOIN DataChangeSetArchives a
                        ON a.ChangeSetId = d.ChangeSetId
                    INNER JOIN OperationHistory h
                        ON h.ChangeSetId = d.ChangeSetId
                    WHERE a.ArchiveId = ? AND h.IsUndoEligible = 1
                    ORDER BY d.rowid DESC
                    LIMIT 1;
                    """,
                    archiveId.ToString("D"));
                if (!string.Equals(
                        latest,
                        originalChangeSetId,
                        StringComparison.Ordinal))
                {
                    result = new GachaAtomicChangeResult(
                        ChangeExecutionStatus.Conflict,
                        ChangeSetId: null,
                        AffectedRecordCount: 0,
                        "A cross-archive change is not the latest eligible operation in every archive.");
                    return;
                }
            }

            List<UndoMaterialRow> materials =
                connection.Query<UndoMaterialRow>(
                    """
                    SELECT ChangeSetId, EntityKind, EntityReference,
                           ChangeKind, ExpectedAfterVersion,
                           SnapshotFormatVersion,
                           BeforeSnapshotJson, AfterSnapshotJson,
                           MaterialBytes
                    FROM UndoMaterials
                    WHERE ChangeSetId = ?
                    ORDER BY Id;
                    """,
                    originalChangeSetId);
            bool allGacha = materials.Count > 0 &&
                materials.All(material =>
                    material.EntityKind == EntityKind &&
                    material.SnapshotFormatVersion ==
                        SnapshotFormatVersion);
            bool allArchiveDomain = materials.Count > 0 &&
                materials.All(material =>
                    IsArchiveDomainEntityKind(material.EntityKind) &&
                    material.SnapshotFormatVersion ==
                        DomainSnapshotFormatVersion);
            if (!allGacha && !allArchiveDomain)
            {
                result = new GachaAtomicChangeResult(
                    ChangeExecutionStatus.Conflict,
                    ChangeSetId: null,
                    AffectedRecordCount: 0,
                    "Undo material is missing or uses an unsupported format.");
                return;
            }

            if (allArchiveDomain)
            {
                result = UndoArchiveDomainChangeSet(
                    connection,
                    request,
                    ParseRequiredGuid(
                        originalChangeSetId,
                        "original change set"),
                    archiveIds,
                    materials);
                return;
            }

            var inverse = new List<PreparedMutation>(materials.Count);
            foreach (UndoMaterialRow material in materials)
            {
                cancellationToken.ThrowIfCancellationRequested();
                GachaRecordRow? originalBefore =
                    DeserializeSnapshot(material.BeforeSnapshotJson);
                GachaRecordRow? originalAfter =
                    DeserializeSnapshot(material.AfterSnapshotJson);
                GachaRecordRow identity =
                    originalAfter ?? originalBefore ??
                    throw new InvalidDataException(
                        "Undo material has no Gacha snapshot.");
                var reference = new GachaFactReference(
                    ParseRequiredGuid(
                        identity.GameAccountId,
                        "game account"),
                    identity.ExternalRecordId);
                GachaFactReadRow? current =
                    ReadCurrent(connection, reference);
                EntityChangeKind originalKind =
                    (EntityChangeKind)material.ChangeKind;

                if (originalKind is EntityChangeKind.Insert or
                    EntityChangeKind.Update)
                {
                    if (current is null ||
                        material.ExpectedAfterVersion is null ||
                        current.Version != material.ExpectedAfterVersion.Value)
                    {
                        result = new GachaAtomicChangeResult(
                            ChangeExecutionStatus.Conflict,
                            ChangeSetId: null,
                            AffectedRecordCount: 0,
                            $"Gacha fact {reference} changed after the original operation.");
                        return;
                    }
                    if (originalAfter is null ||
                        !GachaFactContentEquals(
                            current.ToGachaRow(),
                            originalAfter))
                    {
                        result = new GachaAtomicChangeResult(
                            ChangeExecutionStatus.Conflict,
                            ChangeSetId: null,
                            AffectedRecordCount: 0,
                            $"Gacha fact {reference} no longer matches the original after-state.");
                        return;
                    }
                }
                else if (originalKind == EntityChangeKind.Delete &&
                         current is not null)
                {
                    result = new GachaAtomicChangeResult(
                        ChangeExecutionStatus.Conflict,
                        ChangeSetId: null,
                        AffectedRecordCount: 0,
                        $"Deleted Gacha fact {reference} has been reintroduced.");
                    return;
                }

                Guid factArchiveId = ReadArchiveId(
                    connection,
                    reference.GameAccountId);
                Guid archiveId = archiveIds.Contains(factArchiveId)
                    ? factArchiveId
                    : throw new InvalidDataException(
                        "Undo material references an unrelated archive.");
                if (ReadActiveTombstone(
                        connection,
                        archiveId,
                        reference) is not null)
                {
                    result = new GachaAtomicChangeResult(
                        ChangeExecutionStatus.Conflict,
                        ChangeSetId: null,
                        AffectedRecordCount: 0,
                        $"Gacha fact {reference} was irreversibly deleted.");
                    return;
                }
                switch (originalKind)
                {
                    case EntityChangeKind.Insert:
                        inverse.Add(new PreparedMutation(
                            archiveId,
                            current!.ToGachaRow(),
                            After: null,
                            GachaRecordChangeKind.Substantive,
                            EntityChangeKind.Delete));
                        break;
                    case EntityChangeKind.Update:
                        GachaRecordRow restored =
                            originalBefore ??
                            throw new InvalidDataException(
                                "Update undo material has no before snapshot.");
                        restored.Id = current!.Id;
                        restored.Version = checked(current.Version + 1);
                        inverse.Add(new PreparedMutation(
                            archiveId,
                            current.ToGachaRow(),
                            restored,
                            GachaRecordChangeKind.Substantive,
                            EntityChangeKind.Update));
                        break;
                    case EntityChangeKind.Delete:
                        GachaRecordRow reinserted =
                            originalBefore ??
                            throw new InvalidDataException(
                                "Delete undo material has no before snapshot.");
                        reinserted.Id = 0;
                        reinserted.Version = NextFactVersion(
                            connection,
                            reference);
                        inverse.Add(new PreparedMutation(
                            archiveId,
                            Before: null,
                            reinserted,
                            GachaRecordChangeKind.Substantive,
                            EntityChangeKind.Insert));
                        break;
                    default:
                        throw new InvalidDataException(
                            "Undo material has an invalid change kind.");
                }
            }

            List<TombstoneRow> reintroducedTombstones = connection
                .Query<TombstoneRow>(
                    """
                    SELECT TombstoneKey, TombstoneVersion, ArchiveId, IsActive,
                           ReintroducedByChangeSetId
                    FROM LocalOnlyTombstones
                    WHERE ReintroducedByChangeSetId = ?;
                    """,
                    originalChangeSetId);
            if (reintroducedTombstones.Any(tombstone => tombstone.IsActive))
            {
                result = new GachaAtomicChangeResult(
                    ChangeExecutionStatus.Conflict,
                    ChangeSetId: null,
                    AffectedRecordCount: 0,
                    "A reintroduction Tombstone changed before Undo.");
                return;
            }

            foreach (PreparedMutation mutation in inverse)
            {
                ApplyBusinessMutation(connection, mutation);
            }

            Guid undoChangeSetId = Guid.NewGuid();
            InsertUndoChangeSet(
                connection,
                request,
                undoChangeSetId,
                ParseRequiredGuid(
                    originalChangeSetId,
                    "original change set"),
                archiveIds,
                inverse.Count);
            foreach (PreparedMutation mutation in inverse)
            {
                InsertEntityChangeAndRevision(
                    connection,
                    undoChangeSetId,
                    request.CommittedAt,
                    mutation);
            }
            connection.Execute(
                """
                INSERT INTO OperationHistory
                    (ChangeSetId, IsUndoEligible, IneligibilityReason,
                     UndoneByChangeSetId, MaterialBytes)
                VALUES (?, 0, ?, NULL, 0);
                """,
                undoChangeSetId.ToString("D"),
                (int)UndoIneligibilityReason.InverseOperation);
            connection.Execute(
                """
                UPDATE OperationHistory
                SET IsUndoEligible = 0, IneligibilityReason = ?,
                    UndoneByChangeSetId = ?, MaterialBytes = 0
                WHERE ChangeSetId = ? AND IsUndoEligible = 1;
                """,
                (int)UndoIneligibilityReason.AlreadyUndone,
                undoChangeSetId.ToString("D"),
                originalChangeSetId);
            connection.Execute(
                "DELETE FROM UndoMaterials WHERE ChangeSetId = ?;",
                originalChangeSetId);
            foreach (TombstoneRow tombstone in reintroducedTombstones)
            {
                int updated = connection.Execute(
                    """
                    UPDATE LocalOnlyTombstones
                    SET IsActive = 1, ReintroducedByChangeSetId = NULL
                    WHERE TombstoneKey = ? AND TombstoneVersion = ?
                        AND IsActive = 0 AND ReintroducedByChangeSetId = ?;
                    """,
                    tombstone.TombstoneKey,
                    tombstone.TombstoneVersion,
                    originalChangeSetId);
                if (updated != 1)
                {
                    throw new InvalidOperationException(
                        "The reintroduction Tombstone changed during Undo.");
                }
            }
            InsertUndoCommitResult(
                connection,
                request,
                undoChangeSetId,
                inverse.Count);
            result = new GachaAtomicChangeResult(
                ChangeExecutionStatus.Applied,
                undoChangeSetId,
                inverse.Count);
        });

        return result ?? throw new InvalidOperationException(
            "The Gacha undo transaction did not produce a result.");
    }

    async Task<ArchiveOperationResult>
        IArchiveOperationHistoryStore.UndoLatestAsync(
            ArchiveUndoRequest request,
            CancellationToken cancellationToken)
    {
        GachaAtomicChangeResult result = await UndoLatestAsync(
            new GachaUndoRequest(
                request.OperationId,
                request.ArchiveId,
                request.StartedAt,
                request.CommittedAt,
                request.Summary),
            cancellationToken);
        return ToArchiveOperationResult(result);
    }

    public Task<GachaAtomicChangeResult> IrreversiblyDeleteAsync(
        GachaIrreversibleDeleteRequest request,
        CancellationToken cancellationToken = default) =>
        database.RunIrreversibleDeletionAsync(
            () => IrreversiblyDeleteCoreAsync(request, cancellationToken), cancellationToken);

    private async Task<GachaAtomicChangeResult> IrreversiblyDeleteCoreAsync(
        GachaIrreversibleDeleteRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (chatCopies is not null && await ReadAlreadyCommittedBeforeCopyGuardAsync(request.OperationId, cancellationToken) is { } committedResult)
            return committedResult;
        IAsyncDisposable? deletionLease = null;
        try { if (chatCopies is not null) deletionLease = await chatCopies.ProtectDeletionAsync(request.Reference.GameAccountId, cancellationToken); }
        catch (AiConversationDeletionBlockedException)
        {
            if (await ReadAlreadyCommittedBeforeCopyGuardAsync(request.OperationId, cancellationToken) is { } repeated) return repeated;
            throw;
        }
        await using var copyLease = deletionLease;
        await database.InitializeAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        GachaAtomicChangeResult? result = null;
        await database.Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            CommitResultRow? committed = ReadCommitResult(
                connection,
                request.OperationId);
            if (committed is not null)
            {
                result = ToAlreadyCommittedResult(committed);
                return;
            }

            GachaFactReadRow? current =
                ReadCurrent(connection, request.Reference);
            if (current is null ||
                current.Version != request.ExpectedVersion.Value)
            {
                result = new GachaAtomicChangeResult(
                    ChangeExecutionStatus.Conflict,
                    ChangeSetId: null,
                    AffectedRecordCount: 0,
                    "The Gacha fact no longer has the expected version.");
                return;
            }

            Guid archiveId = ParseRequiredGuid(
                current.ArchiveId,
                "archive");
            string tombstoneKey = CreateTombstoneKey(
                connection,
                archiveId,
                request.Reference);
            string entityReference = request.Reference.ToString();
            Guid[] affectedChangeSetIds =
                connection.Query<ChangeSetIdRow>(
                        """
                        SELECT DISTINCT ChangeSetId
                        FROM EntityChanges
                        WHERE EntityKind = ? AND EntityReference = ?;
                        """,
                        EntityKind,
                        entityReference)
                    .Select(row => ParseRequiredGuid(
                        row.ChangeSetId,
                        "change set"))
                    .ToArray();

            if (connection.Delete(current.ToGachaRow()) != 1)
            {
                throw new InvalidOperationException(
                    "The irreversible Gacha deletion did not affect one row.");
            }
            connection.Execute(
                """
                DELETE FROM GachaRevisions
                WHERE GameAccountId = ? AND ExternalRecordId = ?;
                """,
                request.Reference.GameAccountId.ToString("D"),
                request.Reference.ExternalRecordId);
            foreach (Guid affectedChangeSetId in affectedChangeSetIds)
            {
                connection.Execute(
                    "DELETE FROM UndoMaterials WHERE ChangeSetId = ?;",
                    affectedChangeSetId.ToString("D"));
                connection.Execute(
                    """
                    UPDATE OperationHistory
                    SET IsUndoEligible = 0, IneligibilityReason = ?,
                        MaterialBytes = 0
                    WHERE ChangeSetId = ?;
                    """,
                    (int)UndoIneligibilityReason.IrreversibleDeletion,
                    affectedChangeSetId.ToString("D"));
            }

            Guid changeSetId = Guid.NewGuid();
            InsertIrreversibleDeleteChangeSet(
                connection,
                request,
                changeSetId,
                archiveId);
            connection.Execute(
                """
                INSERT INTO EntityChanges
                    (ChangeSetId, EntityKind, EntityReference, ChangeKind,
                     BeforeVersion, AfterVersion)
                VALUES (?, ?, ?, ?, ?, NULL);
                """,
                changeSetId.ToString("D"),
                EntityKind,
                entityReference,
                (int)EntityChangeKind.Delete,
                current.Version);
            connection.Execute(
                """
                INSERT INTO OperationHistory
                    (ChangeSetId, IsUndoEligible, IneligibilityReason,
                     UndoneByChangeSetId, MaterialBytes)
                VALUES (?, 0, ?, NULL, 0);
                """,
                changeSetId.ToString("D"),
                (int)UndoIneligibilityReason.IrreversibleDeletion);
            connection.Execute(
                """
                INSERT INTO LocalOnlyTombstones
                    (TombstoneKey, TombstoneVersion, ArchiveId, IsActive,
                     DeletedByChangeSetId, DeletedAtUtcTicks,
                     ReintroducedByChangeSetId)
                VALUES (?, 1, ?, 1, ?, ?, NULL)
                ON CONFLICT(TombstoneKey)
                DO UPDATE SET
                    TombstoneVersion = TombstoneVersion + 1,
                    IsActive = 1,
                    DeletedByChangeSetId = excluded.DeletedByChangeSetId,
                    DeletedAtUtcTicks = excluded.DeletedAtUtcTicks,
                    ReintroducedByChangeSetId = NULL;
                """,
                tombstoneKey,
                archiveId.ToString("D"),
                changeSetId.ToString("D"),
                request.CommittedAt.UtcDateTime.Ticks);
            InsertIrreversibleDeleteCommitResult(
                connection,
                request,
                changeSetId);
            result = new GachaAtomicChangeResult(
                ChangeExecutionStatus.Applied,
                changeSetId,
                AffectedRecordCount: 1);
        });

        return result ?? throw new InvalidOperationException(
            "The irreversible Gacha deletion did not produce a result.");
    }

    public Task<GachaAtomicChangeResult> PurgeAccountAsync(
        GachaScopePurgeRequest request,
        CancellationToken cancellationToken = default) =>
        database.RunIrreversibleDeletionAsync(
            () => PurgeScopeAsync(request, purgeArchive: false, cancellationToken), cancellationToken);

    public Task<GachaAtomicChangeResult> PurgeArchiveAsync(
        GachaScopePurgeRequest request,
        CancellationToken cancellationToken = default) =>
        database.RunIrreversibleDeletionAsync(
            () => PurgeScopeAsync(request, purgeArchive: true, cancellationToken), cancellationToken);

    async Task<ArchiveOperationResult>
        IArchiveOperationHistoryStore.PurgeAccountAsync(
            ArchiveScopePurgeRequest request,
            CancellationToken cancellationToken)
    {
        GachaAtomicChangeResult result = await PurgeAccountAsync(
            ToGachaScopePurgeRequest(request),
            cancellationToken);
        return ToArchiveOperationResult(result);
    }

    async Task<ArchiveOperationResult>
        IArchiveOperationHistoryStore.PurgeArchiveAsync(
            ArchiveScopePurgeRequest request,
            CancellationToken cancellationToken)
    {
        GachaAtomicChangeResult result = await PurgeArchiveAsync(
            ToGachaScopePurgeRequest(request),
            cancellationToken);
        return ToArchiveOperationResult(result);
    }

    private async Task<GachaAtomicChangeResult?> ReadAlreadyCommittedBeforeCopyGuardAsync(OperationId operationId, CancellationToken token)
    {
        await database.InitializeAsync(token);
        GachaAtomicChangeResult? result = null;
        await database.Connection.RunInTransactionAsync(connection =>
        {
            token.ThrowIfCancellationRequested();
            if (ReadCommitResult(connection, operationId) is { } receipt) result = ToAlreadyCommittedResult(receipt);
        });
        return result;
    }

    private async Task<GachaAtomicChangeResult> PurgeScopeAsync(
        GachaScopePurgeRequest request,
        bool purgeArchive,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ScopeId == Guid.Empty)
        {
            throw new ArgumentException("Purge scope ID cannot be empty.");
        }
        if (request.CommittedAt < request.StartedAt)
        {
            throw new ArgumentException(
                "Commit time cannot be earlier than start time.");
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Summary);
        if (chatCopies is not null && await ReadAlreadyCommittedBeforeCopyGuardAsync(request.OperationId, cancellationToken) is { } committedResult)
            return committedResult;
        IAsyncDisposable? deletionLease = null;
        try { if (chatCopies is not null) deletionLease = await chatCopies.ProtectDeletionAsync(request.ScopeId, cancellationToken); }
        catch (AiConversationDeletionBlockedException)
        {
            if (await ReadAlreadyCommittedBeforeCopyGuardAsync(request.OperationId, cancellationToken) is { } repeated) return repeated;
            throw;
        }
        await using var copyLease = deletionLease;
        await database.InitializeAsync(cancellationToken);

        GachaAtomicChangeResult? result = null;
        await database.Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            CommitResultRow? committed = ReadCommitResult(
                connection,
                request.OperationId);
            if (committed is not null)
            {
                result = ToAlreadyCommittedResult(committed);
                return;
            }

            Guid archiveId;
            Guid[] accountIds;
            if (purgeArchive)
            {
                string? archive = connection.ExecuteScalar<string?>(
                    "SELECT Id FROM PlayerArchives WHERE Id = ?;",
                    request.ScopeId.ToString("D"));
                if (archive is null)
                {
                    throw new KeyNotFoundException(
                        "The player archive to purge does not exist.");
                }

                archiveId = request.ScopeId;
                accountIds = connection.Query<AccountIdRow>(
                        "SELECT Id FROM GameAccounts WHERE PlayerArchiveId = ?;",
                        archiveId.ToString("D"))
                    .Select(row => ParseRequiredGuid(row.Id, "game account"))
                    .ToArray();
            }
            else
            {
                AccountIdentityScopeRow? account = connection
                    .Query<AccountIdentityScopeRow>(
                        """
                        SELECT Id, PlayerArchiveId, GameRoleIdentityId
                        FROM GameAccounts
                        WHERE Id = ?;
                        """,
                        request.ScopeId.ToString("D"))
                    .SingleOrDefault();
                if (account is null)
                {
                    throw new KeyNotFoundException(
                        "The game account to purge does not exist.");
                }

                archiveId = ParseRequiredGuid(
                    account.PlayerArchiveId,
                    "archive");
                accountIds = [request.ScopeId];
            }

            var facts = new List<PurgeTombstone>();
            var domainFacts = new List<PurgeTombstone>();
            var affectedChangeSets = new HashSet<Guid>();
            foreach (Guid accountId in accountIds)
            {
                string accountKey = accountId.ToString("D");
                string prefix = accountKey + "/";
                AccountIdentityScopeRow scope = connection
                    .Query<AccountIdentityScopeRow>(
                        """
                        SELECT Id, PlayerArchiveId, GameRoleIdentityId
                        FROM GameAccounts
                        WHERE Id = ?;
                        """,
                        accountKey)
                    .Single();
                Dictionary<string, long> gachaVersions = connection
                    .Query<GachaPurgeVersionRow>(
                        """
                        SELECT ExternalRecordId, MAX(Version) AS Version
                        FROM
                        (
                            SELECT ExternalRecordId, Version FROM GachaRecords
                            WHERE GameAccountId = ?
                            UNION ALL
                            SELECT ExternalRecordId, COALESCE(AfterVersion, BeforeVersion, 0)
                            FROM GachaRevisions WHERE GameAccountId = ?
                        )
                        GROUP BY ExternalRecordId;
                        """,
                        accountKey,
                        accountKey)
                    .ToDictionary(
                        row => row.ExternalRecordId,
                        row => row.Version,
                        StringComparer.Ordinal);
                Dictionary<(string EntityKind, string EntityReference), long>
                    entityChangeVersions = connection
                    .Query<EntityChangeVersionRow>(
                        """
                        SELECT EntityKind, EntityReference,
                            MAX(COALESCE(AfterVersion, BeforeVersion, 0)) AS Version
                        FROM EntityChanges
                        WHERE EntityReference LIKE ?
                        GROUP BY EntityKind, EntityReference;
                        """,
                        prefix + "%")
                    .ToDictionary(
                        row => (row.EntityKind, row.EntityReference),
                        row => row.Version);
                foreach ((var key, long version) in entityChangeVersions)
                {
                    if (key.EntityKind != EntityKind)
                    {
                        continue;
                    }

                    string externalId = key.EntityReference[prefix.Length..];
                    // Keep LIKE's scope discovery and exact matching for version history.
                    long changeVersion = key.EntityReference.StartsWith(
                        prefix,
                        StringComparison.Ordinal)
                        ? version
                        : 0;
                    gachaVersions[externalId] = Math.Max(
                        gachaVersions.GetValueOrDefault(externalId),
                        changeVersion);
                }

                foreach ((string externalId, long versionHighWater) in gachaVersions)
                {
                    GachaFactReference reference = new(accountId, externalId);
                    facts.Add(new PurgeTombstone(
                        CreateScopeTombstoneKey(
                            archiveId,
                            reference.GameAccountId,
                            scope.GameRoleIdentityId,
                            reference.ExternalRecordId),
                        Math.Max(1, versionHighWater)));
                }

                foreach (DomainIdentityVersionRow row in connection
                    .Query<DomainIdentityVersionRow>(
                        """
                        WITH ScopeEntities AS
                        (
                            SELECT DomainKind, EntityId FROM ArchiveDomainFacts
                            WHERE GameAccountId = ?
                            UNION
                            SELECT DomainKind, EntityId FROM ArchiveDomainRevisions
                            WHERE GameAccountId = ?
                        )
                        SELECT DomainKind, EntityId, MAX(Version) AS Version
                        FROM
                        (
                            SELECT DomainKind, EntityId, Version FROM ScopeEntities
                            JOIN ArchiveDomainFacts USING (DomainKind, EntityId)
                            UNION ALL
                            SELECT DomainKind, EntityId, COALESCE(AfterVersion, BeforeVersion, 0)
                            FROM ScopeEntities
                            JOIN ArchiveDomainRevisions USING (DomainKind, EntityId)
                        )
                        GROUP BY DomainKind, EntityId;
                        """,
                        accountKey,
                        accountKey))
                {
                    long versionHighWater = Math.Max(
                        row.Version,
                        entityChangeVersions.GetValueOrDefault(
                            (row.DomainKind, prefix + row.EntityId)));
                    domainFacts.Add(new PurgeTombstone(
                        CreateDomainTombstoneKey(
                            archiveId,
                            accountId,
                            scope.GameRoleIdentityId,
                            row.DomainKind,
                            row.EntityId),
                        Math.Max(1, versionHighWater)));
                }

                foreach (ChangeSetIdRow row in connection
                    .Query<ChangeSetIdRow>(
                        """
                        SELECT DISTINCT ChangeSetId FROM GachaRevisions
                        WHERE GameAccountId = ?
                        UNION
                        SELECT DISTINCT ChangeSetId FROM EntityChanges
                        WHERE EntityKind = ? AND EntityReference LIKE ?
                        UNION
                        SELECT DISTINCT ChangeSetId FROM UndoMaterials
                        WHERE EntityKind = ? AND EntityReference LIKE ?;
                        """,
                        accountId.ToString("D"),
                        EntityKind,
                        prefix + "%",
                        EntityKind,
                        prefix + "%"))
                {
                    affectedChangeSets.Add(ParseRequiredGuid(
                        row.ChangeSetId,
                        "change set"));
                }
                foreach (ChangeSetIdRow row in connection
                    .Query<ChangeSetIdRow>(
                        """
                        SELECT DISTINCT ChangeSetId FROM ArchiveDomainRevisions
                        WHERE GameAccountId = ?
                        UNION
                        SELECT DISTINCT ChangeSetId FROM EntityChanges
                        WHERE EntityKind IN (?, ?, ?) AND EntityReference LIKE ?
                        UNION
                        SELECT DISTINCT ChangeSetId FROM UndoMaterials
                        WHERE EntityKind IN (?, ?, ?) AND EntityReference LIKE ?;
                        """,
                        accountId.ToString("D"),
                        ItemObservationEntityKind,
                        ManualAcquisitionEntityKind,
                        ChallengeObservationEntityKind,
                        prefix + "%",
                        ItemObservationEntityKind,
                        ManualAcquisitionEntityKind,
                        ChallengeObservationEntityKind,
                        prefix + "%"))
                {
                    affectedChangeSets.Add(ParseRequiredGuid(
                        row.ChangeSetId,
                        "change set"));
                }
            }

            IProgress<ArchiveDeletionProgress>? progress = request.Progress;
            progress?.Report(new(ArchiveDeletionStage.ClearingHistory));
            foreach (Guid affectedChangeSetId in affectedChangeSets)
            {
                connection.Execute(
                    "DELETE FROM UndoMaterials WHERE ChangeSetId = ?;",
                    affectedChangeSetId.ToString("D"));
                connection.Execute(
                    """
                    UPDATE OperationHistory
                    SET IsUndoEligible = 0, IneligibilityReason = ?,
                        MaterialBytes = 0
                    WHERE ChangeSetId = ?;
                    """,
                    (int)UndoIneligibilityReason.IrreversibleDeletion,
                    affectedChangeSetId.ToString("D"));
            }

            foreach (Guid accountId in accountIds)
            {
                string prefix = accountId.ToString("D") + "/";
                connection.Execute(
                    "DELETE FROM GachaRevisions WHERE GameAccountId = ?;",
                    accountId.ToString("D"));
                connection.Execute(
                    "DELETE FROM ArchiveDomainRevisions WHERE GameAccountId = ?;",
                    accountId.ToString("D"));
                connection.Execute(
                    "DELETE FROM EntityChanges WHERE EntityKind = ? AND EntityReference LIKE ?;",
                    EntityKind,
                    prefix + "%");
                connection.Execute(
                    """
                    DELETE FROM EntityChanges
                    WHERE EntityKind IN (?, ?, ?) AND EntityReference LIKE ?;
                    """,
                    ItemObservationEntityKind,
                    ManualAcquisitionEntityKind,
                    ChallengeObservationEntityKind,
                    prefix + "%");
                connection.Execute(
                    """
                    DELETE FROM PortableImportReceiptAccounts
                    WHERE TargetAccountId = ?;
                    """,
                    accountId.ToString("D"));
                connection.Execute(
                    "DELETE FROM GachaRecords WHERE GameAccountId = ?;",
                    accountId.ToString("D"));
                connection.Execute(
                    "DELETE FROM ArchiveDomainFacts WHERE GameAccountId = ?;",
                    accountId.ToString("D"));
            }
            connection.Execute(
                "DELETE FROM DomainPortableReceipts WHERE TargetArchiveId = ?;",
                archiveId.ToString("D"));

            Guid changeSetId = Guid.NewGuid();
            int totalTombstones = facts.Count + domainFacts.Count;
            InsertScopePurgeChangeSet(
                connection,
                request,
                changeSetId,
                archiveId,
                totalTombstones);
            if (totalTombstones > 0)
            {
                progress?.Report(new(
                    ArchiveDeletionStage.RecordingDeletions,
                    Total: totalTombstones));
            }

            int writtenTombstones = 0;
            long recordingStartedAt = Stopwatch.GetTimestamp();
            TimeSpan lastReported = TimeSpan.Zero;
            TimeSpan reportInterval = TimeSpan.FromMilliseconds(150);
            string archiveKey = archiveId.ToString("D");
            string changeSetKey = changeSetId.ToString("D");
            long deletedAt = request.CommittedAt.UtcDateTime.Ticks;
            foreach (PurgeTombstone tombstone in facts.Concat(domainFacts))
            {
                connection.Execute(
                    """
                    INSERT INTO LocalOnlyTombstones
                        (TombstoneKey, TombstoneVersion, ArchiveId, IsActive,
                         DeletedByChangeSetId, DeletedAtUtcTicks,
                         ReintroducedByChangeSetId)
                    VALUES (?, ?, ?, 1, ?, ?, NULL)
                    ON CONFLICT(TombstoneKey)
                    DO UPDATE SET
                        TombstoneVersion = MAX(
                            TombstoneVersion + 1,
                            excluded.TombstoneVersion),
                        IsActive = 1,
                        DeletedByChangeSetId = excluded.DeletedByChangeSetId,
                        DeletedAtUtcTicks = excluded.DeletedAtUtcTicks,
                        ReintroducedByChangeSetId = NULL;
                    """,
                    tombstone.TombstoneKey,
                    tombstone.VersionHighWater,
                    archiveKey,
                    changeSetKey,
                    deletedAt);

                if (progress is null)
                {
                    continue;
                }

                writtenTombstones++;
                TimeSpan elapsed = Stopwatch.GetElapsedTime(recordingStartedAt);
                if (writtenTombstones == totalTombstones ||
                    elapsed - lastReported >= reportInterval)
                {
                    TimeSpan? remaining = writtenTombstones >= 64 &&
                        writtenTombstones < totalTombstones &&
                        elapsed >= TimeSpan.FromSeconds(1)
                        ? elapsed / writtenTombstones *
                            (totalTombstones - writtenTombstones)
                        : null;
                    progress.Report(new(
                        ArchiveDeletionStage.RecordingDeletions,
                        writtenTombstones,
                        totalTombstones,
                        remaining));
                    lastReported = elapsed;
                }
            }

            progress?.Report(new(ArchiveDeletionStage.Finalizing));
            connection.Execute(
                """
                INSERT INTO OperationHistory
                    (ChangeSetId, IsUndoEligible, IneligibilityReason,
                     UndoneByChangeSetId, MaterialBytes)
                VALUES (?, 0, ?, NULL, 0);
                """,
                changeSetId.ToString("D"),
                (int)UndoIneligibilityReason.IrreversibleDeletion);
            // Match the existing receipt cleanup boundary for private account mappings.
            if (purgeArchive)
            {
                connection.Execute(
                    """
                    UPDATE OperationCommitResults
                    SET PortableApplySummaryJson = NULL
                    WHERE json_extract(PortableApplySummaryJson, '$.TargetArchiveId') = ?;
                    """, archiveId.ToString("D"));
            }
            else
            {
                connection.Execute(
                    """
                    UPDATE OperationCommitResults
                    SET PortableApplySummaryJson = NULL
                    WHERE EXISTS (
                        SELECT 1 FROM json_each(PortableApplySummaryJson, '$.Accounts') AS account
                        WHERE json_extract(account.value, '$.Target') = ?
                    );
                    """, request.ScopeId.ToString("D"));
            }
            if (purgeArchive)
            {
                connection.Execute(
                    "DELETE FROM PlayerArchives WHERE Id = ?;",
                    archiveId.ToString("D"));
            }
            else
            {
                connection.Execute(
                    "DELETE FROM GameAccounts WHERE Id = ?;",
                    request.ScopeId.ToString("D"));
            }

            connection.Execute(
                """
                INSERT INTO OperationCommitResults
                    (OperationId, ChangeSetId, Status,
                     AffectedRecordCount, CommittedAtUtcTicks)
                VALUES (?, ?, ?, ?, ?);
                """,
                request.OperationId.ToString(),
                changeSetId.ToString("D"),
                (int)ChangeExecutionStatus.Applied,
                facts.Count + domainFacts.Count,
                request.CommittedAt.UtcDateTime.Ticks);
            result = new GachaAtomicChangeResult(
                ChangeExecutionStatus.Applied,
                changeSetId,
                facts.Count + domainFacts.Count);
        });

        return result ?? throw new InvalidOperationException(
            "The Gacha scope purge did not produce a result.");
    }

    private static GachaScopePurgeRequest ToGachaScopePurgeRequest(
        ArchiveScopePurgeRequest request) =>
        new(
            request.OperationId,
            request.ScopeId,
            request.StartedAt,
            request.CommittedAt,
            request.Summary) { Progress = request.Progress };

    private static ArchiveOperationResult ToArchiveOperationResult(
        GachaAtomicChangeResult result) =>
        new(
            result.Status,
            result.ChangeSetId,
            result.AffectedRecordCount,
            result.ConflictReason,
            result.OriginalStatus,
            result.CleanupPlan);

    public async Task<GachaPortableApplyResult> ApplyAsync(
        GachaPortableApplyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Package);
        ArgumentNullException.ThrowIfNull(request.Plan);
        if (request.ReceiptBatchId == Guid.Empty)
        {
            throw new ArgumentException(
                "Receipt batch ID cannot be empty.",
                nameof(request));
        }
        await database.InitializeAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        GachaPortableApplyResult? result = null;
        await database.Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            CommitResultRow? committed = ReadCommitResult(
                connection,
                request.OperationId);
            if (committed is not null)
            {
                result = ReadCommittedPortableResult(
                    connection,
                    committed);
                return;
            }

            PortablePreparation preparation;
            try
            {
                preparation = PreparePortableApply(
                    connection,
                    request,
                    cancellationToken);
            }
            catch (PortableApplySuppressedException exception)
            {
                result = new GachaPortableApplyResult(
                    ChangeExecutionStatus.Suppressed,
                    ChangeSetId: null,
                    TargetArchiveId: exception.Warnings[0].ArchiveId,
                    Accounts: [],
                    InsertedRecordCount: 0,
                    UpdatedRecordCount: 0,
                    SkippedRecordCount: 0,
                    exception.Message,
                    exception.Warnings[0],
                    ReintroductionWarnings: exception.Warnings);
                return;
            }
            catch (PortableApplyConflictException exception)
            {
                result = new GachaPortableApplyResult(
                    ChangeExecutionStatus.Conflict,
                    ChangeSetId: null,
                    TargetArchiveId: null,
                    Accounts: [],
                    InsertedRecordCount: 0,
                    UpdatedRecordCount: 0,
                    SkippedRecordCount: 0,
                    exception.Message);
                return;
            }

            bool hasPersistentChange =
                preparation.CreateArchive ||
                preparation.IdentitiesToInsert.Count > 0 ||
                preparation.Accounts.Any(account => account.CreateAccount) ||
                preparation.AliasesToInsert.Count > 0 ||
                preparation.Mutations.Count > 0;
            if (!hasPersistentChange)
            {
                InsertPortableNoOpCommitResult(connection, request);
                result = new GachaPortableApplyResult(
                    ChangeExecutionStatus.NoOp,
                    ChangeSetId: null,
                    preparation.ArchiveId,
                    preparation.Accounts.Select(
                        account => account.ToResult()).ToArray(),
                    InsertedRecordCount: 0,
                    UpdatedRecordCount: 0,
                    preparation.Accounts.Sum(
                        account => account.SkippedRecordCount));
                SavePortableApplySummary(connection, request.OperationId, result);
                return;
            }

            bool infrastructureChanged =
                preparation.CreateArchive ||
                preparation.IdentitiesToInsert.Count > 0 ||
                preparation.Accounts.Any(account => account.CreateAccount) ||
                preparation.AliasesToInsert.Count > 0;
            if (preparation.Mutations.Count > 0)
            {
                HistoryCleanupPlan? cleanupPlan = BuildCleanupPlan(
                    connection,
                    request.OperationId,
                    captureUndoRequested: !infrastructureChanged,
                    preparation.Mutations);
                if (cleanupPlan is not null)
                {
                    if (cleanupPlan.Candidates.Count == 0 ||
                        cleanupPlan.AvailableBytes +
                        cleanupPlan.ReclaimableBytes <
                        cleanupPlan.RequiredBytes)
                    {
                        throw new IOException(
                            "There is not enough storage for the Portable Gacha apply, even after eligible undo material cleanup.");
                    }
                    if (request.CleanupConfirmationId !=
                        cleanupPlan.ConfirmationId)
                    {
                        result = new GachaPortableApplyResult(
                            ChangeExecutionStatus.NeedsConfirmation,
                            ChangeSetId: null,
                            preparation.ArchiveId,
                            Accounts: [],
                            InsertedRecordCount: 0,
                            UpdatedRecordCount: 0,
                            SkippedRecordCount: 0,
                            CleanupPlan: cleanupPlan);
                        return;
                    }

                    EvictChangeSets(
                        connection,
                        cleanupPlan.Candidates.Select(
                            candidate => candidate.ChangeSetId));
                }
            }

            if (preparation.CreateArchive)
            {
                connection.Execute(
                    """
                    INSERT INTO PlayerArchives
                        (Id, Name, CreatedAtUtcTicks, UpdatedAtUtcTicks)
                    VALUES (?, ?, ?, ?);
                    """,
                    preparation.ArchiveId.ToString("D"),
                    request.Plan.Archive.ProposedName,
                    request.ReceivedAt.UtcDateTime.Ticks,
                    request.ReceivedAt.UtcDateTime.Ticks);
            }
            foreach (GameRoleIdentity identity in
                     preparation.IdentitiesToInsert)
            {
                connection.Insert(GameRoleIdentityRow.FromDomain(identity));
            }
            foreach (PreparedPortableAccount account in
                     preparation.Accounts.Where(account =>
                         account.CreateAccount))
            {
                connection.Execute(
                    """
                    INSERT INTO GameAccounts
                        (Id, PlayerArchiveId, GameRoleIdentityId, Uid,
                         ServerRegion, DisplayName, IsPlaceholder,
                         CreatedAtUtcTicks, UpdatedAtUtcTicks)
                    VALUES (?, ?, ?, ?, ?, ?, 0, ?, ?);
                    """,
                    account.TargetAccountId.ToString("D"),
                    preparation.ArchiveId.ToString("D"),
                    account.TargetIdentityId.ToString(),
                    account.Source.RoleIdentity.NaturalIdentity.Uid,
                    (int)MapServerRegion(
                        account.Source.RoleIdentity.NaturalIdentity),
                    account.Source.DisplayName,
                    request.ReceivedAt.UtcDateTime.Ticks,
                    request.ReceivedAt.UtcDateTime.Ticks);
            }
            foreach (PreparedMutation mutation in preparation.Mutations)
            {
                ApplyBusinessMutation(connection, mutation);
            }

            Guid changeSetId = Guid.NewGuid();
            InsertPortableChangeSet(
                connection,
                request,
                changeSetId,
                preparation.ArchiveId,
                preparation.Mutations.Count);
            foreach ((GameRoleIdentityId source, GameRoleIdentityId target)
                     in preparation.AliasesToInsert)
            {
                connection.Execute(
                    """
                    INSERT INTO RoleIdentityAliases
                        (SourceIdentityId, TargetIdentityId,
                         CreatedByChangeSetId)
                    VALUES (?, ?, ?);
                    """,
                    source.ToString(),
                    target.ToString(),
                    changeSetId.ToString("D"));
            }

            bool undoEligible =
                !infrastructureChanged &&
                preparation.Mutations.Count > 0 &&
                ReadUndoLimit(connection, preparation.ArchiveId) > 0;
            long materialBytes = 0;
            foreach (PreparedMutation mutation in preparation.Mutations)
            {
                InsertEntityChangeAndRevision(
                    connection,
                    changeSetId,
                    request.ReceivedAt,
                    mutation);
                if (undoEligible)
                {
                    materialBytes += InsertUndoMaterial(
                        connection,
                        changeSetId,
                        mutation);
                }
            }
            connection.Execute(
                """
                INSERT INTO OperationHistory
                    (ChangeSetId, IsUndoEligible, IneligibilityReason,
                     UndoneByChangeSetId, MaterialBytes)
                VALUES (?, ?, ?, NULL, ?);
                """,
                changeSetId.ToString("D"),
                undoEligible,
                (int)(undoEligible
                    ? UndoIneligibilityReason.None
                    : UndoIneligibilityReason.Disabled),
                materialBytes);

            Guid receiptId = Guid.NewGuid();
            connection.Execute(
                """
                INSERT INTO PortableImportReceipts
                    (ReceiptId, ChangeSetId, PackageFingerprint,
                     ReceivedAtUtcTicks, ReceivedAtOffsetMinutes,
                     ReceiptBatchId, SourceArchiveId, TargetArchiveId,
                     AccountCount, RecordCount)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?);
                """,
                receiptId.ToString("D"),
                changeSetId.ToString("D"),
                request.Plan.PackageFingerprint,
                request.ReceivedAt.UtcDateTime.Ticks,
                checked((int)request.ReceivedAt.Offset.TotalMinutes),
                request.ReceiptBatchId.ToString("D"),
                request.Package.SourceArchive.ArchiveReference.ToString("D"),
                preparation.ArchiveId.ToString("D"),
                preparation.Accounts.Count,
                preparation.Mutations.Count);
            foreach (PreparedPortableAccount account in
                     preparation.Accounts)
            {
                connection.Execute(
                    """
                    INSERT INTO PortableImportReceiptAccounts
                        (ReceiptId, SourceAccountId, TargetAccountId,
                         SourceRoleIdentityId, TargetRoleIdentityId)
                    VALUES (?, ?, ?, ?, ?);
                    """,
                    receiptId.ToString("D"),
                    account.Source.AccountReference.ToString("D"),
                    account.TargetAccountId.ToString("D"),
                    account.Source.RoleIdentity.Id.ToString(),
                    account.TargetIdentityId.ToString());
            }
            foreach (ActiveTombstone tombstone in
                     preparation.ConfirmedReintroductions)
            {
                connection.Execute(
                    """
                    UPDATE LocalOnlyTombstones
                    SET IsActive = 0, ReintroducedByChangeSetId = ?
                    WHERE TombstoneKey = ? AND TombstoneVersion = ?
                        AND IsActive = 1;
                    """,
                    changeSetId.ToString("D"),
                    tombstone.TombstoneKey,
                    tombstone.TombstoneVersion);
            }
            InsertPortableCommitResult(
                connection,
                request,
                changeSetId,
                preparation.Mutations.Count);
            if (undoEligible)
            {
                ApplyCapacityLimits(
                    connection,
                    [preparation.ArchiveId]);
            }

            result = new GachaPortableApplyResult(
                ChangeExecutionStatus.Applied,
                changeSetId,
                preparation.ArchiveId,
                preparation.Accounts.Select(
                    account => account.ToResult()).ToArray(),
                preparation.Accounts.Sum(
                    account => account.InsertedRecordCount),
                preparation.Accounts.Sum(
                    account => account.UpdatedRecordCount),
                preparation.Accounts.Sum(
                    account => account.SkippedRecordCount));
            SavePortableApplySummary(connection, request.OperationId, result);
        });

        return result ?? throw new InvalidOperationException(
            "The Portable Gacha apply transaction did not produce a result.");
    }

    public async Task<GachaPortableApplyResult> ApplyAsync(
        GachaPortableIndexedApplyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Package);
        ArgumentNullException.ThrowIfNull(request.Plan);
        if (request.ReceiptBatchId == Guid.Empty)
        {
            throw new ArgumentException(
                "Receipt batch ID cannot be empty.",
                nameof(request));
        }
        await database.InitializeAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        GachaPortableApplyResult? result = null;
        await database.Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            CommitResultRow? committed = ReadCommitResult(
                connection,
                request.OperationId);
            if (committed is not null)
            {
                result = ReadCommittedPortableResult(connection, committed);
                return;
            }

            IndexedPortablePreparation preparation;
            try
            {
                preparation = PrepareIndexedPortableApply(
                    connection,
                    request,
                    cancellationToken);
            }
            catch (PortableApplySuppressedException exception)
            {
                result = new GachaPortableApplyResult(
                    ChangeExecutionStatus.Suppressed,
                    ChangeSetId: null,
                    exception.Warnings[0].ArchiveId,
                    Accounts: [],
                    InsertedRecordCount: 0,
                    UpdatedRecordCount: 0,
                    SkippedRecordCount: 0,
                    exception.Message,
                    exception.Warnings[0],
                    ReintroductionWarnings: exception.Warnings);
                return;
            }
            catch (PortableApplyConflictException exception)
            {
                result = new GachaPortableApplyResult(
                    ChangeExecutionStatus.Conflict,
                    ChangeSetId: null,
                    TargetArchiveId: null,
                    Accounts: [],
                    InsertedRecordCount: 0,
                    UpdatedRecordCount: 0,
                    SkippedRecordCount: 0,
                    exception.Message);
                return;
            }

            bool infrastructureChanged =
                preparation.CreateArchive ||
                preparation.IdentitiesToInsert.Count > 0 ||
                preparation.Accounts.Any(account => account.CreateAccount) ||
                preparation.AliasesToInsert.Count > 0;
            bool hasPersistentChange =
                infrastructureChanged || preparation.MutationCount > 0;
            if (!hasPersistentChange)
            {
                InsertIndexedPortableNoOpCommitResult(connection, request);
                result = new GachaPortableApplyResult(
                    ChangeExecutionStatus.NoOp,
                    ChangeSetId: null,
                    preparation.ArchiveId,
                    preparation.Accounts.Select(
                        account => account.ToResult()).ToArray(),
                    InsertedRecordCount: 0,
                    UpdatedRecordCount: 0,
                    preparation.Accounts.Sum(
                        account => account.SkippedRecordCount));
                SavePortableApplySummary(connection, request.OperationId, result);
                return;
            }

            if (preparation.MutationCount > 0)
            {
                HistoryCleanupPlan? cleanupPlan = BuildCleanupPlan(
                    connection,
                    request.OperationId,
                    captureUndoRequested: !infrastructureChanged,
                    [preparation.ArchiveId],
                    preparation.MutationCount,
                    preparation.SnapshotBytes);
                if (cleanupPlan is not null)
                {
                    if (cleanupPlan.Candidates.Count == 0 ||
                        cleanupPlan.AvailableBytes +
                        cleanupPlan.ReclaimableBytes < cleanupPlan.RequiredBytes)
                    {
                        throw new IOException(
                            "There is not enough storage for the Portable Gacha apply, even after eligible undo material cleanup.");
                    }
                    if (request.CleanupConfirmationId !=
                        cleanupPlan.ConfirmationId)
                    {
                        result = new GachaPortableApplyResult(
                            ChangeExecutionStatus.NeedsConfirmation,
                            ChangeSetId: null,
                            preparation.ArchiveId,
                            Accounts: [],
                            InsertedRecordCount: 0,
                            UpdatedRecordCount: 0,
                            SkippedRecordCount: 0,
                            CleanupPlan: cleanupPlan);
                        return;
                    }
                    EvictChangeSets(
                        connection,
                        cleanupPlan.Candidates.Select(
                            candidate => candidate.ChangeSetId));
                }
            }

            InsertIndexedPortableParents(connection, request, preparation);
            Guid changeSetId = Guid.NewGuid();
            InsertIndexedPortableChangeSet(
                connection,
                request,
                changeSetId,
                preparation.ArchiveId,
                preparation.MutationCount);
            foreach ((GameRoleIdentityId source, GameRoleIdentityId target)
                     in preparation.AliasesToInsert)
            {
                connection.Execute(
                    """
                    INSERT INTO RoleIdentityAliases
                        (SourceIdentityId, TargetIdentityId,
                         CreatedByChangeSetId)
                    VALUES (?, ?, ?);
                    """,
                    source.ToString(),
                    target.ToString(),
                    changeSetId.ToString("D"));
            }

            bool undoEligible =
                !infrastructureChanged &&
                preparation.MutationCount > 0 &&
                ReadUndoLimit(connection, preparation.ArchiveId) > 0;
            long materialBytes = ApplyIndexedPortableMutations(
                connection,
                request,
                preparation,
                changeSetId,
                undoEligible,
                cancellationToken);
            InsertIndexedPortableHistoryAndReceipt(
                connection,
                request,
                preparation,
                changeSetId,
                undoEligible,
                materialBytes);
            if (undoEligible)
            {
                ApplyCapacityLimits(connection, [preparation.ArchiveId]);
            }

            result = new GachaPortableApplyResult(
                ChangeExecutionStatus.Applied,
                changeSetId,
                preparation.ArchiveId,
                preparation.Accounts.Select(
                    account => account.ToResult()).ToArray(),
                preparation.Accounts.Sum(
                    account => account.InsertedRecordCount),
                preparation.Accounts.Sum(
                    account => account.UpdatedRecordCount),
                preparation.Accounts.Sum(
                    account => account.SkippedRecordCount));
            SavePortableApplySummary(connection, request.OperationId, result);
        });

        return result ?? throw new InvalidOperationException(
            "The indexed Portable Gacha apply transaction did not produce a result.");
    }

    public async Task<int> GetUndoLimitAsync(
        Guid archiveId,
        CancellationToken cancellationToken = default)
    {
        ValidateArchiveId(archiveId);
        await database.InitializeAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        await EnsureArchiveExistsAsync(archiveId);
        return await database.Connection.ExecuteScalarAsync<int?>(
                """
                SELECT UndoLimit
                FROM ArchiveUndoSettings
                WHERE ArchiveId = ?;
                """,
                archiveId.ToString("D")) ??
            UndoRetentionPolicy.DefaultLimit;
    }

    public async Task<UndoLimitChangeResult> SetUndoLimitAsync(
        Guid archiveId,
        int undoLimit,
        CancellationToken cancellationToken = default)
    {
        ValidateArchiveId(archiveId);
        UndoRetentionPolicy.ValidateLimit(undoLimit);
        await database.InitializeAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        UndoLimitChangeResult? result = null;
        await database.Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureArchiveExists(connection, archiveId);
            int previous = ReadUndoLimit(connection, archiveId);
            connection.Execute(
                """
                INSERT INTO ArchiveUndoSettings (ArchiveId, UndoLimit)
                VALUES (?, ?)
                ON CONFLICT(ArchiveId)
                DO UPDATE SET UndoLimit = excluded.UndoLimit;
                """,
                archiveId.ToString("D"),
                undoLimit);

            Guid[] evictions = undoLimit == 0
                ? []
                : FindCapacityEvictions(
                    connection,
                    archiveId,
                    undoLimit);
            EvictChangeSets(connection, evictions);
            result = new UndoLimitChangeResult(
                previous,
                undoLimit,
                evictions);
        });
        return result!;
    }

    public async Task<IReadOnlyList<OperationHistoryItem>> GetHistoryAsync(
        Guid archiveId,
        int count,
        CancellationToken cancellationToken = default)
    {
        ValidateArchiveId(archiveId);
        if (count <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(count),
                "History count must be positive.");
        }
        await database.InitializeAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        await EnsureArchiveExistsAsync(archiveId);

        List<OperationHistoryReadRow> rows =
            await database.Connection.QueryAsync<OperationHistoryReadRow>(
                """
                SELECT d.ChangeSetId, d.OperationKind,
                       d.CommittedAtUtcTicks, d.CommittedAtOffsetMinutes,
                       d.Summary, d.AffectedRecordCount,
                       h.IsUndoEligible, h.IneligibilityReason,
                       h.UndoneByChangeSetId
                FROM DataChangeSets d
                INNER JOIN DataChangeSetArchives a
                    ON a.ChangeSetId = d.ChangeSetId
                INNER JOIN OperationHistory h
                    ON h.ChangeSetId = d.ChangeSetId
                WHERE a.ArchiveId = ?
                ORDER BY d.rowid DESC
                LIMIT ?;
                """,
                archiveId.ToString("D"),
                count);
        var result = new List<OperationHistoryItem>(rows.Count);
        foreach (OperationHistoryReadRow row in rows)
        {
            List<ArchiveIdRow> archiveRows =
                await database.Connection.QueryAsync<ArchiveIdRow>(
                    """
                    SELECT ArchiveId FROM DataChangeSetArchives
                    WHERE ChangeSetId = ? ORDER BY ArchiveId;
                    """,
                    row.ChangeSetId);
            result.Add(new OperationHistoryItem(
                ParseRequiredGuid(row.ChangeSetId, "change set"),
                (DataChangeOperationKind)row.OperationKind,
                ReadTimestamp(
                    row.CommittedAtUtcTicks,
                    row.CommittedAtOffsetMinutes),
                row.Summary,
                row.AffectedRecordCount,
                row.IsUndoEligible,
                (UndoIneligibilityReason)row.IneligibilityReason,
                ParseOptionalGuid(row.UndoneByChangeSetId),
                archiveRows.Select(item => ParseRequiredGuid(
                    item.ArchiveId,
                    "archive"))
                .ToArray()));
        }
        return result;
    }

    public async Task<IReadOnlyList<GachaRevisionItem>> GetRevisionsAsync(
        Guid changeSetId,
        CancellationToken cancellationToken = default)
    {
        if (changeSetId == Guid.Empty)
        {
            throw new ArgumentException(
                "Change set ID cannot be empty.",
                nameof(changeSetId));
        }
        await database.InitializeAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        List<GachaRevisionReadRow> rows =
            await database.Connection.QueryAsync<GachaRevisionReadRow>(
                """
                SELECT RevisionId, ChangeSetId, GameAccountId,
                       ExternalRecordId, ChangeKind, BeforeVersion,
                       AfterVersion, BeforeSnapshotJson, AfterSnapshotJson,
                       CreatedAtUtcTicks, CreatedAtOffsetMinutes
                FROM GachaRevisions
                WHERE ChangeSetId = ?
                ORDER BY rowid;
                """,
                changeSetId.ToString("D"));
        return rows.Select(row => new GachaRevisionItem(
                ParseRequiredGuid(row.RevisionId, "revision"),
                ParseRequiredGuid(row.ChangeSetId, "change set"),
                new GachaFactReference(
                    ParseRequiredGuid(row.GameAccountId, "game account"),
                    row.ExternalRecordId),
                (EntityChangeKind)row.ChangeKind,
                row.BeforeVersion is long before
                    ? new FactVersion(before)
                    : null,
                row.AfterVersion is long after
                    ? new FactVersion(after)
                    : null,
                DeserializeSnapshot(row.BeforeSnapshotJson)?.ToDomain(),
                DeserializeSnapshot(row.AfterSnapshotJson)?.ToDomain(),
                ReadTimestamp(
                    row.CreatedAtUtcTicks,
                    row.CreatedAtOffsetMinutes ?? 0)))
            .ToArray();
    }

    public Task<IReadOnlyList<GachaRevisionItem>> GetRecordRevisionsAsync(
        GachaFactReference reference, CancellationToken cancellationToken = default) =>
        ReadRevisionsAsync(reference.GameAccountId, reference.ExternalRecordId, cancellationToken);

    public Task<IReadOnlyList<GachaRevisionItem>>
        GetRevisionsByAccountAsync(
            Guid gameAccountId,
            CancellationToken cancellationToken = default) =>
        ReadRevisionsAsync(gameAccountId, null, cancellationToken);

    private async Task<IReadOnlyList<GachaRevisionItem>> ReadRevisionsAsync(
        Guid gameAccountId, string? externalRecordId, CancellationToken cancellationToken)
    {
        if (gameAccountId == Guid.Empty)
        {
            throw new ArgumentException(
                "Game account ID cannot be empty.",
                nameof(gameAccountId));
        }
        await database.InitializeAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        string account = gameAccountId.ToString("D");
        string recordFilter = externalRecordId is null ? "" : " AND ExternalRecordId = ?";
        object[] arguments = externalRecordId is null ? [account] : [account, externalRecordId];
        List<GachaRevisionReadRow> rows =
            await database.Connection.QueryAsync<GachaRevisionReadRow>(
                $"""
                SELECT RevisionId, ChangeSetId, GameAccountId,
                       ExternalRecordId, ChangeKind, BeforeVersion,
                       AfterVersion, BeforeSnapshotJson, AfterSnapshotJson,
                       CreatedAtUtcTicks, CreatedAtOffsetMinutes
                FROM GachaRevisions
                WHERE GameAccountId = ?{recordFilter}
                ORDER BY CreatedAtUtcTicks, rowid;
                """,
                arguments);
        cancellationToken.ThrowIfCancellationRequested();
        return rows.Select(row => new GachaRevisionItem(
                ParseRequiredGuid(row.RevisionId, "revision"),
                ParseRequiredGuid(row.ChangeSetId, "change set"),
                new GachaFactReference(
                    ParseRequiredGuid(row.GameAccountId, "game account"),
                    row.ExternalRecordId),
                (EntityChangeKind)row.ChangeKind,
                row.BeforeVersion is long before
                    ? new FactVersion(before)
                    : null,
                row.AfterVersion is long after
                    ? new FactVersion(after)
                    : null,
                DeserializeSnapshot(row.BeforeSnapshotJson)?.ToDomain(),
                DeserializeSnapshot(row.AfterSnapshotJson)?.ToDomain(),
                ReadTimestamp(
                    row.CreatedAtUtcTicks,
                    row.CreatedAtOffsetMinutes ?? 0)))
            .ToArray();
    }

    internal async Task<GachaRevisionItem?> FindRevisionAsync(
        Guid gameAccountId,
        Guid revisionId,
        CancellationToken cancellationToken = default)
    {
        if (gameAccountId == Guid.Empty)
        {
            throw new ArgumentException(
                "Game account ID cannot be empty.",
                nameof(gameAccountId));
        }
        if (revisionId == Guid.Empty)
        {
            throw new ArgumentException(
                "Revision ID cannot be empty.",
                nameof(revisionId));
        }
        await database.InitializeAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        GachaRevisionReadRow? row = (await database.Connection
                .QueryAsync<GachaRevisionReadRow>(
                    """
                    SELECT RevisionId, ChangeSetId, GameAccountId,
                           ExternalRecordId, ChangeKind, BeforeVersion,
                           AfterVersion, BeforeSnapshotJson, AfterSnapshotJson,
                           CreatedAtUtcTicks, CreatedAtOffsetMinutes
                    FROM GachaRevisions
                    WHERE GameAccountId = ? AND RevisionId = ?;
                    """,
                    gameAccountId.ToString("D"),
                    revisionId.ToString("D")))
            .SingleOrDefault();
        return row is null
            ? null
            : new GachaRevisionItem(
                ParseRequiredGuid(row.RevisionId, "revision"),
                ParseRequiredGuid(row.ChangeSetId, "change set"),
                new GachaFactReference(
                    ParseRequiredGuid(row.GameAccountId, "game account"),
                    row.ExternalRecordId),
                (EntityChangeKind)row.ChangeKind,
                row.BeforeVersion is long before
                    ? new FactVersion(before)
                    : null,
                row.AfterVersion is long after
                    ? new FactVersion(after)
                    : null,
                DeserializeSnapshot(row.BeforeSnapshotJson)?.ToDomain(),
                DeserializeSnapshot(row.AfterSnapshotJson)?.ToDomain(),
                ReadTimestamp(
                    row.CreatedAtUtcTicks,
                    row.CreatedAtOffsetMinutes ?? 0));
    }

    private static IndexedPortablePreparation PrepareIndexedPortableApply(
        SQLiteConnection connection,
        GachaPortableIndexedApplyRequest request,
        CancellationToken cancellationToken)
    {
        if (!request.Plan.CanApply ||
            !string.Equals(
                request.Package.PackageFingerprint,
                request.Plan.PackageFingerprint,
                StringComparison.Ordinal))
        {
            throw new PortableApplyConflictException(
                "The Portable package or plan changed after preview.");
        }

        Guid archiveId;
        bool createArchive;
        if (request.Plan.Archive.Kind ==
            GachaPortableArchivePlanKind.CreateNew)
        {
            archiveId = request.Plan.Archive.ProposedArchiveId ??
                throw new PortableApplyConflictException(
                    "The plan has no proposed archive ID.");
            createArchive = true;
            if (connection.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM PlayerArchives WHERE Id = ?;",
                    archiveId.ToString("D")) != 0)
            {
                throw new PortableApplyConflictException(
                    "The proposed archive ID is already in use.");
            }
            if (request.Plan.RequireUniqueArchiveNames &&
                connection.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM PlayerArchives WHERE Name = ?;",
                    request.Plan.Archive.ProposedName) != 0)
            {
                throw new PortableApplyConflictException(
                    "The proposed archive name is no longer unique.");
            }
        }
        else if (request.Plan.Archive.Kind ==
                 GachaPortableArchivePlanKind.MapExisting)
        {
            archiveId = request.Plan.Archive.TargetArchiveId ??
                throw new PortableApplyConflictException(
                    "The plan has no target archive ID.");
            createArchive = false;
            PortableArchiveStateRow? archive =
                connection.Query<PortableArchiveStateRow>(
                        """
                        SELECT Id, Name, UpdatedAtUtcTicks
                        FROM PlayerArchives
                        WHERE Id = ?;
                        """,
                        archiveId.ToString("D"))
                    .SingleOrDefault();
            if (archive is null ||
                archive.Name != request.Plan.Archive.ProposedName ||
                request.Plan.Archive.TargetArchiveUpdatedAt is null ||
                archive.UpdatedAtUtcTicks != request.Plan.Archive
                    .TargetArchiveUpdatedAt.Value.UtcDateTime.Ticks)
            {
                throw new PortableApplyConflictException(
                    "The target archive changed after it was planned.");
            }
        }
        else
        {
            throw new PortableApplyConflictException(
                "The Portable import still requires an archive selection.");
        }

        Dictionary<Guid, GachaPortableAccountImportPlan> plans =
            request.Plan.Accounts.ToDictionary(
                plan => plan.SourceAccountReference);
        if (plans.Count != request.Plan.Accounts.Count ||
            request.Package.Accounts.Any(account =>
                !plans.ContainsKey(account.AccountReference)))
        {
            throw new PortableApplyConflictException(
                "The Portable account mapping is ambiguous.");
        }

        var identitiesToInsert = new Dictionary<
            GameRoleIdentityId,
            GameRoleIdentity>();
        var aliasesToInsert = new List<(
            GameRoleIdentityId Source,
            GameRoleIdentityId Target)>();
        var accounts = new List<PreparedIndexedPortableAccount>(
            request.Package.Accounts.Count);
        var warnings = new List<TombstoneReintroductionWarning>();
        bool archiveHasTombstones = connection.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM LocalOnlyTombstones WHERE ArchiveId = ?;",
            archiveId.ToString("D")) > 0;
        int mutationCount = 0;
        long snapshotBytes = 0;

        foreach (GachaPortableIndexedAccount source in request.Package.Accounts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GachaPortableAccountImportPlan plan = plans[source.AccountReference];
            GameRoleIdentityId targetIdentityId =
                plan.Identity.TargetIdentityId ??
                throw new PortableApplyConflictException(
                    "The account plan has no target identity.");
            PrepareIndexedIdentity(
                connection,
                source,
                plan,
                targetIdentityId,
                identitiesToInsert,
                aliasesToInsert);
            (Guid targetAccountId, bool createAccount) =
                ValidateIndexedTargetAccount(
                    connection,
                    archiveId,
                    targetIdentityId,
                    plan);
            // A newly proposed account has no current facts. When its archive
            // also has no deletion marker (including inactive version high
            // water) and the account GUID has no historical fact reference,
            // every planned Add starts at version 1. This avoids two rounds
            // of per-record state/version lookups while preserving the
            // conservative path for purge/reintroduction.
            bool useFreshAccountFastPath = createAccount &&
                !archiveHasTombstones &&
                !HasHistoricalFactReferences(
                    connection,
                    targetAccountId);

            int inserted = 0;
            int updated = 0;
            int skipped = 0;
            for (int offset = 0;
                 offset < source.RecordCount;
                 offset += 500)
            {
                cancellationToken.ThrowIfCancellationRequested();
                IReadOnlyList<GachaPortableIndexedPlanEntry> page =
                    request.Package.ReadPlanPage(
                        source.AccountReference,
                        offset,
                        500);
                foreach (GachaPortableIndexedPlanEntry entry in page)
                {
                    PreparedMutation? mutation = useFreshAccountFastPath
                        ? PrepareFreshAccountMutation(
                            entry,
                            archiveId,
                            targetAccountId)
                        : PrepareIndexedMutation(
                            connection,
                            entry,
                            archiveId,
                            targetAccountId,
                            targetIdentityId,
                            request.Plan.Mode,
                            request.ReintroductionConfirmations ?? [],
                            warnings);
                    switch (entry.Kind)
                    {
                        case GachaPortableIndexedPlanKind.Add:
                            inserted++;
                            break;
                        case GachaPortableIndexedPlanKind.Replace:
                            updated++;
                            break;
                        case GachaPortableIndexedPlanKind.Skip:
                            skipped++;
                            break;
                        default:
                            throw new PortableApplyConflictException(
                                "The indexed plan contains a conflict entry.");
                    }
                    if (mutation is not null)
                    {
                        mutationCount++;
                        snapshotBytes = checked(
                            snapshotBytes + GetSnapshotBytes(mutation));
                    }
                }
            }

            if (inserted != plan.AddCount ||
                updated != plan.ReplaceCount ||
                skipped != plan.SkipCount ||
                plan.ConflictCount != 0)
            {
                throw new PortableApplyConflictException(
                    "The target Gacha facts changed after they were planned.");
            }
            accounts.Add(new PreparedIndexedPortableAccount(
                source,
                targetAccountId,
                targetIdentityId,
                createAccount,
                useFreshAccountFastPath,
                inserted,
                updated,
                skipped));
        }

        if (warnings.Count > 0)
        {
            throw new PortableApplySuppressedException(warnings);
        }
        if (accounts.Sum(account => account.InsertedRecordCount) !=
                request.Plan.Preview.AddCount ||
            accounts.Sum(account => account.UpdatedRecordCount) !=
                request.Plan.Preview.ReplaceCount ||
            accounts.Sum(account => account.SkippedRecordCount) !=
                request.Plan.Preview.SkipCount ||
            mutationCount != request.Plan.Preview.AddCount +
                request.Plan.Preview.ReplaceCount)
        {
            throw new PortableApplyConflictException(
                "The Portable preview no longer matches the current target.");
        }

        return new IndexedPortablePreparation(
            archiveId,
            createArchive,
            identitiesToInsert.Values.ToArray(),
            aliasesToInsert,
            accounts,
            mutationCount,
            snapshotBytes);
    }

    private static void PrepareIndexedIdentity(
        SQLiteConnection connection,
        GachaPortableIndexedAccount source,
        GachaPortableAccountImportPlan plan,
        GameRoleIdentityId targetIdentityId,
        IDictionary<GameRoleIdentityId, GameRoleIdentity> identitiesToInsert,
        ICollection<(GameRoleIdentityId Source, GameRoleIdentityId Target)>
            aliasesToInsert)
    {
        PortableIdentityStateRow? sourceIdentity =
            ReadIdentity(connection, source.RoleIdentity.Id);
        if (sourceIdentity is not null &&
            sourceIdentity.ToNaturalIdentity() !=
                source.RoleIdentity.NaturalIdentity)
        {
            throw new PortableApplyConflictException(
                "The source identity GUID now refers to another natural identity.");
        }
        PortableIdentityStateRow? targetIdentity =
            ReadIdentity(connection, targetIdentityId);
        if (targetIdentity is null)
        {
            if (plan.Identity.Kind !=
                    GachaPortableIdentityPlanKind.PreserveSource ||
                targetIdentityId != source.RoleIdentity.Id)
            {
                throw new PortableApplyConflictException(
                    "The planned target identity no longer exists.");
            }
            identitiesToInsert[targetIdentityId] = source.RoleIdentity;
        }
        else if (targetIdentity.ToNaturalIdentity() !=
                 source.RoleIdentity.NaturalIdentity)
        {
            throw new PortableApplyConflictException(
                "The target identity no longer matches the source natural identity.");
        }

        if (source.RoleIdentity.Id == targetIdentityId)
        {
            return;
        }
        PortableAliasRow? alias = connection.Query<PortableAliasRow>(
                """
                SELECT SourceIdentityId, TargetIdentityId
                FROM RoleIdentityAliases
                WHERE SourceIdentityId = ?;
                """,
                source.RoleIdentity.Id.ToString())
            .SingleOrDefault();
        if (alias is not null &&
            alias.TargetIdentityId != targetIdentityId.ToString())
        {
            throw new PortableApplyConflictException(
                "The source identity already has another alias target.");
        }
        if (connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM RoleIdentityAliases " +
                "WHERE SourceIdentityId = ?;",
                targetIdentityId.ToString()) != 0)
        {
            throw new PortableApplyConflictException(
                "The planned identity alias would create an alias chain.");
        }
        if (alias is null)
        {
            aliasesToInsert.Add((source.RoleIdentity.Id, targetIdentityId));
        }
    }

    private static (Guid TargetAccountId, bool CreateAccount)
        ValidateIndexedTargetAccount(
            SQLiteConnection connection,
            Guid archiveId,
            GameRoleIdentityId targetIdentityId,
            GachaPortableAccountImportPlan plan)
    {
        if (plan.TargetAccountId is Guid existingAccountId)
        {
            PortableAccountStateRow? targetAccount = ReadPortableAccount(
                connection,
                existingAccountId);
            if (targetAccount is null ||
                targetAccount.PlayerArchiveId != archiveId.ToString("D") ||
                targetAccount.GameRoleIdentityId != targetIdentityId.ToString() ||
                plan.TargetAccountUpdatedAt is null ||
                targetAccount.UpdatedAtUtcTicks !=
                    plan.TargetAccountUpdatedAt.Value.UtcDateTime.Ticks)
            {
                throw new PortableApplyConflictException(
                    "A target account changed after it was planned.");
            }
            int actualCount = connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM GachaRecords WHERE GameAccountId = ?;",
                existingAccountId.ToString("D"));
            if (actualCount != plan.TargetRecordCountAtPlan)
            {
                throw new PortableApplyConflictException(
                    "A target account record count changed after it was planned.");
            }
            return (existingAccountId, false);
        }

        Guid proposedAccountId = plan.ProposedAccountId ??
            throw new PortableApplyConflictException(
                "The plan has no proposed account ID.");
        if (connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM GameAccounts WHERE Id = ?;",
                proposedAccountId.ToString("D")) != 0)
        {
            throw new PortableApplyConflictException(
                "The proposed account ID is already in use.");
        }
        return (proposedAccountId, true);
    }

    private static PreparedMutation? PrepareIndexedMutation(
        SQLiteConnection connection,
        GachaPortableIndexedPlanEntry entry,
        Guid archiveId,
        Guid targetAccountId,
        GameRoleIdentityId targetIdentityId,
        GachaPortableApplyMode mode,
        IReadOnlyList<TombstoneReintroductionConfirmation> confirmations,
        ICollection<TombstoneReintroductionWarning> warnings)
    {
        var reference = new GachaFactReference(
            targetAccountId,
            entry.Source.ExternalRecordId);
        GachaRecord targetRecord = entry.Source with
        {
            GameAccountId = targetAccountId
        };
        GachaRecordRow proposed = GachaRecordRow.FromDomain(targetRecord);
        GachaFactReadRow? current = ReadCurrent(connection, reference);
        if (entry.Kind == GachaPortableIndexedPlanKind.Skip)
        {
            if (current is null ||
                !PortableFactsEqual(
                    current.ToGachaRow().ToDomain(),
                    targetRecord))
            {
                throw new PortableApplyConflictException(
                    $"Gacha fact {reference} changed after planning.");
            }
            return null;
        }
        if (entry.Kind == GachaPortableIndexedPlanKind.Replace)
        {
            if (mode != GachaPortableApplyMode.ReplaceExisting ||
                current is null ||
                entry.ExpectedTarget is null ||
                !PortableFactsEqual(
                    current.ToGachaRow().ToDomain(),
                    entry.ExpectedTarget))
            {
                throw new PortableApplyConflictException(
                    $"Gacha fact {reference} changed after planning.");
            }
            GachaRecordRow before = current.ToGachaRow();
            proposed.Id = before.Id;
            proposed.Version = checked(before.Version + 1);
            GachaRecordChange change = GachaRecordChangeClassifier.Compare(
                before.ToDomain(),
                proposed.ToDomain());
            if (change.Kind == GachaRecordChangeKind.NoOp)
            {
                throw new PortableApplyConflictException(
                    $"Gacha fact {reference} no longer matches the replacement preview.");
            }
            return new PreparedMutation(
                archiveId,
                before,
                proposed,
                change.Kind,
                EntityChangeKind.Update);
        }
        if (entry.Kind != GachaPortableIndexedPlanKind.Add || current is not null)
        {
            throw new PortableApplyConflictException(
                $"Gacha fact {reference} changed after planning.");
        }

        proposed.Version = NextFactVersion(
            connection,
            reference,
            archiveId,
            targetIdentityId);
        string tombstoneKey = CreateTombstoneKey(
            archiveId,
            targetIdentityId,
            reference.ExternalRecordId);
        TombstoneRow? tombstone = connection.Query<TombstoneRow>(
                """
                SELECT TombstoneKey, TombstoneVersion, ArchiveId, IsActive
                FROM LocalOnlyTombstones
                WHERE TombstoneKey = ? AND IsActive = 1;
                """,
                tombstoneKey)
            .SingleOrDefault();
        if (tombstone is not null &&
            !confirmations.Any(confirmation =>
                confirmation.TombstoneKey == tombstoneKey &&
                confirmation.TombstoneVersion == tombstone.TombstoneVersion &&
                confirmation.Reference == reference))
        {
            warnings.Add(new TombstoneReintroductionWarning(
                tombstoneKey,
                tombstone.TombstoneVersion,
                reference,
                archiveId));
        }
        return new PreparedMutation(
            archiveId,
            Before: null,
            proposed,
            GachaRecordChangeKind.Substantive,
            EntityChangeKind.Insert);
    }

    private static bool HasHistoricalFactReferences(
        SQLiteConnection connection,
        Guid gameAccountId) =>
        connection.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM EntityChanges " +
            "WHERE EntityKind = ? AND EntityReference LIKE ?;",
            EntityKind,
            $"{gameAccountId:D}/%") > 0;

    private static PreparedMutation PrepareFreshAccountMutation(
        GachaPortableIndexedPlanEntry entry,
        Guid archiveId,
        Guid targetAccountId)
    {
        if (entry.Kind != GachaPortableIndexedPlanKind.Add ||
            entry.ExpectedTarget is not null)
        {
            throw new PortableApplyConflictException(
                "A fresh Portable account contains a non-add plan entry.");
        }

        GachaRecord targetRecord = entry.Source with
        {
            GameAccountId = targetAccountId
        };
        GachaRecordRow proposed = GachaRecordRow.FromDomain(targetRecord);
        proposed.Version = 1;
        return new PreparedMutation(
            archiveId,
            Before: null,
            proposed,
            GachaRecordChangeKind.Substantive,
            EntityChangeKind.Insert);
    }

    private static long GetSnapshotBytes(PreparedMutation mutation)
    {
        string? before = SerializeSnapshot(mutation.Before);
        string? after = SerializeSnapshot(mutation.After);
        return (before is null ? 0 : Encoding.UTF8.GetByteCount(before)) +
            (after is null ? 0 : Encoding.UTF8.GetByteCount(after));
    }

    private static void InsertIndexedPortableParents(
        SQLiteConnection connection,
        GachaPortableIndexedApplyRequest request,
        IndexedPortablePreparation preparation)
    {
        if (preparation.CreateArchive)
        {
            connection.Execute(
                """
                INSERT INTO PlayerArchives
                    (Id, Name, CreatedAtUtcTicks, UpdatedAtUtcTicks)
                VALUES (?, ?, ?, ?);
                """,
                preparation.ArchiveId.ToString("D"),
                request.Plan.Archive.ProposedName,
                request.ReceivedAt.UtcDateTime.Ticks,
                request.ReceivedAt.UtcDateTime.Ticks);
        }
        foreach (GameRoleIdentity identity in preparation.IdentitiesToInsert)
        {
            connection.Insert(GameRoleIdentityRow.FromDomain(identity));
        }
        foreach (PreparedIndexedPortableAccount account in
                 preparation.Accounts.Where(account => account.CreateAccount))
        {
            connection.Execute(
                """
                INSERT INTO GameAccounts
                    (Id, PlayerArchiveId, GameRoleIdentityId, Uid,
                     ServerRegion, DisplayName, IsPlaceholder,
                     CreatedAtUtcTicks, UpdatedAtUtcTicks)
                VALUES (?, ?, ?, ?, ?, ?, 0, ?, ?);
                """,
                account.TargetAccountId.ToString("D"),
                preparation.ArchiveId.ToString("D"),
                account.TargetIdentityId.ToString(),
                account.Source.RoleIdentity.NaturalIdentity.Uid,
                (int)MapServerRegion(
                    account.Source.RoleIdentity.NaturalIdentity),
                account.Source.DisplayName,
                request.ReceivedAt.UtcDateTime.Ticks,
                request.ReceivedAt.UtcDateTime.Ticks);
        }
    }

    private static PortablePreparation PreparePortableApply(
        SQLiteConnection connection,
        GachaPortableApplyRequest request,
        CancellationToken cancellationToken)
    {
        if (!request.Plan.CanApply)
        {
            throw new PortableApplyConflictException(
                "The Portable import plan is not applicable.");
        }
        string fingerprint =
            GachaPortablePackageFingerprint.Compute(request.Package);
        if (!string.Equals(
                fingerprint,
                request.Plan.PackageFingerprint,
                StringComparison.Ordinal))
        {
            throw new PortableApplyConflictException(
                "The Portable package changed after it was planned.");
        }
        if (request.Package.Accounts.Count != request.Plan.Accounts.Count)
        {
            throw new PortableApplyConflictException(
                "The Portable account set changed after it was planned.");
        }

        Guid archiveId;
        bool createArchive;
        if (request.Plan.Archive.Kind ==
            GachaPortableArchivePlanKind.CreateNew)
        {
            archiveId = request.Plan.Archive.ProposedArchiveId ??
                throw new PortableApplyConflictException(
                    "The plan has no proposed archive ID.");
            createArchive = true;
            if (connection.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM PlayerArchives WHERE Id = ?;",
                    archiveId.ToString("D")) != 0)
            {
                throw new PortableApplyConflictException(
                    "The proposed archive ID is already in use.");
            }
            if (request.Plan.RequireUniqueArchiveNames &&
                connection.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM PlayerArchives WHERE Name = ?;",
                    request.Plan.Archive.ProposedName) != 0)
            {
                throw new PortableApplyConflictException(
                    "The proposed archive name is no longer unique.");
            }
        }
        else if (request.Plan.Archive.Kind ==
                 GachaPortableArchivePlanKind.MapExisting)
        {
            archiveId = request.Plan.Archive.TargetArchiveId ??
                throw new PortableApplyConflictException(
                    "The plan has no target archive ID.");
            createArchive = false;
            PortableArchiveStateRow? archive =
                connection.Query<PortableArchiveStateRow>(
                        """
                        SELECT Id, Name, UpdatedAtUtcTicks
                        FROM PlayerArchives
                        WHERE Id = ?;
                        """,
                        archiveId.ToString("D"))
                    .SingleOrDefault();
            if (archive is null ||
                archive.Name != request.Plan.Archive.ProposedName ||
                request.Plan.Archive.TargetArchiveUpdatedAt is null ||
                archive.UpdatedAtUtcTicks != request.Plan.Archive
                    .TargetArchiveUpdatedAt.Value.UtcDateTime.Ticks)
            {
                throw new PortableApplyConflictException(
                    "The target archive changed after it was planned.");
            }
        }
        else
        {
            throw new PortableApplyConflictException(
                "The Portable import still requires an archive selection.");
        }

        Dictionary<Guid, GachaPortableAccountImportPlan> plans =
            request.Plan.Accounts.ToDictionary(
                plan => plan.SourceAccountReference);
        if (plans.Count != request.Plan.Accounts.Count ||
            request.Package.Accounts.Any(account =>
                !plans.ContainsKey(account.AccountReference)))
        {
            throw new PortableApplyConflictException(
                "The Portable account mapping is ambiguous.");
        }

        var identitiesToInsert = new Dictionary<
            GameRoleIdentityId,
            GameRoleIdentity>();
        var aliasesToInsert = new List<(
            GameRoleIdentityId Source,
            GameRoleIdentityId Target)>();
        var accounts = new List<PreparedPortableAccount>(
            request.Package.Accounts.Count);
        var mutations = new List<PreparedMutation>();
        var confirmedReintroductions = new List<ActiveTombstone>();
        var unconfirmedReintroductions =
            new List<TombstoneReintroductionWarning>();
        IReadOnlyList<TombstoneReintroductionConfirmation> confirmations =
            request.ReintroductionConfirmations ?? [];

        foreach (GachaPortableAccount source in request.Package.Accounts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GachaPortableAccountImportPlan plan =
                plans[source.AccountReference];
            GameRoleIdentityId targetIdentityId =
                plan.Identity.TargetIdentityId ??
                throw new PortableApplyConflictException(
                    "The account plan has no target identity.");
            PortableIdentityStateRow? sourceIdentity =
                ReadIdentity(connection, source.RoleIdentity.Id);
            if (sourceIdentity is not null &&
                sourceIdentity.ToNaturalIdentity() !=
                    source.RoleIdentity.NaturalIdentity)
            {
                throw new PortableApplyConflictException(
                    "The source identity GUID now refers to another natural identity.");
            }

            PortableIdentityStateRow? targetIdentity =
                ReadIdentity(connection, targetIdentityId);
            if (targetIdentity is null)
            {
                if (plan.Identity.Kind !=
                        GachaPortableIdentityPlanKind.PreserveSource ||
                    targetIdentityId != source.RoleIdentity.Id)
                {
                    throw new PortableApplyConflictException(
                        "The planned target identity no longer exists.");
                }

                identitiesToInsert[targetIdentityId] =
                    source.RoleIdentity;
            }
            else if (targetIdentity.ToNaturalIdentity() !=
                     source.RoleIdentity.NaturalIdentity)
            {
                throw new PortableApplyConflictException(
                    "The target identity no longer matches the source natural identity.");
            }

            if (source.RoleIdentity.Id != targetIdentityId)
            {
                PortableAliasRow? alias = connection
                    .Query<PortableAliasRow>(
                        """
                        SELECT SourceIdentityId, TargetIdentityId
                        FROM RoleIdentityAliases
                        WHERE SourceIdentityId = ?;
                        """,
                        source.RoleIdentity.Id.ToString())
                    .SingleOrDefault();
                if (alias is not null &&
                    alias.TargetIdentityId != targetIdentityId.ToString())
                {
                    throw new PortableApplyConflictException(
                        "The source identity already has another alias target.");
                }
                if (connection.ExecuteScalar<int>(
                        """
                        SELECT COUNT(*)
                        FROM RoleIdentityAliases
                        WHERE SourceIdentityId = ?;
                        """,
                        targetIdentityId.ToString()) != 0)
                {
                    throw new PortableApplyConflictException(
                        "The planned identity alias would create an alias chain.");
                }
                if (alias is null)
                {
                    aliasesToInsert.Add(
                        (source.RoleIdentity.Id, targetIdentityId));
                }
            }

            Guid targetAccountId;
            bool createAccount;
            PortableAccountStateRow? targetAccount = null;
            if (plan.TargetAccountId is Guid existingAccountId)
            {
                targetAccountId = existingAccountId;
                createAccount = false;
                targetAccount = ReadPortableAccount(
                    connection,
                    targetAccountId);
                if (targetAccount is null ||
                    targetAccount.PlayerArchiveId !=
                        archiveId.ToString("D") ||
                    targetAccount.GameRoleIdentityId !=
                        targetIdentityId.ToString() ||
                    plan.TargetAccountUpdatedAt is null ||
                    targetAccount.UpdatedAtUtcTicks !=
                        plan.TargetAccountUpdatedAt.Value.UtcDateTime.Ticks)
                {
                    throw new PortableApplyConflictException(
                        "A target account changed after it was planned.");
                }
                int actualCount = connection.ExecuteScalar<int>(
                    """
                    SELECT COUNT(*)
                    FROM GachaRecords
                    WHERE GameAccountId = ?;
                    """,
                    targetAccountId.ToString("D"));
                if (actualCount != plan.TargetRecordCountAtPlan)
                {
                    throw new PortableApplyConflictException(
                        "A target account record count changed after it was planned.");
                }
            }
            else
            {
                targetAccountId = plan.ProposedAccountId ??
                    throw new PortableApplyConflictException(
                        "The plan has no proposed account ID.");
                createAccount = true;
                if (connection.ExecuteScalar<int>(
                        "SELECT COUNT(*) FROM GameAccounts WHERE Id = ?;",
                        targetAccountId.ToString("D")) != 0)
                {
                    throw new PortableApplyConflictException(
                        "The proposed account ID is already in use.");
                }
            }

            int inserted = 0;
            int updated = 0;
            int skipped = 0;
            Dictionary<string, GachaPortableRecordReplacement> replacements =
                plan.Replacements.ToDictionary(
                    replacement => replacement.ExternalRecordId,
                    StringComparer.Ordinal);
            foreach (GachaRecord sourceRecord in source.Records)
            {
                var reference = new GachaFactReference(
                    targetAccountId,
                    sourceRecord.ExternalRecordId);
                GachaRecord targetRecord =
                    sourceRecord with { GameAccountId = targetAccountId };
                GachaRecordRow proposed =
                    GachaRecordRow.FromDomain(targetRecord);
                GachaFactReadRow? current =
                    ReadCurrent(connection, reference);
                if (current is not null)
                {
                    GachaRecord currentRecord =
                        current.ToGachaRow().ToDomain();
                    if (PortableFactsEqual(currentRecord, targetRecord))
                    {
                        skipped++;
                        continue;
                    }

                    if (request.Plan.Mode !=
                            GachaPortableApplyMode.ReplaceExisting ||
                        !replacements.TryGetValue(
                            sourceRecord.ExternalRecordId,
                            out GachaPortableRecordReplacement? replacement) ||
                        !PortableFactsEqual(
                            currentRecord,
                            replacement.ExpectedTarget))
                    {
                        throw new PortableApplyConflictException(
                            $"Gacha fact {reference} changed after planning.");
                    }

                    GachaRecordRow before = current.ToGachaRow();
                    proposed.Id = before.Id;
                    proposed.Version = checked(before.Version + 1);
                    GachaRecordChange change =
                        GachaRecordChangeClassifier.Compare(
                            before.ToDomain(),
                            proposed.ToDomain());
                    if (change.Kind == GachaRecordChangeKind.NoOp)
                    {
                        throw new PortableApplyConflictException(
                            $"Gacha fact {reference} no longer matches the replacement preview.");
                    }
                    mutations.Add(new PreparedMutation(
                        archiveId,
                        before,
                        proposed,
                        change.Kind,
                        EntityChangeKind.Update));
                    updated++;
                    continue;
                }

                proposed.Version = NextFactVersion(
                    connection,
                    reference,
                    archiveId,
                    targetIdentityId);
                string tombstoneKey = CreateTombstoneKey(
                    archiveId,
                    targetIdentityId,
                    reference.ExternalRecordId);
                TombstoneRow? tombstone = connection
                    .Query<TombstoneRow>(
                        """
                        SELECT TombstoneKey, TombstoneVersion,
                               ArchiveId, IsActive
                        FROM LocalOnlyTombstones
                        WHERE TombstoneKey = ? AND IsActive = 1;
                        """,
                        tombstoneKey)
                    .SingleOrDefault();
                if (tombstone is not null)
                {
                    bool confirmed = confirmations.Any(confirmation =>
                        confirmation.TombstoneKey == tombstoneKey &&
                        confirmation.TombstoneVersion ==
                            tombstone.TombstoneVersion &&
                        confirmation.Reference == reference);
                    if (!confirmed)
                    {
                        unconfirmedReintroductions.Add(
                            new TombstoneReintroductionWarning(
                                tombstoneKey,
                                tombstone.TombstoneVersion,
                                reference,
                                archiveId));
                    }
                    else
                    {
                        confirmedReintroductions.Add(
                        new ActiveTombstone(
                            tombstoneKey,
                            tombstone.TombstoneVersion));
                    }
                }

                mutations.Add(new PreparedMutation(
                    archiveId,
                    Before: null,
                    proposed,
                    GachaRecordChangeKind.Substantive,
                    EntityChangeKind.Insert));
                inserted++;
            }

            if (inserted != plan.AddCount ||
                updated != plan.ReplaceCount ||
                skipped != plan.SkipCount ||
                plan.ConflictCount != 0)
            {
                throw new PortableApplyConflictException(
                    "The target Gacha facts changed after they were planned.");
            }
            accounts.Add(new PreparedPortableAccount(
                source,
                targetAccountId,
                targetIdentityId,
                createAccount,
                inserted,
                updated,
                skipped));
        }

        if (accounts.Sum(account => account.InsertedRecordCount) !=
                request.Plan.Preview.AddCount ||
            accounts.Sum(account => account.UpdatedRecordCount) !=
                request.Plan.Preview.ReplaceCount ||
            mutations.Count !=
                request.Plan.Preview.AddCount +
                request.Plan.Preview.ReplaceCount ||
            accounts.Sum(account => account.SkippedRecordCount) !=
                request.Plan.Preview.SkipCount)
        {
            throw new PortableApplyConflictException(
                "The Portable preview no longer matches the current target.");
        }

        if (unconfirmedReintroductions.Count > 0)
        {
            throw new PortableApplySuppressedException(
                unconfirmedReintroductions);
        }

        return new PortablePreparation(
            archiveId,
            createArchive,
            identitiesToInsert.Values.ToArray(),
            aliasesToInsert,
            accounts,
            mutations,
            confirmedReintroductions);
    }

    private static bool TryValidateProposedParents(
        SQLiteConnection connection,
        GachaAtomicChangeRequest request,
        out Dictionary<Guid, GameAccount> proposedAccounts,
        out string? conflict)
    {
        proposedAccounts = request.AccountsToCreate.ToDictionary(
            account => account.Id);
        conflict = null;
        if (request.ArchiveToCreate is PlayerArchive archive)
        {
            if (connection.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM PlayerArchives WHERE Id = ?;",
                    archive.Id.ToString("D")) != 0)
            {
                conflict =
                    $"The proposed archive {archive.Id:D} already exists.";
                return false;
            }
            if (connection.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM PlayerArchives WHERE Name = ?;",
                    archive.Name) != 0)
            {
                conflict =
                    $"An archive named '{archive.Name}' already exists.";
                return false;
            }
        }

        var proposedNaturalIdentities =
            new HashSet<(Guid ArchiveId, GameRoleNaturalIdentity Identity)>();
        foreach (GameAccount account in request.AccountsToCreate)
        {
            if (!request.Mutations.Any(mutation =>
                    mutation.Reference.GameAccountId == account.Id))
            {
                conflict =
                    $"Proposed game account {account.Id:D} has no Gacha mutation.";
                return false;
            }
            if (connection.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM GameAccounts WHERE Id = ?;",
                    account.Id.ToString("D")) != 0)
            {
                conflict =
                    $"The proposed game account {account.Id:D} already exists.";
                return false;
            }
            bool archiveExists = request.ArchiveToCreate?.Id ==
                    account.PlayerArchiveId ||
                connection.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM PlayerArchives WHERE Id = ?;",
                    account.PlayerArchiveId.ToString("D")) != 0;
            if (!archiveExists)
            {
                conflict =
                    $"The target archive {account.PlayerArchiveId:D} no longer exists.";
                return false;
            }

            if (connection.ExecuteScalar<int>(
                    """
                    SELECT COUNT(*) FROM GameAccounts
                    WHERE PlayerArchiveId = ? AND Uid = ? AND GameRoleIdentityId IS NULL;
                    """, account.PlayerArchiveId.ToString("D"), account.Uid) != 0)
            {
                conflict = "The target archive contains an unresolved account with the same UID.";
                return false;
            }

            GameRoleIdentity identity = account.RoleIdentity!;
            if (!GenshinGameRoleIdentity.TryCreate(
                    account.Uid,
                    account.ServerRegion,
                    out GameRoleNaturalIdentity? expectedIdentity) ||
                expectedIdentity != identity.NaturalIdentity)
            {
                conflict =
                    $"The proposed game account {account.Id:D} does not match its shared role identity.";
                return false;
            }
            if (!proposedNaturalIdentities.Add(
                    (account.PlayerArchiveId, identity.NaturalIdentity)))
            {
                conflict =
                    "The request proposes duplicate game roles in one archive.";
                return false;
            }

            GameRoleIdentityRow? identityById = connection
                .Query<GameRoleIdentityRow>(
                    "SELECT Id, GameBiz, Server, Uid FROM GameRoleIdentities WHERE Id = ?;",
                    identity.Id.ToString())
                .SingleOrDefault();
            if (identityById is not null &&
                identityById.ToDomain() != identity)
            {
                conflict =
                    $"Shared role identity {identity.Id} now refers to different natural identity data.";
                return false;
            }
            GameRoleIdentityRow? identityByNatural = connection
                .Query<GameRoleIdentityRow>(
                    """
                    SELECT Id, GameBiz, Server, Uid
                    FROM GameRoleIdentities
                    WHERE GameBiz = ? AND Server = ? AND Uid = ?;
                    """,
                    identity.NaturalIdentity.GameBiz,
                    identity.NaturalIdentity.Server,
                    identity.NaturalIdentity.Uid)
                .SingleOrDefault();
            if (identityByNatural is not null &&
                !string.Equals(
                    identityByNatural.Id,
                    identity.Id.ToString(),
                    StringComparison.OrdinalIgnoreCase))
            {
                conflict =
                    "The natural identity now maps to another shared role identity.";
                return false;
            }
            if (connection.ExecuteScalar<int>(
                    """
                    SELECT COUNT(*)
                    FROM GameAccounts ga
                    INNER JOIN GameRoleIdentities gri
                        ON gri.Id = ga.GameRoleIdentityId
                    WHERE ga.PlayerArchiveId = ?
                        AND gri.GameBiz = ? AND gri.Server = ? AND gri.Uid = ?;
                    """,
                    account.PlayerArchiveId.ToString("D"),
                    identity.NaturalIdentity.GameBiz,
                    identity.NaturalIdentity.Server,
                    identity.NaturalIdentity.Uid) != 0)
            {
                conflict =
                    "The target archive already contains this game role.";
                return false;
            }
        }

        return true;
    }

    private static void InsertProposedParentsIfNeeded(
        SQLiteConnection connection,
        PlayerArchive? archiveToCreate,
        GameAccount account)
    {
        if (archiveToCreate is not null &&
            connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM PlayerArchives WHERE Id = ?;",
                archiveToCreate.Id.ToString("D")) == 0)
        {
            connection.Insert(PlayerArchiveRow.FromDomain(archiveToCreate));
        }

        GameRoleIdentity identity = account.RoleIdentity!;
        if (connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM GameRoleIdentities WHERE Id = ?;",
                identity.Id.ToString()) == 0)
        {
            connection.Insert(GameRoleIdentityRow.FromDomain(identity));
        }
        connection.Insert(GameAccountRow.FromDomain(account));
    }

    private static PreparedMutation? PrepareMutation(
        SQLiteConnection connection,
        GachaFactMutation mutation,
        GachaFactReadRow? current,
        Guid archiveId,
        GameRoleIdentityId? knownIdentityId = null)
    {
        if (current is null)
        {
            if (mutation.ProposedRecord is null)
            {
                return null;
            }

            GachaRecordRow after =
                GachaRecordRow.FromDomain(mutation.ProposedRecord);
            after.Version = NextFactVersion(
                connection,
                mutation.Reference,
                archiveId,
                knownIdentityId);
            return new PreparedMutation(
                archiveId,
                Before: null,
                after,
                GachaRecordChangeKind.Substantive,
                EntityChangeKind.Insert);
        }

        GachaRecordRow before = current.ToGachaRow();
        if (mutation.ProposedRecord is null)
        {
            return new PreparedMutation(
                archiveId,
                before,
                After: null,
                GachaRecordChangeKind.Substantive,
                EntityChangeKind.Delete);
        }

        GachaRecordRow proposed =
            GachaRecordRow.FromDomain(mutation.ProposedRecord);
        proposed.Id = before.Id;
        proposed.Version = checked(before.Version + 1);
        GachaRecordChange change = GachaRecordChangeClassifier.Compare(
            before.ToDomain(),
            proposed.ToDomain());
        if (change.Kind == GachaRecordChangeKind.NoOp)
        {
            return null;
        }

        return new PreparedMutation(
            archiveId,
            before,
            proposed,
            change.Kind,
            EntityChangeKind.Update);
    }

    private static void ApplyBusinessMutation(
        SQLiteConnection connection,
        PreparedMutation mutation)
    {
        switch (mutation.EntityChangeKind)
        {
            case EntityChangeKind.Insert:
                connection.Insert(mutation.After!);
                break;
            case EntityChangeKind.Update:
                if (connection.Update(mutation.After!) != 1)
                {
                    throw new InvalidOperationException(
                        "The Gacha fact update did not affect one row.");
                }
                break;
            case EntityChangeKind.Delete:
                if (connection.Delete(mutation.Before!) != 1)
                {
                    throw new InvalidOperationException(
                        "The Gacha fact deletion did not affect one row.");
                }
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    private static long NextFactVersion(
        SQLiteConnection connection,
        GachaFactReference reference,
        Guid? knownArchiveId = null,
        GameRoleIdentityId? knownIdentityId = null)
    {
        long entityVersion = connection.ExecuteScalar<long>(
            """
            SELECT COALESCE(MAX(COALESCE(AfterVersion, BeforeVersion, 0)), 0)
            FROM EntityChanges
            WHERE EntityKind = ? AND EntityReference = ?;
            """,
            EntityKind,
            reference.ToString());
        Guid archiveId = knownArchiveId ??
            ReadArchiveId(connection, reference.GameAccountId);
        bool accountExists = connection.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM GameAccounts WHERE Id = ?;",
            reference.GameAccountId.ToString("D")) > 0;
        IEnumerable<string> tombstoneKeys =
            knownArchiveId is not null &&
            (knownIdentityId is not null || !accountExists)
            ? knownIdentityId is not null
                ?
                [
                    CreateTombstoneKey(
                        archiveId,
                        knownIdentityId.Value,
                        reference.ExternalRecordId),
                    CreateLocalAccountTombstoneKey(
                        archiveId,
                        reference.GameAccountId,
                        reference.ExternalRecordId)
                ]
                :
                [
                    CreateLocalAccountTombstoneKey(
                        archiveId,
                        reference.GameAccountId,
                        reference.ExternalRecordId)
                ]
            : GetTombstoneKeys(
                connection,
                archiveId,
                reference);
        long tombstoneVersion = tombstoneKeys
            .Select(key => connection.ExecuteScalar<long>(
                """
                SELECT COALESCE(MAX(TombstoneVersion), 0)
                FROM LocalOnlyTombstones
                WHERE TombstoneKey = ?;
                """,
                key))
            .DefaultIfEmpty(0)
            .Max();
        return checked(Math.Max(entityVersion, tombstoneVersion) + 1);
    }

    private static bool GachaFactContentEquals(
        GachaRecordRow current,
        GachaRecordRow expected) =>
        current.ToDomain() == expected.ToDomain();

    private static void InsertChangeSet(
        SQLiteConnection connection,
        GachaAtomicChangeRequest request,
        Guid changeSetId,
        IReadOnlyCollection<Guid> archiveIds,
        int affectedRecordCount)
    {
        connection.Execute(
            """
            INSERT INTO DataChangeSets
                (ChangeSetId, OperationId, OperationKind,
                 StartedAtUtcTicks, StartedAtOffsetMinutes,
                 CommittedAtUtcTicks, CommittedAtOffsetMinutes,
                 Origin, Summary, AffectedRecordCount, UndoOfChangeSetId)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?);
            """,
            changeSetId.ToString("D"),
            request.OperationId.ToString(),
            (int)request.OperationKind,
            request.StartedAt.UtcDateTime.Ticks,
            checked((int)request.StartedAt.Offset.TotalMinutes),
            request.CommittedAt.UtcDateTime.Ticks,
            checked((int)request.CommittedAt.Offset.TotalMinutes),
            (int)request.Origin,
            request.Summary,
            affectedRecordCount,
            request.UndoOfChangeSetId?.ToString("D"));

        foreach (Guid archiveId in archiveIds)
        {
            connection.Execute(
                """
                INSERT INTO DataChangeSetArchives (ChangeSetId, ArchiveId)
                VALUES (?, ?);
                """,
                changeSetId.ToString("D"),
                archiveId.ToString("D"));
        }
    }

    private static void InsertUndoChangeSet(
        SQLiteConnection connection,
        GachaUndoRequest request,
        Guid changeSetId,
        Guid originalChangeSetId,
        IEnumerable<Guid> archiveIds,
        int affectedRecordCount)
    {
        connection.Execute(
            """
            INSERT INTO DataChangeSets
                (ChangeSetId, OperationId, OperationKind,
                 StartedAtUtcTicks, StartedAtOffsetMinutes,
                 CommittedAtUtcTicks, CommittedAtOffsetMinutes,
                 Origin, Summary, AffectedRecordCount, UndoOfChangeSetId)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?);
            """,
            changeSetId.ToString("D"),
            request.OperationId.ToString(),
            (int)DataChangeOperationKind.Undo,
            request.StartedAt.UtcDateTime.Ticks,
            checked((int)request.StartedAt.Offset.TotalMinutes),
            request.CommittedAt.UtcDateTime.Ticks,
            checked((int)request.CommittedAt.Offset.TotalMinutes),
            (int)DataOrigin.UserEntered,
            request.Summary,
            affectedRecordCount,
            originalChangeSetId.ToString("D"));
        foreach (Guid archiveId in archiveIds)
        {
            connection.Execute(
                """
                INSERT INTO DataChangeSetArchives (ChangeSetId, ArchiveId)
                VALUES (?, ?);
                """,
                changeSetId.ToString("D"),
                archiveId.ToString("D"));
        }
    }

    private static void InsertIrreversibleDeleteChangeSet(
        SQLiteConnection connection,
        GachaIrreversibleDeleteRequest request,
        Guid changeSetId,
        Guid archiveId)
    {
        connection.Execute(
            """
            INSERT INTO DataChangeSets
                (ChangeSetId, OperationId, OperationKind,
                 StartedAtUtcTicks, StartedAtOffsetMinutes,
                 CommittedAtUtcTicks, CommittedAtOffsetMinutes,
                 Origin, Summary, AffectedRecordCount, UndoOfChangeSetId)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, 1, NULL);
            """,
            changeSetId.ToString("D"),
            request.OperationId.ToString(),
            (int)DataChangeOperationKind.IrreversibleDelete,
            request.StartedAt.UtcDateTime.Ticks,
            checked((int)request.StartedAt.Offset.TotalMinutes),
            request.CommittedAt.UtcDateTime.Ticks,
            checked((int)request.CommittedAt.Offset.TotalMinutes),
            (int)DataOrigin.UserEntered,
            request.Summary);
        connection.Execute(
            """
            INSERT INTO DataChangeSetArchives (ChangeSetId, ArchiveId)
            VALUES (?, ?);
            """,
            changeSetId.ToString("D"),
            archiveId.ToString("D"));
    }

    private static void InsertScopePurgeChangeSet(
        SQLiteConnection connection,
        GachaScopePurgeRequest request,
        Guid changeSetId,
        Guid archiveId,
        int affectedRecordCount)
    {
        connection.Execute(
            """
            INSERT INTO DataChangeSets
                (ChangeSetId, OperationId, OperationKind,
                 StartedAtUtcTicks, StartedAtOffsetMinutes,
                 CommittedAtUtcTicks, CommittedAtOffsetMinutes,
                 Origin, Summary, AffectedRecordCount, UndoOfChangeSetId)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, NULL);
            """,
            changeSetId.ToString("D"),
            request.OperationId.ToString(),
            (int)DataChangeOperationKind.IrreversibleDelete,
            request.StartedAt.UtcDateTime.Ticks,
            checked((int)request.StartedAt.Offset.TotalMinutes),
            request.CommittedAt.UtcDateTime.Ticks,
            checked((int)request.CommittedAt.Offset.TotalMinutes),
            (int)DataOrigin.UserEntered,
            request.Summary,
            affectedRecordCount);
        connection.Execute(
            """
            INSERT INTO DataChangeSetArchives (ChangeSetId, ArchiveId)
            VALUES (?, ?);
            """,
            changeSetId.ToString("D"),
            archiveId.ToString("D"));
    }

    private static long ApplyIndexedPortableMutations(
        SQLiteConnection connection,
        GachaPortableIndexedApplyRequest request,
        IndexedPortablePreparation preparation,
        Guid changeSetId,
        bool undoEligible,
        CancellationToken cancellationToken)
    {
        long materialBytes = 0;
        var warnings = new List<TombstoneReintroductionWarning>();
        foreach (PreparedIndexedPortableAccount account in preparation.Accounts)
        {
            for (int offset = 0;
                 offset < account.Source.RecordCount;
                 offset += 500)
            {
                cancellationToken.ThrowIfCancellationRequested();
                IReadOnlyList<GachaPortableIndexedPlanEntry> page =
                    request.Package.ReadPlanPage(
                        account.Source.AccountReference,
                        offset,
                        500);
                foreach (GachaPortableIndexedPlanEntry entry in page)
                {
                    PreparedMutation? mutation = account.UseFreshAccountFastPath
                        ? PrepareFreshAccountMutation(
                            entry,
                            preparation.ArchiveId,
                            account.TargetAccountId)
                        : PrepareIndexedMutation(
                            connection,
                            entry,
                            preparation.ArchiveId,
                            account.TargetAccountId,
                            account.TargetIdentityId,
                            request.Plan.Mode,
                            request.ReintroductionConfirmations ?? [],
                            warnings);
                    if (mutation is null)
                    {
                        continue;
                    }
                    if (warnings.Count > 0)
                    {
                        throw new PortableApplyConflictException(
                            "A Tombstone changed during the Portable transaction.");
                    }
                    ActiveTombstone? reintroduced =
                        !account.UseFreshAccountFastPath &&
                        mutation.EntityChangeKind == EntityChangeKind.Insert
                            ? ReadActiveTombstone(
                                connection,
                                preparation.ArchiveId,
                                mutation.Reference,
                                account.TargetIdentityId)
                            : null;
                    ApplyBusinessMutation(connection, mutation);
                    InsertEntityChangeAndRevision(
                        connection,
                        changeSetId,
                        request.ReceivedAt,
                        mutation);
                    if (undoEligible)
                    {
                        materialBytes += InsertUndoMaterial(
                            connection,
                            changeSetId,
                            mutation);
                    }
                    if (reintroduced is not null)
                    {
                        connection.Execute(
                            """
                            UPDATE LocalOnlyTombstones
                            SET IsActive = 0, ReintroducedByChangeSetId = ?
                            WHERE TombstoneKey = ? AND TombstoneVersion = ?
                                AND IsActive = 1;
                            """,
                            changeSetId.ToString("D"),
                            reintroduced.TombstoneKey,
                            reintroduced.TombstoneVersion);
                    }
                }
            }
        }
        return materialBytes;
    }

    private static void InsertIndexedPortableChangeSet(
        SQLiteConnection connection,
        GachaPortableIndexedApplyRequest request,
        Guid changeSetId,
        Guid archiveId,
        int affectedRecordCount)
    {
        connection.Execute(
            """
            INSERT INTO DataChangeSets
                (ChangeSetId, OperationId, OperationKind,
                 StartedAtUtcTicks, StartedAtOffsetMinutes,
                 CommittedAtUtcTicks, CommittedAtOffsetMinutes,
                 Origin, Summary, AffectedRecordCount, UndoOfChangeSetId)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, NULL);
            """,
            changeSetId.ToString("D"),
            request.OperationId.ToString(),
            (int)DataChangeOperationKind.Import,
            request.ReceivedAt.UtcDateTime.Ticks,
            checked((int)request.ReceivedAt.Offset.TotalMinutes),
            request.ReceivedAt.UtcDateTime.Ticks,
            checked((int)request.ReceivedAt.Offset.TotalMinutes),
            (int)DataOrigin.FurinaImport,
            "Apply Gacha Portable package",
            affectedRecordCount);
        connection.Execute(
            "INSERT INTO DataChangeSetArchives (ChangeSetId, ArchiveId) " +
            "VALUES (?, ?);",
            changeSetId.ToString("D"),
            archiveId.ToString("D"));
    }

    private static void InsertIndexedPortableHistoryAndReceipt(
        SQLiteConnection connection,
        GachaPortableIndexedApplyRequest request,
        IndexedPortablePreparation preparation,
        Guid changeSetId,
        bool undoEligible,
        long materialBytes)
    {
        connection.Execute(
            """
            INSERT INTO OperationHistory
                (ChangeSetId, IsUndoEligible, IneligibilityReason,
                 UndoneByChangeSetId, MaterialBytes)
            VALUES (?, ?, ?, NULL, ?);
            """,
            changeSetId.ToString("D"),
            undoEligible,
            (int)(undoEligible
                ? UndoIneligibilityReason.None
                : UndoIneligibilityReason.Disabled),
            materialBytes);

        Guid receiptId = Guid.NewGuid();
        connection.Execute(
            """
            INSERT INTO PortableImportReceipts
                (ReceiptId, ChangeSetId, PackageFingerprint,
                 ReceivedAtUtcTicks, ReceivedAtOffsetMinutes,
                 ReceiptBatchId, SourceArchiveId, TargetArchiveId,
                 AccountCount, RecordCount)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?);
            """,
            receiptId.ToString("D"),
            changeSetId.ToString("D"),
            request.Plan.PackageFingerprint,
            request.ReceivedAt.UtcDateTime.Ticks,
            checked((int)request.ReceivedAt.Offset.TotalMinutes),
            request.ReceiptBatchId.ToString("D"),
            request.Package.SourceArchive.ArchiveReference.ToString("D"),
            preparation.ArchiveId.ToString("D"),
            preparation.Accounts.Count,
            preparation.MutationCount);
        foreach (PreparedIndexedPortableAccount account in preparation.Accounts)
        {
            connection.Execute(
                """
                INSERT INTO PortableImportReceiptAccounts
                    (ReceiptId, SourceAccountId, TargetAccountId,
                     SourceRoleIdentityId, TargetRoleIdentityId)
                VALUES (?, ?, ?, ?, ?);
                """,
                receiptId.ToString("D"),
                account.Source.AccountReference.ToString("D"),
                account.TargetAccountId.ToString("D"),
                account.Source.RoleIdentity.Id.ToString(),
                account.TargetIdentityId.ToString());
        }
        connection.Execute(
            """
            INSERT INTO OperationCommitResults
                (OperationId, ChangeSetId, Status,
                 AffectedRecordCount, CommittedAtUtcTicks)
            VALUES (?, ?, ?, ?, ?);
            """,
            request.OperationId.ToString(),
            changeSetId.ToString("D"),
            (int)ChangeExecutionStatus.Applied,
            preparation.MutationCount,
            request.ReceivedAt.UtcDateTime.Ticks);
    }

    private static void InsertIndexedPortableNoOpCommitResult(
        SQLiteConnection connection,
        GachaPortableIndexedApplyRequest request)
    {
        connection.Execute(
            """
            INSERT INTO OperationCommitResults
                (OperationId, ChangeSetId, Status,
                 AffectedRecordCount, CommittedAtUtcTicks)
            VALUES (?, NULL, ?, 0, ?);
            """,
            request.OperationId.ToString(),
            (int)ChangeExecutionStatus.NoOp,
            request.ReceivedAt.UtcDateTime.Ticks);
    }

    private static void InsertPortableChangeSet(
        SQLiteConnection connection,
        GachaPortableApplyRequest request,
        Guid changeSetId,
        Guid archiveId,
        int affectedRecordCount)
    {
        connection.Execute(
            """
            INSERT INTO DataChangeSets
                (ChangeSetId, OperationId, OperationKind,
                 StartedAtUtcTicks, StartedAtOffsetMinutes,
                 CommittedAtUtcTicks, CommittedAtOffsetMinutes,
                 Origin, Summary, AffectedRecordCount, UndoOfChangeSetId)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, NULL);
            """,
            changeSetId.ToString("D"),
            request.OperationId.ToString(),
            (int)DataChangeOperationKind.Import,
            request.ReceivedAt.UtcDateTime.Ticks,
            checked((int)request.ReceivedAt.Offset.TotalMinutes),
            request.ReceivedAt.UtcDateTime.Ticks,
            checked((int)request.ReceivedAt.Offset.TotalMinutes),
            (int)DataOrigin.FurinaImport,
            "Apply Gacha Portable package",
            affectedRecordCount);
        connection.Execute(
            """
            INSERT INTO DataChangeSetArchives (ChangeSetId, ArchiveId)
            VALUES (?, ?);
            """,
            changeSetId.ToString("D"),
            archiveId.ToString("D"));
    }

    private static void InsertEntityChangeAndRevision(
        SQLiteConnection connection,
        Guid changeSetId,
        DateTimeOffset committedAt,
        PreparedMutation mutation)
    {
        string entityReference = mutation.Reference.ToString();
        connection.Execute(
            """
            INSERT INTO EntityChanges
                (ChangeSetId, EntityKind, EntityReference, ChangeKind,
                 BeforeVersion, AfterVersion)
            VALUES (?, ?, ?, ?, ?, ?);
            """,
            changeSetId.ToString("D"),
            EntityKind,
            entityReference,
            (int)mutation.EntityChangeKind,
            mutation.Before?.Version,
            mutation.After?.Version);

        string? beforeJson = SerializeSnapshot(mutation.Before);
        string? afterJson = SerializeSnapshot(mutation.After);
        connection.Execute(
            """
            INSERT INTO GachaRevisions
                (RevisionId, ChangeSetId, GameAccountId, ExternalRecordId,
                 ChangeKind, BeforeVersion, AfterVersion,
                 SnapshotFormatVersion, BeforeSnapshotJson, AfterSnapshotJson,
                 CreatedAtUtcTicks, CreatedAtOffsetMinutes)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?);
            """,
            Guid.NewGuid().ToString("D"),
            changeSetId.ToString("D"),
            mutation.Reference.GameAccountId.ToString("D"),
            mutation.Reference.ExternalRecordId,
            (int)mutation.EntityChangeKind,
            mutation.Before?.Version,
            mutation.After?.Version,
            SnapshotFormatVersion,
            beforeJson,
            afterJson,
            committedAt.UtcDateTime.Ticks,
            checked((int)committedAt.Offset.TotalMinutes));
    }

    private static long InsertUndoMaterial(
        SQLiteConnection connection,
        Guid changeSetId,
        PreparedMutation mutation)
    {
        string? beforeJson = SerializeSnapshot(mutation.Before);
        string? afterJson = SerializeSnapshot(mutation.After);
        long bytes =
            (beforeJson is null ? 0 : Encoding.UTF8.GetByteCount(beforeJson)) +
            (afterJson is null ? 0 : Encoding.UTF8.GetByteCount(afterJson));
        connection.Execute(
            """
            INSERT INTO UndoMaterials
                (ChangeSetId, EntityKind, EntityReference, ChangeKind,
                 ExpectedAfterVersion, SnapshotFormatVersion,
                 BeforeSnapshotJson, AfterSnapshotJson, MaterialBytes)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?);
            """,
            changeSetId.ToString("D"),
            EntityKind,
            mutation.Reference.ToString(),
            (int)mutation.EntityChangeKind,
            mutation.After?.Version,
            SnapshotFormatVersion,
            beforeJson,
            afterJson,
            bytes);
        return bytes;
    }

    private static void InsertCommitResult(
        SQLiteConnection connection,
        GachaAtomicChangeRequest request,
        Guid? changeSetId,
        ChangeExecutionStatus status,
        int affectedRecordCount)
    {
        connection.Execute(
            """
            INSERT INTO OperationCommitResults
                (OperationId, ChangeSetId, Status,
                 AffectedRecordCount, CommittedAtUtcTicks, GachaCommitCountsJson)
            VALUES (?, ?, ?, ?, ?, ?);
            """,
            request.OperationId.ToString(),
            changeSetId?.ToString("D"),
            (int)status,
            affectedRecordCount,
            request.CommittedAt.UtcDateTime.Ticks,
            request.BatchCounts is null ? null : JsonSerializer.Serialize(request.BatchCounts));
    }

    private static void InsertUndoCommitResult(
        SQLiteConnection connection,
        GachaUndoRequest request,
        Guid changeSetId,
        int affectedRecordCount)
    {
        connection.Execute(
            """
            INSERT INTO OperationCommitResults
                (OperationId, ChangeSetId, Status,
                 AffectedRecordCount, CommittedAtUtcTicks)
            VALUES (?, ?, ?, ?, ?);
            """,
            request.OperationId.ToString(),
            changeSetId.ToString("D"),
            (int)ChangeExecutionStatus.Applied,
            affectedRecordCount,
            request.CommittedAt.UtcDateTime.Ticks);
    }

    private static void InsertIrreversibleDeleteCommitResult(
        SQLiteConnection connection,
        GachaIrreversibleDeleteRequest request,
        Guid changeSetId)
    {
        connection.Execute(
            """
            INSERT INTO OperationCommitResults
                (OperationId, ChangeSetId, Status,
                 AffectedRecordCount, CommittedAtUtcTicks)
            VALUES (?, ?, ?, 1, ?);
            """,
            request.OperationId.ToString(),
            changeSetId.ToString("D"),
            (int)ChangeExecutionStatus.Applied,
            request.CommittedAt.UtcDateTime.Ticks);
    }

    private static void InsertPortableCommitResult(
        SQLiteConnection connection,
        GachaPortableApplyRequest request,
        Guid changeSetId,
        int affectedRecordCount)
    {
        connection.Execute(
            """
            INSERT INTO OperationCommitResults
                (OperationId, ChangeSetId, Status,
                 AffectedRecordCount, CommittedAtUtcTicks)
            VALUES (?, ?, ?, ?, ?);
            """,
            request.OperationId.ToString(),
            changeSetId.ToString("D"),
            (int)ChangeExecutionStatus.Applied,
            affectedRecordCount,
            request.ReceivedAt.UtcDateTime.Ticks);
    }

    private static void InsertPortableNoOpCommitResult(
        SQLiteConnection connection,
        GachaPortableApplyRequest request)
    {
        connection.Execute(
            """
            INSERT INTO OperationCommitResults
                (OperationId, ChangeSetId, Status,
                 AffectedRecordCount, CommittedAtUtcTicks)
            VALUES (?, NULL, ?, 0, ?);
            """,
            request.OperationId.ToString(),
            (int)ChangeExecutionStatus.NoOp,
            request.ReceivedAt.UtcDateTime.Ticks);
    }

    private static void SavePortableApplySummary(
        SQLiteConnection connection,
        OperationId operationId,
        GachaPortableApplyResult result)
    {
        var summary = new PortableApplySummary(
            result.TargetArchiveId,
            result.Accounts.Select(account => new PortableAccountApplySummary(
                account.SourceAccountReference,
                account.TargetAccountId,
                account.TargetRoleIdentityId.Value,
                account.InsertedRecordCount,
                account.UpdatedRecordCount,
                account.SkippedRecordCount)).ToArray(),
            result.InsertedRecordCount,
            result.UpdatedRecordCount,
            result.SkippedRecordCount);
        connection.Execute(
            "UPDATE OperationCommitResults SET PortableApplySummaryJson = ? WHERE OperationId = ?;",
            JsonSerializer.Serialize(summary), operationId.ToString());
    }

    private sealed record PortableApplySummary(
        Guid? TargetArchiveId,
        PortableAccountApplySummary[] Accounts,
        int Inserted,
        int Updated,
        int Skipped);

    private sealed record PortableAccountApplySummary(
        Guid Source,
        Guid Target,
        Guid Identity,
        int Inserted,
        int Updated,
        int Skipped);

    private static GachaPortableApplyResult ReadCommittedPortableResult(
        SQLiteConnection connection,
        CommitResultRow committed)
    {
        if (committed.PortableApplySummaryJson is string json)
        {
            PortableApplySummary summary = JsonSerializer.Deserialize<PortableApplySummary>(json)
                ?? throw new InvalidDataException("The stored Portable apply result is missing.");
            return new GachaPortableApplyResult(
                ChangeExecutionStatus.AlreadyCommitted,
                ParseOptionalGuid(committed.ChangeSetId),
                summary.TargetArchiveId,
                summary.Accounts.Select(account => new GachaPortableAccountApplyResult(
                    account.Source, account.Target, new GameRoleIdentityId(account.Identity),
                    account.Inserted, account.Updated, account.Skipped)).ToArray(),
                summary.Inserted, summary.Updated, summary.Skipped);
        }

        if (committed.ChangeSetId is null)
        {
            return new GachaPortableApplyResult(
                ChangeExecutionStatus.AlreadyCommitted,
                ChangeSetId: null,
                TargetArchiveId: null,
                Accounts: [],
                InsertedRecordCount: 0,
                UpdatedRecordCount: 0,
                SkippedRecordCount: 0,
                HasOriginalCounts: false);
        }

        PortableReceiptReadRow? receipt =
            connection.Query<PortableReceiptReadRow>(
                    """
                    SELECT ReceiptId, TargetArchiveId, RecordCount
                    FROM PortableImportReceipts
                    WHERE ChangeSetId = ?;
                    """,
                    committed.ChangeSetId)
                .SingleOrDefault();
        if (receipt is null)
        {
            return new GachaPortableApplyResult(
                ChangeExecutionStatus.AlreadyCommitted,
                ParseOptionalGuid(committed.ChangeSetId),
                TargetArchiveId: null,
                Accounts: [],
                InsertedRecordCount: 0,
                UpdatedRecordCount: 0,
                SkippedRecordCount: 0,
                HasOriginalCounts: false);
        }

        GachaPortableAccountApplyResult[] accounts =
            connection.Query<PortableReceiptAccountReadRow>(
                    """
                    SELECT SourceAccountId, TargetAccountId,
                           TargetRoleIdentityId
                    FROM PortableImportReceiptAccounts
                    WHERE ReceiptId = ?;
                    """,
                    receipt.ReceiptId)
                .Select(row => new GachaPortableAccountApplyResult(
                    ParseRequiredGuid(
                        row.SourceAccountId,
                        "source account"),
                    ParseRequiredGuid(
                        row.TargetAccountId,
                        "target account"),
                    new GameRoleIdentityId(
                        ParseRequiredGuid(
                            row.TargetRoleIdentityId,
                            "target role identity")),
                    InsertedRecordCount: 0,
                    UpdatedRecordCount: 0,
                    SkippedRecordCount: 0))
                .ToArray();
        return new GachaPortableApplyResult(
            ChangeExecutionStatus.AlreadyCommitted,
            ParseRequiredGuid(committed.ChangeSetId, "change set"),
            ParseRequiredGuid(receipt.TargetArchiveId, "target archive"),
            accounts,
            InsertedRecordCount: 0,
            UpdatedRecordCount: 0,
            SkippedRecordCount: 0,
            HasOriginalCounts: false);
    }

    private const string CommitResultQuery =
        """
        SELECT OperationId, ChangeSetId, Status, AffectedRecordCount,
               CommittedAtUtcTicks, PortableApplySummaryJson, GachaCommitCountsJson
        FROM OperationCommitResults
        WHERE OperationId = ?;
        """;

    private static CommitResultRow? ReadCommitResult(
        SQLiteConnection connection,
        OperationId operationId) =>
        connection.FindWithQuery<CommitResultRow>(CommitResultQuery, operationId.ToString());

    private static GachaAtomicChangeResult ToAlreadyCommittedResult(
        CommitResultRow committed) =>
        new(
            ChangeExecutionStatus.AlreadyCommitted,
            ParseOptionalGuid(committed.ChangeSetId),
            committed.AffectedRecordCount,
            OriginalStatus: (ChangeExecutionStatus)committed.Status,
            BatchCounts: committed.GachaCommitCountsJson is string counts
                ? JsonSerializer.Deserialize<GachaCommitCounts>(counts)
                : null);

    private static void ApplyCapacityLimits(
        SQLiteConnection connection,
        IEnumerable<Guid> archiveIds)
    {
        var evictions = new HashSet<string>(StringComparer.Ordinal);
        foreach (Guid archiveId in archiveIds)
        {
            int limit = ReadUndoLimit(connection, archiveId);
            if (limit == 0)
            {
                continue;
            }

            evictions.UnionWith(
                FindCapacityEvictions(
                    connection,
                    archiveId,
                    limit)
                .Select(id => id.ToString("D")));
        }

        EvictChangeSets(
            connection,
            evictions.Select(Guid.Parse));
    }

    private static Guid[] FindCapacityEvictions(
        SQLiteConnection connection,
        Guid archiveId,
        int limit) =>
        connection.Query<ChangeSetIdRow>(
            """
            SELECT d.ChangeSetId
            FROM DataChangeSets d
            INNER JOIN DataChangeSetArchives a
                ON a.ChangeSetId = d.ChangeSetId
            INNER JOIN OperationHistory h
                ON h.ChangeSetId = d.ChangeSetId
            WHERE a.ArchiveId = ? AND h.IsUndoEligible = 1
            ORDER BY d.rowid DESC
            LIMIT -1 OFFSET ?;
            """,
            archiveId.ToString("D"),
            limit)
        .Select(row => ParseRequiredGuid(
            row.ChangeSetId,
            "change set"))
        .ToArray();

    private static void EvictChangeSets(
        SQLiteConnection connection,
        IEnumerable<Guid> changeSetIds)
    {
        foreach (Guid changeSetId in changeSetIds.Distinct())
        {
            connection.Execute(
                """
                UPDATE OperationHistory
                SET IsUndoEligible = 0, IneligibilityReason = ?,
                    MaterialBytes = 0
                WHERE ChangeSetId = ?;
                """,
                (int)UndoIneligibilityReason.CapacityEvicted,
                changeSetId.ToString("D"));
            connection.Execute(
                "DELETE FROM UndoMaterials WHERE ChangeSetId = ?;",
                changeSetId.ToString("D"));
        }
    }

    private HistoryCleanupPlan? BuildCleanupPlan(
        SQLiteConnection connection,
        OperationId operationId,
        bool captureUndoRequested,
        IReadOnlyCollection<PreparedMutation> mutations)
    {
        HistoryStorageCapacity capacity = capacityProvider.GetCapacity();
        if (capacity.AvailableBytes is not long availableBytes)
        {
            return null;
        }

        Guid[] archiveIds = mutations
            .Select(mutation => mutation.ArchiveId)
            .Distinct()
            .ToArray();
        bool captureUndo =
            captureUndoRequested &&
            UndoRetentionPolicy.ShouldCaptureNewMaterial(
                archiveIds.Select(
                    archiveId => ReadUndoLimit(
                        connection,
                        archiveId)));
        long snapshotBytes = mutations.Sum(mutation =>
        {
            string? before = SerializeSnapshot(mutation.Before);
            string? after = SerializeSnapshot(mutation.After);
            return (before is null
                    ? 0
                    : Encoding.UTF8.GetByteCount(before)) +
                (after is null
                    ? 0
                    : Encoding.UTF8.GetByteCount(after));
        });
        long requiredBytes = checked(
            FixedWriteReserveBytes +
            mutations.Count * PerMutationWriteReserveBytes +
            snapshotBytes * (captureUndo ? 2 : 1));
        if (availableBytes >= requiredBytes)
        {
            return null;
        }

        var candidates = new List<HistoryCleanupCandidate>();
        long reclaimableBytes = 0;
        foreach (CleanupCandidateRow row in
                 connection.Query<CleanupCandidateRow>(
                     """
                     SELECT d.ChangeSetId, h.MaterialBytes
                     FROM DataChangeSets d
                     INNER JOIN OperationHistory h
                         ON h.ChangeSetId = d.ChangeSetId
                     WHERE h.IsUndoEligible = 1 AND h.MaterialBytes > 0
                     ORDER BY d.rowid ASC;
                     """))
        {
            Guid changeSetId = ParseRequiredGuid(
                row.ChangeSetId,
                "change set");
            Guid[] candidateArchives =
                connection.Query<ArchiveIdRow>(
                        """
                        SELECT ArchiveId
                        FROM DataChangeSetArchives
                        WHERE ChangeSetId = ?;
                        """,
                        row.ChangeSetId)
                    .Select(candidate => ParseRequiredGuid(
                        candidate.ArchiveId,
                        "archive"))
                    .ToArray();
            if (!candidateArchives.Intersect(archiveIds).Any())
            {
                continue;
            }

            candidates.Add(new HistoryCleanupCandidate(
                changeSetId,
                candidateArchives,
                row.MaterialBytes));
            reclaimableBytes = checked(
                reclaimableBytes + row.MaterialBytes);
            if (availableBytes + reclaimableBytes >= requiredBytes)
            {
                break;
            }
        }

        Guid confirmationId = CreateCleanupConfirmationId(
            operationId,
            requiredBytes,
            candidates.Select(candidate => candidate.ChangeSetId));
        return new HistoryCleanupPlan(
            confirmationId,
            requiredBytes,
            availableBytes,
            reclaimableBytes,
            candidates);
    }

    private HistoryCleanupPlan? BuildCleanupPlan(
        SQLiteConnection connection,
        OperationId operationId,
        bool captureUndoRequested,
        IReadOnlyCollection<Guid> archiveIds,
        int mutationCount,
        long snapshotBytes)
    {
        HistoryStorageCapacity capacity = capacityProvider.GetCapacity();
        if (capacity.AvailableBytes is not long availableBytes)
        {
            return null;
        }
        bool captureUndo =
            captureUndoRequested &&
            UndoRetentionPolicy.ShouldCaptureNewMaterial(
                archiveIds.Select(
                    archiveId => ReadUndoLimit(connection, archiveId)));
        long requiredBytes = checked(
            FixedWriteReserveBytes +
            mutationCount * PerMutationWriteReserveBytes +
            snapshotBytes * (captureUndo ? 2 : 1));
        if (availableBytes >= requiredBytes)
        {
            return null;
        }

        var candidates = new List<HistoryCleanupCandidate>();
        long reclaimableBytes = 0;
        foreach (CleanupCandidateRow row in
                 connection.Query<CleanupCandidateRow>(
                     """
                     SELECT d.ChangeSetId, h.MaterialBytes
                     FROM DataChangeSets d
                     INNER JOIN OperationHistory h
                         ON h.ChangeSetId = d.ChangeSetId
                     WHERE h.IsUndoEligible = 1 AND h.MaterialBytes > 0
                     ORDER BY d.rowid ASC;
                     """))
        {
            Guid changeSetId = ParseRequiredGuid(
                row.ChangeSetId,
                "change set");
            Guid[] candidateArchives = connection.Query<ArchiveIdRow>(
                    "SELECT ArchiveId FROM DataChangeSetArchives " +
                    "WHERE ChangeSetId = ?;",
                    row.ChangeSetId)
                .Select(candidate => ParseRequiredGuid(
                    candidate.ArchiveId,
                    "archive"))
                .ToArray();
            if (!candidateArchives.Intersect(archiveIds).Any())
            {
                continue;
            }
            candidates.Add(new HistoryCleanupCandidate(
                changeSetId,
                candidateArchives,
                row.MaterialBytes));
            reclaimableBytes = checked(reclaimableBytes + row.MaterialBytes);
            if (availableBytes + reclaimableBytes >= requiredBytes)
            {
                break;
            }
        }

        Guid confirmationId = CreateCleanupConfirmationId(
            operationId,
            requiredBytes,
            candidates.Select(candidate => candidate.ChangeSetId));
        return new HistoryCleanupPlan(
            confirmationId,
            requiredBytes,
            availableBytes,
            reclaimableBytes,
            candidates);
    }

    private static Guid CreateCleanupConfirmationId(
        OperationId operationId,
        long requiredBytes,
        IEnumerable<Guid> changeSetIds)
    {
        string value =
            $"{operationId}|{requiredBytes}|" +
            string.Join(
                ",",
                changeSetIds.Select(id => id.ToString("D")));
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return new Guid(hash.AsSpan(0, 16));
    }

    private static int ReadUndoLimit(
        SQLiteConnection connection,
        Guid archiveId)
    {
        int? configured = connection.ExecuteScalar<int?>(
            """
            SELECT UndoLimit
            FROM ArchiveUndoSettings
            WHERE ArchiveId = ?;
            """,
            archiveId.ToString("D"));
        return configured ?? UndoRetentionPolicy.DefaultLimit;
    }

    private async Task EnsureArchiveExistsAsync(Guid archiveId)
    {
        int count = await database.Connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM PlayerArchives WHERE Id = ?;",
            archiveId.ToString("D"));
        if (count != 1)
        {
            throw new KeyNotFoundException(
                $"Archive {archiveId:D} does not exist.");
        }
    }

    private static void EnsureArchiveExists(
        SQLiteConnection connection,
        Guid archiveId)
    {
        int count = connection.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM PlayerArchives WHERE Id = ?;",
            archiveId.ToString("D"));
        if (count != 1)
        {
            throw new KeyNotFoundException(
                $"Archive {archiveId:D} does not exist.");
        }
    }

    private static void ValidateArchiveId(Guid archiveId)
    {
        if (archiveId == Guid.Empty)
        {
            throw new ArgumentException(
                "Archive ID cannot be empty.",
                nameof(archiveId));
        }
    }

    private static DateTimeOffset ReadTimestamp(
        long utcTicks,
        int offsetMinutes)
    {
        if (offsetMinutes is < -840 or > 840)
        {
            throw new InvalidDataException(
                "The stored timestamp offset is invalid.");
        }

        return new DateTimeOffset(utcTicks, TimeSpan.Zero)
            .ToOffset(TimeSpan.FromMinutes(offsetMinutes));
    }

    private static GachaFactReadRow? ReadCurrent(
        SQLiteConnection connection,
        GachaFactReference reference) =>
        connection.Query<GachaFactReadRow>(
            """
            SELECT g.*, a.PlayerArchiveId AS ArchiveId
            FROM GachaRecords g
            INNER JOIN GameAccounts a ON a.Id = g.GameAccountId
            WHERE g.GameAccountId = ? AND g.ExternalRecordId = ?;
            """,
            reference.GameAccountId.ToString("D"),
            reference.ExternalRecordId)
        .SingleOrDefault();

    private static PortableIdentityStateRow? ReadIdentity(
        SQLiteConnection connection,
        GameRoleIdentityId identityId) =>
        connection.Query<PortableIdentityStateRow>(
                """
                SELECT Id, GameBiz, Server, Uid
                FROM GameRoleIdentities
                WHERE Id = ?;
                """,
                identityId.ToString())
            .SingleOrDefault();

    private static PortableAccountStateRow? ReadPortableAccount(
        SQLiteConnection connection,
        Guid accountId) =>
        connection.Query<PortableAccountStateRow>(
                """
                SELECT Id, PlayerArchiveId, GameRoleIdentityId,
                       UpdatedAtUtcTicks
                FROM GameAccounts
                WHERE Id = ?;
                """,
                accountId.ToString("D"))
            .SingleOrDefault();

    private static bool PortableFactsEqual(
        GachaRecord target,
        GachaRecord source) =>
        target.ItemName == source.ItemName &&
        target.ItemId == source.ItemId &&
        target.ItemType == source.ItemType &&
        target.GachaType == source.GachaType &&
        target.UigfGachaType == source.UigfGachaType &&
        target.ScheduleId == source.ScheduleId && target.IsUp == source.IsUp &&
        target.RankType == source.RankType &&
        target.Count == source.Count &&
        target.Time.UtcDateTime.Ticks ==
            source.Time.UtcDateTime.Ticks &&
        target.Time.Offset == source.Time.Offset;

    private static GameServerRegion MapServerRegion(GameRoleNaturalIdentity identity) =>
        GenshinServer.FromCode(identity.Server)?.Region
        ?? throw new PortableApplyConflictException($"Unsupported Genshin server {identity.Server}.");

    private static Guid ReadArchiveId(
        SQLiteConnection connection,
        Guid gameAccountId)
    {
        string? archiveId = connection.ExecuteScalar<string?>(
            "SELECT PlayerArchiveId FROM GameAccounts WHERE Id = ?;",
            gameAccountId.ToString("D"));
        return archiveId is null
            ? throw new InvalidOperationException(
                $"Game account {gameAccountId:D} does not exist.")
            : ParseRequiredGuid(archiveId, "archive");
    }

    private static ActiveTombstone? ReadActiveTombstone(
        SQLiteConnection connection,
        Guid archiveId,
        GachaFactReference reference,
        GameRoleIdentityId? knownIdentityId = null)
    {
        IEnumerable<string> keys = knownIdentityId is not null
            ?
            [
                CreateTombstoneKey(
                    archiveId,
                    knownIdentityId.Value,
                    reference.ExternalRecordId),
                CreateLocalAccountTombstoneKey(
                    archiveId,
                    reference.GameAccountId,
                    reference.ExternalRecordId)
            ]
            : GetTombstoneKeys(
                connection,
                archiveId,
                reference);
        TombstoneRow? row = keys
            .Select(key => connection.Query<TombstoneRow>(
                    """
                    SELECT TombstoneKey, TombstoneVersion, ArchiveId, IsActive
                    FROM LocalOnlyTombstones
                    WHERE TombstoneKey = ? AND IsActive = 1;
                    """,
                    key)
                .SingleOrDefault())
            .Where(candidate => candidate is not null)
            .OrderByDescending(candidate => candidate!.TombstoneVersion)
            .FirstOrDefault();
        return row is null
            ? null
            : new ActiveTombstone(
                row.TombstoneKey,
                row.TombstoneVersion);
    }

    private static string CreateTombstoneKey(
        SQLiteConnection connection,
        Guid archiveId,
        GachaFactReference reference)
    {
        return TryCreateTombstoneKey(
                connection,
                archiveId,
                reference) ??
            CreateLocalAccountTombstoneKey(
                archiveId,
                reference.GameAccountId,
                reference.ExternalRecordId);
    }

    private static string CreateTombstoneKey(
        Guid archiveId,
        GameRoleIdentityId roleIdentityId,
        string externalRecordId)
    {
        string canonical =
            $"gacha|{archiveId:D}|{roleIdentityId.ToString().ToLowerInvariant()}|" +
            externalRecordId;
        return Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))
            .ToLowerInvariant();
    }

    private static string? TryCreateTombstoneKey(
        SQLiteConnection connection,
        Guid archiveId,
        GachaFactReference reference)
    {
        AccountIdentityScopeRow? scope =
            connection.Query<AccountIdentityScopeRow>(
                    """
                    SELECT PlayerArchiveId, GameRoleIdentityId
                    FROM GameAccounts
                    WHERE Id = ?;
                    """,
                    reference.GameAccountId.ToString("D"))
                .SingleOrDefault();
        if (scope is null ||
            !Guid.TryParseExact(
                scope.PlayerArchiveId,
                "D",
                out Guid storedArchiveId) ||
            storedArchiveId != archiveId)
        {
            throw new InvalidDataException(
                "The Gacha fact account has an invalid archive scope.");
        }
        if (string.IsNullOrWhiteSpace(scope.GameRoleIdentityId))
        {
            return null;
        }

        return CreateTombstoneKey(
            archiveId,
            new GameRoleIdentityId(
                ParseRequiredGuid(
                    scope.GameRoleIdentityId,
                    "role identity")),
            reference.ExternalRecordId);
    }

    private static IEnumerable<string> GetTombstoneKeys(
        SQLiteConnection connection,
        Guid archiveId,
        GachaFactReference reference)
    {
        string localKey = CreateLocalAccountTombstoneKey(
            archiveId,
            reference.GameAccountId,
            reference.ExternalRecordId);
        string? resolvedKey = TryCreateTombstoneKey(
            connection,
            archiveId,
            reference);
        if (resolvedKey is not null)
        {
            yield return resolvedKey;
        }
        yield return localKey;
    }

    private static string CreateScopeTombstoneKey(
        Guid archiveId,
        Guid accountId,
        string? roleIdentityId,
        string externalRecordId)
    {
        if (Guid.TryParseExact(roleIdentityId, "D", out Guid parsedIdentity) &&
            parsedIdentity != Guid.Empty)
        {
            return CreateTombstoneKey(
                archiveId,
                new GameRoleIdentityId(parsedIdentity),
                externalRecordId);
        }

        return CreateLocalAccountTombstoneKey(
            archiveId,
            accountId,
            externalRecordId);
    }

    private static string CreateLocalAccountTombstoneKey(
        Guid archiveId,
        Guid accountId,
        string externalRecordId)
    {
        string canonical =
            $"gacha|{archiveId:D}|local-account|{accountId:D}|" +
            externalRecordId;
        return Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))
            .ToLowerInvariant();
    }

    private static string? SerializeSnapshot(GachaRecordRow? row) =>
        row is null
            ? null
            : JsonSerializer.Serialize(
                GachaRevisionSnapshot.FromRow(row));

    private static GachaRecordRow? DeserializeSnapshot(string? json)
    {
        if (json is null)
        {
            return null;
        }

        GachaRevisionSnapshot snapshot =
            JsonSerializer.Deserialize<GachaRevisionSnapshot>(json) ??
            throw new InvalidDataException(
                "The stored Gacha revision snapshot is invalid.");
        return snapshot.ToRow();
    }

    private static Guid ParseRequiredGuid(string value, string field) =>
        Guid.TryParseExact(value, "D", out Guid parsed) &&
        parsed != Guid.Empty
            ? parsed
            : throw new InvalidDataException(
                $"The stored {field} ID is invalid.");

    private static Guid? ParseOptionalGuid(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : ParseRequiredGuid(value, "change set");

    private sealed record PreparedMutation(
        Guid ArchiveId,
        GachaRecordRow? Before,
        GachaRecordRow? After,
        GachaRecordChangeKind ChangeKind,
        EntityChangeKind EntityChangeKind)
    {
        public GachaFactReference Reference
        {
            get
            {
                GachaRecordRow row = After ?? Before!;
                return new GachaFactReference(
                    Guid.Parse(row.GameAccountId),
                    row.ExternalRecordId);
            }
        }
    }

    private sealed record GachaRevisionSnapshot(
        string GameAccountId,
        string ExternalRecordId,
        string? ItemName,
        string? ItemId,
        string? ItemType,
        string? GachaType,
        string? UigfGachaType,
        int? RankType,
        int Count,
        long TimeUtcTicks,
        int TimeOffsetMinutes,
        int Origin,
        long? ObservedAtUtcTicks,
        int? ObservedAtOffsetMinutes,
        long? FetchedAtUtcTicks,
        int? FetchedAtOffsetMinutes,
        long? ImportedAtUtcTicks,
        int? ImportedAtOffsetMinutes,
        string? AcquisitionBatchId,
        string? SourceProvider,
        string? SourceRecordId,
        string? SourceSnapshotId,
        long Version,
        string? ScheduleId = null,
        int? IsUp = null)
    {
        public static GachaRevisionSnapshot FromRow(GachaRecordRow row) =>
            new(
                row.GameAccountId,
                row.ExternalRecordId,
                row.ItemName,
                row.ItemId,
                row.ItemType,
                row.GachaType,
                row.UigfGachaType,
                row.RankType,
                row.Count,
                row.TimeUtcTicks,
                row.TimeOffsetMinutes,
                row.Origin,
                row.ObservedAtUtcTicks,
                row.ObservedAtOffsetMinutes,
                row.FetchedAtUtcTicks,
                row.FetchedAtOffsetMinutes,
                row.ImportedAtUtcTicks,
                row.ImportedAtOffsetMinutes,
                row.AcquisitionBatchId,
                row.SourceProvider,
                row.SourceRecordId,
                row.SourceSnapshotId,
                row.Version,
                row.ScheduleId,
                row.IsUp);

        public GachaRecordRow ToRow() =>
            new()
            {
                GameAccountId = GameAccountId,
                ExternalRecordId = ExternalRecordId,
                ItemName = ItemName,
                ItemId = ItemId,
                ItemType = ItemType,
                GachaType = GachaType,
                UigfGachaType = UigfGachaType,
                ScheduleId = ScheduleId,
                IsUp = IsUp,
                RankType = RankType,
                Count = Count,
                TimeUtcTicks = TimeUtcTicks,
                TimeOffsetMinutes = TimeOffsetMinutes,
                Origin = Origin,
                ObservedAtUtcTicks = ObservedAtUtcTicks,
                ObservedAtOffsetMinutes = ObservedAtOffsetMinutes,
                FetchedAtUtcTicks = FetchedAtUtcTicks,
                FetchedAtOffsetMinutes = FetchedAtOffsetMinutes,
                ImportedAtUtcTicks = ImportedAtUtcTicks,
                ImportedAtOffsetMinutes = ImportedAtOffsetMinutes,
                AcquisitionBatchId = AcquisitionBatchId,
                SourceProvider = SourceProvider,
                SourceRecordId = SourceRecordId,
                SourceSnapshotId = SourceSnapshotId,
                Version = Version
            };
    }

    private sealed class GachaFactReadRow : GachaRecordRow
    {
        public string ArchiveId { get; set; } = string.Empty;

        public GachaRecordRow ToGachaRow() =>
            new()
            {
                Id = Id,
                GameAccountId = GameAccountId,
                ExternalRecordId = ExternalRecordId,
                ItemName = ItemName,
                ItemId = ItemId,
                ItemType = ItemType,
                GachaType = GachaType,
                UigfGachaType = UigfGachaType,
                ScheduleId = ScheduleId,
                IsUp = IsUp,
                RankType = RankType,
                Count = Count,
                TimeUtcTicks = TimeUtcTicks,
                TimeOffsetMinutes = TimeOffsetMinutes,
                Origin = Origin,
                ObservedAtUtcTicks = ObservedAtUtcTicks,
                ObservedAtOffsetMinutes = ObservedAtOffsetMinutes,
                FetchedAtUtcTicks = FetchedAtUtcTicks,
                FetchedAtOffsetMinutes = FetchedAtOffsetMinutes,
                ImportedAtUtcTicks = ImportedAtUtcTicks,
                ImportedAtOffsetMinutes = ImportedAtOffsetMinutes,
                AcquisitionBatchId = AcquisitionBatchId,
                SourceProvider = SourceProvider,
                SourceRecordId = SourceRecordId,
                SourceSnapshotId = SourceSnapshotId,
                Version = Version
            };
    }

    private sealed class CommitResultRow
    {
        public string OperationId { get; set; } = string.Empty;

        public string? ChangeSetId { get; set; }

        public int Status { get; set; }

        public int AffectedRecordCount { get; set; }

        public long CommittedAtUtcTicks { get; set; }

        public string? PortableApplySummaryJson { get; set; }

        public string? GachaCommitCountsJson { get; set; }
    }

    private sealed class ChangeSetIdRow
    {
        public string ChangeSetId { get; set; } = string.Empty;
    }

    private sealed class ArchiveIdRow
    {
        public string ArchiveId { get; set; } = string.Empty;
    }

    private sealed class UndoMaterialRow
    {
        public string ChangeSetId { get; set; } = string.Empty;

        public string EntityKind { get; set; } = string.Empty;

        public string EntityReference { get; set; } = string.Empty;

        public int ChangeKind { get; set; }

        public long? ExpectedAfterVersion { get; set; }

        public int SnapshotFormatVersion { get; set; }

        public string? BeforeSnapshotJson { get; set; }

        public string? AfterSnapshotJson { get; set; }

        public long MaterialBytes { get; set; }
    }

    private sealed class CleanupCandidateRow
    {
        public string ChangeSetId { get; set; } = string.Empty;

        public long MaterialBytes { get; set; }
    }

    private sealed class OperationHistoryReadRow
    {
        public string ChangeSetId { get; set; } = string.Empty;

        public int OperationKind { get; set; }

        public long CommittedAtUtcTicks { get; set; }

        public int CommittedAtOffsetMinutes { get; set; }

        public string Summary { get; set; } = string.Empty;

        public int AffectedRecordCount { get; set; }

        public bool IsUndoEligible { get; set; }

        public int IneligibilityReason { get; set; }

        public string? UndoneByChangeSetId { get; set; }
    }

    private sealed class GachaRevisionReadRow
    {
        public string RevisionId { get; set; } = string.Empty;

        public string ChangeSetId { get; set; } = string.Empty;

        public string GameAccountId { get; set; } = string.Empty;

        public string ExternalRecordId { get; set; } = string.Empty;

        public int ChangeKind { get; set; }

        public long? BeforeVersion { get; set; }

        public long? AfterVersion { get; set; }

        public string? BeforeSnapshotJson { get; set; }

        public string? AfterSnapshotJson { get; set; }

        public long CreatedAtUtcTicks { get; set; }

        public int? CreatedAtOffsetMinutes { get; set; }
    }

    private sealed class TombstoneRow
    {
        public string TombstoneKey { get; set; } = string.Empty;

        public long TombstoneVersion { get; set; }

        public string ArchiveId { get; set; } = string.Empty;

        public bool IsActive { get; set; }
    }

    private sealed record ActiveTombstone(
        string TombstoneKey,
        long TombstoneVersion);

    private sealed class AccountIdentityScopeRow
    {
        public string Id { get; set; } = string.Empty;

        public string PlayerArchiveId { get; set; } = string.Empty;

        public string? GameRoleIdentityId { get; set; }
    }

    private sealed class AccountIdRow
    {
        public string Id { get; set; } = string.Empty;
    }

    private sealed class GachaPurgeVersionRow
    {
        public string ExternalRecordId { get; set; } = string.Empty;

        public long Version { get; set; }
    }

    private sealed class EntityChangeVersionRow
    {
        public string EntityKind { get; set; } = string.Empty;

        public string EntityReference { get; set; } = string.Empty;

        public long Version { get; set; }
    }

    private sealed record PurgeTombstone(
        string TombstoneKey,
        long VersionHighWater);

    private sealed record PortablePreparation(
        Guid ArchiveId,
        bool CreateArchive,
        IReadOnlyList<GameRoleIdentity> IdentitiesToInsert,
        IReadOnlyList<(
            GameRoleIdentityId Source,
            GameRoleIdentityId Target)> AliasesToInsert,
        IReadOnlyList<PreparedPortableAccount> Accounts,
        IReadOnlyList<PreparedMutation> Mutations,
        IReadOnlyList<ActiveTombstone> ConfirmedReintroductions);

    private sealed record IndexedPortablePreparation(
        Guid ArchiveId,
        bool CreateArchive,
        IReadOnlyList<GameRoleIdentity> IdentitiesToInsert,
        IReadOnlyList<(
            GameRoleIdentityId Source,
            GameRoleIdentityId Target)> AliasesToInsert,
        IReadOnlyList<PreparedIndexedPortableAccount> Accounts,
        int MutationCount,
        long SnapshotBytes);

    private sealed record PreparedIndexedPortableAccount(
        GachaPortableIndexedAccount Source,
        Guid TargetAccountId,
        GameRoleIdentityId TargetIdentityId,
        bool CreateAccount,
        bool UseFreshAccountFastPath,
        int InsertedRecordCount,
        int UpdatedRecordCount,
        int SkippedRecordCount)
    {
        public GachaPortableAccountApplyResult ToResult() =>
            new(
                Source.AccountReference,
                TargetAccountId,
                TargetIdentityId,
                InsertedRecordCount,
                UpdatedRecordCount,
                SkippedRecordCount);
    }

    private sealed record PreparedPortableAccount(
        GachaPortableAccount Source,
        Guid TargetAccountId,
        GameRoleIdentityId TargetIdentityId,
        bool CreateAccount,
        int InsertedRecordCount,
        int UpdatedRecordCount,
        int SkippedRecordCount)
    {
        public GachaPortableAccountApplyResult ToResult() =>
            new(
                Source.AccountReference,
                TargetAccountId,
                TargetIdentityId,
                InsertedRecordCount,
                UpdatedRecordCount,
                SkippedRecordCount);
    }

    private sealed class PortableArchiveStateRow
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public long UpdatedAtUtcTicks { get; set; }
    }

    private sealed class PortableIdentityStateRow
    {
        public string Id { get; set; } = string.Empty;

        public string GameBiz { get; set; } = string.Empty;

        public string Server { get; set; } = string.Empty;

        public string Uid { get; set; } = string.Empty;

        public GameRoleNaturalIdentity ToNaturalIdentity() =>
            new(GameBiz, Server, Uid);
    }

    private sealed class PortableAliasRow
    {
        public string SourceIdentityId { get; set; } = string.Empty;

        public string TargetIdentityId { get; set; } = string.Empty;
    }

    private sealed class PortableAccountStateRow
    {
        public string Id { get; set; } = string.Empty;

        public string PlayerArchiveId { get; set; } = string.Empty;

        public string? GameRoleIdentityId { get; set; }

        public long UpdatedAtUtcTicks { get; set; }
    }

    private sealed class PortableReceiptReadRow
    {
        public string ReceiptId { get; set; } = string.Empty;

        public string TargetArchiveId { get; set; } = string.Empty;

        public int RecordCount { get; set; }
    }

    private sealed class PortableReceiptAccountReadRow
    {
        public string SourceAccountId { get; set; } = string.Empty;

        public string TargetAccountId { get; set; } = string.Empty;

        public string TargetRoleIdentityId { get; set; } = string.Empty;
    }

    private sealed class PortableApplyConflictException(string message)
        : Exception(message);

    private sealed class PortableApplySuppressedException(
        IReadOnlyList<TombstoneReintroductionWarning> warnings)
        : Exception(
            $"The Portable import would reintroduce {warnings.Count} locally deleted Gacha fact(s).")
    {
        public IReadOnlyList<TombstoneReintroductionWarning> Warnings { get; } =
            warnings.Count > 0
                ? warnings
                : throw new ArgumentException(
                    "At least one warning is required.",
                    nameof(warnings));
    }

    private sealed class UnknownStorageCapacityProvider
        : IHistoryStorageCapacityProvider
    {
        public static UnknownStorageCapacityProvider Instance { get; } =
            new();

        public HistoryStorageCapacity GetCapacity() =>
            new(null);
    }
}
