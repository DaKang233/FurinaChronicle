// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.History;

namespace FurinaChronicle.Services.HistoryDomains;

public sealed class ItemObservationCommitRequest
{
    public ItemObservationCommitRequest(
        OperationId operationId,
        DataChangeOperationKind operationKind,
        DataOrigin origin,
        string summary,
        DateTimeOffset startedAt,
        DateTimeOffset committedAt,
        IEnumerable<ItemStateObservation> observations,
        bool captureUndo = true,
        Guid? cleanupConfirmationId = null,
        GameAccount? expectedTarget = null,
        bool createAccount = false)
    {
        ValidateOperation(
            operationKind,
            summary,
            startedAt,
            committedAt);
        if (!Enum.IsDefined(origin))
        {
            throw new ArgumentOutOfRangeException(nameof(origin));
        }
        ItemStateObservation[] normalized = observations.ToArray();
        if (normalized.Length == 0 ||
            normalized.Select(item => item.ObservationId).Distinct().Count() !=
            normalized.Length)
        {
            throw new ArgumentException(
                "At least one unique item observation is required.",
                nameof(observations));
        }

        ValidateTarget(expectedTarget, createAccount, operationKind, origin, normalized.Select(item => item.GameAccountId));
        ExpectedTarget = expectedTarget;
        CreateAccount = createAccount;
        OperationId = operationId;
        OperationKind = operationKind;
        Origin = origin;
        Summary = summary;
        StartedAt = startedAt;
        CommittedAt = committedAt;
        Observations = normalized;
        CaptureUndo = captureUndo && !createAccount;
        CleanupConfirmationId = cleanupConfirmationId;
    }

    public OperationId OperationId { get; }
    public DataChangeOperationKind OperationKind { get; }
    public DataOrigin Origin { get; }
    public string Summary { get; }
    public DateTimeOffset StartedAt { get; }
    public DateTimeOffset CommittedAt { get; }
    public IReadOnlyList<ItemStateObservation> Observations { get; }
    public GameAccount? ExpectedTarget { get; }
    public bool CreateAccount { get; }
    public bool CaptureUndo { get; }
    public Guid? CleanupConfirmationId { get; }

    internal static void ValidateTarget(GameAccount? target, bool createAccount,
        DataChangeOperationKind operation, DataOrigin origin, IEnumerable<Guid> accountIds)
    {
        if (createAccount && (target is null || operation != DataChangeOperationKind.Refresh ||
            origin != DataOrigin.OfficialApi))
            throw new ArgumentException("Only a validated official refresh can create an account.");
        if (target is not null && (target.RoleIdentity is null || accountIds.Any(id => id != target.Id)))
            throw new ArgumentException("The resolved target must own all observations.", nameof(target));
    }

    internal static void ValidateOperation(
        DataChangeOperationKind kind,
        string summary,
        DateTimeOffset startedAt,
        DateTimeOffset committedAt)
    {
        if (!Enum.IsDefined(kind) || kind is DataChangeOperationKind.Undo or
            DataChangeOperationKind.IrreversibleDelete)
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        if (committedAt < startedAt)
        {
            throw new ArgumentException(
                "Commit time cannot be earlier than start time.",
                nameof(committedAt));
        }
    }
}

public sealed record ManualAcquisitionState(
    ManualAcquisition Acquisition,
    FactVersion Version,
    Guid ArchiveId);

public sealed record ManualAcquisitionMutation(
    ManualAcquisitionId AcquisitionId,
    Guid GameAccountId,
    ManualAcquisition? Proposed,
    FactVersion? ExpectedVersion = null)
{
    public bool IsDelete => Proposed is null;
}

public sealed class ManualAcquisitionCommitRequest
{
    public ManualAcquisitionCommitRequest(
        OperationId operationId,
        DataChangeOperationKind operationKind,
        string summary,
        DateTimeOffset startedAt,
        DateTimeOffset committedAt,
        IEnumerable<ManualAcquisitionMutation> mutations,
        bool captureUndo = true,
        Guid? cleanupConfirmationId = null)
    {
        ItemObservationCommitRequest.ValidateOperation(
            operationKind,
            summary,
            startedAt,
            committedAt);
        ManualAcquisitionMutation[] normalized = mutations.ToArray();
        if (normalized.Length == 0 ||
            normalized.Select(item => item.AcquisitionId).Distinct().Count() !=
            normalized.Length)
        {
            throw new ArgumentException(
                "At least one unique manual acquisition mutation is required.",
                nameof(mutations));
        }
        foreach (ManualAcquisitionMutation mutation in normalized)
        {
            if (mutation.GameAccountId == Guid.Empty ||
                mutation.Proposed is not null &&
                (mutation.Proposed.AcquisitionId != mutation.AcquisitionId ||
                 mutation.Proposed.GameAccountId != mutation.GameAccountId))
            {
                throw new ArgumentException(
                    "Manual acquisition mutations must preserve stable identity and account ownership.",
                    nameof(mutations));
            }
        }

        OperationId = operationId;
        OperationKind = operationKind;
        Summary = summary;
        StartedAt = startedAt;
        CommittedAt = committedAt;
        Mutations = normalized;
        CaptureUndo = captureUndo;
        CleanupConfirmationId = cleanupConfirmationId;
    }

    public OperationId OperationId { get; }
    public DataChangeOperationKind OperationKind { get; }
    public string Summary { get; }
    public DateTimeOffset StartedAt { get; }
    public DateTimeOffset CommittedAt { get; }
    public IReadOnlyList<ManualAcquisitionMutation> Mutations { get; }
    public bool CaptureUndo { get; }
    public Guid? CleanupConfirmationId { get; }
}

public sealed class ChallengeObservationCommitRequest
{
    public ChallengeObservationCommitRequest(
        OperationId operationId,
        DataChangeOperationKind operationKind,
        DataOrigin origin,
        string summary,
        DateTimeOffset startedAt,
        DateTimeOffset committedAt,
        IEnumerable<ChallengeObservation> observations,
        bool captureUndo = true,
        Guid? cleanupConfirmationId = null,
        GameAccount? expectedTarget = null,
        bool createAccount = false)
    {
        ItemObservationCommitRequest.ValidateOperation(
            operationKind,
            summary,
            startedAt,
            committedAt);
        if (!Enum.IsDefined(origin))
        {
            throw new ArgumentOutOfRangeException(nameof(origin));
        }
        ChallengeObservation[] normalized = observations.ToArray();
        if (normalized.Length == 0 ||
            normalized.Select(item => item.ObservationId).Distinct().Count() !=
            normalized.Length)
        {
            throw new ArgumentException(
                "At least one unique challenge observation is required.",
                nameof(observations));
        }

        ItemObservationCommitRequest.ValidateTarget(expectedTarget, createAccount, operationKind, origin,
            normalized.Select(item => item.GameAccountId));
        CreateAccount = createAccount;
        ExpectedTarget = expectedTarget;
        OperationId = operationId;
        OperationKind = operationKind;
        Origin = origin;
        Summary = summary;
        StartedAt = startedAt;
        CommittedAt = committedAt;
        Observations = normalized;
        CaptureUndo = captureUndo && !createAccount;
        CleanupConfirmationId = cleanupConfirmationId;
    }

    public OperationId OperationId { get; }
    public DataChangeOperationKind OperationKind { get; }
    public DataOrigin Origin { get; }
    public string Summary { get; }
    public DateTimeOffset StartedAt { get; }
    public DateTimeOffset CommittedAt { get; }
    public IReadOnlyList<ChallengeObservation> Observations { get; }
    public GameAccount? ExpectedTarget { get; }
    public bool CreateAccount { get; }
    public bool CaptureUndo { get; }
    public Guid? CleanupConfirmationId { get; }
}

public sealed record DomainRevisionItem(
    Guid RevisionId,
    Guid ChangeSetId,
    string EntityKind,
    string EntityReference,
    EntityChangeKind ChangeKind,
    FactVersion? BeforeVersion,
    FactVersion? AfterVersion,
    string? BeforeSnapshotJson,
    string? AfterSnapshotJson,
    DateTimeOffset CreatedAt);

public sealed record ManualAcquisitionRevisionItem(
    Guid RevisionId,
    Guid ChangeSetId,
    EntityChangeKind ChangeKind,
    FactVersion? BeforeVersion,
    FactVersion? AfterVersion,
    ManualAcquisition? Before,
    ManualAcquisition? After,
    DateTimeOffset CreatedAt);

public sealed record ArchiveDomainPage<T>(
    IReadOnlyList<T> Items,
    int Offset,
    int Limit,
    int TotalCount);

public sealed record ItemObservationPageQuery(
    Guid GameAccountId,
    InventoryItemKind? Kind = null,
    DateTimeOffset? ObservedFrom = null,
    DateTimeOffset? ObservedTo = null,
    int Offset = 0,
    int Limit = 100);

public sealed record ManualAcquisitionPageQuery(
    Guid GameAccountId,
    InventoryItemKind? Kind = null,
    DateTimeOffset? OccurredFrom = null,
    DateTimeOffset? OccurredTo = null,
    int Offset = 0,
    int Limit = 100);

public sealed record ChallengeObservationPageQuery(
    Guid GameAccountId,
    ChallengeMode? Mode = null,
    string? SeasonId = null,
    DateTimeOffset? ObservedFrom = null,
    DateTimeOffset? ObservedTo = null,
    int Offset = 0,
    int Limit = 100,
    bool CompleteSeasonsOnly = false);

public interface IArchiveDomainHistoryStore
{
    Task<ArchiveOperationResult> CommitItemObservationsAsync(
        ItemObservationCommitRequest request,
        CancellationToken cancellationToken = default);

    Task<ArchiveOperationResult> CommitManualAcquisitionsAsync(
        ManualAcquisitionCommitRequest request,
        CancellationToken cancellationToken = default);

    Task<ArchiveOperationResult> CommitChallengeObservationsAsync(
        ChallengeObservationCommitRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ItemStateObservation>> GetItemObservationsAsync(
        Guid gameAccountId,
        InventoryItemKind? kind = null,
        CancellationToken cancellationToken = default);

    Task<ArchiveDomainPage<ItemStateObservation>>
        GetItemObservationPageAsync(
            ItemObservationPageQuery query,
            CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ManualAcquisitionState>> GetManualAcquisitionsAsync(
        Guid gameAccountId,
        bool includeDeleted = false,
        CancellationToken cancellationToken = default);

    Task<ArchiveDomainPage<ManualAcquisitionState>>
        GetManualAcquisitionPageAsync(
            ManualAcquisitionPageQuery query,
            CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChallengeObservation>> GetChallengeObservationsAsync(
        Guid gameAccountId,
        ChallengeMode? mode = null,
        CancellationToken cancellationToken = default);

    Task<ArchiveDomainPage<ChallengeObservation>>
        GetChallengeObservationPageAsync(
            ChallengeObservationPageQuery query,
            CancellationToken cancellationToken = default);

    Task<ChallengeObservation?> GetCurrentChallengeEvidenceAsync(
        Guid gameAccountId,
        ChallengeMode mode,
        string seasonId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DomainRevisionItem>> GetDomainRevisionsAsync(
        Guid changeSetId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ManualAcquisitionRevisionItem>>
        GetManualAcquisitionRevisionsAsync(
            Guid gameAccountId,
            CancellationToken cancellationToken = default);
}
