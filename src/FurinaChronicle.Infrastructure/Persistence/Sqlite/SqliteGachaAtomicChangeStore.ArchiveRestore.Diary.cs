// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Services.Archives.Portable;
using SQLite;
using DiaryRow = FurinaChronicle.Infrastructure.TravelersDiary.SqliteTravelersDiaryStore.MonthRow;

namespace FurinaChronicle.Infrastructure.Persistence.Sqlite;

public sealed partial class SqliteGachaAtomicChangeStore
{
    private sealed record PreparedDiaryMutation(
        Guid AccountId, Guid RoleId, int YearMonth, int BeforeBytes, DiaryRow? After);

    private static int ParseDiaryMonth(string reference) =>
        reference.Length == 6 &&
        int.TryParse(reference, NumberStyles.None, CultureInfo.InvariantCulture, out int value) &&
        value % 100 is >= 1 and <= 12 && value >= 202001
            ? value
            : throw new InvalidDataException("Invalid Archive diary month.");

    private static List<PreparedDiaryMutation> PrepareArchiveDiary(
        SQLiteConnection connection, ArchiveRestoreApplyRequest request,
        PreparedArchiveParents parents, IReadOnlyList<MaterializedArchiveFact> materialized)
    {
        ArchiveRestorePlan plan = request.Plan;
        bool covered = ArchiveVersionDispatcher.IncludesTravelersDiary(
            request.Package.Summary.Manifest.FormatVersion);
        var changes = new List<PreparedDiaryMutation>();
        var removed = new HashSet<(Guid AccountId, int YearMonth)>();
        foreach (var removal in plan.Removals.Where(r => r.Kind == ArchiveRestoreFactKind.DiaryMonth))
        {
            int month = ParseDiaryMonth(removal.StableReference);
            if (!covered || plan.Mode != ArchiveRestoreMode.Replace ||
                !removed.Add((removal.TargetAccountId, month)))
                throw new ArchiveRestoreApplyConflictException("Invalid diary removal scope.");

            string? role = connection.ExecuteScalar<string>(
                "SELECT GameRoleIdentityId FROM GameAccounts WHERE Id = ? AND PlayerArchiveId = ?;",
                removal.TargetAccountId.ToString("D"), removal.TargetArchiveId.ToString("D"));
            if (!Guid.TryParseExact(role, "D", out Guid roleId))
                throw new ArchiveRestoreApplyConflictException("The diary role changed after preview.");
            int bytes = CheckDiaryTarget(connection, removal.TargetAccountId, roleId, month,
                removal.TargetSemanticDigest);
            changes.Add(new(removal.TargetAccountId, roleId, month, bytes, null));
        }

        // Every row, including those for a previously bound role, must be explicitly
        // accounted for before a parent DELETE can cascade to the diary table.
        foreach (var account in plan.AccountRemovals)
        {
            int count = connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM TravelersDiaryMonths WHERE GameAccountId = ?;",
                account.TargetAccountId.ToString("D"));
            if (count != removed.Count(item => item.AccountId == account.TargetAccountId))
                throw new ArchiveRestoreApplyConflictException(
                    "Cannot remove a target account containing unselected Traveler's Diary data.");
        }

        foreach (var item in materialized.Where(f => f.Plan.Kind == ArchiveRestoreFactKind.DiaryMonth))
        {
            var fact = item.Plan;
            var value = (DiaryMonth)item.Value;
            var accountId = parents.TargetAccounts[fact.SourceAccountReference];
            if (!covered || parents.TargetRoleIds[fact.SourceAccountReference] is not Guid roleId ||
                accountId != fact.TargetAccountId ||
                parents.TargetArchives[fact.SourceArchiveReference] != fact.TargetArchiveId ||
                value.YearMonth != ParseDiaryMonth(fact.StableReference) || !value.IsComplete() ||
                !(fact.Action == ArchiveRestoreFactAction.Add && fact.TargetSemanticDigest is null ||
                  fact.Action == ArchiveRestoreFactAction.Replace && fact.TargetSemanticDigest is not null &&
                  plan.Mode == ArchiveRestoreMode.Replace))
                throw new ArchiveRestoreApplyConflictException("Invalid diary identity or restore action.");

            int bytes = CheckDiaryTarget(connection, accountId, roleId, value.YearMonth,
                fact.TargetSemanticDigest);
            changes.Add(new(accountId, roleId, value.YearMonth, bytes, DiaryRow.FromMonth(value)));
        }
        return changes;
    }

    private static int CheckDiaryTarget(
        SQLiteConnection connection, Guid accountId, Guid roleId, int month, string? expected)
    {
        DiaryRow? row = connection.Query<DiaryRow>(
            """
            SELECT YearMonth, FetchedUtcTicks, Payload FROM TravelersDiaryMonths
            WHERE GameAccountId = ? AND RoleIdentityId = ? AND YearMonth = ?;
            """, accountId.ToString("D"), roleId.ToString("D"), month).SingleOrDefault();
        if (row is null ? expected is not null :
            !string.Equals(ArchiveRestoreSemanticDigest.ForDiaryMonth(row.ToMonth()),
                expected, StringComparison.Ordinal))
            throw new ArchiveRestoreApplyConflictException("The diary month changed after preview.");
        return ArchiveUtf8Bytes(row?.Payload);
    }

    private static void WriteArchiveDiary(
        SQLiteConnection connection, Guid changeSetId, IReadOnlyList<PreparedDiaryMutation> mutations)
    {
        foreach (var mutation in mutations)
        {
            string account = mutation.AccountId.ToString("D");
            string role = mutation.RoleId.ToString("D");
            int month = mutation.YearMonth;
            DiaryRow? row = mutation.After;
            EntityChangeKind kind = row is null ? EntityChangeKind.Delete :
                mutation.BeforeBytes == 0 ? EntityChangeKind.Insert : EntityChangeKind.Update;
            int count = kind switch
            {
                EntityChangeKind.Insert => connection.Execute(
                    """
                    INSERT INTO TravelersDiaryMonths
                        (GameAccountId, RoleIdentityId, YearMonth, FetchedUtcTicks, Payload)
                    VALUES (?, ?, ?, ?, ?);
                    """, account, role, month, row!.FetchedUtcTicks, row.Payload),
                EntityChangeKind.Update => connection.Execute(
                    """
                    UPDATE TravelersDiaryMonths SET FetchedUtcTicks = ?, Payload = ?
                    WHERE GameAccountId = ? AND RoleIdentityId = ? AND YearMonth = ?;
                    """, row!.FetchedUtcTicks, row.Payload, account, role, month),
                _ => connection.Execute(
                    """
                    DELETE FROM TravelersDiaryMonths
                    WHERE GameAccountId = ? AND RoleIdentityId = ? AND YearMonth = ?;
                    """, account, role, month),
            };
            if (count != 1)
                throw new ArchiveRestoreApplyConflictException("Could not apply the planned diary change.");
            connection.Execute(
                """
                INSERT INTO EntityChanges (ChangeSetId, EntityKind, EntityReference, ChangeKind)
                VALUES (?, 'travelers_diary_month', ?, ?);
                """, changeSetId.ToString("D"), FormattableString.Invariant($"{account}/{month:D6}"), (int)kind);
        }
    }
}
