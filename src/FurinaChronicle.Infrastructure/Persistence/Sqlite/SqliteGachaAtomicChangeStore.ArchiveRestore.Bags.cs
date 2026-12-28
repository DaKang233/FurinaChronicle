// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.History;
using FurinaChronicle.Infrastructure.Inventory;
using FurinaChronicle.Services.Archives.Portable;
using SQLite;

namespace FurinaChronicle.Infrastructure.Persistence.Sqlite;

public sealed partial class SqliteGachaAtomicChangeStore
{
    private sealed record PreparedBagMutation(Guid AccountId, Guid RoleId, Guid SnapshotId, int BeforeBytes, BagRow? After);

    private static Guid ParseBagId(string reference) =>
        Guid.TryParseExact(reference, "D", out var id) && reference == id.ToString("D") && id != Guid.Empty
            ? id : throw new InvalidDataException("Invalid bag snapshot ID.");

    private static List<PreparedBagMutation> PrepareArchiveBags(
        SQLiteConnection connection, ArchiveRestoreApplyRequest request,
        PreparedArchiveParents parents, IReadOnlyList<MaterializedArchiveFact> materialized)
    {
        var plan = request.Plan;
        bool covered = ArchiveVersionDispatcher.IncludesBagSnapshots(request.Package.Summary.Manifest.FormatVersion);
        bool wholePack = ArchiveVersionDispatcher.IncludesInventory(request.Package.Summary.Manifest.FormatVersion);
        var changes = new List<PreparedBagMutation>();
        var removed = new HashSet<(Guid Account, Guid Snapshot)>();
        foreach (var removal in plan.Removals.Where(r => r.Kind == ArchiveRestoreFactKind.BagSnapshot))
        {
            Guid snapshot = ParseBagId(removal.StableReference);
            if (!covered || plan.Mode != ArchiveRestoreMode.Replace ||
                !removed.Add((removal.TargetAccountId, snapshot)))
                throw new ArchiveRestoreApplyConflictException("Invalid bag snapshot removal scope.");

            string role = connection.ExecuteScalar<string>(
                "SELECT GameRoleIdentityId FROM GameAccounts WHERE Id=? AND PlayerArchiveId=?",
                removal.TargetAccountId.ToString("D"), removal.TargetArchiveId.ToString("D"));
            if (!Guid.TryParseExact(role, "D", out var roleId))
                throw new ArchiveRestoreApplyConflictException("Bag role changed after preview.");
            int before = CheckTarget(removal.TargetAccountId, roleId, snapshot, removal.TargetSemanticDigest);
            changes.Add(new(removal.TargetAccountId, roleId, snapshot, before, null));
        }

        // Recheck inside the write transaction, including accounts a legacy package would cascade-delete.
        foreach (var account in plan.AccountRemovals)
        {
            int rows = connection.ExecuteScalar<int>("SELECT count(*) FROM BagSnapshots WHERE GameAccountId=?",
                account.TargetAccountId.ToString("D"));
            if (rows != removed.Count(item => item.Account == account.TargetAccountId))
                throw new ArchiveRestoreApplyConflictException("Cannot remove an account with unselected bag snapshots.");
        }

        foreach (var item in materialized.Where(f => f.Plan.Kind == ArchiveRestoreFactKind.BagSnapshot))
        {
            var fact = item.Plan;
            var value = (ArchiveBagSnapshot)item.Value;
            var account = parents.TargetAccounts[fact.SourceAccountReference];
            if (!covered || (!wholePack && value.Entries is not null) || parents.TargetRoleIds[fact.SourceAccountReference] is not Guid roleId ||
                account != fact.TargetAccountId || parents.TargetArchives[fact.SourceArchiveReference] != fact.TargetArchiveId ||
                value.SnapshotId != ParseBagId(fact.StableReference) ||
                !(fact.Action == ArchiveRestoreFactAction.Add && fact.TargetSemanticDigest is null ||
                  fact.Action == ArchiveRestoreFactAction.Replace && fact.TargetSemanticDigest is not null &&
                  plan.Mode == ArchiveRestoreMode.Replace))
                throw new ArchiveRestoreApplyConflictException("Invalid bag snapshot identity or restore action.");
            int before = CheckTarget(account, roleId, value.SnapshotId, fact.TargetSemanticDigest, (int)value.Category);
            changes.Add(new(account, roleId, value.SnapshotId, before, BagRow.FromSnapshot(value.ToObservation(account, roleId))));
        }
        return changes;

        int CheckTarget(Guid account, Guid role, Guid id, string? expected, int? category = null)
        {
            var row = connection.FindWithQuery<BagRow>(BagRow.Query + " AND SnapshotId=?",
                account.ToString("D"), id.ToString("D"));
            if (row is null ? expected is not null : row.RoleIdentityId != role.ToString("D") ||
                (!wholePack && row.Category != 1) || (category.HasValue && category != row.Category) ||
                ArchiveRestoreSemanticDigest.ForBag(ArchiveBagSnapshot.FromObservation(row.ToSnapshot())) != expected)
                throw new ArchiveRestoreApplyConflictException("Bag snapshot changed after preview.");
            return ArchiveUtf8Bytes(row?.Payload);
        }
    }

    private static void WriteArchiveBags(SQLiteConnection connection, Guid changeSetId,
        IReadOnlyList<PreparedBagMutation> mutations)
    {
        foreach (var mutation in mutations)
        {
            string account = mutation.AccountId.ToString("D");
            string id = mutation.SnapshotId.ToString("D");
            string role = mutation.RoleId.ToString("D");
            var kind = mutation.After is null ? EntityChangeKind.Delete :
                mutation.BeforeBytes == 0 ? EntityChangeKind.Insert : EntityChangeKind.Update;
            if (kind == EntityChangeKind.Insert)
                mutation.After!.Insert(connection);
            else
            {
                int changed = mutation.After is { } row
                    ? connection.Execute("""
                        UPDATE BagSnapshots SET ObservedUtcTicks=?, Payload=?, Category=?, EntryCount=?, OffsetMinutes=?
                        WHERE GameAccountId=? AND RoleIdentityId=? AND SnapshotId=?
                        """, row.ObservedUtcTicks, row.Payload, row.Category, row.EntryCount, row.OffsetMinutes, account, role, id)
                    : connection.Execute("""
                        DELETE FROM BagSnapshots WHERE GameAccountId=? AND RoleIdentityId=? AND SnapshotId=?
                        """, account, role, id);
                if (changed != 1) throw new ArchiveRestoreApplyConflictException("Cannot apply planned bag change.");
            }

            connection.Execute("""
                INSERT INTO EntityChanges (ChangeSetId, EntityKind, EntityReference, ChangeKind)
                VALUES (?, 'bag-snapshot', ?, ?)
                """, changeSetId.ToString("D"), $"{account}/{id}", (int)kind);
        }
    }
}
