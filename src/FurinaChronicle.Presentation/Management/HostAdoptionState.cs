// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using System.Text;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Management;

public sealed record HostDatabaseInfo(
    bool Exists,
    long SizeBytes,
    DateTimeOffset? LastWriteUtc);

public sealed record HostDatabaseValidation(
    int ApplicationId,
    int SchemaVersion,
    string QuickCheck,
    bool IsValid,
    long SizeBytes,
    string Sha256,
    int TableCount);

public sealed record HostAdoptionMarker(
    string MarkerVersion,
    string Status,
    DateTimeOffset CompletedAtUtc,
    string Version,
    string DatabaseFileName,
    string DatabasePathHash,
    long DatabaseSizeBytes,
    string DatabaseSha256,
    string? BackupFileName,
    string? BackupSha256,
    int ApplicationId,
    int SchemaVersion,
    string QuickCheck,
    int TableCount,
    string CredentialsPolicy,
    string ReceiptId,
    bool? FullSchemaValidated = null);

public sealed record HostAdoptionPaths(
    bool IsProduction,
    string DataRoot,
    string DatabasePath,
    string BackupsDirectory,
    string MarkerPath,
    string? PreviousDatabasePath = null);

public interface IHostAdoptionPort
{
    Task<HostDatabaseInfo> InspectDatabaseAsync(string databasePath, CancellationToken cancellationToken = default);

    Task InstallRelocatedDatabaseAsync(string backupPath, CancellationToken cancellationToken = default);

    Task<HostDatabaseValidation> ValidateDatabaseAsync(
        string databasePath,
        CancellationToken cancellationToken = default);

    Task<HostDatabaseValidation> ValidateFullDatabaseAsync(
        string sourcePath,
        string validationCopyPath,
        CancellationToken cancellationToken = default);

    Task<string> ComputeSha256Async(
        string path,
        CancellationToken cancellationToken = default);

    Task EnsureDirectoryAsync(string path, CancellationToken cancellationToken = default);

    Task BackupAsync(
        string sourcePath,
        string backupPath,
        CancellationToken cancellationToken = default);

    Task InitializeNewDatabaseAsync(string databasePath, CancellationToken cancellationToken = default);

    Task<HostAdoptionMarker?> ReadMarkerAsync(
        string markerPath,
        CancellationToken cancellationToken = default);

    Task WriteMarkerAsync(
        string markerPath,
        HostAdoptionMarker marker,
        CancellationToken cancellationToken = default);

    Task<bool> IsLegacyHostRunningAsync(CancellationToken cancellationToken = default);
}

public sealed record HostAdoptionSnapshot
{
    public HostAdoptionPaths Paths { get; init; } =
        new(false, string.Empty, string.Empty, string.Empty, string.Empty);
    public HostDatabaseInfo Database { get; init; } = new(false, 0, null);
    public string? RelocationSource { get; init; }
    public HostAdoptionMarker? Marker { get; init; }
    public bool LegacyHostRunning { get; init; }
    public bool DatabaseValid { get; init; }
    public bool IsAdopted { get; init; }
    public bool IsBusy { get; init; }
    public string Status { get; init; } = AppLanguage.Text("Checking for existing data…");
    public string? Error { get; init; }
    public bool RequiresAction => !IsAdopted;
    public bool CanInitialize => !Database.Exists && Error is null;
}

public sealed record HostAdoptionResult(bool Succeeded, string Message)
{
    public HostAdoptionMarker? Marker { get; init; }
}

// First-run adoption validates the selected source and a mandatory backup before
// permitting an in-place open or installing a copy at the configured data location.
public sealed class HostAdoptionState(
    IHostAdoptionPort port,
    HostAdoptionPaths paths,
    string version,
    TimeProvider timeProvider)
{
    public HostAdoptionSnapshot Snapshot { get; private set; } = new() { Paths = paths };

    public async Task EnterAsync(CancellationToken cancellationToken = default)
    {
        Set(Snapshot with
        {
            Paths = paths,
            IsBusy = true,
            Error = null,
            Status = AppLanguage.Text("Checking the data folder and its adoption status…")
        });
        try
        {
            HostDatabaseInfo database = await port.InspectDatabaseAsync(paths.DatabasePath, cancellationToken);
            string? relocationSource = null;
            if (!database.Exists && paths.PreviousDatabasePath is { } previousPath)
            {
                database = await port.InspectDatabaseAsync(previousPath, cancellationToken);
                if (database.Exists) relocationSource = previousPath;
            }
            HostAdoptionMarker? marker = await port.ReadMarkerAsync(
                paths.MarkerPath,
                cancellationToken);
            bool legacy = await port.IsLegacyHostRunningAsync(cancellationToken);
            bool valid = false;
            if (!legacy && marker is not null && database.Exists && relocationSource is null)
            {
                valid = (await port.ValidateDatabaseAsync(
                    paths.DatabasePath,
                    cancellationToken)).IsValid;
                if (valid && marker.FullSchemaValidated != true)
                {
                    // Markers written before the full-Schema validation fix must not be trusted
                    // just because PRAGMA values look valid. Validate a disposable copy before
                    // allowing startup; an old incomplete marker must fall back to adoption.
                    string validationDirectory = Path.GetDirectoryName(paths.MarkerPath) ??
                        paths.DataRoot;
                    valid = (await port.ValidateFullDatabaseAsync(
                        paths.DatabasePath,
                        Path.Combine(validationDirectory, "adoption-validation.db3"),
                        cancellationToken)).IsValid;
                }
            }

            bool adopted = marker is { Status: "Adopted" or "Initialized" } && database.Exists && valid;
            Set(new HostAdoptionSnapshot
            {
                Paths = paths,
                Database = database,
                RelocationSource = relocationSource,
                Marker = marker,
                LegacyHostRunning = legacy,
                DatabaseValid = valid,
                IsAdopted = adopted,
                Status = legacy
                    ? AppLanguage.Text("An older MAUI app may still be running. Close it before continuing.")
                    : adopted
                        ? AppLanguage.Text("WinUI already uses the existing furinachronicle.db3 database.")
                        : relocationSource is not null
                            ? AppLanguage.Text("Found older archives. Confirm copying them to the Documents folder.")
                            : database.Exists
                            ? AppLanguage.Text("Found an existing database. To use it in WinUI, confirm the read-only check, backup, and adoption marker.")
                            : AppLanguage.Text("No existing database was found. You can create an empty database.")
            });
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Set(Snapshot with
            {
                IsBusy = false,
                Error = LogSanitizer.Sanitize(exception.Message),
                Status = AppLanguage.Text("Could not check for existing data. The database was left untouched.")
            });
        }
    }

    public async Task<HostAdoptionResult> AdoptAsync(
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.LegacyHostRunning)
        {
            return Fail(AppLanguage.Text("An older MAUI app may still be running. Close it before continuing."));
        }

        if (Snapshot.IsAdopted && !force)
        {
            return new(true, AppLanguage.Text("WinUI already uses the existing data and retains the original adoption backup."))
            {
                Marker = Snapshot.Marker
            };
        }

        if (!Snapshot.Database.Exists)
        {
            return Fail(AppLanguage.Text("No existing database was found. Choose to initialize a new database."));
        }

        Set(Snapshot with
        {
            IsBusy = true,
            Error = null,
            Status = AppLanguage.Text("Validating the existing database in read-only mode…")
        });
        try
        {
            string? relocationSource = Snapshot.RelocationSource;
            string sourcePath = relocationSource ?? paths.DatabasePath;
            HostDatabaseValidation validation = await port.ValidateDatabaseAsync(
                sourcePath,
                cancellationToken);
            if (!validation.IsValid)
            {
                return Fail(AppLanguage.Text("The existing database failed read-only validation (application_id, schema, or quick_check). ") +
                    AppLanguage.Text("Setup kept the original database."));
            }

            await port.EnsureDirectoryAsync(paths.BackupsDirectory, cancellationToken);
            string backupName =
                $"{timeProvider.GetUtcNow():yyyyMMdd-HHmmss-fff}-" +
                $"{Guid.NewGuid().ToString("N")[..8]}-pre-adoption.db3";
            string backupPath = Path.Combine(paths.BackupsDirectory, backupName);
            Set(Snapshot with { Status = AppLanguage.Text("Creating the required backup before adoption…") });
            await port.BackupAsync(sourcePath, backupPath, cancellationToken);
            HostDatabaseValidation backup = await port.ValidateDatabaseAsync(
                backupPath,
                cancellationToken);
            if (!backup.IsValid)
            {
                return Fail(AppLanguage.Text("The pre-adoption backup did not pass validation. Setup kept the original database."));
            }

            Set(Snapshot with { Status = AppLanguage.Text("Validating a temporary copy against the full application schema…") });
            string validationDirectory = Path.GetDirectoryName(paths.MarkerPath) ??
                paths.DataRoot;
            string validationCopyPath = Path.Combine(
                validationDirectory,
                "adoption-validation.db3");
            HostDatabaseValidation fullValidation;
            try
            {
                fullValidation = await port.ValidateFullDatabaseAsync(
                    backupPath,
                    validationCopyPath,
                    cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                return Fail(
                    AppLanguage.Text("The database is incomplete or this version cannot open it. Setup kept the original database."));
            }

            if (!fullValidation.IsValid)
            {
                return Fail(
                    AppLanguage.Text("The database is incomplete or this version cannot open it. Setup kept the original database."));
            }

            if (relocationSource is not null)
            {
                Set(Snapshot with { Status = AppLanguage.Text("Copying archives to the Documents folder…") });
                await port.InstallRelocatedDatabaseAsync(backupPath, cancellationToken);
                validation = backup;
            }

            Set(Snapshot with { Status = AppLanguage.Text("Writing the adoption marker…") });
            HostAdoptionMarker marker = new(
                "ui6-host-adoption-v1",
                "Adopted",
                timeProvider.GetUtcNow(),
                version,
                Path.GetFileName(paths.DatabasePath),
                HashPath(paths.DatabasePath),
                validation.SizeBytes,
                validation.Sha256,
                backupName,
                backup.Sha256,
                validation.ApplicationId,
                validation.SchemaVersion,
                validation.QuickCheck,
                validation.TableCount,
                paths.PreviousDatabasePath is not null ? "PreserveLocal" : "Reauthorize",
                Guid.NewGuid().ToString("N"),
                FullSchemaValidated: true);
            await port.WriteMarkerAsync(paths.MarkerPath, marker, cancellationToken);
            Set(Snapshot with
            {
                IsBusy = false,
                Marker = marker,
                RelocationSource = null,
                DatabaseValid = true,
                IsAdopted = true,
                Status = AppLanguage.Text("Adoption completed. WinUI will use your existing database. The backup and adoption marker are ready.")
            });
            return new(
                true,
                AppLanguage.Text("Adoption completed. WinUI will use your existing database. The backup and adoption marker are ready."))
            {
                Marker = marker
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Fail(
                AppLanguage.Text("Adoption failed. The original database is still available. ") +
                AppLanguage.Format($"Reason: {LogSanitizer.Sanitize(exception.Message)}"));
        }
    }

    public async Task<HostAdoptionResult> InitializeAsync(
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.LegacyHostRunning)
        {
            return Fail(AppLanguage.Text("An older MAUI app may still be running. Close it before continuing."));
        }

        if (Snapshot.RelocationSource is not null || Snapshot.Database.Exists && !force)
        {
            return Fail(AppLanguage.Text("A database already exists. Choose to adopt existing data."));
        }

        Set(Snapshot with
        {
            IsBusy = true,
            Error = null,
            Status = AppLanguage.Text("Initializing a new empty database with the MAUI schema…")
        });
        try
        {
            if (paths.PreviousDatabasePath is { } previousPath &&
                (await port.InspectDatabaseAsync(previousPath, cancellationToken)).Exists &&
                !(await port.InspectDatabaseAsync(paths.DatabasePath, cancellationToken)).Exists)
            {
                return Fail(AppLanguage.Text("Found older archives. Confirm copying them to the Documents folder."));
            }

            await port.EnsureDirectoryAsync(
                Path.GetDirectoryName(paths.DatabasePath)!,
                cancellationToken);
            await port.InitializeNewDatabaseAsync(paths.DatabasePath, cancellationToken);
            HostDatabaseValidation validation = await port.ValidateDatabaseAsync(
                paths.DatabasePath,
                cancellationToken);
            if (!validation.IsValid)
            {
                return Fail(AppLanguage.Text("The new database failed validation. The adoption marker was not written."));
            }

            HostAdoptionMarker marker = new(
                "ui6-host-adoption-v1",
                "Initialized",
                timeProvider.GetUtcNow(),
                version,
                Path.GetFileName(paths.DatabasePath),
                HashPath(paths.DatabasePath),
                validation.SizeBytes,
                validation.Sha256,
                null,
                null,
                validation.ApplicationId,
                validation.SchemaVersion,
                validation.QuickCheck,
                validation.TableCount,
                paths.PreviousDatabasePath is not null ? "PreserveLocal" : "Reauthorize",
                Guid.NewGuid().ToString("N"),
                FullSchemaValidated: true);
            await port.WriteMarkerAsync(paths.MarkerPath, marker, cancellationToken);
            Set(Snapshot with
            {
                IsBusy = false,
                Database = new HostDatabaseInfo(
                    true,
                    validation.SizeBytes,
                    timeProvider.GetUtcNow()),
                Marker = marker,
                DatabaseValid = true,
                IsAdopted = true,
                Status = AppLanguage.Text("WinUI will use the new empty database.")
            });
            return new(
                true,
                AppLanguage.Text("The empty database and its adoption marker are ready."))
            {
                Marker = marker
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Fail(
                AppLanguage.Text("Could not initialize the new database. The adoption marker was not written. ") +
                AppLanguage.Format($"Reason: {LogSanitizer.Sanitize(exception.Message)}"));
        }
    }

    public string BuildRollbackText()
    {
        string backup = Snapshot.Marker?.BackupFileName ??
            AppLanguage.Text("the required pre-adoption backup in Backups");
        if (paths.PreviousDatabasePath is not null)
        {
            return AppLanguage.Text("The previous profile is kept as a copy. This version saves new records in the Documents folder.") +
                Environment.NewLine + AppLanguage.Format($"Backup: {backup}");
        }
        return AppLanguage.Text("Close WinUI before opening the same database in MAUI. MAUI will see data recorded after adoption. ") +
            AppLanguage.Text("To restore the database to its earlier state, close both apps and use the pre-adoption backup in Backups. ") +
            AppLanguage.Text("The backup contains only data from before adoption.") + Environment.NewLine +
            AppLanguage.Format($"Backup: {backup}. Sign in again or paste your SToken to restore access.");
    }

    public string CredentialsText =>
        paths.PreviousDatabasePath is not null
            ? AppLanguage.Text("Existing WinUI sign-ins stay in the Windows user profile.")
            : AppLanguage.Text("To use stored credentials in WinUI, sign in again or paste your SToken.");

    private HostAdoptionResult Fail(string message)
    {
        Set(Snapshot with
        {
            IsBusy = false,
            Error = message,
            Status = message
        });
        return new(false, message);
    }

    private static string HashPath(string path) =>
        Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(Path.GetDirectoryName(path) ?? path)));

    private void Set(HostAdoptionSnapshot snapshot) => Snapshot = snapshot;
}
