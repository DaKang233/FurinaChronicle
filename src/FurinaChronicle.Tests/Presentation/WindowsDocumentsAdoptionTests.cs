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
}
