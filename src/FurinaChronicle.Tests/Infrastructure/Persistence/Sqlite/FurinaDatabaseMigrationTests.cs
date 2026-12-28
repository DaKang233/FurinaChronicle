// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using SQLite;

namespace FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

public sealed class FurinaDatabaseMigrationTests
{
    private const int CurrentApplicationId = 0x46554348;
    private const int CurrentSchemaVersion = FurinaDatabase.CurrentSchemaVersion;

    [Theory]
    [InlineData("DROP INDEX UX_GachaRecords_Account_ExternalId;", "UX_GachaRecords_Account_ExternalId")]
    [InlineData("DROP TRIGGER TR_Chronicle_GachaRecords_UPDATE;", "TR_Chronicle_GachaRecords_UPDATE")]
    public async Task InitializeAsync_RejectsMissingCriticalSchemaObject(string drop, string name)
    {
        await using var fixture = MigrationFixture.Create();
        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }
        using (SQLiteConnection raw = fixture.OpenRawConnection())
        {
            raw.Execute(drop);
        }

        await using FurinaDatabase reopened = fixture.OpenDatabase();
        InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(
            () => reopened.InitializeAsync());
        Assert.Contains(name, error.Message);
    }

    [Fact]
    public async Task InitializeAsync_WaitsForOtherOwnerOfInitializationLock()
    {
        await using var fixture = MigrationFixture.Create();
        await using FurinaDatabase database = fixture.OpenDatabase();
        using (var otherOwner = new FileStream(
                   database.DatabasePath + ".initialize.lock",
                   FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => database.InitializeAsync(cancellation.Token));
        }
        await database.InitializeAsync();
        using SQLiteConnection raw = fixture.OpenRawConnection();
        AssertCurrentSchema(raw);
    }

    [Fact]
    public async Task InitializeAsync_NewDatabase_CreatesCurrentSchema()
    {
        await using var fixture = MigrationFixture.Create();

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        AssertCurrentSchema(connection);

        string[] gachaColumns = connection
            .Query<NameRow>("PRAGMA table_info(GachaRecords);")
            .Select(row => row.Name)
            .ToArray();
        Assert.Contains("ItemId", gachaColumns);
        Assert.Contains("ItemType", gachaColumns);
        Assert.Contains("GachaType", gachaColumns);
        Assert.Contains("UigfGachaType", gachaColumns);
        Assert.Contains("Count", gachaColumns);
        Assert.Contains("Origin", gachaColumns);
        Assert.Contains("ObservedAtUtcTicks", gachaColumns);
        Assert.Contains("ObservedAtOffsetMinutes", gachaColumns);
        Assert.Contains("FetchedAtUtcTicks", gachaColumns);
        Assert.Contains("FetchedAtOffsetMinutes", gachaColumns);
        Assert.Contains("ImportedAtUtcTicks", gachaColumns);
        Assert.Contains("ImportedAtOffsetMinutes", gachaColumns);
        Assert.Contains("AcquisitionBatchId", gachaColumns);
        Assert.Contains("SourceProvider", gachaColumns);
        Assert.Contains("SourceRecordId", gachaColumns);
        Assert.Contains("SourceSnapshotId", gachaColumns);
        Assert.Contains("Version", gachaColumns);
        string[] archiveColumns = connection
            .Query<NameRow>("PRAGMA table_info(PlayerArchives);")
            .Select(row => row.Name)
            .ToArray();
        Assert.Contains("CreatedAtOffsetMinutes", archiveColumns);
        Assert.Contains("UpdatedAtOffsetMinutes", archiveColumns);
        string[] accountColumns = connection
            .Query<NameRow>("PRAGMA table_info(GameAccounts);")
            .Select(row => row.Name)
            .ToArray();
        Assert.Contains("CreatedAtOffsetMinutes", accountColumns);
        Assert.Contains("UpdatedAtOffsetMinutes", accountColumns);
        Assert.Contains("UnresolvedReason", accountColumns);
        string[] revisionColumns = connection
            .Query<NameRow>("PRAGMA table_info(GachaRevisions);")
            .Select(row => row.Name)
            .ToArray();
        Assert.Contains("CreatedAtOffsetMinutes", revisionColumns);
        string[] domainRevisionColumns = connection
            .Query<NameRow>("PRAGMA table_info(ArchiveDomainRevisions);")
            .Select(row => row.Name)
            .ToArray();
        Assert.Contains("CreatedAtOffsetMinutes", domainRevisionColumns);
        Assert.Equal(
            1,
            connection.ExecuteScalar<int>(
                "SELECT RequireUniqueArchiveNames FROM PortableApplicationSettings WHERE Id = 1;"));

        string[] indexes = connection.Query<NameRow>(
                """
                SELECT name
                FROM sqlite_master
                WHERE type = 'index' AND name NOT LIKE 'sqlite_%';
                """)
            .Select(row => row.Name)
            .ToArray();
        Assert.Contains("IX_AchievementCorrections_ChangeSetId", indexes);
        Assert.Contains("IX_GameAccounts_PlayerArchiveId", indexes);
        Assert.Contains("IX_GameAccounts_GameRoleIdentityId", indexes);
        Assert.Contains("UX_GameAccounts_Archive_RoleIdentity", indexes);
        Assert.Contains("UX_GameAccounts_Archive_UnresolvedIdentity", indexes);
        Assert.Contains("UX_GameRoleIdentities_NaturalIdentity", indexes);
        Assert.DoesNotContain("UX_GameAccounts_PlayerArchiveId_Uid", indexes);
        Assert.Contains("UX_GachaRecords_Account_ExternalId", indexes);
        Assert.Contains("IX_GachaRecords_TimeUtcTicks", indexes);
        Assert.Contains("IX_GachaRecords_GameAccountId", indexes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(99)]
    public async Task InitializeAsync_PreReleaseDatabase_RejectsAndPreservesOldData(
        int oldVersion)
    {
        await using var fixture = MigrationFixture.Create();
        fixture.CreatePreReleaseDatabase(oldVersion);

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            FurinaDatabaseCompatibilityException exception =
                await Assert.ThrowsAsync<FurinaDatabaseCompatibilityException>(
                    () => database.InitializeAsync());

            Assert.Equal(0, exception.ActualApplicationId);
            Assert.Equal(oldVersion, exception.ActualSchemaVersion);
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        Assert.Equal(
            oldVersion,
            connection.ExecuteScalar<int>("PRAGMA user_version;"));
        Assert.Equal(
            0,
            connection.ExecuteScalar<int>("PRAGMA application_id;"));
        Assert.Equal(
            1,
            connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM PlayerArchives;"));
        Assert.Equal(
            1,
            connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM GameAccounts;"));
        Assert.Equal(
            1,
            connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM GachaRecords;"));
        Assert.Equal(
            "old-gacha",
            connection.ExecuteScalar<string>(
                "SELECT ExternalRecordId FROM GachaRecords LIMIT 1;"));
    }

    [Fact]
    public async Task InitializeAsync_VersionSevenDatabase_MigratesToCurrent()
    {
        await using var fixture = MigrationFixture.Create();
        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }

        using (SQLiteConnection legacy = fixture.OpenRawConnection())
        {
            legacy.Execute("DROP TABLE ArchiveReplaceRecoveryPoints;");
            legacy.Execute("DROP TABLE ArchiveRestoreReceiptAccounts;");
            legacy.Execute("DROP TABLE ArchiveRestoreReceiptArchives;");
            legacy.Execute("DROP TABLE ArchiveRestoreReceipts;");
            legacy.Execute("DROP TABLE PortableApplicationSettings;");
            DropVersionTenGachaColumns(legacy);
            legacy.Execute("DROP TABLE BagSnapshots;");
            legacy.Execute("PRAGMA user_version = 7;");
        }

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        AssertCurrentSchema(connection);
        Assert.Equal(
            1,
            connection.ExecuteScalar<int>(
                "SELECT RequireUniqueArchiveNames FROM PortableApplicationSettings WHERE Id = 1;"));
    }

    [Fact]
    public async Task InitializeAsync_VersionEightDatabase_MigratesReceiptAndPreservesMappings()
    {
        await using var fixture = MigrationFixture.Create();
        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }

        Guid archiveId = Guid.NewGuid();
        Guid accountId = Guid.NewGuid();
        Guid receiptId = Guid.NewGuid();
        Guid operationId = Guid.NewGuid();
        Guid sourceArchiveId = Guid.NewGuid();
        Guid sourceAccountId = Guid.NewGuid();
        using (SQLiteConnection legacy = fixture.OpenRawConnection())
        {
            legacy.Execute("PRAGMA foreign_keys = OFF;");
            legacy.Execute("DROP TABLE ArchiveRestoreReceiptAccounts;");
            legacy.Execute("DROP TABLE ArchiveRestoreReceiptArchives;");
            legacy.Execute(
                "ALTER TABLE ArchiveRestoreReceipts RENAME TO ArchiveRestoreReceiptsV9;");
            legacy.Execute(
                """
                CREATE TABLE ArchiveRestoreReceipts
                (
                    ReceiptId TEXT PRIMARY KEY NOT NULL,
                    OperationId TEXT NOT NULL UNIQUE,
                    ChangeSetId TEXT UNIQUE,
                    PackageFingerprint TEXT NOT NULL,
                    PlanFingerprint TEXT NOT NULL,
                    Status INTEGER NOT NULL,
                    ReceivedAtUtcTicks INTEGER NOT NULL,
                    ReceivedAtOffsetMinutes INTEGER NOT NULL,
                    AffectedRecordCount INTEGER NOT NULL,
                    ArchiveCount INTEGER NOT NULL,
                    AccountCount INTEGER NOT NULL,
                    FactCount INTEGER NOT NULL,
                    FOREIGN KEY (ChangeSetId)
                        REFERENCES DataChangeSets(ChangeSetId)
                );
                """);
            legacy.Execute("DROP TABLE ArchiveRestoreReceiptsV9;");
            legacy.Execute(
                """
                CREATE TABLE ArchiveRestoreReceiptArchives
                (
                    ReceiptId TEXT NOT NULL,
                    SourceArchiveReference TEXT NOT NULL,
                    TargetArchiveId TEXT NOT NULL,
                    PRIMARY KEY (ReceiptId, SourceArchiveReference),
                    FOREIGN KEY (ReceiptId)
                        REFERENCES ArchiveRestoreReceipts(ReceiptId)
                        ON DELETE CASCADE,
                    FOREIGN KEY (TargetArchiveId)
                        REFERENCES PlayerArchives(Id)
                );
                """);
            legacy.Execute(
                """
                CREATE TABLE ArchiveRestoreReceiptAccounts
                (
                    ReceiptId TEXT NOT NULL,
                    SourceArchiveReference TEXT NOT NULL,
                    SourceAccountReference TEXT NOT NULL,
                    TargetArchiveId TEXT NOT NULL,
                    TargetAccountId TEXT NOT NULL,
                    TargetRoleIdentityId TEXT,
                    PRIMARY KEY (
                        ReceiptId,
                        SourceArchiveReference,
                        SourceAccountReference),
                    FOREIGN KEY (ReceiptId)
                        REFERENCES ArchiveRestoreReceipts(ReceiptId)
                        ON DELETE CASCADE,
                    FOREIGN KEY (TargetArchiveId)
                        REFERENCES PlayerArchives(Id),
                    FOREIGN KEY (TargetAccountId)
                        REFERENCES GameAccounts(Id),
                    FOREIGN KEY (TargetRoleIdentityId)
                        REFERENCES GameRoleIdentities(Id)
                );
                """);
            legacy.Execute("DROP TABLE ArchiveReplaceRecoveryPoints;");
            DropVersionTenGachaColumns(legacy);
            legacy.Execute(
                """
                INSERT INTO PlayerArchives
                    (Id, Name, CreatedAtUtcTicks, UpdatedAtUtcTicks)
                VALUES (?, 'v8', 1, 1);
                """,
                archiveId.ToString("D"));
            legacy.Execute(
                """
                INSERT INTO GameAccounts
                    (Id, PlayerArchiveId, GameRoleIdentityId, Uid,
                     ServerRegion, DisplayName, IsPlaceholder,
                     CreatedAtUtcTicks, UpdatedAtUtcTicks)
                VALUES (?, ?, NULL, 'legacy', 0, NULL, 1, 1, 1);
                """,
                accountId.ToString("D"),
                archiveId.ToString("D"));
            legacy.Execute(
                """
                INSERT INTO ArchiveRestoreReceipts
                    (ReceiptId, OperationId, ChangeSetId,
                     PackageFingerprint, PlanFingerprint, Status,
                     ReceivedAtUtcTicks, ReceivedAtOffsetMinutes,
                     AffectedRecordCount, ArchiveCount, AccountCount, FactCount)
                VALUES (?, ?, NULL, 'package', 'plan', 2, 1, 0, 0, 1, 1, 0);
                """,
                receiptId.ToString("D"),
                operationId.ToString("D"));
            legacy.Execute(
                """
                INSERT INTO ArchiveRestoreReceiptArchives
                    (ReceiptId, SourceArchiveReference, TargetArchiveId)
                VALUES (?, ?, ?);
                """,
                receiptId.ToString("D"),
                sourceArchiveId.ToString("D"),
                archiveId.ToString("D"));
            legacy.Execute(
                """
                INSERT INTO ArchiveRestoreReceiptAccounts
                    (ReceiptId, SourceArchiveReference,
                     SourceAccountReference, TargetArchiveId,
                     TargetAccountId, TargetRoleIdentityId)
                VALUES (?, ?, ?, ?, ?, NULL);
                """,
                receiptId.ToString("D"),
                sourceArchiveId.ToString("D"),
                sourceAccountId.ToString("D"),
                archiveId.ToString("D"),
                accountId.ToString("D"));
            legacy.Execute("DROP TABLE BagSnapshots;");
            legacy.Execute("PRAGMA user_version = 8;");
        }

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        AssertCurrentSchema(connection);
        Assert.Equal(
            1,
            connection.ExecuteScalar<int>(
                "SELECT Mode FROM ArchiveRestoreReceipts WHERE ReceiptId = ?;",
                receiptId.ToString("D")));
        Assert.Null(
            connection.ExecuteScalar<string?>(
                "SELECT RecoveryPointId FROM ArchiveRestoreReceipts WHERE ReceiptId = ?;",
                receiptId.ToString("D")));
        Assert.Equal(
            accountId.ToString("D"),
            connection.ExecuteScalar<string>(
                "SELECT TargetAccountId FROM ArchiveRestoreReceiptAccounts WHERE ReceiptId = ?;",
                receiptId.ToString("D")));
    }

    [Fact]
    public async Task InitializeAsync_VersionNineDatabase_AddsGachaFidelityColumns()
    {
        await using var fixture = MigrationFixture.Create();
        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }
        using (SQLiteConnection legacy = fixture.OpenRawConnection())
        {
            DropVersionTenGachaColumns(legacy);
            legacy.Execute("DROP TABLE BagSnapshots;");
            legacy.Execute("PRAGMA user_version = 9;");
        }

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        AssertCurrentSchema(connection);
        string[] columns = connection
            .Query<NameRow>("PRAGMA table_info(GachaRecords);")
            .Select(row => row.Name)
            .ToArray();
        Assert.Contains("ObservedAtUtcTicks", columns);
        Assert.Contains("ObservedAtOffsetMinutes", columns);
        Assert.Contains("SourceProvider", columns);
        Assert.Contains("SourceRecordId", columns);
        Assert.Contains("SourceSnapshotId", columns);
        string[] revisionColumns = connection
            .Query<NameRow>("PRAGMA table_info(GachaRevisions);")
            .Select(row => row.Name)
            .ToArray();
        Assert.Contains("CreatedAtOffsetMinutes", revisionColumns);
        string[] domainRevisionColumns = connection
            .Query<NameRow>("PRAGMA table_info(ArchiveDomainRevisions);")
            .Select(row => row.Name)
            .ToArray();
        Assert.Contains("CreatedAtOffsetMinutes", domainRevisionColumns);
        string[] archiveColumns = connection
            .Query<NameRow>("PRAGMA table_info(PlayerArchives);")
            .Select(row => row.Name)
            .ToArray();
        Assert.Contains("CreatedAtOffsetMinutes", archiveColumns);
        Assert.Contains("UpdatedAtOffsetMinutes", archiveColumns);
        string[] accountColumns = connection
            .Query<NameRow>("PRAGMA table_info(GameAccounts);")
            .Select(row => row.Name)
            .ToArray();
        Assert.Contains("CreatedAtOffsetMinutes", accountColumns);
        Assert.Contains("UpdatedAtOffsetMinutes", accountColumns);
    }

    [Fact]
    public async Task InitializeAsync_FutureSchemaVersion_RejectsAndPreservesOldData()
    {
        await using var fixture = MigrationFixture.Create();
        fixture.CreatePreReleaseDatabase(
            schemaVersion: CurrentSchemaVersion + 1,
            applicationId: CurrentApplicationId);

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            FurinaDatabaseCompatibilityException exception =
                await Assert.ThrowsAsync<FurinaDatabaseCompatibilityException>(
                    () => database.InitializeAsync());

            Assert.Equal(CurrentApplicationId, exception.ActualApplicationId);
            Assert.Equal(
                CurrentSchemaVersion + 1,
                exception.ActualSchemaVersion);
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        Assert.Equal(
            CurrentApplicationId,
            connection.ExecuteScalar<int>("PRAGMA application_id;"));
        Assert.Equal(
            CurrentSchemaVersion + 1,
            connection.ExecuteScalar<int>("PRAGMA user_version;"));
        Assert.Equal(
            "old-gacha",
            connection.ExecuteScalar<string>(
                "SELECT ExternalRecordId FROM GachaRecords LIMIT 1;"));
    }

    [Fact]
    public async Task InitializeAsync_DamagedCurrentSchema_RejectsAndPreservesOldData()
    {
        await using var fixture = MigrationFixture.Create();
        fixture.CreatePreReleaseDatabase(
            schemaVersion: CurrentSchemaVersion,
            applicationId: CurrentApplicationId);

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            InvalidDataException exception =
                await Assert.ThrowsAsync<InvalidDataException>(
                    () => database.InitializeAsync());
            Assert.Contains(
                "missing",
                exception.Message,
                StringComparison.OrdinalIgnoreCase);
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        Assert.Equal(
            CurrentSchemaVersion,
            connection.ExecuteScalar<int>("PRAGMA user_version;"));
        Assert.Equal(
            CurrentApplicationId,
            connection.ExecuteScalar<int>("PRAGMA application_id;"));
        Assert.Equal(
            "old-gacha",
            connection.ExecuteScalar<string>(
                "SELECT ExternalRecordId FROM GachaRecords LIMIT 1;"));
        Assert.Equal(
            0,
            connection.ExecuteScalar<int>(
                """
                SELECT COUNT(*) FROM sqlite_master
                WHERE type = 'table' AND name = 'GameRoleIdentities';
                """));
    }

    [Fact]
    public async Task InitializeAsync_VersionOne_MigratesAndPreservesData()
    {
        await using var fixture = MigrationFixture.Create();
        Guid archiveId = Guid.NewGuid();
        Guid accountId = Guid.NewGuid();
        fixture.CreateVersionOneDatabase(archiveId, accountId);

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }

        using SQLiteConnection reopened = fixture.OpenRawConnection();
        AssertCurrentSchema(reopened);
        Assert.Equal(
            1,
            reopened.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM PlayerArchives;"));
        Assert.Equal(
            1,
            reopened.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM GameAccounts;"));
        Assert.Equal(
            1,
            reopened.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM GachaRecords;"));
        Assert.Equal(
            "gacha-1",
            reopened.ExecuteScalar<string>(
                "SELECT ExternalRecordId FROM GachaRecords LIMIT 1;"));
        Assert.Equal(
            0,
            reopened.ExecuteScalar<int>(
                """
                SELECT COUNT(*)
                FROM sqlite_master
                WHERE type = 'table' AND name = 'WishRecords';
                """));
        Assert.Equal(
            1,
            reopened.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM GameRoleIdentities;"));
        Assert.NotNull(
            reopened.ExecuteScalar<string?>(
                "SELECT GameRoleIdentityId FROM GameAccounts LIMIT 1;"));
        AssertLegacyGachaProvenanceIsUnknown(reopened, "gacha-1");
    }

    [Fact]
    public async Task InitializeAsync_VersionTwo_MigratesSharedAndUnresolvedIdentities()
    {
        await using var fixture = MigrationFixture.Create();
        Guid firstArchiveId = Guid.NewGuid();
        Guid secondArchiveId = Guid.NewGuid();
        Guid firstResolvedAccountId = Guid.NewGuid();
        Guid secondResolvedAccountId = Guid.NewGuid();
        Guid unresolvedAccountId = Guid.NewGuid();
        fixture.CreateVersionTwoDatabase(
            firstArchiveId,
            secondArchiveId,
            firstResolvedAccountId,
            secondResolvedAccountId,
            unresolvedAccountId);

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        AssertCurrentSchema(connection);

        string expectedIdentityId = GenshinGameRoleIdentity
            .CreateIdentity("800000001", GameServerRegion.Asia)
            .Id
            .ToString();
        string[] resolvedIdentityIds = connection.Query<IdentityReferenceRow>(
                """
                SELECT GameRoleIdentityId
                FROM GameAccounts
                WHERE Id IN (?, ?)
                ORDER BY Id;
                """,
                firstResolvedAccountId.ToString("D"),
                secondResolvedAccountId.ToString("D"))
            .Select(row => row.GameRoleIdentityId!)
            .ToArray();

        Assert.Equal(2, resolvedIdentityIds.Length);
        Assert.All(
            resolvedIdentityIds,
            identityId => Assert.Equal(expectedIdentityId, identityId));
        Assert.Equal(
            1,
            connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM GameRoleIdentities;"));
        Assert.Null(
            connection.ExecuteScalar<string?>(
                """
                SELECT GameRoleIdentityId
                FROM GameAccounts
                WHERE Id = ?;
                """,
                unresolvedAccountId.ToString("D")));
        Assert.Equal(
            3,
            connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM GachaRecords;"));
        AssertLegacyGachaProvenanceIsUnknown(connection, "resolved-1");
    }

    [Fact]
    public async Task InitializeAsync_VersionThree_AddsUnknownProvenanceAndPreservesData()
    {
        await using var fixture = MigrationFixture.Create();
        Guid firstArchiveId = Guid.NewGuid();
        Guid secondArchiveId = Guid.NewGuid();
        Guid firstAccountId = Guid.NewGuid();
        Guid secondAccountId = Guid.NewGuid();
        Guid unresolvedAccountId = Guid.NewGuid();
        fixture.CreateVersionThreeDatabase(
            firstArchiveId,
            secondArchiveId,
            firstAccountId,
            secondAccountId,
            unresolvedAccountId);

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
            await database.InitializeAsync();
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        AssertCurrentSchema(connection);
        Assert.Equal(
            3,
            connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM GachaRecords;"));
        AssertLegacyGachaProvenanceIsUnknown(connection, "resolved-1");
    }

    [Fact]
    public async Task InitializeAsync_VersionFour_AddsHistoryBaselineWithoutInventingHistory()
    {
        await using var fixture = MigrationFixture.Create();
        Guid archiveId = Guid.NewGuid();
        Guid accountId = Guid.NewGuid();
        fixture.CreateVersionFourDatabase(archiveId, accountId);

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        AssertCurrentSchema(connection);
        Assert.Equal(
            1L,
            connection.ExecuteScalar<long>(
                "SELECT Version FROM GachaRecords WHERE ExternalRecordId = 'resolved-1';"));
        Assert.Equal(
            0,
            connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM DataChangeSets;"));
        Assert.Equal(
            0,
            connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM GachaRevisions;"));
        Assert.Equal(
            0,
            connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM OperationHistory;"));
    }

    [Fact]
    public async Task InitializeAsync_VersionFive_AddsDomainHistoryWithoutInventingFacts()
    {
        await using var fixture = MigrationFixture.Create();
        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }
        using (SQLiteConnection legacy = fixture.OpenRawConnection())
        {
            legacy.Execute("DROP TABLE ArchiveReplaceRecoveryPoints;");
            legacy.Execute("DROP TABLE ArchiveRestoreReceiptAccounts;");
            legacy.Execute("DROP TABLE ArchiveRestoreReceiptArchives;");
            legacy.Execute("DROP TABLE ArchiveRestoreReceipts;");
            legacy.Execute("DROP TABLE PortableApplicationSettings;");
            foreach (string trigger in legacy.Query<NameRow>(
                         "SELECT name FROM sqlite_master WHERE type = 'trigger' AND name LIKE 'TR_Chronicle_%';")
                     .Select(row => row.Name))
            {
                legacy.Execute($"DROP TRIGGER {trigger};");
            }
            legacy.Execute("DROP TABLE ChronicleEntries;");
            legacy.Execute("DROP TABLE ChronicleGenerations;");
            legacy.Execute("DROP TABLE ChronicleScopeStates;");
            legacy.Execute(
                "DROP INDEX UX_DomainPortableReceipts_Dataset_Fingerprint_Target;");
            legacy.Execute("DROP INDEX IX_ArchiveDomainRevisions_Fact;");
            legacy.Execute("DROP INDEX IX_ArchiveDomainFacts_Archive;");
            legacy.Execute("DROP INDEX IX_ArchiveDomainFacts_Account_Kind_Sequence;");
            legacy.Execute("DROP TABLE DomainPortableReceipts;");
            legacy.Execute("DROP TABLE ArchiveDomainRevisions;");
            legacy.Execute("DROP TABLE ArchiveDomainFacts;");
            legacy.Execute("DROP TABLE BagSnapshots;");
            legacy.Execute("PRAGMA user_version = 5;");
        }

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        AssertCurrentSchema(connection);
        Assert.Equal(
            0,
            connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM ArchiveDomainFacts;"));
        Assert.Equal(
            0,
            connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM ArchiveDomainRevisions;"));
    }

    [Fact]
    public async Task InitializeAsync_VersionFourLateFailure_RollsBackEntireMigration()
    {
        await using var fixture = MigrationFixture.Create();
        fixture.CreateVersionFourDatabase(Guid.NewGuid(), Guid.NewGuid());
        fixture.AddConflictingVersionFiveTable();

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await Assert.ThrowsAsync<SQLiteException>(
                () => database.InitializeAsync());
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        Assert.Equal(
            4,
            connection.ExecuteScalar<int>("PRAGMA user_version;"));
        string[] columns = connection
            .Query<NameRow>("PRAGMA table_info(GachaRecords);")
            .Select(row => row.Name)
            .ToArray();
        Assert.DoesNotContain("Version", columns);
        Assert.Equal(
            1,
            connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM DataChangeSets;"));
    }

    [Fact]
    public async Task InitializeAsync_VersionThreeLateMigrationFailure_RollsBackAddedColumns()
    {
        await using var fixture = MigrationFixture.Create();
        fixture.CreateVersionThreeDatabase(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid());
        fixture.AddConflictingVersionFourColumn();

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await Assert.ThrowsAsync<SQLiteException>(
                () => database.InitializeAsync());
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        Assert.Equal(
            3,
            connection.ExecuteScalar<int>("PRAGMA user_version;"));
        string[] columns = connection
            .Query<NameRow>("PRAGMA table_info(GachaRecords);")
            .Select(row => row.Name)
            .ToArray();
        Assert.DoesNotContain("Origin", columns);
        Assert.Contains("FetchedAtUtcTicks", columns);
        Assert.Equal(
            "resolved-1",
            connection.ExecuteScalar<string>(
                "SELECT ExternalRecordId FROM GachaRecords ORDER BY Id LIMIT 1;"));
    }

    [Fact]
    public async Task InitializeAsync_VersionTwo_UsesUidDerivedRegionOverStaleStoredRegion()
    {
        await using var fixture = MigrationFixture.Create();
        Guid firstArchiveId = Guid.NewGuid();
        Guid secondArchiveId = Guid.NewGuid();
        Guid firstAccountId = Guid.NewGuid();
        Guid secondAccountId = Guid.NewGuid();
        Guid unresolvedAccountId = Guid.NewGuid();
        fixture.CreateVersionTwoDatabase(
            firstArchiveId,
            secondArchiveId,
            firstAccountId,
            secondAccountId,
            unresolvedAccountId);
        using (SQLiteConnection raw = fixture.OpenRawConnection())
        {
            raw.Execute(
                "UPDATE GameAccounts SET ServerRegion = ? WHERE Id = ?;",
                (int)GameServerRegion.America,
                firstAccountId.ToString("D"));
        }

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        Assert.Equal(
            (int)GameServerRegion.Asia,
            connection.ExecuteScalar<int>(
                "SELECT ServerRegion FROM GameAccounts WHERE Id = ?;",
                firstAccountId.ToString("D")));
        Assert.Equal(
            GenshinGameRoleIdentity
                .CreateIdentity("800000001", GameServerRegion.Asia)
                .Id
                .ToString(),
            connection.ExecuteScalar<string>(
                "SELECT GameRoleIdentityId FROM GameAccounts WHERE Id = ?;",
                firstAccountId.ToString("D")));
    }

    [Fact]
    public async Task InitializeAsync_InvalidVersionOneSchema_FailsWithoutChangingDatabase()
    {
        await using var fixture = MigrationFixture.Create();
        fixture.CreatePreReleaseDatabase(
            schemaVersion: 1,
            applicationId: CurrentApplicationId);

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await Assert.ThrowsAsync<SQLiteException>(
                () => database.InitializeAsync());
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        Assert.Equal(
            CurrentApplicationId,
            connection.ExecuteScalar<int>("PRAGMA application_id;"));
        Assert.Equal(
            1,
            connection.ExecuteScalar<int>("PRAGMA user_version;"));
        Assert.Equal(
            "old-gacha",
            connection.ExecuteScalar<string>(
                "SELECT ExternalRecordId FROM GachaRecords LIMIT 1;"));
        Assert.Equal(
            0,
            connection.ExecuteScalar<int>(
                """
                SELECT COUNT(*)
                FROM sqlite_master
                WHERE type = 'table' AND name = 'WishRecords';
                """));
    }

    [Fact]
    public async Task InitializeAsync_VersionOneIdentityMigrationFailure_RollsBackEntireChain()
    {
        await using var fixture = MigrationFixture.Create();
        Guid archiveId = Guid.NewGuid();
        Guid accountId = Guid.NewGuid();
        fixture.CreateVersionOneDatabase(archiveId, accountId);
        fixture.RemoveVersionOneIdentityColumn();

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await Assert.ThrowsAsync<SQLiteException>(
                () => database.InitializeAsync());
        }

        using SQLiteConnection connection = fixture.OpenRawConnection();
        Assert.Equal(
            1,
            connection.ExecuteScalar<int>("PRAGMA user_version;"));
        Assert.Equal(
            1,
            connection.ExecuteScalar<int>(
                """
                SELECT COUNT(*)
                FROM sqlite_master
                WHERE type = 'table' AND name = 'WishRecords';
                """));
        Assert.Equal(
            0,
            connection.ExecuteScalar<int>(
                """
                SELECT COUNT(*)
                FROM sqlite_master
                WHERE type = 'table' AND name = 'GachaRecords';
                """));
        Assert.Equal(
            "gacha-1",
            connection.ExecuteScalar<string>(
                "SELECT ExternalRecordId FROM WishRecords LIMIT 1;"));
    }

    [Fact]
    public async Task InitializeAsync_CanceledToken_DoesNotCreateSchema()
    {
        await using var fixture = MigrationFixture.Create();
        await using FurinaDatabase database = fixture.OpenDatabase();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => database.InitializeAsync(cancellation.Token));

        using SQLiteConnection connection = fixture.OpenRawConnection();
        Assert.Equal(
            0,
            connection.ExecuteScalar<int>("PRAGMA user_version;"));
        Assert.Equal(
            0,
            connection.ExecuteScalar<int>("PRAGMA application_id;"));
    }

    [Fact]
    public async Task InitializeAsync_VersionTenPreservesAccountsAndKnownDiagnostics()
    {
        await using var fixture = MigrationFixture.Create();
        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }
        Guid archiveId = Guid.NewGuid();
        Guid resolvedId = Guid.NewGuid();
        Guid placeholderId = Guid.NewGuid();
        Guid unresolvedId = Guid.NewGuid();
        using (SQLiteConnection legacy = fixture.OpenRawConnection())
        {
            legacy.Insert(PlayerArchiveRow.FromDomain(
                SqliteRepositoryTestContext.CreateArchive("v10 archive", archiveId)));
            GameAccount resolved = SqliteRepositoryTestContext.CreateAccount(
                archiveId, id: resolvedId);
            legacy.Insert(GameRoleIdentityRow.FromDomain(resolved.RoleIdentity!));
            legacy.Insert(GameAccountRow.FromDomain(resolved));
            legacy.Insert(GameAccountRow.FromDomain(
                SqliteRepositoryTestContext.CreateAccount(archiveId,
                    uid: "old-placeholder", region: GameServerRegion.Unknown,
                    id: placeholderId, isPlaceholder: true)));
            legacy.Insert(GameAccountRow.FromDomain(
                SqliteRepositoryTestContext.CreateAccount(archiveId,
                    uid: "old-unresolved", region: GameServerRegion.Unknown,
                    id: unresolvedId)));
            legacy.Execute("ALTER TABLE GameAccounts DROP COLUMN UnresolvedReason;");
            legacy.Execute("DROP TABLE BagSnapshots;");
            legacy.Execute("PRAGMA user_version = 10;");
        }

        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
            await database.InitializeAsync();
            var accounts = new SqliteGameAccountRepository(database);
            Assert.Null((await accounts.GetByIdAsync(resolvedId))!.UnresolvedReason);
            Assert.Equal("placeholder_account",
                (await accounts.GetByIdAsync(placeholderId))!.UnresolvedReason);
            Assert.Equal("legacy_unresolved_identity",
                (await accounts.GetByIdAsync(unresolvedId))!.UnresolvedReason);
        }
        await using (FurinaDatabase reopened = fixture.OpenDatabase())
        {
            await reopened.InitializeAsync();
        }
        using SQLiteConnection raw = fixture.OpenRawConnection();
        AssertCurrentSchema(raw);
        Assert.Equal(3, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM GameAccounts;"));
        Assert.Equal(archiveId.ToString("D"),
            raw.ExecuteScalar<string>("SELECT PlayerArchiveId FROM GameAccounts WHERE Id = ?;",
                placeholderId.ToString("D")));
        Assert.Equal(0, raw.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM pragma_foreign_key_check;"));
    }

    [Fact]
    public async Task InitializeAsync_VersionTenFailureRollsBackReasonColumnAndVersion()
    {
        await using var fixture = MigrationFixture.Create();
        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await database.InitializeAsync();
        }
        using (SQLiteConnection legacy = fixture.OpenRawConnection())
        {
            legacy.Insert(PlayerArchiveRow.FromDomain(
                SqliteRepositoryTestContext.CreateArchive("keep on failure")));
            legacy.Execute("ALTER TABLE GameAccounts DROP COLUMN UnresolvedReason;");
            legacy.Execute("ALTER TABLE GameAccounts DROP COLUMN IsPlaceholder;");
            legacy.Execute("DROP TABLE BagSnapshots;");
            legacy.Execute("PRAGMA user_version = 10;");
        }
        await using (FurinaDatabase database = fixture.OpenDatabase())
        {
            await Assert.ThrowsAsync<SQLiteException>(() => database.InitializeAsync());
        }
        using SQLiteConnection raw = fixture.OpenRawConnection();
        Assert.Equal(10, raw.ExecuteScalar<int>("PRAGMA user_version;"));
        Assert.DoesNotContain(raw.Query<NameRow>("PRAGMA table_info(GameAccounts);"),
            column => column.Name == "UnresolvedReason");
        Assert.Equal("keep on failure",
            raw.ExecuteScalar<string>("SELECT Name FROM PlayerArchives;"));
    }

    private static void DropVersionTenGachaColumns(
        SQLiteConnection connection)
    {
        connection.Execute(
            "ALTER TABLE GameAccounts DROP COLUMN UnresolvedReason;");
        connection.Execute(
            "ALTER TABLE GachaRecords DROP COLUMN ObservedAtUtcTicks;");
        connection.Execute(
            "ALTER TABLE GachaRecords DROP COLUMN ObservedAtOffsetMinutes;");
        connection.Execute(
            "ALTER TABLE GachaRecords DROP COLUMN SourceProvider;");
        connection.Execute(
            "ALTER TABLE GachaRecords DROP COLUMN SourceRecordId;");
        connection.Execute(
            "ALTER TABLE GachaRecords DROP COLUMN SourceSnapshotId;");
        connection.Execute(
            "ALTER TABLE GachaRevisions DROP COLUMN CreatedAtOffsetMinutes;");
        connection.Execute(
            "ALTER TABLE ArchiveDomainRevisions DROP COLUMN CreatedAtOffsetMinutes;");
        connection.Execute(
            "ALTER TABLE PlayerArchives DROP COLUMN CreatedAtOffsetMinutes;");
        connection.Execute(
            "ALTER TABLE PlayerArchives DROP COLUMN UpdatedAtOffsetMinutes;");
        connection.Execute(
            "ALTER TABLE GameAccounts DROP COLUMN CreatedAtOffsetMinutes;");
        connection.Execute(
            "ALTER TABLE GameAccounts DROP COLUMN UpdatedAtOffsetMinutes;");
    }

    private static void AssertCurrentSchema(SQLiteConnection connection)
    {
        Assert.Equal(
            CurrentSchemaVersion,
            connection.ExecuteScalar<int>("PRAGMA user_version;"));
        Assert.Equal(
            CurrentApplicationId,
            connection.ExecuteScalar<int>("PRAGMA application_id;"));

        string[] tables = connection.Query<NameRow>(
                """
                SELECT name
                FROM sqlite_master
                WHERE type = 'table' AND name NOT LIKE 'sqlite_%';
                """)
            .Select(row => row.Name)
            .ToArray();
        Assert.Equal(
            [
                "AchievementCorrections",
                "AchievementRecords",
                "ArchiveDomainFacts",
                "ArchiveDomainRevisions",
                "ArchiveReplaceRecoveryPoints",
                "ArchiveRestoreReceiptAccounts",
                "ArchiveRestoreReceiptArchives",
                "ArchiveRestoreReceipts",
                "ArchiveUndoSettings",
                "BagSnapshots",
                "ChronicleEntries",
                "ChronicleGenerations",
                "ChronicleScopeStates",
                "DataChangeSetArchives",
                "DataChangeSets",
                "DomainPortableReceipts",
                "EntityChanges",
                "GachaRecords",
                "GachaRevisions",
                "GameAccounts",
                "GameRoleIdentities",
                "LocalOnlyTombstones",
                "OperationCommitResults",
                "OperationHistory",
                "PlayerArchives",
                "PortableApplicationSettings",
                "PortableImportReceiptAccounts",
                "PortableImportReceipts",
                "RoleIdentityAliases",
                "TravelersDiaryMonths",
                "UndoMaterials",
            ],
            tables.Order(StringComparer.Ordinal).ToArray());

        Assert.Empty(
            connection.Query<ForeignKeyCheckRow>(
                "PRAGMA foreign_key_check;"));

        List<ForeignKeyDefinitionRow> accountForeignKeys = connection
            .Query<ForeignKeyDefinitionRow>(
                "PRAGMA foreign_key_list(GameAccounts);");
        ForeignKeyDefinitionRow archiveForeignKey = Assert.Single(
            accountForeignKeys,
            foreignKey => foreignKey.Table == "PlayerArchives");
        Assert.Equal("CASCADE", archiveForeignKey.OnDelete);
        ForeignKeyDefinitionRow identityForeignKey = Assert.Single(
            accountForeignKeys,
            foreignKey => foreignKey.Table == "GameRoleIdentities");
        Assert.Equal("NO ACTION", identityForeignKey.OnDelete);

        var correctionKeys = connection.Query<ForeignKeyDefinitionRow>(
            "PRAGMA foreign_key_list(AchievementCorrections);");
        Assert.Equal(["AchievementRecords", "AchievementRecords", "AchievementRecords", "DataChangeSets"],
            correctionKeys.Select(key => key.Table).Order(StringComparer.Ordinal).ToArray());
        Assert.All(correctionKeys, key => Assert.Equal("CASCADE", key.OnDelete));

        ForeignKeyDefinitionRow gachaForeignKey = Assert.Single(
            connection.Query<ForeignKeyDefinitionRow>(
                "PRAGMA foreign_key_list(GachaRecords);"));
        Assert.Equal("GameAccounts", gachaForeignKey.Table);
        Assert.Equal("CASCADE", gachaForeignKey.OnDelete);

        Assert.DoesNotContain(
            connection.Query<ForeignKeyDefinitionRow>(
                "PRAGMA foreign_key_list(ArchiveRestoreReceiptAccounts);"),
            foreignKey => foreignKey.Table == "GameAccounts");
    }

    private static void AssertLegacyGachaProvenanceIsUnknown(
        SQLiteConnection connection,
        string externalRecordId)
    {
        LegacyProvenanceRow row = Assert.Single(
            connection.Query<LegacyProvenanceRow>(
                """
                SELECT Origin, FetchedAtUtcTicks, FetchedAtOffsetMinutes,
                       ImportedAtUtcTicks, ImportedAtOffsetMinutes,
                       AcquisitionBatchId, Version
                FROM GachaRecords
                WHERE ExternalRecordId = ?;
                """,
                externalRecordId));
        Assert.Equal(0, row.Origin);
        Assert.Null(row.FetchedAtUtcTicks);
        Assert.Null(row.FetchedAtOffsetMinutes);
        Assert.Null(row.ImportedAtUtcTicks);
        Assert.Null(row.ImportedAtOffsetMinutes);
        Assert.Null(row.AcquisitionBatchId);
        Assert.Equal(1, row.Version);
    }

    private sealed class NameRow
    {
        public string Name { get; set; } = string.Empty;
    }

    private sealed class ForeignKeyCheckRow
    {
        [Column("table")]
        public string Table { get; set; } = string.Empty;
    }

    private sealed class IdentityReferenceRow
    {
        public string? GameRoleIdentityId { get; set; }
    }

    private sealed class LegacyProvenanceRow
    {
        public int Origin { get; set; }

        public long? FetchedAtUtcTicks { get; set; }

        public int? FetchedAtOffsetMinutes { get; set; }

        public long? ImportedAtUtcTicks { get; set; }

        public int? ImportedAtOffsetMinutes { get; set; }

        public string? AcquisitionBatchId { get; set; }

        public long Version { get; set; }
    }

    private sealed class ForeignKeyDefinitionRow
    {
        [Column("table")]
        public string Table { get; set; } = string.Empty;

        [Column("on_delete")]
        public string OnDelete { get; set; } = string.Empty;
    }

    private sealed class MigrationFixture : IAsyncDisposable
    {
        private readonly string directory;

        private MigrationFixture(string directory)
        {
            this.directory = directory;
            DatabasePath = Path.Combine(directory, "migration.db3");
        }

        public string DatabasePath { get; }

        public static MigrationFixture Create()
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                "FurinaChronicleMigrationTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return new MigrationFixture(directory);
        }

        public FurinaDatabase OpenDatabase() =>
            new(new SqliteDatabaseOptions(DatabasePath));

        public SQLiteConnection OpenRawConnection() =>
            new(
                DatabasePath,
                SQLiteOpenFlags.ReadWrite |
                SQLiteOpenFlags.Create |
                SQLiteOpenFlags.FullMutex,
                storeDateTimeAsTicks: true);

        public void CreatePreReleaseDatabase(
            int schemaVersion,
            int applicationId = 0)
        {
            using SQLiteConnection connection = OpenRawConnection();
            connection.Execute(
                """
                CREATE TABLE PlayerArchives
                (
                    Id TEXT PRIMARY KEY NOT NULL,
                    Name TEXT
                );
                """);
            connection.Execute(
                """
                CREATE TABLE GameAccounts
                (
                    Id TEXT PRIMARY KEY NOT NULL,
                    PlayerArchiveId TEXT,
                    Uid TEXT
                );
                """);
            connection.Execute(
                """
                CREATE TABLE GachaRecords
                (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    GameAccountId TEXT,
                    ExternalRecordId TEXT
                );
                """);

            connection.Execute(
                "INSERT INTO PlayerArchives (Id, Name) VALUES ('old-archive', 'Old');");
            connection.Execute(
                """
                INSERT INTO GameAccounts (Id, PlayerArchiveId, Uid)
                VALUES ('old-account', 'old-archive', '800000001');
                """);
            connection.Execute(
                """
                INSERT INTO GachaRecords (GameAccountId, ExternalRecordId)
                VALUES ('old-account', 'old-gacha');
                """);
            connection.Execute($"PRAGMA application_id = {applicationId};");
            connection.Execute($"PRAGMA user_version = {schemaVersion};");
        }

        public void CreateVersionOneDatabase(Guid archiveId, Guid accountId)
        {
            using SQLiteConnection connection = OpenRawConnection();
            DateTimeOffset now = DateTimeOffset.UtcNow;

            connection.Execute(
                """
                CREATE TABLE PlayerArchives
                (
                    Id TEXT PRIMARY KEY NOT NULL,
                    Name TEXT NOT NULL,
                    CreatedAtUtcTicks INTEGER NOT NULL,
                    UpdatedAtUtcTicks INTEGER NOT NULL
                );
                """);
            connection.Execute(
                """
                CREATE TABLE GameAccounts
                (
                    Id TEXT PRIMARY KEY NOT NULL,
                    PlayerArchiveId TEXT NOT NULL,
                    Uid TEXT NOT NULL,
                    ServerRegion INTEGER NOT NULL,
                    DisplayName TEXT,
                    IsPlaceholder INTEGER NOT NULL,
                    CreatedAtUtcTicks INTEGER NOT NULL,
                    UpdatedAtUtcTicks INTEGER NOT NULL,
                    FOREIGN KEY (PlayerArchiveId)
                        REFERENCES PlayerArchives(Id)
                        ON DELETE CASCADE
                );
                """);
            connection.Execute(
                """
                CREATE TABLE WishRecords
                (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    GameAccountId TEXT NOT NULL,
                    ExternalRecordId TEXT NOT NULL,
                    ItemName TEXT,
                    ItemId TEXT,
                    ItemType TEXT,
                    GachaType TEXT,
                    UigfGachaType TEXT,
                    RankType INTEGER,
                    Count INTEGER NOT NULL,
                    TimeUtcTicks INTEGER NOT NULL,
                    TimeOffsetMinutes INTEGER NOT NULL,
                    FOREIGN KEY (GameAccountId)
                        REFERENCES GameAccounts(Id)
                        ON DELETE CASCADE
                );
                """);
            connection.Execute(
                """
                CREATE INDEX IX_GameAccounts_PlayerArchiveId
                ON GameAccounts(PlayerArchiveId);
                """);
            connection.Execute(
                """
                CREATE UNIQUE INDEX UX_GameAccounts_PlayerArchiveId_Uid
                ON GameAccounts(PlayerArchiveId, Uid);
                """);
            connection.Execute(
                """
                CREATE UNIQUE INDEX UX_WishRecords_Account_ExternalId
                ON WishRecords(GameAccountId, ExternalRecordId);
                """);
            connection.Execute(
                """
                CREATE INDEX IX_WishRecords_TimeUtcTicks
                ON WishRecords(TimeUtcTicks);
                """);
            connection.Execute(
                """
                CREATE INDEX IX_WishRecords_GameAccountId
                ON WishRecords(GameAccountId);
                """);

            connection.Execute(
                """
                INSERT INTO PlayerArchives
                    (Id, Name, CreatedAtUtcTicks, UpdatedAtUtcTicks)
                VALUES (?, ?, ?, ?);
                """,
                archiveId.ToString("D"),
                "Preserved archive",
                now.UtcDateTime.Ticks,
                now.UtcDateTime.Ticks);
            connection.Execute(
                """
                INSERT INTO GameAccounts
                    (Id, PlayerArchiveId, Uid, ServerRegion, DisplayName,
                     IsPlaceholder, CreatedAtUtcTicks, UpdatedAtUtcTicks)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?);
                """,
                accountId.ToString("D"),
                archiveId.ToString("D"),
                "800000001",
                5,
                null,
                false,
                now.UtcDateTime.Ticks,
                now.UtcDateTime.Ticks);
            connection.Execute(
                """
                INSERT INTO WishRecords
                    (GameAccountId, ExternalRecordId, ItemName, ItemId,
                     ItemType, GachaType, UigfGachaType, RankType, Count,
                     TimeUtcTicks, TimeOffsetMinutes)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?);
                """,
                accountId.ToString("D"),
                "gacha-1",
                "Furina",
                "10000089",
                "Character",
                "301",
                "301",
                5,
                1,
                now.UtcDateTime.Ticks,
                480);
            connection.Execute($"PRAGMA application_id = {CurrentApplicationId};");
            connection.Execute("PRAGMA user_version = 1;");
        }

        public void CreateVersionTwoDatabase(
            Guid firstArchiveId,
            Guid secondArchiveId,
            Guid firstResolvedAccountId,
            Guid secondResolvedAccountId,
            Guid unresolvedAccountId)
        {
            using SQLiteConnection connection = OpenRawConnection();
            DateTimeOffset now = DateTimeOffset.UtcNow;

            connection.Execute(
                """
                CREATE TABLE PlayerArchives
                (
                    Id TEXT PRIMARY KEY NOT NULL,
                    Name TEXT NOT NULL,
                    CreatedAtUtcTicks INTEGER NOT NULL,
                    UpdatedAtUtcTicks INTEGER NOT NULL
                );
                """);
            connection.Execute(
                """
                CREATE TABLE GameAccounts
                (
                    Id TEXT PRIMARY KEY NOT NULL,
                    PlayerArchiveId TEXT NOT NULL,
                    Uid TEXT NOT NULL,
                    ServerRegion INTEGER NOT NULL,
                    DisplayName TEXT,
                    IsPlaceholder INTEGER NOT NULL,
                    CreatedAtUtcTicks INTEGER NOT NULL,
                    UpdatedAtUtcTicks INTEGER NOT NULL,
                    FOREIGN KEY (PlayerArchiveId)
                        REFERENCES PlayerArchives(Id)
                        ON DELETE CASCADE
                );
                """);
            connection.Execute(
                """
                CREATE TABLE GachaRecords
                (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    GameAccountId TEXT NOT NULL,
                    ExternalRecordId TEXT NOT NULL,
                    ItemName TEXT,
                    ItemId TEXT,
                    ItemType TEXT,
                    GachaType TEXT,
                    UigfGachaType TEXT,
                    RankType INTEGER,
                    Count INTEGER NOT NULL,
                    TimeUtcTicks INTEGER NOT NULL,
                    TimeOffsetMinutes INTEGER NOT NULL,
                    FOREIGN KEY (GameAccountId)
                        REFERENCES GameAccounts(Id)
                        ON DELETE CASCADE
                );
                """);
            connection.Execute(
                "CREATE INDEX IX_GameAccounts_PlayerArchiveId ON GameAccounts(PlayerArchiveId);");
            connection.Execute(
                "CREATE UNIQUE INDEX UX_GameAccounts_PlayerArchiveId_Uid ON GameAccounts(PlayerArchiveId, Uid);");
            connection.Execute(
                "CREATE UNIQUE INDEX UX_GachaRecords_Account_ExternalId ON GachaRecords(GameAccountId, ExternalRecordId);");
            connection.Execute(
                "CREATE INDEX IX_GachaRecords_TimeUtcTicks ON GachaRecords(TimeUtcTicks);");
            connection.Execute(
                "CREATE INDEX IX_GachaRecords_GameAccountId ON GachaRecords(GameAccountId);");

            InsertArchive(connection, firstArchiveId, "First", now);
            InsertArchive(connection, secondArchiveId, "Second", now);
            InsertAccount(
                connection,
                firstResolvedAccountId,
                firstArchiveId,
                "800000001",
                GameServerRegion.Asia,
                isPlaceholder: false,
                now);
            InsertAccount(
                connection,
                secondResolvedAccountId,
                secondArchiveId,
                "800000001",
                GameServerRegion.Asia,
                isPlaceholder: false,
                now);
            InsertAccount(
                connection,
                unresolvedAccountId,
                firstArchiveId,
                "legacy-id",
                GameServerRegion.Unknown,
                isPlaceholder: true,
                now);

            InsertGacha(connection, firstResolvedAccountId, "resolved-1", now);
            InsertGacha(connection, secondResolvedAccountId, "resolved-2", now);
            InsertGacha(connection, unresolvedAccountId, "unresolved-1", now);

            connection.Execute(
                $"PRAGMA application_id = {CurrentApplicationId};");
            connection.Execute("PRAGMA user_version = 2;");
        }

        public void CreateVersionThreeDatabase(
            Guid firstArchiveId,
            Guid secondArchiveId,
            Guid firstResolvedAccountId,
            Guid secondResolvedAccountId,
            Guid unresolvedAccountId)
        {
            CreateVersionTwoDatabase(
                firstArchiveId,
                secondArchiveId,
                firstResolvedAccountId,
                secondResolvedAccountId,
                unresolvedAccountId);

            using SQLiteConnection connection = OpenRawConnection();
            GameRoleIdentity identity =
                GenshinGameRoleIdentity.CreateIdentity(
                    "800000001",
                    GameServerRegion.Asia);
            connection.Execute(
                """
                CREATE TABLE GameRoleIdentities
                (
                    Id TEXT PRIMARY KEY NOT NULL,
                    GameBiz TEXT NOT NULL,
                    Server TEXT NOT NULL,
                    Uid TEXT NOT NULL
                );
                """);
            connection.Execute(
                """
                CREATE UNIQUE INDEX UX_GameRoleIdentities_NaturalIdentity
                ON GameRoleIdentities(GameBiz, Server, Uid);
                """);
            connection.Execute(
                """
                ALTER TABLE GameAccounts
                ADD COLUMN GameRoleIdentityId TEXT
                    REFERENCES GameRoleIdentities(Id);
                """);
            connection.Execute(
                """
                INSERT INTO GameRoleIdentities (Id, GameBiz, Server, Uid)
                VALUES (?, ?, ?, ?);
                """,
                identity.Id.ToString(),
                identity.NaturalIdentity.GameBiz,
                identity.NaturalIdentity.Server,
                identity.NaturalIdentity.Uid);
            connection.Execute(
                """
                UPDATE GameAccounts
                SET GameRoleIdentityId = ?
                WHERE Uid = ? AND IsPlaceholder = 0;
                """,
                identity.Id.ToString(),
                identity.NaturalIdentity.Uid);
            connection.Execute(
                "DROP INDEX UX_GameAccounts_PlayerArchiveId_Uid;");
            connection.Execute(
                "CREATE INDEX IX_GameAccounts_GameRoleIdentityId ON GameAccounts(GameRoleIdentityId);");
            connection.Execute(
                """
                CREATE UNIQUE INDEX UX_GameAccounts_Archive_RoleIdentity
                ON GameAccounts(PlayerArchiveId, GameRoleIdentityId)
                WHERE GameRoleIdentityId IS NOT NULL;
                """);
            connection.Execute(
                """
                CREATE UNIQUE INDEX UX_GameAccounts_Archive_UnresolvedIdentity
                ON GameAccounts(PlayerArchiveId, Uid, ServerRegion)
                WHERE GameRoleIdentityId IS NULL;
                """);
            connection.Execute("PRAGMA user_version = 3;");
        }

        public void AddConflictingVersionFourColumn()
        {
            using SQLiteConnection connection = OpenRawConnection();
            connection.Execute(
                "ALTER TABLE GachaRecords ADD COLUMN FetchedAtUtcTicks INTEGER;");
        }

        public void CreateVersionFourDatabase(
            Guid archiveId,
            Guid accountId)
        {
            Guid secondArchiveId = Guid.NewGuid();
            Guid secondAccountId = Guid.NewGuid();
            Guid unresolvedAccountId = Guid.NewGuid();
            CreateVersionThreeDatabase(
                archiveId,
                secondArchiveId,
                accountId,
                secondAccountId,
                unresolvedAccountId);

            using SQLiteConnection connection = OpenRawConnection();
            connection.Execute(
                "ALTER TABLE GachaRecords ADD COLUMN Origin INTEGER NOT NULL DEFAULT 0;");
            connection.Execute(
                "ALTER TABLE GachaRecords ADD COLUMN FetchedAtUtcTicks INTEGER;");
            connection.Execute(
                "ALTER TABLE GachaRecords ADD COLUMN FetchedAtOffsetMinutes INTEGER;");
            connection.Execute(
                "ALTER TABLE GachaRecords ADD COLUMN ImportedAtUtcTicks INTEGER;");
            connection.Execute(
                "ALTER TABLE GachaRecords ADD COLUMN ImportedAtOffsetMinutes INTEGER;");
            connection.Execute(
                "ALTER TABLE GachaRecords ADD COLUMN AcquisitionBatchId TEXT;");
            connection.Execute("PRAGMA user_version = 4;");
        }

        public void AddConflictingVersionFiveTable()
        {
            using SQLiteConnection connection = OpenRawConnection();
            connection.Execute(
                """
                CREATE TABLE DataChangeSets
                (
                    ChangeSetId TEXT PRIMARY KEY NOT NULL
                );
                """);
            connection.Execute(
                "INSERT INTO DataChangeSets (ChangeSetId) VALUES ('preexisting');");
        }

        public void RemoveVersionOneIdentityColumn()
        {
            using SQLiteConnection connection = OpenRawConnection();
            connection.Execute(
                "ALTER TABLE GameAccounts DROP COLUMN IsPlaceholder;");
        }

        private static void InsertArchive(
            SQLiteConnection connection,
            Guid archiveId,
            string name,
            DateTimeOffset now)
        {
            connection.Execute(
                """
                INSERT INTO PlayerArchives
                    (Id, Name, CreatedAtUtcTicks, UpdatedAtUtcTicks)
                VALUES (?, ?, ?, ?);
                """,
                archiveId.ToString("D"),
                name,
                now.UtcDateTime.Ticks,
                now.UtcDateTime.Ticks);
        }

        private static void InsertAccount(
            SQLiteConnection connection,
            Guid accountId,
            Guid archiveId,
            string uid,
            GameServerRegion region,
            bool isPlaceholder,
            DateTimeOffset now)
        {
            connection.Execute(
                """
                INSERT INTO GameAccounts
                    (Id, PlayerArchiveId, Uid, ServerRegion, DisplayName,
                     IsPlaceholder, CreatedAtUtcTicks, UpdatedAtUtcTicks)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?);
                """,
                accountId.ToString("D"),
                archiveId.ToString("D"),
                uid,
                (int)region,
                null,
                isPlaceholder,
                now.UtcDateTime.Ticks,
                now.UtcDateTime.Ticks);
        }

        private static void InsertGacha(
            SQLiteConnection connection,
            Guid accountId,
            string externalRecordId,
            DateTimeOffset now)
        {
            connection.Execute(
                """
                INSERT INTO GachaRecords
                    (GameAccountId, ExternalRecordId, Count,
                     TimeUtcTicks, TimeOffsetMinutes)
                VALUES (?, ?, ?, ?, ?);
                """,
                accountId.ToString("D"),
                externalRecordId,
                1,
                now.UtcDateTime.Ticks,
                480);
        }

        public ValueTask DisposeAsync()
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }

            return ValueTask.CompletedTask;
        }
    }
}
