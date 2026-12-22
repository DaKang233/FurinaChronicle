// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using SQLite;

namespace FurinaChronicle.Infrastructure.Persistence.Sqlite;

// Only call inside the transaction that writes the first collected records.
internal static class SqliteCollectionAccount
{
    internal static bool CanInsert(SQLiteConnection connection, GameAccount account)
    {
        SqliteGameAccountRepository.ValidateRoleIdentity(account);
        if (account.IsPlaceholder || account.RoleIdentity is not { } role) return false;
        string archiveId = account.PlayerArchiveId.ToString("D");
        return connection.ExecuteScalar<int>(
            """
            SELECT EXISTS(SELECT 1 FROM PlayerArchives WHERE Id = ?)
               AND NOT EXISTS(SELECT 1 FROM GameAccounts WHERE Id = ? OR
                 (PlayerArchiveId = ? AND (GameRoleIdentityId = ? OR (GameRoleIdentityId IS NULL AND Uid = ?))))
               AND NOT EXISTS(SELECT 1 FROM GameRoleIdentities
                 WHERE GameBiz = ? AND Server = ? AND Uid = ? AND Id <> ?);
            """, archiveId, account.Id.ToString("D"), archiveId, role.Id.ToString(), account.Uid,
            role.NaturalIdentity.GameBiz, role.NaturalIdentity.Server, role.NaturalIdentity.Uid,
            role.Id.ToString()) == 1;
    }

    internal static void Insert(SQLiteConnection connection, GameAccount account)
    {
        if (!CanInsert(connection, account))
            throw new InvalidOperationException("The selected archive or account changed during collection.");
        SqliteGameAccountRepository.EnsureRoleIdentity(connection, account.RoleIdentity);
        connection.Insert(GameAccountRow.FromDomain(account));
    }
}
