// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Services.Archives.Portable;
using SQLite;
using AchievementRow = FurinaChronicle.Infrastructure.Achievements.SqliteAchievementStore.RecordRow;

namespace FurinaChronicle.Infrastructure.Persistence.Sqlite;

public sealed partial class SqliteGachaAtomicChangeStore
{
    private sealed record PreparedAchievementMutation(
        Guid AccountId, Guid RoleId, int AchievementId, int BeforeBytes, AchievementRow? After);

    private static int ParseAchievement(string reference) =>
        int.TryParse(reference, NumberStyles.None, CultureInfo.InvariantCulture, out int value) &&
        value > 0 && reference == value.ToString(CultureInfo.InvariantCulture)
            ? value
            : throw new InvalidDataException("Invalid Archive achievement ID.");

    private static List<PreparedAchievementMutation> PrepareArchiveAchievements(
        SQLiteConnection connection, ArchiveRestoreApplyRequest request,
        PreparedArchiveParents parents, IReadOnlyList<MaterializedArchiveFact> materialized)
    {
        ArchiveRestorePlan plan = request.Plan;
        bool covered = ArchiveVersionDispatcher.IncludesAchievements(
            request.Package.Summary.Manifest.FormatVersion);
        var changes = new List<PreparedAchievementMutation>();
        var removed = new HashSet<(Guid AccountId, int AchievementId)>();
        foreach (var removal in plan.Removals.Where(r => r.Kind == ArchiveRestoreFactKind.Achievement))
        {
            int achievementId = ParseAchievement(removal.StableReference);
            if (!covered || plan.Mode != ArchiveRestoreMode.Replace ||
                !removed.Add((removal.TargetAccountId, achievementId)))
                throw new ArchiveRestoreApplyConflictException("Invalid achievement removal scope.");

            string? role = connection.ExecuteScalar<string>(
                "SELECT GameRoleIdentityId FROM GameAccounts WHERE Id = ? AND PlayerArchiveId = ?;",
                removal.TargetAccountId.ToString("D"), removal.TargetArchiveId.ToString("D"));
            if (!Guid.TryParseExact(role, "D", out Guid roleId))
                throw new ArchiveRestoreApplyConflictException("The achievement role changed after preview.");
            int bytes = CheckAchievementTarget(connection, removal.TargetAccountId, roleId, achievementId,
                removal.TargetSemanticDigest);
            changes.Add(new(removal.TargetAccountId, roleId, achievementId, bytes, null));
        }

        // Every row, including those for a previously bound role, must be explicitly
        // accounted for before a parent DELETE can cascade to the achievement table.
        foreach (var account in plan.AccountRemovals)
        {
            int count = connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM AchievementRecords WHERE GameAccountId = ?;",
                account.TargetAccountId.ToString("D"));
            if (count != removed.Count(item => item.AccountId == account.TargetAccountId))
                throw new ArchiveRestoreApplyConflictException(
                    "Cannot remove a target account containing unselected achievement data.");
        }

        foreach (var item in materialized.Where(f => f.Plan.Kind == ArchiveRestoreFactKind.Achievement))
        {
            var fact = item.Plan;
            var value = (AchievementRecord)item.Value;
            var accountId = parents.TargetAccounts[fact.SourceAccountReference];
            if (!covered || parents.TargetRoleIds[fact.SourceAccountReference] is not Guid roleId ||
                accountId != fact.TargetAccountId ||
                parents.TargetArchives[fact.SourceArchiveReference] != fact.TargetArchiveId ||
                value.Id != ParseAchievement(fact.StableReference) || !value.IsValid() ||
                !(fact.Action == ArchiveRestoreFactAction.Add && fact.TargetSemanticDigest is null ||
                  fact.Action == ArchiveRestoreFactAction.Replace && fact.TargetSemanticDigest is not null &&
                  plan.Mode == ArchiveRestoreMode.Replace))
                throw new ArchiveRestoreApplyConflictException("Invalid achievement identity or restore action.");

            int bytes = CheckAchievementTarget(connection, accountId, roleId, value.Id,
                fact.TargetSemanticDigest);
            changes.Add(new(accountId, roleId, value.Id, bytes, AchievementRow.FromRecord(value)));
        }
        return changes;
    }

    private static int CheckAchievementTarget(
        SQLiteConnection connection, Guid accountId, Guid roleId, int achievementId, string? expected)
    {
        AchievementRow? row = connection.Query<AchievementRow>(
            """
            SELECT AchievementId, Payload FROM AchievementRecords
            WHERE GameAccountId = ? AND RoleIdentityId = ? AND AchievementId = ?;
            """, accountId.ToString("D"), roleId.ToString("D"), achievementId).SingleOrDefault();
        if (row is null ? expected is not null :
            !string.Equals(ArchiveRestoreSemanticDigest.ForAchievement(row.ToRecord()),
                expected, StringComparison.Ordinal))
            throw new ArchiveRestoreApplyConflictException("The achievement changed after preview.");
        return ArchiveUtf8Bytes(row?.Payload);
    }

    private static void WriteArchiveAchievements(
        SQLiteConnection connection, Guid changeSetId, IReadOnlyList<PreparedAchievementMutation> mutations)
    {
        foreach (var mutation in mutations)
        {
            string account = mutation.AccountId.ToString("D");
            string role = mutation.RoleId.ToString("D");
            int achievementId = mutation.AchievementId;
            AchievementRow? row = mutation.After;
            EntityChangeKind kind = row is null ? EntityChangeKind.Delete :
                mutation.BeforeBytes == 0 ? EntityChangeKind.Insert : EntityChangeKind.Update;
            int count = kind switch
            {
                EntityChangeKind.Insert => connection.Execute(
                    """
                    INSERT INTO AchievementRecords
                        (GameAccountId, RoleIdentityId, AchievementId, Payload)
                    VALUES (?, ?, ?, ?);
                    """, account, role, achievementId, row!.Payload),
                EntityChangeKind.Update => connection.Execute(
                    """
                    UPDATE AchievementRecords SET Payload = ?
                    WHERE GameAccountId = ? AND RoleIdentityId = ? AND AchievementId = ?;
                    """, row!.Payload, account, role, achievementId),
                _ => connection.Execute(
                    """
                    DELETE FROM AchievementRecords
                    WHERE GameAccountId = ? AND RoleIdentityId = ? AND AchievementId = ?;
                    """, account, role, achievementId),
            };
            if (count != 1)
                throw new ArchiveRestoreApplyConflictException("Could not apply the planned achievement change.");
            // Deletions cascade. Replacing the current observation also ends its local correction history.
            if (kind == EntityChangeKind.Update)
                connection.Execute(
                    """
                    DELETE FROM AchievementCorrections
                    WHERE GameAccountId = ? AND RoleIdentityId = ? AND AchievementId = ?;
                    """, account, role, achievementId);
            connection.Execute(
                """
                INSERT INTO EntityChanges (ChangeSetId, EntityKind, EntityReference, ChangeKind)
                VALUES (?, 'achievement', ?, ?);
                """, changeSetId.ToString("D"), FormattableString.Invariant($"{account}/{achievementId}"), (int)kind);
        }

        foreach (var group in mutations.GroupBy(mutation => mutation.AccountId))
        {
            SqliteAchievementStore.AdvanceChronicleScopes(connection, group.Key,
                destructive: group.Any(mutation => mutation.After is null || mutation.BeforeBytes != 0));
        }
    }
}
