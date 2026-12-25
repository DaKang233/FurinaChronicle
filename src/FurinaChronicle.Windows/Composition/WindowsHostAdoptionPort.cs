// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Presentation.Management;
using SQLite;

namespace FurinaChronicle.Windows.Composition;

// Windows-side adoption port. It only inspects file metadata until the user confirms; the source
// database is opened read-only for validation and consistent backup. A directory relocation
// installs a copy of that backup and retains the original database.
public sealed class WindowsHostAdoptionPort(WindowsPaths paths, SqliteDatabaseSession databaseSession)
    : IHostAdoptionPort, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);
    private bool legacyCheckPassed;
    private readonly SqliteDatabaseSession? legacySession = paths.LegacyDatabasePath is { } legacyPath
        ? new(new SqliteDatabaseOptions(legacyPath))
        : null;

    public Task<HostDatabaseInfo> InspectDatabaseAsync(
        string databasePath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var info = new FileInfo(databasePath);
            return Task.FromResult(new HostDatabaseInfo(
                true, info.Length, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero)));
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return Task.FromResult(new HostDatabaseInfo(false, 0, null));
        }
    }

    public async Task InstallRelocatedDatabaseAsync(
        string backupPath,
        CancellationToken cancellationToken = default)
    {
        if (legacySession is not { IsHeld: true } || !databaseSession.IsHeld)
            throw new IOException("The database sessions for relocation are not available.");

        if (File.Exists(paths.DatabasePath))
            throw new IOException("A database already exists at the destination.");

        string sourceData = Path.GetDirectoryName(legacySession.DatabasePath)!;
        string targetData = Path.GetDirectoryName(paths.DatabasePath)!;
        await CopyDataFolderAsync(
            Path.Combine(Path.GetDirectoryName(sourceData)!, "Backups"), paths.BackupsDirectory, cancellationToken);
        await CopyDataFolderAsync(
            Path.Combine(sourceData, "archive-recovery"), Path.Combine(targetData, "archive-recovery"), cancellationToken);

        // Install the database last so an interrupted copy can be retried without adopting
        // a database whose recovery files or older backups are not yet available.
        await CopyFileAsync(backupPath, paths.DatabasePath, allowExisting: false, cancellationToken);
    }

    private async Task CopyDataFolderAsync(string source, string destination, CancellationToken cancellationToken)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(source);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return;
        }

        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("A linked directory cannot be copied during relocation.");

        Directory.CreateDirectory(destination);
        foreach (FileSystemInfo entry in new DirectoryInfo(source).EnumerateFileSystemInfos())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("A linked file cannot be copied during relocation.");

            string target = Path.Combine(destination, entry.Name);
            if (entry is DirectoryInfo folder)
                await CopyDataFolderAsync(folder.FullName, target, cancellationToken);
            else
                await CopyFileAsync(entry.FullName, target, allowExisting: true, cancellationToken);
        }
    }

    private async Task CopyFileAsync(
        string source, string destination, bool allowExisting, CancellationToken cancellationToken)
    {
        if (File.Exists(destination))
        {
            if (allowExisting &&
                string.Equals(await ComputeSha256Async(source, cancellationToken),
                    await ComputeSha256Async(destination, cancellationToken), StringComparison.Ordinal))
                return;

            throw new IOException("A different file already exists at the destination.");
        }

        string staging = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read,
                FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 81920, FileOptions.Asynchronous))
            {
                await input.CopyToAsync(output, cancellationToken);
                output.Flush(flushToDisk: true);
            }

            if (allowExisting is false &&
                !string.Equals(await ComputeSha256Async(source, cancellationToken),
                    await ComputeSha256Async(staging, cancellationToken), StringComparison.Ordinal))
                throw new IOException("The copied database did not match its verified backup.");

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(staging, destination);
        }
        finally
        {
            try { File.Delete(staging); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public async Task<HostDatabaseValidation> ValidateDatabaseAsync(
        string databasePath,
        CancellationToken cancellationToken = default)
    {
        long size = 0;
        string sha = string.Empty;
        try
        {
            size = new FileInfo(databasePath).Length;
            sha = await ComputeSha256Async(databasePath, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            using var connection = new SQLiteConnection(
                databasePath,
                SQLiteOpenFlags.ReadOnly | SQLiteOpenFlags.FullMutex,
                storeDateTimeAsTicks: true);
            int applicationId = connection.ExecuteScalar<int>("PRAGMA application_id;");
            int schema = connection.ExecuteScalar<int>("PRAGMA user_version;");
            string quick = connection.ExecuteScalar<string>("PRAGMA quick_check;") ??
                string.Empty;
            int tables = connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table';");
            bool valid = applicationId == 0x46554348 && schema is >= 12 and <= FurinaDatabase.CurrentSchemaVersion &&
                string.Equals(quick, "ok", StringComparison.OrdinalIgnoreCase);
            return new(
                applicationId,
                schema,
                valid ? "ok" : "failed",
                valid,
                size,
                sha,
                tables);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return new(0, 0, "unavailable", false, size, sha, 0);
        }
    }

    public async Task<HostDatabaseValidation> ValidateFullDatabaseAsync(
        string sourcePath,
        string validationCopyPath,
        CancellationToken cancellationToken = default)
    {
        try
        {
            string? directory = Path.GetDirectoryName(validationCopyPath);
            if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
            File.Copy(sourcePath, validationCopyPath, overwrite: true);
            // The production file stays untouched: only this disposable copy is opened by the
            // full application Schema initializer/migrator.
            var database = new FurinaDatabase(new SqliteDatabaseOptions(validationCopyPath));
            try
            {
                await database.InitializeAsync(cancellationToken);
            }
            finally
            {
                await database.DisposeAsync();
            }

            return await ValidateDatabaseAsync(validationCopyPath, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return new(0, 0, "schema-incomplete", false, 0, string.Empty, 0);
        }
        finally
        {
            DeleteWithSidecars(validationCopyPath);
        }
    }

    private static void DeleteWithSidecars(string path)
    {
        foreach (string candidate in new[]
        {
            path,
            path + "-wal",
            path + "-shm",
            path + "-journal",
            path + ".initialize.lock"
        })
        {
            try
            {
                if (File.Exists(candidate)) File.Delete(candidate);
            }
            catch (Exception)
            {
            }
        }
    }

    public async Task<string> ComputeSha256Async(
        string path,
        CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(
            await SHA256.HashDataAsync(stream, cancellationToken));
    }

    public Task EnsureDirectoryAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(path);
        return Task.CompletedTask;
    }

    public Task BackupAsync(
        string sourcePath,
        string backupPath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var source = new SQLiteConnection(
            sourcePath,
            SQLiteOpenFlags.ReadOnly | SQLiteOpenFlags.FullMutex,
            storeDateTimeAsTicks: true);
        source.Backup(backupPath, "main");
        return Task.CompletedTask;
    }

    public async Task InitializeNewDatabaseAsync(
        string databasePath,
        CancellationToken cancellationToken = default)
    {
        string? directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var database = new FurinaDatabase(new SqliteDatabaseOptions(databasePath), databaseSession);
        try
        {
            await database.InitializeAsync(cancellationToken);
        }
        finally
        {
            await database.DisposeAsync();
        }
    }

    public async Task<HostAdoptionMarker?> ReadMarkerAsync(
        string markerPath,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(markerPath)) return null;
        try
        {
            string json = await File.ReadAllTextAsync(markerPath, cancellationToken);
            return JsonSerializer.Deserialize<HostAdoptionMarker>(json, JsonOptions);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public async Task WriteMarkerAsync(
        string markerPath,
        HostAdoptionMarker marker,
        CancellationToken cancellationToken = default)
    {
        string? directory = Path.GetDirectoryName(markerPath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        string temporary = markerPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await File.WriteAllTextAsync(
            temporary,
            JsonSerializer.Serialize(marker, JsonOptions),
            cancellationToken);
        File.Move(temporary, markerPath, overwrite: true);
    }

    public Task<bool> IsLegacyHostRunningAsync(
        CancellationToken cancellationToken = default)
    {
        // After the first successful probe, later MAUI launches cannot initialize while
        // this host still holds the shared sidecar. They must not invalidate an adoption.
        if (legacyCheckPassed && databaseSession.IsHeld) return Task.FromResult(false);

        if (legacySession is not null && !legacySession.TryAcquire()) return Task.FromResult(true);

        string[] knownNames =
        [
            "FurinaChronicle.App",
            "FurinaChronicle.App.Windows",
            "FurinaChronicle"
        ];
        try
        {
            foreach (Process process in Process.GetProcesses())
            {
                try
                {
                    if (process.Id == Environment.ProcessId) continue;
                    if (knownNames.Contains(
                        process.ProcessName,
                        StringComparer.OrdinalIgnoreCase))
                    {
                        legacySession?.Dispose();
                        return Task.FromResult(true);
                    }
                }
                catch (Exception)
                {
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
        catch (Exception)
        {
        }

        legacyCheckPassed = databaseSession.IsHeld;
        return Task.FromResult(false);
    }

    public void Dispose() => legacySession?.Dispose();
}
