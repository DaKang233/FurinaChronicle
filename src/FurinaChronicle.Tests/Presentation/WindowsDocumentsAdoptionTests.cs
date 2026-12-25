// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Windows.Composition;

namespace FurinaChronicle.Tests.Presentation;

public sealed class WindowsDocumentsAdoptionTests
{
    [Fact]
    public void DocumentsDefaultKeepsPrivateDataInLocalAppDataAndOverridesKeepTheirLayout()
    {
        string root = Path.Combine(Path.GetTempPath(), "furina-documents-layout");
        string documents = Path.Combine(root, "Documents");
        string appData = Path.Combine(root, "LocalAppData");
        string profile = Path.Combine(appData, "User Name", "com.companyname.furinachronicle.app");
        var defaults = new WindowsPaths(null, null, documents, appData);
        Assert.Equal(Path.Combine(documents, "FurinaChronicle", "Data", "furinachronicle.db3"), defaults.DatabasePath);
        Assert.Equal(Path.Combine(documents, "FurinaChronicle", "Backups"), defaults.BackupsDirectory);
        Assert.Equal(Path.Combine(profile, "Data", "furinachronicle.db3"), defaults.LegacyDatabasePath);
        Assert.Equal(profile, defaults.PrivateDataRoot);
        Assert.StartsWith(profile, defaults.SettingsDirectory);
        Assert.StartsWith(profile, defaults.CredentialFilePath);
        Assert.StartsWith(profile, defaults.ImageCacheDirectory);

        string custom = Path.Combine(root, "Custom");
        var production = new WindowsPaths(null, custom, documents, appData);
        Assert.Equal(Path.Combine(custom, "Data", "furinachronicle.db3"), production.DatabasePath);
        Assert.Null(production.LegacyDatabasePath);
        var preview = new WindowsPaths(custom, null, documents, appData);
        Assert.Equal(Path.Combine(custom, "UI1", "WinUI", "ui1-preview.db3"), preview.DatabasePath);
        Assert.Null(preview.LegacyDatabasePath);
        Assert.NotNull(new WindowsPaths(null, null, "", appData).ConfigurationError);
    }

    [Fact]
    public async Task ConfirmedRelocationUsesVerifiedCopyAndRetainsLegacyDatabase()
    {
        string root = Path.Combine(Path.GetTempPath(), "furina-documents-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new WindowsPaths(null, null, Path.Combine(root, "Documents"), Path.Combine(root, "Local"));
            string source = paths.LegacyDatabasePath!;
            string sourceData = Path.GetDirectoryName(source)!;
            string legacyBackups = Path.Combine(Path.GetDirectoryName(sourceData)!, "Backups");
            string legacyRecovery = Path.Combine(sourceData, "archive-recovery");
            Directory.CreateDirectory(legacyBackups);
            Directory.CreateDirectory(legacyRecovery);
            await File.WriteAllTextAsync(Path.Combine(legacyBackups, "old.fca"), "backup fixture");
            await File.WriteAllTextAsync(Path.Combine(legacyRecovery, "point.db3"), "recovery fixture");

            var expected = new PlayerArchive(Guid.NewGuid(), "Legacy fixture", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
            await using (var oldDatabase = new FurinaDatabase(new SqliteDatabaseOptions(source)))
                await new SqlitePlayerArchiveRepository(oldDatabase).AddAsync(expected);

            using var session = new SqliteDatabaseSession(new SqliteDatabaseOptions(paths.DatabasePath));
            Assert.True(session.TryAcquire());
            using var port = new WindowsHostAdoptionPort(paths, session);
            string originalHash = await port.ComputeSha256Async(source);
            var adoptionPaths = new HostAdoptionPaths(true, paths.DataRoot, paths.DatabasePath,
                paths.BackupsDirectory, paths.AdoptionMarkerPath, source);
            var state = new HostAdoptionState(port, adoptionPaths, "0.11.2", TimeProvider.System);
            await state.EnterAsync();
            Assert.Equal(source, state.Snapshot.RelocationSource);
            Assert.False(state.Snapshot.CanInitialize);
            Assert.False((await state.InitializeAsync()).Succeeded);
            Assert.False(File.Exists(paths.DatabasePath));

            HostAdoptionResult result = await state.AdoptAsync();
            Assert.True(result.Succeeded, result.Message);
            Assert.Equal(originalHash, await port.ComputeSha256Async(source));
            Assert.Equal("backup fixture", await File.ReadAllTextAsync(Path.Combine(paths.BackupsDirectory, "old.fca")));
            Assert.Equal("recovery fixture", await File.ReadAllTextAsync(
                Path.Combine(Path.GetDirectoryName(paths.DatabasePath)!, "archive-recovery", "point.db3")));
            Assert.Equal(result.Marker!.BackupSha256,
                await port.ComputeSha256Async(Path.Combine(paths.BackupsDirectory, result.Marker.BackupFileName!)));

            await using (var currentDatabase = new FurinaDatabase(new SqliteDatabaseOptions(paths.DatabasePath), session))
                Assert.Equal(expected, Assert.Single(await new SqlitePlayerArchiveRepository(currentDatabase).GetAllAsync()));
            await state.EnterAsync();
            Assert.True(state.Snapshot.IsAdopted);
            Assert.Null(state.Snapshot.RelocationSource);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task LegacySessionBlocksRelocationAndInitializationUntilReleased()
    {
        var directory = Directory.CreateTempSubdirectory("FurinaAdoptionLock-");
        try
        {
            WindowsPaths paths = CreatePaths(directory);
            string source = paths.LegacyDatabasePath!;
            PlayerArchive expected = await SeedArchiveAsync(source, "Occupied legacy archive");
            using var destination = Acquire(paths.DatabasePath);
            using var port = new WindowsHostAdoptionPort(paths, destination);
            string originalHash = await port.ComputeSha256Async(source);
            HostAdoptionState state = CreateState(paths, port);

            using (Acquire(source))
            {
                await state.EnterAsync();
                Assert.True(state.Snapshot.LegacyHostRunning);
                Assert.Equal(source, state.Snapshot.RelocationSource);
                Assert.False((await state.AdoptAsync()).Succeeded);
                Assert.False((await state.InitializeAsync()).Succeeded);
                Assert.False(state.Snapshot.IsAdopted);
                Assert.False(File.Exists(paths.DatabasePath));
                Assert.False(File.Exists(paths.AdoptionMarkerPath));
                Assert.False(Directory.Exists(paths.BackupsDirectory));
                Assert.Equal(originalHash, await port.ComputeSha256Async(source));
            }

            // Exercise the same recheck the page offers after the older host closes.
            await state.EnterAsync();
            Assert.False(state.Snapshot.LegacyHostRunning);
            using var contender = new SqliteDatabaseSession(new SqliteDatabaseOptions(source));
            Assert.False(contender.TryAcquire());
            HostAdoptionResult adopted = await state.AdoptAsync();
            Assert.True(adopted.Succeeded, adopted.Message);
            await AssertArchiveAsync(paths.DatabasePath, expected, destination);
            Assert.Equal(originalHash, await port.ComputeSha256Async(source));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecoveryCopyFailurePreservesSourceAndCanRetryAfterReopen(bool directoryAtDestination)
    {
        var directory = Directory.CreateTempSubdirectory("FurinaAdoptionRetry-");
        try
        {
            WindowsPaths paths = CreatePaths(directory);
            string source = paths.LegacyDatabasePath!;
            string sourceData = Path.GetDirectoryName(source)!;
            string priorSnapshot = Path.Combine(directory.FullName, "earlier.db3");
            PlayerArchive current = await SeedArchiveAsync(source, "Current synthetic archive");
            PlayerArchive earlier = await SeedArchiveAsync(priorSnapshot, "Earlier synthetic archive");
            var selection = new JsonFileArchiveSelectionStore(paths.SelectionFilePath);
            await selection.SaveCurrentArchiveIdAsync(current.Id);
            byte[] originalSelection = await File.ReadAllBytesAsync(paths.SelectionFilePath);
            string oldBackupDir = Path.Combine(Path.GetDirectoryName(sourceData)!, "Backups");
            string oldRecoveryDir = Path.Combine(sourceData, "archive-recovery");
            string newRecoveryDir = Path.Combine(Path.GetDirectoryName(paths.DatabasePath)!, "archive-recovery");
            Directory.CreateDirectory(oldBackupDir);
            Directory.CreateDirectory(oldRecoveryDir);
            Directory.CreateDirectory(newRecoveryDir);
            string oldBackup = Path.Combine(oldBackupDir, "older.db3");
            string oldRecovery = Path.Combine(oldRecoveryDir, "before-replace.db3");
            string newBackup = Path.Combine(paths.BackupsDirectory, "older.db3");
            string newRecovery = Path.Combine(newRecoveryDir, "before-replace.db3");
            const string conflict = "Do not overwrite this destination file.";
            if (directoryAtDestination)
                Directory.CreateDirectory(newRecovery); // Makes the final move fail after writing a staging file.
            else
                await File.WriteAllTextAsync(newRecovery, conflict);

            string sourceHash, recoveryHash, legacyBackupHash;
            using (var destination = Acquire(paths.DatabasePath))
            using (var port = new WindowsHostAdoptionPort(paths, destination))
            {
                await port.BackupAsync(priorSnapshot, oldBackup);
                await port.BackupAsync(priorSnapshot, oldRecovery);
                sourceHash = await port.ComputeSha256Async(source);
                recoveryHash = await port.ComputeSha256Async(oldRecovery);
                legacyBackupHash = await port.ComputeSha256Async(oldBackup);
                HostAdoptionState state = CreateState(paths, port);
                await state.EnterAsync();
                Assert.Equal(source, state.Snapshot.RelocationSource);

                HostAdoptionResult failed = await state.AdoptAsync();
                Assert.False(failed.Succeeded);
                Assert.False(state.Snapshot.IsBusy);
                Assert.False(state.Snapshot.IsAdopted);
                Assert.NotNull(state.Snapshot.Error);
                Assert.False(File.Exists(paths.DatabasePath));
                Assert.False(File.Exists(paths.AdoptionMarkerPath));
                Assert.Empty(Directory.EnumerateFiles(paths.DataRoot, "*.tmp", SearchOption.AllDirectories));
                Assert.Empty(Directory.EnumerateFiles(paths.DataRoot, "adoption-validation.db3*", SearchOption.AllDirectories));
                if (directoryAtDestination)
                    Assert.Empty(Directory.EnumerateFileSystemEntries(newRecovery));
                else
                    Assert.Equal(conflict, await File.ReadAllTextAsync(newRecovery));
                Assert.Equal(sourceHash, await port.ComputeSha256Async(source));
                Assert.Equal(originalSelection, await File.ReadAllBytesAsync(paths.SelectionFilePath));
                Assert.Equal(recoveryHash, await port.ComputeSha256Async(oldRecovery));
                Assert.Equal(legacyBackupHash, await port.ComputeSha256Async(oldBackup));
                Assert.Equal(legacyBackupHash, await port.ComputeSha256Async(newBackup));
                string preAdoptionBackup = Assert.Single(Directory.GetFiles(paths.BackupsDirectory, "*-pre-adoption.db3"));
                await AssertArchiveAsync(preAdoptionBackup, current);
            }

            // Resolve only the synthetic obstruction; leave copied backups in place for retry.
            if (directoryAtDestination)
                Directory.Delete(newRecovery);
            else
                File.Delete(newRecovery);
            HostAdoptionMarker marker;
            using (var destination = Acquire(paths.DatabasePath))
            using (var port = new WindowsHostAdoptionPort(paths, destination))
            {
                HostAdoptionState state = CreateState(paths, port);
                await state.EnterAsync();
                Assert.Equal(source, state.Snapshot.RelocationSource);
                Assert.False(state.Snapshot.IsAdopted);
                HostAdoptionResult retry = await state.AdoptAsync();
                Assert.True(retry.Succeeded, retry.Message);
                marker = Assert.IsType<HostAdoptionMarker>(retry.Marker);
                Assert.True(marker.FullSchemaValidated);
                Assert.Equal("PreserveLocal", marker.CredentialsPolicy);
                Assert.Equal(FurinaDatabase.CurrentSchemaVersion, marker.SchemaVersion);
                Assert.Equal(sourceHash, await port.ComputeSha256Async(source));
                Assert.Equal(recoveryHash, await port.ComputeSha256Async(newRecovery));
                Assert.Equal(legacyBackupHash, await port.ComputeSha256Async(newBackup));
                string verifiedBackup = Path.Combine(paths.BackupsDirectory, marker.BackupFileName!);
                Assert.Equal(marker.BackupSha256, await port.ComputeSha256Async(verifiedBackup));
                Assert.Equal(marker.BackupSha256, await port.ComputeSha256Async(paths.DatabasePath));
                await AssertArchiveAsync(verifiedBackup, current);
                await AssertArchiveAsync(newRecovery, earlier);
            }

            using (var destination = Acquire(paths.DatabasePath))
            using (var port = new WindowsHostAdoptionPort(paths, destination))
            {
                HostAdoptionState state = CreateState(paths, port);
                await state.EnterAsync();
                Assert.True(state.Snapshot.IsAdopted);
                Assert.Equal(marker, state.Snapshot.Marker);
                Assert.Null(state.Snapshot.RelocationSource);
                await AssertArchiveAsync(paths.DatabasePath, current, destination);
                Assert.Equal(current.Id, await new JsonFileArchiveSelectionStore(paths.SelectionFilePath)
                    .LoadCurrentArchiveIdAsync());
                Assert.Equal(originalSelection, await File.ReadAllBytesAsync(paths.SelectionFilePath));
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ExistingDocumentsDatabaseTakesPrecedenceOverLegacyDatabase()
    {
        var directory = Directory.CreateTempSubdirectory("FurinaAdoptionExisting-");
        try
        {
            WindowsPaths paths = CreatePaths(directory);
            string source = paths.LegacyDatabasePath!;
            await SeedArchiveAsync(source, "Do not relocate this legacy archive");
            PlayerArchive existing = await SeedArchiveAsync(paths.DatabasePath, "Existing Documents archive");
            string legacyBackups = Path.Combine(paths.PrivateDataRoot, "Backups");
            Directory.CreateDirectory(legacyBackups);
            string oldBackup = Path.Combine(legacyBackups, "legacy-only.db3");
            using var destination = Acquire(paths.DatabasePath);
            using var port = new WindowsHostAdoptionPort(paths, destination);
            await port.BackupAsync(source, oldBackup);
            string sourceHash = await port.ComputeSha256Async(source);
            string destinationHash = await port.ComputeSha256Async(paths.DatabasePath);
            HostAdoptionState state = CreateState(paths, port);
            await state.EnterAsync();
            Assert.Null(state.Snapshot.RelocationSource);
            Assert.True(state.Snapshot.Database.Exists);
            Assert.True(state.Snapshot.RequiresAction);

            HostAdoptionResult adopted = await state.AdoptAsync();
            Assert.True(adopted.Succeeded, adopted.Message);
            HostAdoptionMarker marker = Assert.IsType<HostAdoptionMarker>(adopted.Marker);
            Assert.Equal(sourceHash, await port.ComputeSha256Async(source));
            Assert.Equal(destinationHash, await port.ComputeSha256Async(paths.DatabasePath));
            Assert.False(File.Exists(Path.Combine(paths.BackupsDirectory, Path.GetFileName(oldBackup))));
            await AssertArchiveAsync(Path.Combine(paths.BackupsDirectory, marker.BackupFileName!), existing);
            await AssertArchiveAsync(paths.DatabasePath, existing, destination);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static WindowsPaths CreatePaths(DirectoryInfo root) =>
        new(null, null, Path.Combine(root.FullName, "Documents"), Path.Combine(root.FullName, "Local"));

    private static HostAdoptionState CreateState(WindowsPaths paths, WindowsHostAdoptionPort port) =>
        new(port, new(true, paths.DataRoot, paths.DatabasePath, paths.BackupsDirectory,
            paths.AdoptionMarkerPath, paths.LegacyDatabasePath), "0.11.2.490", TimeProvider.System);

    private static SqliteDatabaseSession Acquire(string path)
    {
        var session = new SqliteDatabaseSession(new SqliteDatabaseOptions(path));
        Assert.True(session.TryAcquire());
        return session;
    }

    private static async Task<PlayerArchive> SeedArchiveAsync(string path, string name)
    {
        var archive = new PlayerArchive(Guid.NewGuid(), name, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        await using var database = new FurinaDatabase(new SqliteDatabaseOptions(path));
        await new SqlitePlayerArchiveRepository(database).AddAsync(archive);
        return archive;
    }

    private static async Task AssertArchiveAsync(string path, PlayerArchive expected, SqliteDatabaseSession? session = null)
    {
        Assert.True(File.Exists(path));
        await using var database = new FurinaDatabase(new SqliteDatabaseOptions(path), session);
        Assert.Equal(expected, Assert.Single(await new SqlitePlayerArchiveRepository(database).GetAllAsync()));
    }
}
