// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Infrastructure.Inventory;
using SQLite;

namespace FurinaChronicle.Infrastructure.Persistence.Sqlite;

public sealed class FurinaDatabase : IAsyncDisposable
{
    public const int CurrentSchemaVersion = 17;
    private const int BagSchemaVersion = 16;
    private const int OdeSchemaVersion = 15;
    private const int AchievementSchemaVersion = 14;
    private const int TravelersDiarySchemaVersion = 13;
    private const int OperationSummarySchemaVersion = 12;
    private const int ArchiveUnresolvedReasonSchemaVersion = 11;
    private const int ArchiveFidelitySchemaVersion = 10;
    private const int ArchiveReplaceSchemaVersion = 9;
    private const int ArchiveRestoreSchemaVersion = 8;
    private const int ChronicleSchemaVersion = 7;
    private const int ArchiveDomainSchemaVersion = 6;
    private const int AtomicHistorySchemaVersion = 5;
    private const int ProvenanceSchemaVersion = 4;
    private const int SharedIdentitySchemaVersion = 3;
    private const int PreSharedIdentitySchemaVersion = 2;
    private const int LegacyGachaSchemaVersion = 1;
    private const string LegacyGachaRecordsTableName = "WishRecords";
    private const string LegacyGachaRecordsUniqueIndexName =
        "UX_WishRecords_Account_ExternalId";
    private const string LegacyGachaRecordsTimeIndexName =
        "IX_WishRecords_TimeUtcTicks";
    private const string LegacyGachaRecordsAccountIndexName =
        "IX_WishRecords_GameAccountId";

    // "FUCH" distinguishes the current v1 generation from pre-release
    // databases that also used PRAGMA user_version values such as 1.
    private const int CurrentApplicationId = 0x46554348;

    private readonly SemaphoreSlim initializeGate = new(1, 1);
    private readonly SemaphoreSlim irreversibleDeletionGate = new(1, 1);
    private readonly object disposalGate = new();
    private readonly SqliteDatabaseSession? session;
    private bool initialized;
    private Task? disposal;

    internal SQLiteAsyncConnection Connection { get; }

    internal string DatabasePath { get; }

    public FurinaDatabase(SqliteDatabaseOptions options, SqliteDatabaseSession? session = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        DatabasePath = options.DatabasePath;
        this.session = session;
        if (session is not null && !string.Equals(session.DatabasePath, DatabasePath, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The session must protect this database.", nameof(session));
        }
        string? directory = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        SQLiteOpenFlags flags =
            SQLiteOpenFlags.ReadWrite |
            SQLiteOpenFlags.Create |
            SQLiteOpenFlags.FullMutex;
        Connection = new SQLiteAsyncConnection(
            DatabasePath,
            flags,
            storeDateTimeAsTicks: true);
    }

    public async Task InitializeAsync(
        CancellationToken cancellationToken = default)
    {
        if (session is { IsHeld: false })
        {
            throw new InvalidOperationException("The host must acquire the database session before initialization.");
        }

        if (initialized)
        {
            return;
        }

        await initializeGate.WaitAsync(cancellationToken);
        try
        {
            if (initialized)
            {
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();
            using FileStream? initializationLock = session is null
                ? await AcquireInitializationLockAsync(cancellationToken)
                : null;
            await Connection.SetBusyTimeoutAsync(TimeSpan.FromSeconds(5));
            await Connection.ExecuteAsync("PRAGMA foreign_keys = ON;");

            int schemaVersion = await Connection.ExecuteScalarAsync<int>(
                "PRAGMA user_version;");
            int applicationId = await Connection.ExecuteScalarAsync<int>(
                "PRAGMA application_id;");

            if (applicationId == CurrentApplicationId &&
                schemaVersion == CurrentSchemaVersion)
            {
                await ValidateSchemaAsync(cancellationToken);
                initialized = true;
                return;
            }

            if (applicationId == CurrentApplicationId &&
                schemaVersion == LegacyGachaSchemaVersion)
            {
                await MigrateVersionOneToCurrentAsync(cancellationToken);
            }
            else if (applicationId == CurrentApplicationId &&
                     schemaVersion == PreSharedIdentitySchemaVersion)
            {
                await MigrateVersionTwoToCurrentAsync(cancellationToken);
            }
            else if (applicationId == CurrentApplicationId &&
                     schemaVersion == SharedIdentitySchemaVersion)
            {
                await MigrateVersionThreeToCurrentAsync(cancellationToken);
            }
            else if (applicationId == CurrentApplicationId &&
                     schemaVersion == ProvenanceSchemaVersion)
            {
                await MigrateVersionFourToCurrentAsync(cancellationToken);
            }
            else if (applicationId == CurrentApplicationId &&
                     schemaVersion == AtomicHistorySchemaVersion)
            {
                await MigrateVersionFiveToCurrentAsync(cancellationToken);
            }
            else if (applicationId == CurrentApplicationId &&
                     schemaVersion == ArchiveDomainSchemaVersion)
            {
                await MigrateVersionSixToCurrentAsync(cancellationToken);
            }
            else if (applicationId == CurrentApplicationId &&
                     schemaVersion == ChronicleSchemaVersion)
            {
                await MigrateVersionSevenToCurrentAsync(cancellationToken);
            }
            else if (applicationId == CurrentApplicationId &&
                     schemaVersion == ArchiveRestoreSchemaVersion)
            {
                await MigrateVersionEightToCurrentAsync(cancellationToken);
            }
            else if (applicationId == CurrentApplicationId &&
                     schemaVersion == ArchiveReplaceSchemaVersion)
            {
                await MigrateVersionNineToCurrentAsync(cancellationToken);
            }
            else if (applicationId == CurrentApplicationId &&
                     schemaVersion == ArchiveFidelitySchemaVersion)
            {
                await MigrateVersionTenToCurrentAsync(cancellationToken);
            }
            else if (applicationId == CurrentApplicationId &&
                     schemaVersion == ArchiveUnresolvedReasonSchemaVersion)
            {
                await MigrateVersionElevenToCurrentAsync(cancellationToken);
            }
            else if (applicationId == CurrentApplicationId &&
                     schemaVersion is OperationSummarySchemaVersion or TravelersDiarySchemaVersion)
            {
                await ValidateSchemaAsync(cancellationToken, schemaVersion);
                await Connection.RunInTransactionAsync(connection =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (schemaVersion == OperationSummarySchemaVersion)
                    {
                        if (connection.ExecuteScalar<int>(
                            "SELECT COUNT(*) FROM sqlite_master WHERE name='TravelersDiaryMonths' COLLATE NOCASE") != 0)
                            throw new InvalidDataException("Schema 12 contains an unexpected diary table.");
                        CreateTravelersDiaryTable(connection);
                    }
                    if (connection.ExecuteScalar<int>(
                        """
                        SELECT COUNT(*) FROM sqlite_master
                        WHERE name COLLATE NOCASE IN ('AchievementRecords', 'AchievementCorrections')
                        """) != 0)
                        throw new InvalidDataException($"Schema {schemaVersion} contains an unexpected achievement table.");
                    CreateAchievementTables(connection);
                    AddOdeColumns(connection);
                    CreateBagTable(connection);
                    cancellationToken.ThrowIfCancellationRequested();
                    connection.Execute($"PRAGMA user_version = {CurrentSchemaVersion};");
                });
            }
            else if (applicationId == CurrentApplicationId && schemaVersion == BagSchemaVersion)
            {
                await ValidateSchemaAsync(cancellationToken, schemaVersion);
                await Connection.RunInTransactionAsync(connection =>
                {
                    AddInventoryHeaders(connection, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    connection.Execute($"PRAGMA user_version = {CurrentSchemaVersion};");
                });
            }
            else if (applicationId == CurrentApplicationId && schemaVersion is AchievementSchemaVersion or OdeSchemaVersion)
            {
                await ValidateSchemaAsync(cancellationToken, schemaVersion);
                await Connection.RunInTransactionAsync(connection =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (schemaVersion == AchievementSchemaVersion) AddOdeColumns(connection);
                    CreateBagTable(connection);
                    cancellationToken.ThrowIfCancellationRequested();
                    connection.Execute($"PRAGMA user_version = {CurrentSchemaVersion};");
                });
            }
            else if (applicationId == 0 &&
                     schemaVersion == 0 &&
                     await IsEmptyDatabaseAsync(cancellationToken))
            {
                await CreateCurrentSchemaAsync(cancellationToken);
            }
            else
            {
                throw new FurinaDatabaseCompatibilityException(
                    applicationId,
                    schemaVersion,
                    CurrentApplicationId,
                    CurrentSchemaVersion);
            }

            await ValidateSchemaAsync(cancellationToken);
            initialized = true;
        }
        finally
        {
            initializeGate.Release();
        }
    }

    private async Task<FileStream> AcquireInitializationLockAsync(CancellationToken cancellationToken)
    {
        // Keep the sidecar in place so competing processes always lock the same file.
        long startedAt = Stopwatch.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return SqliteDatabaseSession.OpenInitializationLock(DatabasePath);
            }
            catch (IOException exception)
            {
                if (Stopwatch.GetElapsedTime(startedAt) >= TimeSpan.FromSeconds(10))
                {
                    throw new IOException("Unable to acquire the SQLite initialization lock.", exception);
                }
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
            }
        }
    }

    private async Task MigrateVersionOneToCurrentAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            connection.Execute(
                $"DROP INDEX IF EXISTS {LegacyGachaRecordsUniqueIndexName};");
            connection.Execute(
                $"DROP INDEX IF EXISTS {LegacyGachaRecordsTimeIndexName};");
            connection.Execute(
                $"DROP INDEX IF EXISTS {LegacyGachaRecordsAccountIndexName};");
            connection.Execute(
                $"ALTER TABLE {LegacyGachaRecordsTableName} " +
                "RENAME TO GachaRecords;");
            CreateGachaRecordIndexes(connection);
            MigrateVersionTwoToVersionThree(connection, cancellationToken);
            MigrateVersionThreeToVersionFour(connection);
            MigrateVersionFourToVersionFive(connection);
            MigrateVersionFiveToVersionSix(connection);
            MigrateVersionSixToVersionSeven(connection);
            MigrateVersionSevenToVersionEight(connection);
            MigrateVersionEightToVersionNine(connection);
            SetCurrentSchemaVersion(connection);
        });
    }

    private async Task MigrateVersionTwoToCurrentAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            MigrateVersionTwoToVersionThree(connection, cancellationToken);
            MigrateVersionThreeToVersionFour(connection);
            MigrateVersionFourToVersionFive(connection);
            MigrateVersionFiveToVersionSix(connection);
            MigrateVersionSixToVersionSeven(connection);
            MigrateVersionSevenToVersionEight(connection);
            MigrateVersionEightToVersionNine(connection);
            SetCurrentSchemaVersion(connection);
        });
    }

    private async Task MigrateVersionThreeToCurrentAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            MigrateVersionThreeToVersionFour(connection);
            MigrateVersionFourToVersionFive(connection);
            MigrateVersionFiveToVersionSix(connection);
            MigrateVersionSixToVersionSeven(connection);
            MigrateVersionSevenToVersionEight(connection);
            MigrateVersionEightToVersionNine(connection);
            SetCurrentSchemaVersion(connection);
        });
    }

    private async Task MigrateVersionFourToCurrentAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            MigrateVersionFourToVersionFive(connection);
            MigrateVersionFiveToVersionSix(connection);
            MigrateVersionSixToVersionSeven(connection);
            MigrateVersionSevenToVersionEight(connection);
            MigrateVersionEightToVersionNine(connection);
            SetCurrentSchemaVersion(connection);
        });
    }

    private async Task MigrateVersionFiveToCurrentAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            MigrateVersionFiveToVersionSix(connection);
            MigrateVersionSixToVersionSeven(connection);
            MigrateVersionSevenToVersionEight(connection);
            MigrateVersionEightToVersionNine(connection);
            SetCurrentSchemaVersion(connection);
        });
    }

    private async Task MigrateVersionSixToCurrentAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            MigrateVersionSixToVersionSeven(connection);
            MigrateVersionSevenToVersionEight(connection);
            MigrateVersionEightToVersionNine(connection);
            SetCurrentSchemaVersion(connection);
        });
    }

    private async Task MigrateVersionSevenToCurrentAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            MigrateVersionSevenToVersionEight(connection);
            MigrateVersionEightToVersionNine(connection);
            SetCurrentSchemaVersion(connection);
        });
    }

    private async Task MigrateVersionEightToCurrentAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            MigrateVersionEightToVersionNine(connection);
            SetCurrentSchemaVersion(connection);
        });
    }

    private async Task MigrateVersionNineToCurrentAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            SetCurrentSchemaVersion(connection);
        });
    }

    private async Task MigrateVersionTenToCurrentAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            SetCurrentSchemaVersion(connection);
        });
    }

    private async Task MigrateVersionElevenToCurrentAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            SetCurrentSchemaVersion(connection);
        });
    }

    private static void MigrateVersionTwoToVersionThree(
        SQLiteConnection connection,
        CancellationToken cancellationToken)
    {
        CreateGameRoleIdentityTable(connection);
        connection.Execute(
            """
            ALTER TABLE GameAccounts
            ADD COLUMN GameRoleIdentityId TEXT
                REFERENCES GameRoleIdentities(Id);
            """);

        List<LegacyGameAccountIdentityRow> accounts = connection
            .Query<LegacyGameAccountIdentityRow>(
                """
                SELECT Id, Uid, ServerRegion, IsPlaceholder
                FROM GameAccounts;
                """);

        foreach (LegacyGameAccountIdentityRow account in accounts)
        {
            cancellationToken.ThrowIfCancellationRequested();

            GameServerRegion storedRegion =
                (GameServerRegion)account.ServerRegion;
            GameServerRegion inferredRegion =
                GameServerRegionResolver.Resolve(account.Uid);
            GameServerRegion resolvedRegion =
                inferredRegion == GameServerRegion.Unknown
                    ? storedRegion
                    : inferredRegion;

            if (account.IsPlaceholder ||
                !GenshinGameRoleIdentity.TryCreate(
                    account.Uid,
                    resolvedRegion,
                    out GameRoleNaturalIdentity? naturalIdentity))
            {
                continue;
            }

            var roleIdentity = new GameRoleIdentity(
                GameRoleIdentityId.FromNaturalIdentity(naturalIdentity),
                naturalIdentity);
            GameRoleIdentityRow row =
                GameRoleIdentityRow.FromDomain(roleIdentity);

            connection.Execute(
                """
                INSERT OR IGNORE INTO GameRoleIdentities
                    (Id, GameBiz, Server, Uid)
                VALUES (?, ?, ?, ?);
                """,
                row.Id,
                row.GameBiz,
                row.Server,
                row.Uid);

            int matchingIdentityCount = connection.ExecuteScalar<int>(
                """
                SELECT COUNT(*)
                FROM GameRoleIdentities
                WHERE Id = ? AND GameBiz = ? AND Server = ? AND Uid = ?;
                """,
                row.Id,
                row.GameBiz,
                row.Server,
                row.Uid);
            if (matchingIdentityCount != 1)
            {
                throw new InvalidDataException(
                    $"Role identity collision while migrating game account {account.Id}.");
            }

            connection.Execute(
                """
                UPDATE GameAccounts
                SET GameRoleIdentityId = ?, ServerRegion = ?
                WHERE Id = ?;
                """,
                row.Id,
                (int)resolvedRegion,
                account.Id);
        }

        connection.Execute(
            "DROP INDEX IF EXISTS UX_GameAccounts_PlayerArchiveId_Uid;");
        CreateGameAccountIdentityIndexes(connection);
    }

    private static void MigrateVersionThreeToVersionFour(
        SQLiteConnection connection)
    {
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
    }

    private static void MigrateVersionFourToVersionFive(
        SQLiteConnection connection)
    {
        connection.Execute(
            "ALTER TABLE GachaRecords ADD COLUMN Version INTEGER NOT NULL DEFAULT 1;");
        CreateHistoryTables(connection);
    }

    private static void MigrateVersionFiveToVersionSix(
        SQLiteConnection connection) =>
        CreateArchiveDomainHistoryTables(connection);

    private static void MigrateVersionSixToVersionSeven(
        SQLiteConnection connection) =>
        CreateChronicleProjectionTables(connection);

    private static void MigrateVersionSevenToVersionEight(
        SQLiteConnection connection) =>
        CreateArchiveRestoreTablesVersionEight(connection);

    private static void MigrateVersionEightToVersionNine(
        SQLiteConnection connection)
    {
        connection.Execute(
            "ALTER TABLE ArchiveRestoreReceipts ADD COLUMN Mode INTEGER NOT NULL DEFAULT 1;");
        connection.Execute(
            "ALTER TABLE ArchiveRestoreReceipts ADD COLUMN RecoveryPointId TEXT;");
        connection.Execute(
            """
            CREATE TABLE ArchiveRestoreReceiptAccountsV9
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
                FOREIGN KEY (TargetRoleIdentityId)
                    REFERENCES GameRoleIdentities(Id)
            );
            """);
        connection.Execute(
            """
            INSERT INTO ArchiveRestoreReceiptAccountsV9
                (ReceiptId, SourceArchiveReference, SourceAccountReference,
                 TargetArchiveId, TargetAccountId, TargetRoleIdentityId)
            SELECT ReceiptId, SourceArchiveReference, SourceAccountReference,
                   TargetArchiveId, TargetAccountId, TargetRoleIdentityId
            FROM ArchiveRestoreReceiptAccounts;
            """);
        connection.Execute("DROP TABLE ArchiveRestoreReceiptAccounts;");
        connection.Execute(
            "ALTER TABLE ArchiveRestoreReceiptAccountsV9 RENAME TO ArchiveRestoreReceiptAccounts;");
        CreateArchiveReplaceTables(connection);
    }

    private static void SetCurrentSchemaVersion(SQLiteConnection connection)
    {
        MigrateVersionNineToVersionTen(connection);
        MigrateVersionTenToVersionEleven(connection);
        MigrateVersionElevenToVersionTwelve(connection);
        CreateTravelersDiaryTable(connection);
        CreateAchievementTables(connection);
        AddOdeColumns(connection);
        CreateBagTable(connection);
        connection.Execute(
            $"PRAGMA user_version = {CurrentSchemaVersion};");
    }

    private static void AddOdeColumns(SQLiteConnection connection)
    {
        var columns = connection.GetTableInfo("GachaRecords").Select(column => column.Name).ToHashSet();
        if (!columns.Contains("ScheduleId")) connection.Execute("ALTER TABLE GachaRecords ADD COLUMN ScheduleId TEXT;");
        if (!columns.Contains("IsUp")) connection.Execute("ALTER TABLE GachaRecords ADD COLUMN IsUp INTEGER;");
    }

    private static void CreateTravelersDiaryTable(SQLiteConnection connection) =>
        connection.Execute(
            """
            CREATE TABLE IF NOT EXISTS TravelersDiaryMonths
            (
                GameAccountId TEXT NOT NULL REFERENCES GameAccounts(Id) ON DELETE CASCADE,
                RoleIdentityId TEXT NOT NULL REFERENCES GameRoleIdentities(Id),
                YearMonth INTEGER NOT NULL,
                FetchedUtcTicks INTEGER NOT NULL,
                Payload TEXT NOT NULL,
                PRIMARY KEY (GameAccountId, RoleIdentityId, YearMonth)
            );
            """);

    private static void AddInventoryHeaders(SQLiteConnection connection, CancellationToken token)
    {
        connection.Execute("ALTER TABLE BagSnapshots ADD COLUMN Category INTEGER NOT NULL DEFAULT 1 CHECK(Category IN (1, 2))");
        connection.Execute("ALTER TABLE BagSnapshots ADD COLUMN EntryCount INTEGER NOT NULL DEFAULT 1 CHECK(EntryCount BETWEEN 1 AND 100000)");
        connection.Execute("ALTER TABLE BagSnapshots ADD COLUMN OffsetMinutes INTEGER NOT NULL DEFAULT 0 CHECK(OffsetMinutes BETWEEN -840 AND 840)");
        foreach (var row in connection.Query<BagRow>("SELECT * FROM BagSnapshots"))
        {
            token.ThrowIfCancellationRequested();
            var value = row.ToSnapshot(legacy: true);
            connection.Execute("""
                UPDATE BagSnapshots SET EntryCount = ?, OffsetMinutes = ?
                WHERE GameAccountId = ? AND SnapshotId = ?
                """, value.Items.Count, (int)value.ObservedAt!.Value.Offset.TotalMinutes, row.GameAccountId, row.SnapshotId);
        }
    }

    private static void CreateBagTable(SQLiteConnection connection)
    {
        if (connection.ExecuteScalar<int>(
            "SELECT count(*) FROM sqlite_master WHERE name = 'BagSnapshots' COLLATE NOCASE") != 0)
            throw new InvalidDataException("Unexpected bag table before Schema 16.");
        connection.Execute("""
            CREATE TABLE BagSnapshots (
                GameAccountId TEXT NOT NULL REFERENCES GameAccounts(Id) ON DELETE CASCADE,
                RoleIdentityId TEXT NOT NULL REFERENCES GameRoleIdentities(Id),
                SnapshotId TEXT NOT NULL,
                ObservedUtcTicks INTEGER NOT NULL,
                Payload TEXT NOT NULL,
                Category INTEGER NOT NULL DEFAULT 1 CHECK(Category IN (1, 2)),
                EntryCount INTEGER NOT NULL DEFAULT 1 CHECK(EntryCount BETWEEN 1 AND 100000),
                OffsetMinutes INTEGER NOT NULL DEFAULT 0 CHECK(OffsetMinutes BETWEEN -840 AND 840),
                PRIMARY KEY (GameAccountId, SnapshotId)
            );
            """);
        connection.Execute("""
            CREATE INDEX IX_BagSnapshots_AccountTime ON BagSnapshots(GameAccountId, ObservedUtcTicks DESC);
            """);
    }

    private static void CreateAchievementTables(SQLiteConnection connection)
    {
        connection.Execute(
            """
            CREATE TABLE IF NOT EXISTS AchievementRecords
            (
                GameAccountId TEXT NOT NULL REFERENCES GameAccounts(Id) ON DELETE CASCADE,
                RoleIdentityId TEXT NOT NULL REFERENCES GameRoleIdentities(Id),
                AchievementId INTEGER NOT NULL,
                Payload TEXT NOT NULL,
                PRIMARY KEY (GameAccountId, RoleIdentityId, AchievementId)
            );
            """);
        connection.Execute(
            """
            CREATE TABLE IF NOT EXISTS AchievementCorrections
            (
                GameAccountId TEXT NOT NULL,
                RoleIdentityId TEXT NOT NULL,
                AchievementId INTEGER NOT NULL,
                ChangeSetId TEXT NOT NULL REFERENCES DataChangeSets(ChangeSetId) ON DELETE CASCADE,
                BeforePayload TEXT,
                AfterPayload TEXT NOT NULL,
                PRIMARY KEY (GameAccountId, RoleIdentityId, AchievementId, ChangeSetId),
                FOREIGN KEY (GameAccountId, RoleIdentityId, AchievementId)
                    REFERENCES AchievementRecords(GameAccountId, RoleIdentityId, AchievementId)
                    ON DELETE CASCADE
            );
            """);
        connection.Execute(
            """
            CREATE INDEX IF NOT EXISTS IX_AchievementCorrections_ChangeSetId
            ON AchievementCorrections(ChangeSetId);
            """);
    }

    private static void AddOperationSummaryColumns(SQLiteConnection connection)
    {
        AddColumnIfMissing(connection, "OperationCommitResults", "PortableApplySummaryJson", "TEXT");
        AddColumnIfMissing(connection, "OperationCommitResults", "GachaCommitCountsJson", "TEXT");
    }

    private static void MigrateVersionElevenToVersionTwelve(SQLiteConnection connection)
    {
        AddOperationSummaryColumns(connection);
        // Receipt targets are historical identifiers. Keep the receipt and its
        // original mappings when an archive is permanently removed.
        connection.Execute("ALTER TABLE ArchiveRestoreReceiptArchives RENAME TO ArchiveRestoreReceiptArchivesV11;");
        connection.Execute("ALTER TABLE ArchiveRestoreReceiptAccounts RENAME TO ArchiveRestoreReceiptAccountsV11;");
        CreateArchiveRestoreReceiptMappingTables(connection);
        connection.Execute(
            """
            INSERT INTO ArchiveRestoreReceiptArchives (ReceiptId, SourceArchiveReference, TargetArchiveId)
            SELECT ReceiptId, SourceArchiveReference, TargetArchiveId
            FROM ArchiveRestoreReceiptArchivesV11;
            """);
        connection.Execute(
            """
            INSERT INTO ArchiveRestoreReceiptAccounts
                (ReceiptId, SourceArchiveReference, SourceAccountReference,
                 TargetArchiveId, TargetAccountId, TargetRoleIdentityId)
            SELECT ReceiptId, SourceArchiveReference, SourceAccountReference,
                   TargetArchiveId, TargetAccountId, TargetRoleIdentityId
            FROM ArchiveRestoreReceiptAccountsV11;
            """);
        connection.Execute("DROP TABLE ArchiveRestoreReceiptAccountsV11;");
        connection.Execute("DROP TABLE ArchiveRestoreReceiptArchivesV11;");
    }

    private static void MigrateVersionTenToVersionEleven(
        SQLiteConnection connection)
    {
        if (connection.Query<SchemaColumnRow>("PRAGMA table_info(GameAccounts);")
            .Any(value => value.Name == "UnresolvedReason"))
        {
            return;
        }
        connection.Execute(
            "ALTER TABLE GameAccounts ADD COLUMN UnresolvedReason TEXT;");
        // Reproduce only the explanation the old exporter could prove.
        // Lost source explanations cannot be reconstructed from a v10 database.
        connection.Execute(
            """
            UPDATE GameAccounts
            SET UnresolvedReason = CASE
                WHEN IsPlaceholder <> 0 THEN 'placeholder_account'
                ELSE 'legacy_unresolved_identity'
            END
            WHERE GameRoleIdentityId IS NULL;
            """);
    }

    private static void MigrateVersionNineToVersionTen(
        SQLiteConnection connection)
    {
        AddColumnIfMissing(
            connection,
            "GachaRecords",
            "ObservedAtUtcTicks",
            "INTEGER");
        AddColumnIfMissing(
            connection,
            "GachaRecords",
            "ObservedAtOffsetMinutes",
            "INTEGER");
        AddColumnIfMissing(
            connection,
            "GachaRecords",
            "SourceProvider",
            "TEXT");
        AddColumnIfMissing(
            connection,
            "GachaRecords",
            "SourceRecordId",
            "TEXT");
        AddColumnIfMissing(
            connection,
            "GachaRecords",
            "SourceSnapshotId",
            "TEXT");
        AddColumnIfMissing(
            connection,
            "GachaRevisions",
            "CreatedAtOffsetMinutes",
            "INTEGER");
        AddColumnIfMissing(
            connection,
            "ArchiveDomainRevisions",
            "CreatedAtOffsetMinutes",
            "INTEGER");
        AddColumnIfMissing(
            connection,
            "PlayerArchives",
            "CreatedAtOffsetMinutes",
            "INTEGER");
        AddColumnIfMissing(
            connection,
            "PlayerArchives",
            "UpdatedAtOffsetMinutes",
            "INTEGER");
        AddColumnIfMissing(
            connection,
            "GameAccounts",
            "CreatedAtOffsetMinutes",
            "INTEGER");
        AddColumnIfMissing(
            connection,
            "GameAccounts",
            "UpdatedAtOffsetMinutes",
            "INTEGER");
    }

    private static void AddColumnIfMissing(
        SQLiteConnection connection,
        string table,
        string column,
        string declaration)
    {
        bool exists = connection.Query<SchemaColumnRow>(
                $"PRAGMA table_info({table});")
            .Any(value => string.Equals(
                value.Name,
                column,
                StringComparison.Ordinal));
        if (!exists)
        {
            connection.Execute(
                $"ALTER TABLE {table} ADD COLUMN {column} {declaration};");
        }
    }

    private async Task<bool> IsEmptyDatabaseAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        int schemaObjectCount = await Connection.ExecuteScalarAsync<int>(
            """
            SELECT COUNT(*)
            FROM sqlite_master
            WHERE name NOT LIKE 'sqlite_%';
            """);

        cancellationToken.ThrowIfCancellationRequested();
        return schemaObjectCount == 0;
    }

    private async Task ValidateSchemaAsync(
        CancellationToken cancellationToken, int schemaVersion = CurrentSchemaVersion)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string quickCheck = await Connection.ExecuteScalarAsync<string>(
            "PRAGMA quick_check;");
        if (!string.Equals(quickCheck, "ok", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"SQLite integrity check failed: {quickCheck}. The database was not modified.");
        }

        await ValidateTableColumnsAsync(
            "PlayerArchives",
            [
                "Id",
                "Name",
                "CreatedAtUtcTicks",
                "CreatedAtOffsetMinutes",
                "UpdatedAtUtcTicks",
                "UpdatedAtOffsetMinutes",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "GameRoleIdentities",
            ["Id", "GameBiz", "Server", "Uid"],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "GameAccounts",
            [
                "Id",
                "PlayerArchiveId",
                "GameRoleIdentityId",
                "Uid",
                "ServerRegion",
                "DisplayName",
                "IsPlaceholder",
                "UnresolvedReason",
                "CreatedAtUtcTicks",
                "CreatedAtOffsetMinutes",
                "UpdatedAtUtcTicks",
                "UpdatedAtOffsetMinutes",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "GachaRecords",
            [
                "Id",
                "GameAccountId",
                "ExternalRecordId",
                "ItemName",
                "ItemId",
                "ItemType",
                "GachaType",
                "UigfGachaType",
                "RankType",
                "Count",
                "TimeUtcTicks",
                "TimeOffsetMinutes",
                "Origin",
                "ObservedAtUtcTicks",
                "ObservedAtOffsetMinutes",
                "FetchedAtUtcTicks",
                "FetchedAtOffsetMinutes",
                "ImportedAtUtcTicks",
                "ImportedAtOffsetMinutes",
                "AcquisitionBatchId",
                "SourceProvider",
                "SourceRecordId",
                "SourceSnapshotId",
                "Version",
                .. schemaVersion >= OdeSchemaVersion ? new[] { "ScheduleId", "IsUp" } : Array.Empty<string>(),
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "DataChangeSets",
            [
                "ChangeSetId",
                "OperationId",
                "OperationKind",
                "StartedAtUtcTicks",
                "StartedAtOffsetMinutes",
                "CommittedAtUtcTicks",
                "CommittedAtOffsetMinutes",
                "Origin",
                "Summary",
                "AffectedRecordCount",
                "UndoOfChangeSetId",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "DataChangeSetArchives",
            ["ChangeSetId", "ArchiveId"],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "EntityChanges",
            [
                "Id",
                "ChangeSetId",
                "EntityKind",
                "EntityReference",
                "ChangeKind",
                "BeforeVersion",
                "AfterVersion",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "GachaRevisions",
            [
                "RevisionId",
                "ChangeSetId",
                "GameAccountId",
                "ExternalRecordId",
                "ChangeKind",
                "BeforeVersion",
                "AfterVersion",
                "SnapshotFormatVersion",
                "BeforeSnapshotJson",
                "AfterSnapshotJson",
                "CreatedAtUtcTicks",
                "CreatedAtOffsetMinutes",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "OperationHistory",
            [
                "ChangeSetId",
                "IsUndoEligible",
                "IneligibilityReason",
                "UndoneByChangeSetId",
                "MaterialBytes",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "UndoMaterials",
            [
                "Id",
                "ChangeSetId",
                "EntityKind",
                "EntityReference",
                "ChangeKind",
                "ExpectedAfterVersion",
                "SnapshotFormatVersion",
                "BeforeSnapshotJson",
                "AfterSnapshotJson",
                "MaterialBytes",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "ArchiveUndoSettings",
            ["ArchiveId", "UndoLimit"],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "OperationCommitResults",
            [
                "OperationId",
                "ChangeSetId",
                "Status",
                "AffectedRecordCount",
                "CommittedAtUtcTicks",
                "PortableApplySummaryJson",
                "GachaCommitCountsJson",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "LocalOnlyTombstones",
            [
                "TombstoneKey",
                "TombstoneVersion",
                "ArchiveId",
                "IsActive",
                "DeletedByChangeSetId",
                "DeletedAtUtcTicks",
                "ReintroducedByChangeSetId",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "RoleIdentityAliases",
            [
                "SourceIdentityId",
                "TargetIdentityId",
                "CreatedByChangeSetId",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "PortableImportReceipts",
            [
                "ReceiptId",
                "ChangeSetId",
                "PackageFingerprint",
                "ReceivedAtUtcTicks",
                "ReceivedAtOffsetMinutes",
                "ReceiptBatchId",
                "SourceArchiveId",
                "TargetArchiveId",
                "AccountCount",
                "RecordCount",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "PortableImportReceiptAccounts",
            [
                "ReceiptId",
                "SourceAccountId",
                "TargetAccountId",
                "SourceRoleIdentityId",
                "TargetRoleIdentityId",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "ArchiveDomainFacts",
            [
                "DomainKind",
                "EntityId",
                "GameAccountId",
                "ArchiveId",
                "TypeKey",
                "SequenceUtcTicks",
                "Version",
                "ContentHash",
                "SnapshotFormatVersion",
                "SnapshotJson",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "ArchiveDomainRevisions",
            [
                "RevisionId",
                "ChangeSetId",
                "DomainKind",
                "EntityId",
                "GameAccountId",
                "ChangeKind",
                "BeforeVersion",
                "AfterVersion",
                "SnapshotFormatVersion",
                "BeforeSnapshotJson",
                "AfterSnapshotJson",
                "CreatedAtUtcTicks",
                "CreatedAtOffsetMinutes",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "DomainPortableReceipts",
            [
                "ReceiptId",
                "ChangeSetId",
                "DatasetKind",
                "PackageFingerprint",
                "ReceivedAtUtcTicks",
                "ReceivedAtOffsetMinutes",
                "TargetArchiveId",
                "RecordCount",
            ],
            cancellationToken);
        if (schemaVersion >= TravelersDiarySchemaVersion)
        {
            await ValidateTableColumnsAsync(
                "TravelersDiaryMonths",
                ["GameAccountId", "RoleIdentityId", "YearMonth", "FetchedUtcTicks", "Payload"],
                cancellationToken);
        }
        if (schemaVersion >= BagSchemaVersion)
        {
            await ValidateTableColumnsAsync(
                "BagSnapshots",
                schemaVersion == BagSchemaVersion
                    ? ["GameAccountId", "RoleIdentityId", "SnapshotId", "ObservedUtcTicks", "Payload"]
                    : ["GameAccountId", "RoleIdentityId", "SnapshotId", "ObservedUtcTicks", "Payload",
                        "Category", "EntryCount", "OffsetMinutes"],
                cancellationToken);
        }
        if (schemaVersion >= AchievementSchemaVersion)
        {
            await ValidateTableColumnsAsync(
                "AchievementRecords",
                ["GameAccountId", "RoleIdentityId", "AchievementId", "Payload"],
                cancellationToken);
            await ValidateTableColumnsAsync(
                "AchievementCorrections",
                ["GameAccountId", "RoleIdentityId", "AchievementId", "ChangeSetId", "BeforePayload", "AfterPayload"],
                cancellationToken);
        }
        await ValidateTableColumnsAsync(
            "ChronicleScopeStates",
            ["ScopeKind", "ScopeId", "SourceEpoch", "DestructiveEpoch"],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "ChronicleGenerations",
            [
                "GenerationId", "ScopeKind", "ScopeId", "SourceEpoch",
                "ScopeSelectionHash", "DestructiveEpoch", "ProjectionVersion", "ProfileVersion",
                "CatalogVersion", "CreatedAtUtcTicks", "ExpiresAtUtcTicks",
                "IsInvalidated",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "ChronicleEntries",
            [
                "GenerationId", "EntryId", "SortAtUtcTicks", "IsUndated",
                "OccurredStartUtcTicks", "OccurredEndUtcTicks", "Domain", "Kind",
                "Timelines", "MinimumGranularity", "BaseOrigin", "RankType",
                "ItemId", "PayloadJson",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "PortableApplicationSettings",
            ["Id", "RequireUniqueArchiveNames"],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "ArchiveRestoreReceipts",
            [
                "ReceiptId", "OperationId", "ChangeSetId",
                "PackageFingerprint", "PlanFingerprint", "Status",
                "ReceivedAtUtcTicks", "ReceivedAtOffsetMinutes",
                "AffectedRecordCount", "ArchiveCount", "AccountCount",
                "FactCount", "Mode", "RecoveryPointId",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "ArchiveRestoreReceiptArchives",
            ["ReceiptId", "SourceArchiveReference", "TargetArchiveId"],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "ArchiveRestoreReceiptAccounts",
            [
                "ReceiptId", "SourceArchiveReference",
                "SourceAccountReference", "TargetArchiveId",
                "TargetAccountId", "TargetRoleIdentityId",
            ],
            cancellationToken);
        await ValidateTableColumnsAsync(
            "ArchiveReplaceRecoveryPoints",
            [
                "RecoveryPointId", "OperationId", "FileName",
                "PackageFingerprint", "PlanFingerprint",
                "DatabaseApplicationId", "DatabaseSchemaVersion",
                "Length", "Sha256", "CreatedAtUtcTicks",
                "CreatedAtOffsetMinutes", "CommittedAtUtcTicks",
                "CommittedAtOffsetMinutes", "IsCurrent",
            ],
            cancellationToken);

        await ValidateRequiredIndexesAndTriggersAsync(cancellationToken);

        List<ForeignKeyViolationRow> violations =
            await Connection.QueryAsync<ForeignKeyViolationRow>(
                "PRAGMA foreign_key_check;");
        if (violations.Count > 0)
        {
            throw new InvalidDataException(
                "SQLite foreign-key validation failed. The database was not modified.");
        }
    }

    private async Task ValidateRequiredIndexesAndTriggersAsync(CancellationToken cancellationToken)
    {
        const string recordIndex = "UX_GachaRecords_Account_ExternalId";
        int uniqueIndex = await Connection.ExecuteScalarAsync<int>(
            """
            SELECT COUNT(*) FROM pragma_index_list('GachaRecords')
            WHERE name = ? AND "unique" = 1 AND partial = 0;
            """, recordIndex);
        List<string> indexColumns = await Connection.QueryScalarsAsync<string>(
            "SELECT name FROM pragma_index_info(?) ORDER BY seqno;", recordIndex);
        if (uniqueIndex != 1 || !indexColumns.SequenceEqual(["GameAccountId", "ExternalRecordId"]))
        {
            throw new InvalidDataException($"Required SQLite index is missing or invalid: {recordIndex}.");
        }

        var triggers = new List<(string Name, string Table)>
        {
            ("TR_Chronicle_GameAccounts_DELETE", "GameAccounts"),
            ("TR_Chronicle_PlayerArchives_DELETE", "PlayerArchives"),
            ("TR_Chronicle_UndoScope", "DataChangeSetArchives"),
        };
        foreach (string table in new[] { "GachaRecords", "ArchiveDomainFacts" })
        {
            foreach (string action in new[] { "INSERT", "UPDATE", "DELETE" })
            {
                triggers.Add(($"TR_Chronicle_{table}_{action}", table));
            }
        }
        foreach ((string name, string table) in triggers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = await Connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM sqlite_schema WHERE type = 'trigger' AND name = ? AND tbl_name = ?;",
                name, table);
            if (count != 1)
            {
                throw new InvalidDataException($"Required SQLite trigger is missing: {name}.");
            }
        }
    }

    public async Task<FurinaDatabaseDiagnostics> GetDiagnosticsAsync(
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        int schemaVersion = await Connection.ExecuteScalarAsync<int>(
            "PRAGMA user_version;");
        int applicationId = await Connection.ExecuteScalarAsync<int>(
            "PRAGMA application_id;");
        string integrityCheck = await Connection.ExecuteScalarAsync<string>(
            "PRAGMA quick_check;");
        return new FurinaDatabaseDiagnostics(
            schemaVersion,
            applicationId,
            integrityCheck);
    }

    private async Task ValidateTableColumnsAsync(
        string tableName,
        IReadOnlyCollection<string> requiredColumns,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        int tableCount = await Connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = ?;",
            tableName);
        if (tableCount != 1)
        {
            throw new InvalidDataException(
                $"Required database table {tableName} is missing. The database was not modified.");
        }

        List<SchemaColumnRow> columns =
            await Connection.QueryAsync<SchemaColumnRow>(
                $"PRAGMA table_info({tableName});");
        HashSet<string> columnNames = columns
            .Select(column => column.Name)
            .ToHashSet(StringComparer.Ordinal);
        string[] missing = requiredColumns
            .Where(column => !columnNames.Contains(column))
            .ToArray();
        if (missing.Length > 0)
        {
            throw new InvalidDataException(
                $"Database table {tableName} is missing required columns: " +
                $"{string.Join(", ", missing)}. The database was not modified.");
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private async Task CreateCurrentSchemaAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            connection.Execute(
                """
                CREATE TABLE PlayerArchives
                (
                    Id TEXT PRIMARY KEY NOT NULL,
                    Name TEXT NOT NULL,
                    CreatedAtUtcTicks INTEGER NOT NULL,
                    CreatedAtOffsetMinutes INTEGER,
                    UpdatedAtUtcTicks INTEGER NOT NULL,
                    UpdatedAtOffsetMinutes INTEGER
                );
                """);

            CreateGameRoleIdentityTable(connection);

            connection.Execute(
                """
                CREATE TABLE GameAccounts
                (
                    Id TEXT PRIMARY KEY NOT NULL,
                    PlayerArchiveId TEXT NOT NULL,
                    GameRoleIdentityId TEXT,
                    Uid TEXT NOT NULL,
                    ServerRegion INTEGER NOT NULL,
                    DisplayName TEXT,
                    IsPlaceholder INTEGER NOT NULL,
                    UnresolvedReason TEXT,
                    CreatedAtUtcTicks INTEGER NOT NULL,
                    CreatedAtOffsetMinutes INTEGER,
                    UpdatedAtUtcTicks INTEGER NOT NULL,
                    UpdatedAtOffsetMinutes INTEGER,
                    FOREIGN KEY (PlayerArchiveId)
                        REFERENCES PlayerArchives(Id)
                        ON DELETE CASCADE,
                    FOREIGN KEY (GameRoleIdentityId)
                        REFERENCES GameRoleIdentities(Id)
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
                    ScheduleId TEXT,
                    IsUp INTEGER,
                    RankType INTEGER,
                    Count INTEGER NOT NULL,
                    TimeUtcTicks INTEGER NOT NULL,
                    TimeOffsetMinutes INTEGER NOT NULL,
                    Origin INTEGER NOT NULL,
                    ObservedAtUtcTicks INTEGER,
                    ObservedAtOffsetMinutes INTEGER,
                    FetchedAtUtcTicks INTEGER,
                    FetchedAtOffsetMinutes INTEGER,
                    ImportedAtUtcTicks INTEGER,
                    ImportedAtOffsetMinutes INTEGER,
                    AcquisitionBatchId TEXT,
                    SourceProvider TEXT,
                    SourceRecordId TEXT,
                    SourceSnapshotId TEXT,
                    Version INTEGER NOT NULL DEFAULT 1,
                    FOREIGN KEY (GameAccountId)
                        REFERENCES GameAccounts(Id)
                        ON DELETE CASCADE
                );
                """);

            CreateHistoryTables(connection);
            AddOperationSummaryColumns(connection);
            CreateArchiveDomainHistoryTables(connection);
            CreateChronicleProjectionTables(connection);
            CreateArchiveRestoreTables(connection);
            CreateArchiveReplaceTables(connection);
            CreateTravelersDiaryTable(connection);
            CreateAchievementTables(connection);
            CreateBagTable(connection);

            connection.Execute(
                """
                CREATE INDEX IX_GameAccounts_PlayerArchiveId
                ON GameAccounts(PlayerArchiveId);
                """);

            CreateGameAccountIdentityIndexes(connection);

            CreateGachaRecordIndexes(connection);

            connection.Execute(
                $"PRAGMA application_id = {CurrentApplicationId};");
            connection.Execute(
                $"PRAGMA user_version = {CurrentSchemaVersion};");
        });
    }

    private static void CreateHistoryTables(SQLiteConnection connection)
    {
        connection.Execute(
            """
            CREATE TABLE DataChangeSets
            (
                ChangeSetId TEXT PRIMARY KEY NOT NULL,
                OperationId TEXT NOT NULL UNIQUE,
                OperationKind INTEGER NOT NULL,
                StartedAtUtcTicks INTEGER NOT NULL,
                StartedAtOffsetMinutes INTEGER NOT NULL,
                CommittedAtUtcTicks INTEGER NOT NULL,
                CommittedAtOffsetMinutes INTEGER NOT NULL,
                Origin INTEGER NOT NULL,
                Summary TEXT NOT NULL,
                AffectedRecordCount INTEGER NOT NULL,
                UndoOfChangeSetId TEXT,
                FOREIGN KEY (UndoOfChangeSetId)
                    REFERENCES DataChangeSets(ChangeSetId)
            );
            """);

        connection.Execute(
            """
            CREATE TABLE DataChangeSetArchives
            (
                ChangeSetId TEXT NOT NULL,
                ArchiveId TEXT NOT NULL,
                PRIMARY KEY (ChangeSetId, ArchiveId),
                FOREIGN KEY (ChangeSetId)
                    REFERENCES DataChangeSets(ChangeSetId)
                    ON DELETE CASCADE
            );
            """);

        connection.Execute(
            """
            CREATE TABLE EntityChanges
            (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ChangeSetId TEXT NOT NULL,
                EntityKind TEXT NOT NULL,
                EntityReference TEXT NOT NULL,
                ChangeKind INTEGER NOT NULL,
                BeforeVersion INTEGER,
                AfterVersion INTEGER,
                FOREIGN KEY (ChangeSetId)
                    REFERENCES DataChangeSets(ChangeSetId)
                    ON DELETE CASCADE
            );
            """);

        connection.Execute(
            """
            CREATE TABLE GachaRevisions
            (
                RevisionId TEXT PRIMARY KEY NOT NULL,
                ChangeSetId TEXT NOT NULL,
                GameAccountId TEXT NOT NULL,
                ExternalRecordId TEXT NOT NULL,
                ChangeKind INTEGER NOT NULL,
                BeforeVersion INTEGER,
                AfterVersion INTEGER,
                SnapshotFormatVersion INTEGER NOT NULL,
                BeforeSnapshotJson TEXT,
                AfterSnapshotJson TEXT,
                CreatedAtUtcTicks INTEGER NOT NULL,
                CreatedAtOffsetMinutes INTEGER,
                FOREIGN KEY (ChangeSetId)
                    REFERENCES DataChangeSets(ChangeSetId)
                    ON DELETE CASCADE
            );
            """);

        connection.Execute(
            """
            CREATE TABLE OperationHistory
            (
                ChangeSetId TEXT PRIMARY KEY NOT NULL,
                IsUndoEligible INTEGER NOT NULL,
                IneligibilityReason INTEGER NOT NULL,
                UndoneByChangeSetId TEXT,
                MaterialBytes INTEGER NOT NULL,
                FOREIGN KEY (ChangeSetId)
                    REFERENCES DataChangeSets(ChangeSetId)
                    ON DELETE CASCADE,
                FOREIGN KEY (UndoneByChangeSetId)
                    REFERENCES DataChangeSets(ChangeSetId)
            );
            """);

        connection.Execute(
            """
            CREATE TABLE UndoMaterials
            (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ChangeSetId TEXT NOT NULL,
                EntityKind TEXT NOT NULL,
                EntityReference TEXT NOT NULL,
                ChangeKind INTEGER NOT NULL,
                ExpectedAfterVersion INTEGER,
                SnapshotFormatVersion INTEGER NOT NULL,
                BeforeSnapshotJson TEXT,
                AfterSnapshotJson TEXT,
                MaterialBytes INTEGER NOT NULL,
                FOREIGN KEY (ChangeSetId)
                    REFERENCES DataChangeSets(ChangeSetId)
                    ON DELETE CASCADE,
                UNIQUE (ChangeSetId, EntityKind, EntityReference)
            );
            """);

        connection.Execute(
            """
            CREATE TABLE ArchiveUndoSettings
            (
                ArchiveId TEXT PRIMARY KEY NOT NULL,
                UndoLimit INTEGER NOT NULL DEFAULT 3,
                FOREIGN KEY (ArchiveId)
                    REFERENCES PlayerArchives(Id)
                    ON DELETE CASCADE
            );
            """);

        connection.Execute(
            """
            CREATE TABLE OperationCommitResults
            (
                OperationId TEXT PRIMARY KEY NOT NULL,
                ChangeSetId TEXT UNIQUE,
                Status INTEGER NOT NULL,
                AffectedRecordCount INTEGER NOT NULL,
                CommittedAtUtcTicks INTEGER NOT NULL,
                FOREIGN KEY (ChangeSetId)
                    REFERENCES DataChangeSets(ChangeSetId)
            );
            """);

        connection.Execute(
            """
            CREATE TABLE LocalOnlyTombstones
            (
                TombstoneKey TEXT PRIMARY KEY NOT NULL,
                TombstoneVersion INTEGER NOT NULL,
                ArchiveId TEXT NOT NULL,
                IsActive INTEGER NOT NULL,
                DeletedByChangeSetId TEXT NOT NULL,
                DeletedAtUtcTicks INTEGER NOT NULL,
                ReintroducedByChangeSetId TEXT,
                FOREIGN KEY (DeletedByChangeSetId)
                    REFERENCES DataChangeSets(ChangeSetId),
                FOREIGN KEY (ReintroducedByChangeSetId)
                    REFERENCES DataChangeSets(ChangeSetId)
            );
            """);

        connection.Execute(
            """
            CREATE TABLE RoleIdentityAliases
            (
                SourceIdentityId TEXT PRIMARY KEY NOT NULL,
                TargetIdentityId TEXT NOT NULL,
                CreatedByChangeSetId TEXT NOT NULL,
                FOREIGN KEY (TargetIdentityId)
                    REFERENCES GameRoleIdentities(Id),
                FOREIGN KEY (CreatedByChangeSetId)
                    REFERENCES DataChangeSets(ChangeSetId)
            );
            """);

        connection.Execute(
            """
            CREATE TABLE PortableImportReceipts
            (
                ReceiptId TEXT PRIMARY KEY NOT NULL,
                ChangeSetId TEXT NOT NULL UNIQUE,
                PackageFingerprint TEXT NOT NULL,
                ReceivedAtUtcTicks INTEGER NOT NULL,
                ReceivedAtOffsetMinutes INTEGER NOT NULL,
                ReceiptBatchId TEXT NOT NULL,
                SourceArchiveId TEXT NOT NULL,
                TargetArchiveId TEXT NOT NULL,
                AccountCount INTEGER NOT NULL,
                RecordCount INTEGER NOT NULL,
                FOREIGN KEY (ChangeSetId)
                    REFERENCES DataChangeSets(ChangeSetId)
            );
            """);

        connection.Execute(
            """
            CREATE TABLE PortableImportReceiptAccounts
            (
                ReceiptId TEXT NOT NULL,
                SourceAccountId TEXT NOT NULL,
                TargetAccountId TEXT NOT NULL,
                SourceRoleIdentityId TEXT NOT NULL,
                TargetRoleIdentityId TEXT NOT NULL,
                PRIMARY KEY (ReceiptId, SourceAccountId),
                FOREIGN KEY (ReceiptId)
                    REFERENCES PortableImportReceipts(ReceiptId)
                    ON DELETE CASCADE
            );
            """);

        connection.Execute(
            """
            CREATE INDEX IX_DataChangeSetArchives_Archive_ChangeSet
            ON DataChangeSetArchives(ArchiveId, ChangeSetId);
            """);
        connection.Execute(
            """
            CREATE INDEX IX_EntityChanges_ChangeSet
            ON EntityChanges(ChangeSetId);
            """);
        connection.Execute(
            """
            CREATE INDEX IX_GachaRevisions_Fact
            ON GachaRevisions(GameAccountId, ExternalRecordId, CreatedAtUtcTicks);
            """);
        connection.Execute(
            """
            CREATE INDEX IX_OperationHistory_UndoEligible
            ON OperationHistory(IsUndoEligible, ChangeSetId);
            """);
        connection.Execute(
            """
            CREATE INDEX IX_LocalOnlyTombstones_Archive_Active
            ON LocalOnlyTombstones(ArchiveId, IsActive);
            """);
    }

    private static void CreateArchiveDomainHistoryTables(
        SQLiteConnection connection)
    {
        connection.Execute(
            """
            CREATE TABLE ArchiveDomainFacts
            (
                DomainKind TEXT NOT NULL,
                EntityId TEXT NOT NULL,
                GameAccountId TEXT NOT NULL,
                ArchiveId TEXT NOT NULL,
                TypeKey TEXT,
                SequenceUtcTicks INTEGER,
                Version INTEGER NOT NULL,
                ContentHash TEXT NOT NULL,
                SnapshotFormatVersion INTEGER NOT NULL,
                SnapshotJson TEXT NOT NULL,
                PRIMARY KEY (DomainKind, EntityId),
                FOREIGN KEY (GameAccountId)
                    REFERENCES GameAccounts(Id)
                    ON DELETE CASCADE,
                FOREIGN KEY (ArchiveId)
                    REFERENCES PlayerArchives(Id)
                    ON DELETE CASCADE
            );
            """);
        connection.Execute(
            """
            CREATE TABLE ArchiveDomainRevisions
            (
                RevisionId TEXT PRIMARY KEY NOT NULL,
                ChangeSetId TEXT NOT NULL,
                DomainKind TEXT NOT NULL,
                EntityId TEXT NOT NULL,
                GameAccountId TEXT NOT NULL,
                ChangeKind INTEGER NOT NULL,
                BeforeVersion INTEGER,
                AfterVersion INTEGER,
                SnapshotFormatVersion INTEGER NOT NULL,
                BeforeSnapshotJson TEXT,
                AfterSnapshotJson TEXT,
                CreatedAtUtcTicks INTEGER NOT NULL,
                CreatedAtOffsetMinutes INTEGER,
                FOREIGN KEY (ChangeSetId)
                    REFERENCES DataChangeSets(ChangeSetId)
                    ON DELETE CASCADE
            );
            """);
        connection.Execute(
            """
            CREATE TABLE DomainPortableReceipts
            (
                ReceiptId TEXT PRIMARY KEY NOT NULL,
                ChangeSetId TEXT NOT NULL UNIQUE,
                DatasetKind TEXT NOT NULL,
                PackageFingerprint TEXT NOT NULL,
                ReceivedAtUtcTicks INTEGER NOT NULL,
                ReceivedAtOffsetMinutes INTEGER NOT NULL,
                TargetArchiveId TEXT NOT NULL,
                RecordCount INTEGER NOT NULL,
                FOREIGN KEY (ChangeSetId)
                    REFERENCES DataChangeSets(ChangeSetId)
            );
            """);
        connection.Execute(
            """
            CREATE INDEX IX_ArchiveDomainFacts_Account_Kind_Sequence
            ON ArchiveDomainFacts(
                GameAccountId,
                DomainKind,
                SequenceUtcTicks,
                EntityId);
            """);
        connection.Execute(
            """
            CREATE INDEX IX_ArchiveDomainFacts_Archive
            ON ArchiveDomainFacts(ArchiveId, DomainKind);
            """);
        connection.Execute(
            """
            CREATE INDEX IX_ArchiveDomainRevisions_Fact
            ON ArchiveDomainRevisions(
                DomainKind,
                EntityId,
                CreatedAtUtcTicks);
            """);
        connection.Execute(
            """
            CREATE UNIQUE INDEX UX_DomainPortableReceipts_Dataset_Fingerprint_Target
            ON DomainPortableReceipts(
                DatasetKind,
                PackageFingerprint,
                TargetArchiveId);
            """);
    }

    private static void CreateChronicleProjectionTables(SQLiteConnection connection)
    {
        connection.Execute(
            """
            CREATE TABLE ChronicleScopeStates
            (
                ScopeKind INTEGER NOT NULL,
                ScopeId TEXT NOT NULL,
                SourceEpoch INTEGER NOT NULL DEFAULT 0,
                DestructiveEpoch INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (ScopeKind, ScopeId)
            );
            """);
        connection.Execute(
            """
            CREATE TABLE ChronicleGenerations
            (
                GenerationId TEXT PRIMARY KEY NOT NULL,
                ScopeKind INTEGER NOT NULL,
                ScopeId TEXT NOT NULL,
                ScopeSelectionHash TEXT NOT NULL,
                SourceEpoch INTEGER NOT NULL,
                DestructiveEpoch INTEGER NOT NULL,
                ProjectionVersion INTEGER NOT NULL,
                ProfileVersion INTEGER NOT NULL,
                CatalogVersion TEXT NOT NULL,
                CreatedAtUtcTicks INTEGER NOT NULL,
                ExpiresAtUtcTicks INTEGER NOT NULL,
                IsInvalidated INTEGER NOT NULL DEFAULT 0
            );
            """);
        connection.Execute(
            """
            CREATE TABLE ChronicleEntries
            (
                GenerationId TEXT NOT NULL,
                EntryId TEXT NOT NULL,
                SortAtUtcTicks INTEGER,
                IsUndated INTEGER NOT NULL,
                OccurredStartUtcTicks INTEGER,
                OccurredEndUtcTicks INTEGER,
                Domain INTEGER NOT NULL,
                Kind INTEGER NOT NULL,
                Timelines INTEGER NOT NULL,
                MinimumGranularity INTEGER NOT NULL,
                BaseOrigin INTEGER NOT NULL,
                RankType INTEGER,
                ItemId TEXT,
                PayloadJson TEXT NOT NULL,
                PRIMARY KEY (GenerationId, EntryId),
                FOREIGN KEY (GenerationId)
                    REFERENCES ChronicleGenerations(GenerationId)
                    ON DELETE CASCADE
            );
            """);
        connection.Execute(
            """
            CREATE INDEX IX_ChronicleGenerations_Scope_Current
            ON ChronicleGenerations(ScopeKind, ScopeId, ScopeSelectionHash, IsInvalidated, CreatedAtUtcTicks DESC);
            """);
        connection.Execute(
            """
            CREATE INDEX IX_ChronicleEntries_Page
            ON ChronicleEntries(GenerationId, IsUndated, SortAtUtcTicks DESC, EntryId DESC);
            """);

        CreateChronicleFactTriggers(connection, "GachaRecords", "GameAccountId");
        CreateChronicleFactTriggers(connection, "ArchiveDomainFacts", "GameAccountId");
        connection.Execute(
            """
            CREATE TRIGGER TR_Chronicle_GameAccounts_DELETE
            BEFORE DELETE ON GameAccounts
            BEGIN
                UPDATE ChronicleScopeStates
                SET SourceEpoch = SourceEpoch + 1,
                    DestructiveEpoch = DestructiveEpoch + 1
                WHERE (ScopeKind = 1 AND ScopeId = OLD.Id)
                   OR (ScopeKind = 2 AND ScopeId = OLD.PlayerArchiveId);
                UPDATE ChronicleGenerations SET IsInvalidated = 1
                WHERE (ScopeKind = 1 AND ScopeId = OLD.Id)
                   OR (ScopeKind = 2 AND ScopeId = OLD.PlayerArchiveId);
                DELETE FROM ChronicleEntries WHERE GenerationId IN
                    (SELECT GenerationId FROM ChronicleGenerations WHERE IsInvalidated = 1);
            END;
            """);
        connection.Execute(
            """
            CREATE TRIGGER TR_Chronicle_PlayerArchives_DELETE
            BEFORE DELETE ON PlayerArchives
            BEGIN
                UPDATE ChronicleScopeStates
                SET SourceEpoch = SourceEpoch + 1,
                    DestructiveEpoch = DestructiveEpoch + 1
                WHERE (ScopeKind = 2 AND ScopeId = OLD.Id)
                   OR (ScopeKind = 1 AND ScopeId IN
                       (SELECT Id FROM GameAccounts WHERE PlayerArchiveId = OLD.Id));
                UPDATE ChronicleGenerations SET IsInvalidated = 1
                WHERE (ScopeKind = 2 AND ScopeId = OLD.Id)
                   OR (ScopeKind = 1 AND ScopeId IN
                       (SELECT Id FROM GameAccounts WHERE PlayerArchiveId = OLD.Id));
                DELETE FROM ChronicleEntries WHERE GenerationId IN
                    (SELECT GenerationId FROM ChronicleGenerations WHERE IsInvalidated = 1);
            END;
            """);
        connection.Execute(
            """
            CREATE TRIGGER TR_Chronicle_UndoScope
            AFTER INSERT ON DataChangeSetArchives
            WHEN (SELECT OperationKind FROM DataChangeSets WHERE ChangeSetId = NEW.ChangeSetId) = 5
            BEGIN
                UPDATE ChronicleScopeStates
                SET SourceEpoch = SourceEpoch + 1,
                    DestructiveEpoch = DestructiveEpoch + 1
                WHERE (ScopeKind = 2 AND ScopeId = NEW.ArchiveId)
                   OR (ScopeKind = 1 AND ScopeId IN
                        (SELECT Id FROM GameAccounts WHERE PlayerArchiveId = NEW.ArchiveId));
                UPDATE ChronicleGenerations
                SET IsInvalidated = 1
                WHERE (ScopeKind = 2 AND ScopeId = NEW.ArchiveId)
                   OR (ScopeKind = 1 AND ScopeId IN
                        (SELECT Id FROM GameAccounts WHERE PlayerArchiveId = NEW.ArchiveId));
                DELETE FROM ChronicleEntries
                WHERE GenerationId IN
                    (SELECT GenerationId FROM ChronicleGenerations WHERE IsInvalidated = 1);
            END;
            """);
    }

    private static void CreateArchiveRestoreTables(SQLiteConnection connection)
    {
        connection.Execute(
            """
            CREATE TABLE PortableApplicationSettings
            (
                Id INTEGER PRIMARY KEY NOT NULL CHECK (Id = 1),
                RequireUniqueArchiveNames INTEGER NOT NULL
            );
            """);
        connection.Execute(
            """
            INSERT INTO PortableApplicationSettings
                (Id, RequireUniqueArchiveNames)
            VALUES (1, 1);
            """);
        connection.Execute(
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
                Mode INTEGER NOT NULL DEFAULT 1,
                RecoveryPointId TEXT,
                FOREIGN KEY (ChangeSetId)
                    REFERENCES DataChangeSets(ChangeSetId)
            );
            """);
        CreateArchiveRestoreReceiptMappingTables(connection);
        connection.Execute(
            """
            CREATE INDEX IX_ArchiveRestoreReceipts_Package_Plan
            ON ArchiveRestoreReceipts(PackageFingerprint, PlanFingerprint);
            """);
    }

    private static void CreateArchiveRestoreReceiptMappingTables(SQLiteConnection connection)
    {
        connection.Execute(
            """
            CREATE TABLE ArchiveRestoreReceiptArchives
            (
                ReceiptId TEXT NOT NULL,
                SourceArchiveReference TEXT NOT NULL,
                TargetArchiveId TEXT NOT NULL,
                PRIMARY KEY (ReceiptId, SourceArchiveReference),
                FOREIGN KEY (ReceiptId)
                    REFERENCES ArchiveRestoreReceipts(ReceiptId)
                    ON DELETE CASCADE
            );
            """);
        connection.Execute(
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
                FOREIGN KEY (TargetRoleIdentityId)
                    REFERENCES GameRoleIdentities(Id)
            );
            """);
    }

    private static void CreateArchiveRestoreTablesVersionEight(
        SQLiteConnection connection)
    {
        connection.Execute(
            """
            CREATE TABLE PortableApplicationSettings
            (
                Id INTEGER PRIMARY KEY NOT NULL CHECK (Id = 1),
                RequireUniqueArchiveNames INTEGER NOT NULL
            );
            """);
        connection.Execute(
            """
            INSERT INTO PortableApplicationSettings
                (Id, RequireUniqueArchiveNames)
            VALUES (1, 1);
            """);
        connection.Execute(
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
        connection.Execute(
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
        connection.Execute(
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
        connection.Execute(
            """
            CREATE INDEX IX_ArchiveRestoreReceipts_Package_Plan
            ON ArchiveRestoreReceipts(PackageFingerprint, PlanFingerprint);
            """);
    }

    private static void CreateArchiveReplaceTables(
        SQLiteConnection connection)
    {
        connection.Execute(
            """
            CREATE TABLE ArchiveReplaceRecoveryPoints
            (
                RecoveryPointId TEXT PRIMARY KEY NOT NULL,
                OperationId TEXT NOT NULL UNIQUE,
                FileName TEXT NOT NULL UNIQUE,
                PackageFingerprint TEXT NOT NULL,
                PlanFingerprint TEXT NOT NULL,
                DatabaseApplicationId INTEGER NOT NULL,
                DatabaseSchemaVersion INTEGER NOT NULL,
                Length INTEGER NOT NULL,
                Sha256 TEXT NOT NULL,
                CreatedAtUtcTicks INTEGER NOT NULL,
                CreatedAtOffsetMinutes INTEGER NOT NULL,
                CommittedAtUtcTicks INTEGER NOT NULL,
                CommittedAtOffsetMinutes INTEGER NOT NULL,
                IsCurrent INTEGER NOT NULL
            );
            """);
        connection.Execute(
            """
            CREATE UNIQUE INDEX UX_ArchiveReplaceRecoveryPoints_Current
            ON ArchiveReplaceRecoveryPoints(IsCurrent)
            WHERE IsCurrent = 1;
            """);
    }

    private static void CreateChronicleFactTriggers(
        SQLiteConnection connection,
        string tableName,
        string accountColumn)
    {
        foreach (string action in new[] { "INSERT", "UPDATE", "DELETE" })
        {
            string reference = action == "DELETE" ? "OLD" : "NEW";
            bool destructive = action != "INSERT";
            string triggerName = $"TR_Chronicle_{tableName}_{action}";
            string destructiveUpdate = destructive
                ? ", DestructiveEpoch = DestructiveEpoch + 1"
                : string.Empty;
            string invalidation = destructive
                ? $"""
                  UPDATE ChronicleGenerations SET IsInvalidated = 1
                  WHERE (ScopeKind = 1 AND ScopeId = {reference}.{accountColumn})
                     OR (ScopeKind = 2 AND ScopeId =
                         (SELECT PlayerArchiveId FROM GameAccounts WHERE Id = {reference}.{accountColumn}));
                  DELETE FROM ChronicleEntries WHERE GenerationId IN
                      (SELECT GenerationId FROM ChronicleGenerations WHERE IsInvalidated = 1);
                  """
                : string.Empty;
            connection.Execute($$"""
                CREATE TRIGGER {{triggerName}}
                AFTER {{action}} ON {{tableName}}
                BEGIN
                    UPDATE ChronicleScopeStates
                    SET SourceEpoch = SourceEpoch + 1{{destructiveUpdate}}
                    WHERE (ScopeKind = 1 AND ScopeId = {{reference}}.{{accountColumn}})
                       OR (ScopeKind = 2 AND ScopeId =
                           (SELECT PlayerArchiveId FROM GameAccounts WHERE Id = {{reference}}.{{accountColumn}}));
                    {{invalidation}}
                END;
                """);
        }
    }

    private static void CreateGachaRecordIndexes(SQLiteConnection connection)
    {
        connection.Execute(
            """
            CREATE UNIQUE INDEX UX_GachaRecords_Account_ExternalId
            ON GachaRecords(GameAccountId, ExternalRecordId);
            """);

        connection.Execute(
            """
            CREATE INDEX IX_GachaRecords_TimeUtcTicks
            ON GachaRecords(TimeUtcTicks);
            """);

        connection.Execute(
            """
            CREATE INDEX IX_GachaRecords_GameAccountId
            ON GachaRecords(GameAccountId);
            """);
    }

    private static void CreateGameRoleIdentityTable(
        SQLiteConnection connection)
    {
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
    }

    private static void CreateGameAccountIdentityIndexes(
        SQLiteConnection connection)
    {
        connection.Execute(
            """
            CREATE INDEX IX_GameAccounts_GameRoleIdentityId
            ON GameAccounts(GameRoleIdentityId);
            """);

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
    }

    private sealed class LegacyGameAccountIdentityRow
    {
        public string Id { get; set; } = string.Empty;

        public string Uid { get; set; } = string.Empty;

        public int ServerRegion { get; set; }

        public bool IsPlaceholder { get; set; }
    }

    private sealed class SchemaColumnRow
    {
        public string Name { get; set; } = string.Empty;
    }

    private sealed class ForeignKeyViolationRow
    {
        [Column("table")]
        public string Table { get; set; } = string.Empty;
    }

    internal async Task<T> RunIrreversibleDeletionAsync<T>(Func<Task<T>> delete, CancellationToken cancellationToken)
    {
        ThrowIfDisposing();
        await irreversibleDeletionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposing();
            return await Task.Run(delete, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            irreversibleDeletionGate.Release();
        }
    }

    private void ThrowIfDisposing()
    {
        lock (disposalGate)
        {
            ObjectDisposedException.ThrowIf(disposal is not null, this);
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (disposalGate)
        {
            return new(disposal ??= CloseAfterIrreversibleDeletionAsync());
        }
    }

    private async Task CloseAfterIrreversibleDeletionAsync()
    {
        // sqlite-net closes a pooled connection without waiting on its transaction lock.
        await irreversibleDeletionGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await initializeGate.WaitAsync().ConfigureAwait(false);
            try
            {
                await Connection.CloseAsync().ConfigureAwait(false);
            }
            finally
            {
                initializeGate.Release();
            }
        }
        finally
        {
            irreversibleDeletionGate.Release();
        }
    }
}
