// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Services.HistoryDomains;

namespace FurinaChronicle.Services.Archives.Portable;

public sealed partial class PlanArchiveRestore
{
    private static async Task PlanDomainAsync(
        IArchiveRestoreStagedPackage source,
        IArchiveRestoreTargetSnapshot target,
        ArchiveRestoreMode mode,
        IReadOnlySet<ArchiveReplaceDomain> domains,
        ArchiveRestoreAccountMapping account,
        Guid targetArchiveId,
        Guid targetAccountId,
        bool targetExists,
        ICollection<ArchiveRestoreFactPlan> facts,
        ICollection<ArchiveRestoreTombstoneProbe> probes,
        ICollection<ArchiveRestoreConflict> conflicts,
        CancellationToken cancellationToken)
    {
        if (domains.Contains(ArchiveReplaceDomain.ItemObservation))
        await foreach (ItemStateObservation value in source.ReadItemObservationsAsync(
            account.SourceAccountReference,
            cancellationToken))
        {
            ArchiveIndexedFact<ItemStateObservation>? existing = targetExists
                ? await target.FindItemObservationAsync(
                    targetAccountId, value.ObservationId, cancellationToken)
                : null;
            AddComparison(
                account, targetArchiveId, targetAccountId,
                ArchiveRestoreFactKind.ItemObservation,
                value.ObservationId.ToString(), value.ObservationId.ToString(),
                ArchiveRestoreSemanticDigest.ForItemObservation(value),
                existing?.SemanticDigest, mode, facts, probes, conflicts);
        }
        if (domains.Contains(ArchiveReplaceDomain.ManualAcquisition))
        await foreach (ManualAcquisitionState value in source
            .ReadManualAcquisitionsAsync(
                account.SourceAccountReference,
                cancellationToken))
        {
            string stable = value.Acquisition.AcquisitionId.ToString();
            ArchiveIndexedFact<ManualAcquisitionState>? existing = targetExists
                ? await target.FindManualAcquisitionAsync(
                    targetAccountId, value.Acquisition.AcquisitionId,
                    cancellationToken)
                : null;
            AddComparison(
                account, targetArchiveId, targetAccountId,
                ArchiveRestoreFactKind.ManualAcquisition,
                stable, stable,
                ArchiveRestoreSemanticDigest.ForManualAcquisition(value),
                existing?.SemanticDigest, mode, facts, probes, conflicts);
        }
        if (domains.Contains(ArchiveReplaceDomain.ManualAcquisition))
        await foreach (ManualAcquisitionRevisionItem value in source
            .ReadManualAcquisitionRevisionsAsync(
                account.SourceAccountReference,
                cancellationToken))
        {
            string? tombstoneReference = value.After?.AcquisitionId.ToString() ??
                value.Before?.AcquisitionId.ToString();
            if (tombstoneReference is null ||
                value.Before is not null && value.After is not null &&
                value.Before.AcquisitionId != value.After.AcquisitionId)
            {
                conflicts.Add(new ArchiveRestoreConflict(
                    ArchiveRestoreConflictCode.RevisionDifference,
                    "A manual acquisition Revision changes or omits its stable fact identity.",
                    account.SourceArchiveReference,
                    account.SourceAccountReference,
                    ArchiveRestoreFactKind.ManualAcquisitionRevision,
                    value.RevisionId.ToString("D")));
                continue;
            }
            ArchiveIndexedFact<ManualAcquisitionRevisionItem>? existing = targetExists
                ? await target.FindManualAcquisitionRevisionAsync(
                    targetAccountId, value.RevisionId, cancellationToken)
                : null;
            AddComparison(
                account, targetArchiveId, targetAccountId,
                ArchiveRestoreFactKind.ManualAcquisitionRevision,
                value.RevisionId.ToString("D"), tombstoneReference,
                ArchiveRestoreSemanticDigest.ForManualRevision(value),
                existing?.SemanticDigest, mode, facts, probes, conflicts);
        }
        if (domains.Contains(ArchiveReplaceDomain.ChallengeObservation))
        await foreach (ChallengeObservation value in source
            .ReadChallengeObservationsAsync(
                account.SourceAccountReference,
                cancellationToken))
        {
            string stable = value.ObservationId.ToString();
            ArchiveIndexedFact<ChallengeObservation>? existing = targetExists
                ? await target.FindChallengeObservationAsync(
                    targetAccountId, value.ObservationId, cancellationToken)
                : null;
            AddComparison(
                account, targetArchiveId, targetAccountId,
                ArchiveRestoreFactKind.ChallengeObservation,
                stable, stable,
                ArchiveRestoreSemanticDigest.ForChallenge(value),
                existing?.SemanticDigest, mode, facts, probes, conflicts);
        }
        if (domains.Contains(ArchiveReplaceDomain.TravelersDiary))
        await foreach (DiaryMonth value in source.ReadDiaryMonthsAsync(
            account.SourceAccountReference, cancellationToken))
        {
            string stable = value.YearMonth.ToString("D6", CultureInfo.InvariantCulture);
            if (account.NaturalIdentity is null || account.SourceRoleIdentityId is null ||
                account.TargetRoleIdentityId is null)
            {
                conflicts.Add(new ArchiveRestoreConflict(
                    ArchiveRestoreConflictCode.AccountMapping,
                    "Traveler's Diary requires a resolved game role.",
                    account.SourceArchiveReference,
                    account.SourceAccountReference,
                    ArchiveRestoreFactKind.DiaryMonth,
                    stable));
                continue;
            }
            ArchiveIndexedFact<DiaryMonth>? existing = targetExists
                ? await target.FindDiaryMonthAsync(
                    targetAccountId, value.YearMonth, cancellationToken)
                : null;
            AddComparison(
                account, targetArchiveId, targetAccountId,
                ArchiveRestoreFactKind.DiaryMonth,
                stable, stable,
                ArchiveRestoreSemanticDigest.ForDiaryMonth(value),
                existing?.SemanticDigest, mode, facts, probes, conflicts);
        }

        if (domains.Contains(ArchiveReplaceDomain.BagSnapshots))
        await foreach (var value in source.ReadBagSnapshotsAsync(account.SourceAccountReference, cancellationToken))
        {
            string stable = value.SnapshotId.ToString("D");
            if (account.NaturalIdentity is null || account.SourceRoleIdentityId is null ||
                account.TargetRoleIdentityId is null)
            {
                conflicts.Add(new ArchiveRestoreConflict(
                    ArchiveRestoreConflictCode.AccountMapping, "A bag snapshot requires a resolved game role.",
                    account.SourceArchiveReference, account.SourceAccountReference, ArchiveRestoreFactKind.BagSnapshot,
                    stable));
                continue;
            }
            var existing = targetExists
                ? await target.FindBagSnapshotAsync(targetAccountId, value.SnapshotId, cancellationToken) : null;
            if (mode == ArchiveRestoreMode.Replace && existing is not null &&
                (existing.Value.Entries is null) != (value.Entries is null))
            {
                conflicts.Add(new ArchiveRestoreConflict(ArchiveRestoreConflictCode.BagAccountRemoval,
                    "The same observation ID cannot change its inventory scope.",
                    account.SourceArchiveReference, account.SourceAccountReference, ArchiveRestoreFactKind.BagSnapshot, stable));
                continue;
            }
            AddComparison(account, targetArchiveId, targetAccountId, ArchiveRestoreFactKind.BagSnapshot,
                stable, stable, ArchiveRestoreSemanticDigest.ForBag(value),
                existing?.SemanticDigest, mode, facts, probes, conflicts);
        }

        if (domains.Contains(ArchiveReplaceDomain.Achievements))
        await foreach (AchievementRecord value in source.ReadAchievementsAsync(
            account.SourceAccountReference, cancellationToken))
        {
            string stable = value.Id.ToString(CultureInfo.InvariantCulture);
            if (account.NaturalIdentity is null || account.SourceRoleIdentityId is null ||
                account.TargetRoleIdentityId is null)
            {
                conflicts.Add(new ArchiveRestoreConflict(
                    ArchiveRestoreConflictCode.AccountMapping,
                    "An achievement requires a resolved game role.",
                    account.SourceArchiveReference,
                    account.SourceAccountReference,
                    ArchiveRestoreFactKind.Achievement,
                    stable));
                continue;
            }
            ArchiveIndexedFact<AchievementRecord>? existing = targetExists
                ? await target.FindAchievementAsync(
                    targetAccountId, value.Id, cancellationToken)
                : null;
            AddComparison(
                account, targetArchiveId, targetAccountId,
                ArchiveRestoreFactKind.Achievement,
                stable, stable,
                ArchiveRestoreSemanticDigest.ForAchievement(value),
                existing?.SemanticDigest, mode, facts, probes, conflicts);
        }
    }

    private static void AddComparison(
        ArchiveRestoreAccountMapping account,
        Guid targetArchiveId,
        Guid targetAccountId,
        ArchiveRestoreFactKind kind,
        string stableReference,
        string tombstoneReference,
        string sourceDigest,
        string? targetDigest,
        ArchiveRestoreMode mode,
        ICollection<ArchiveRestoreFactPlan> facts,
        ICollection<ArchiveRestoreTombstoneProbe> probes,
        ICollection<ArchiveRestoreConflict> conflicts)
    {
        ArchiveRestoreFactAction action = targetDigest is null
            ? ArchiveRestoreFactAction.Add
            : string.Equals(sourceDigest, targetDigest, StringComparison.Ordinal)
                ? ArchiveRestoreFactAction.Skip
                : mode == ArchiveRestoreMode.Replace
                    ? ArchiveRestoreFactAction.Replace
                    : ArchiveRestoreFactAction.Conflict;
        facts.Add(new ArchiveRestoreFactPlan(
            account.SourceArchiveReference,
            account.SourceAccountReference,
            targetArchiveId,
            targetAccountId,
            kind,
            stableReference,
            tombstoneReference,
            sourceDigest,
            targetDigest,
            action));
        // These datasets have no independent purge operation or local tombstone kind.
        if (action != ArchiveRestoreFactAction.Skip &&
            kind is not (ArchiveRestoreFactKind.DiaryMonth or ArchiveRestoreFactKind.Achievement or ArchiveRestoreFactKind.BagSnapshot))
        {
            probes.Add(new ArchiveRestoreTombstoneProbe(
                kind,
                targetArchiveId,
                targetAccountId,
                account.TargetRoleIdentityId,
                tombstoneReference));
        }
        if (action == ArchiveRestoreFactAction.Conflict)
        {
            conflicts.Add(new ArchiveRestoreConflict(
                kind is ArchiveRestoreFactKind.GachaRevision or
                    ArchiveRestoreFactKind.ManualAcquisitionRevision
                    ? ArchiveRestoreConflictCode.RevisionDifference
                    : ArchiveRestoreConflictCode.CurrentFactDifference,
                "The target contains the same stable fact ID with different portable semantics.",
                account.SourceArchiveReference,
                account.SourceAccountReference,
                kind,
                stableReference));
        }
    }
}
