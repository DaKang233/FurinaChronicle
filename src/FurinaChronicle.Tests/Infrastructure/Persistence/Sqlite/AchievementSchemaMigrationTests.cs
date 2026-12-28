// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Infrastructure.TravelersDiary;
using FurinaChronicle.Presentation.History;
using SQLite;

namespace FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

public sealed class AchievementSchemaMigrationTests
{
    [Theory]
    [InlineData(12)]
    [InlineData(13)]
    public async Task UpgradePreservesExistingAccountsAndDiaryWithoutCreatingAchievementFacts(int version)
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var archive = SqliteRepositoryTestContext.CreateArchive();
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id);
        await db.Archives.AddAsync(archive);
        await db.Accounts.AddAsync(account);
        var month = DiarySample.Create();
        if (version == 13)
            await new SqliteTravelersDiaryStore(db.Database).SaveAsync(archive.Id, account.Id, [month]);
        await db.Database.DisposeAsync();
        using (var raw = db.OpenRawConnection())
        {
            raw.Execute("DROP TABLE BagSnapshots");
            raw.Execute("DROP TABLE AchievementCorrections");
            raw.Execute("DROP TABLE AchievementRecords");
            if (version == 12) raw.Execute("DROP TABLE TravelersDiaryMonths");
            raw.Execute($"PRAGMA user_version={version}");
        }

        var options = new SqliteDatabaseOptions(db.DatabasePath);
        await using (var migrated = new FurinaDatabase(options))
        {
            await migrated.InitializeAsync();
            using var raw = db.OpenRawConnection();
            Assert.Equal(FurinaDatabase.CurrentSchemaVersion, raw.ExecuteScalar<int>("PRAGMA user_version"));
            Assert.Equal(0, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM AchievementRecords"));
            Assert.Equal(0, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM AchievementCorrections"));
            raw.Execute("PRAGMA foreign_keys=ON");
            const string insert = """
                INSERT INTO AchievementRecords (GameAccountId, RoleIdentityId, AchievementId, Payload)
                SELECT Id, GameRoleIdentityId, 80001, '{}' FROM GameAccounts WHERE Id=?
                """;
            Assert.Equal(1, raw.Execute(insert, account.Id.ToString("D")));
            Assert.Throws<SQLiteException>(() => raw.Execute(insert, account.Id.ToString("D")));
            Assert.Throws<SQLiteException>(() => raw.Execute(
                "UPDATE AchievementRecords SET RoleIdentityId='nonexistent'"));
        }

        await using var reopened = new FurinaDatabase(options);
        var months = await new SqliteTravelersDiaryStore(reopened).ReadAsync(account.Id);
        if (version == 12)
            Assert.Empty(months);
        else
            Assert.Equal(month.Entries.ToArray(), Assert.Single(months).Entries.ToArray());
        using var inspect = db.OpenRawConnection();
        Assert.Equal("ok", inspect.ExecuteScalar<string>("PRAGMA quick_check"));
        Assert.Equal(80001, inspect.ExecuteScalar<int>("SELECT AchievementId FROM AchievementRecords"));
        inspect.Execute("PRAGMA foreign_keys=ON");
        inspect.Execute("DELETE FROM GameAccounts WHERE Id=?", account.Id.ToString("D"));
        Assert.Equal(0, inspect.ExecuteScalar<int>("SELECT COUNT(*) FROM AchievementRecords"));
    }

    [Theory]
    [InlineData(12, "AchievementRecords")]
    [InlineData(12, "AchievementCorrections")]
    [InlineData(13, "AchievementRecords")]
    [InlineData(13, "AchievementCorrections")]
    public async Task UnexpectedAchievementTableRollsBackTheEntireUpgrade(int version, string unexpected)
    {
        await using var db = SqliteRepositoryTestContext.Create();
        await db.Database.InitializeAsync();
        await db.Database.DisposeAsync();
        using (var raw = db.OpenRawConnection())
        {
            raw.Execute("DROP TABLE BagSnapshots");
            raw.Execute("DROP TABLE AchievementCorrections");
            raw.Execute("DROP TABLE AchievementRecords");
            raw.Execute($"CREATE TABLE {unexpected}(Dummy INTEGER)");
            if (version == 12) raw.Execute("DROP TABLE TravelersDiaryMonths");
            raw.Execute($"PRAGMA user_version={version}");
        }

        await using var invalid = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        await Assert.ThrowsAsync<InvalidDataException>(() => invalid.InitializeAsync());
        using var check = db.OpenRawConnection();
        Assert.Equal(version, check.ExecuteScalar<int>("PRAGMA user_version"));
        Assert.Equal(version == 12 ? 0 : 1, check.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM sqlite_master WHERE name='TravelersDiaryMonths'"));
        Assert.Equal(1, check.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM sqlite_master WHERE name IN ('AchievementRecords', 'AchievementCorrections')"));
        Assert.Equal(0, check.ExecuteScalar<int>($"SELECT COUNT(Dummy) FROM {unexpected}"));
    }

    [Theory]
    [InlineData(13, "TravelersDiaryMonths")]
    [InlineData(14, "AchievementRecords")]
    [InlineData(14, "AchievementCorrections")]
    public async Task MissingRequiredTableCannotSilentlyReinitialize(int version, string missingTable)
    {
        await using var db = SqliteRepositoryTestContext.Create();
        await db.Database.InitializeAsync();
        await db.Database.DisposeAsync();
        using (var raw = db.OpenRawConnection())
        {
            raw.Execute("DROP TABLE BagSnapshots");
            raw.Execute("DROP TABLE AchievementCorrections");
            if (missingTable != "AchievementCorrections") raw.Execute("DROP TABLE AchievementRecords");
            if (version == 13) raw.Execute("DROP TABLE TravelersDiaryMonths");
            raw.Execute($"PRAGMA user_version={version}");
        }

        await using var invalid = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        var failure = await Assert.ThrowsAsync<InvalidDataException>(() => invalid.InitializeAsync());
        Assert.Contains(missingTable, failure.Message);
        using var check = db.OpenRawConnection();
        Assert.Equal(version, check.ExecuteScalar<int>("PRAGMA user_version"));
        Assert.Equal(0, check.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM sqlite_master WHERE name=?", missingTable));
    }
}
