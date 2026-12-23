// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Infrastructure.Diagnostics;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Windows.Shell;

namespace FurinaChronicle.Windows.Composition;

// Startup gate for both host modes:
//  - explicit isolated root: writable guard + session lock + synthetic environment;
//  - production: acquire the shared database session before inspection and adoption;
//    open the database for writing only after a verified adoption marker.
// The production path is never opened before the user confirms adoption.
public sealed class WindowsStartupProbe(
    WindowsPaths paths,
    EnvironmentHolder holder,
    SessionLockManager sessionLock,
    SqliteDatabaseSession databaseSession,
    HostAdoptionState adoption,
    WindowsVersionInfo version) : IStartupProbe
{
    public async Task<StartupProbeResult> RunAsync(
        CancellationToken cancellationToken = default)
    {
        if (paths.ConfigurationError is { } configurationError)
        {
            return new(
                false,
                StartupFailureKind.DirectoryNotWritable,
                AppLanguage.Text("The data folder configuration is invalid."),
                configurationError);
        }

        if (paths.IsIsolated)
        {
            StartupProbeResult pathCheck = IsolatedStartupGuard.CheckAndPrepare(
                paths.DataRoot,
                WindowsPaths.PreviewDirectoryVariable);
            if (!pathCheck.Succeeded) return pathCheck;
        }
        else
        {
            try
            {
                if (!databaseSession.TryAcquire())
                {
                    return new(false, StartupFailureKind.SessionBusy, AppLanguage.Text("Another instance is using the database."),
                        AppLanguage.Text("Close the MAUI or WinUI app using this database and try again."));
                }
            }
            catch (UnauthorizedAccessException exception)
            {
                return new(false, StartupFailureKind.DirectoryNotWritable, AppLanguage.Text("Could not acquire the database session lock."),
                    AppLanguage.Format($"Windows denied access (0x{exception.HResult:X8}). Check the process permissions.\n") +
                    AppLanguage.Format($"Lock file: {databaseSession.DatabasePath}.initialize.lock"));
            }
            catch (IOException)
            {
                return new(false, StartupFailureKind.DirectoryNotWritable, AppLanguage.Text("The database folder is unavailable."),
                    AppLanguage.Text("Could not create the database session lock. Check the data folder."));
            }

            await adoption.EnterAsync(cancellationToken);
            if (adoption.Snapshot.LegacyHostRunning)
            {
                databaseSession.Dispose();
                return new(
                    false,
                    StartupFailureKind.SessionBusy,
                    AppLanguage.Text("The previous MAUI app may still be running."),
                    AppLanguage.Text("Close the older MAUI app before opening the same database with WinUI. No changes were saved."));
            }

            if (adoption.Snapshot.RequiresAction)
            {
                return new(
                    false,
                    StartupFailureKind.ProductionAdoptionRequired,
                    adoption.Snapshot.Status,
                    AppLanguage.Text("Confirm database adoption or initialization before the app opens or modifies the production database."))
                {
                    Warning = adoption.Snapshot.Error
                };
            }
        }

        SessionLockResult lockResult = await sessionLock.AcquireAsync(
            paths.SessionLockPath,
            version.Version,
            "WinUI",
            cancellationToken);
        if (!lockResult.Acquired)
        {
            return new(
                false,
                StartupFailureKind.SessionBusy,
                AppLanguage.Text("Another instance is using the data folder."),
                lockResult.Message);
        }

        string? lockWarning = lockResult.State == SessionLockState.RecoveredStale
            ? lockResult.Message
            : null;

        WindowsHostEnvironment environment;
        try
        {
            environment = await holder.GetOrCreateAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (UnauthorizedAccessException)
        {
            return new(
                false,
                StartupFailureKind.DirectoryNotWritable,
                AppLanguage.Text("The data folder is not writable."),
                AppLanguage.Text("Could not create the database structure in this folder. Check its permissions and try again."));
        }
        catch (IOException)
        {
            return new(
                false,
                StartupFailureKind.DatabaseOpenFailed,
                AppLanguage.Text("Could not create the database."),
                AppLanguage.Text("The folder may be in use or the path may be unavailable."));
        }
        catch (Exception)
        {
            return new(
                false,
                StartupFailureKind.Unknown,
                AppLanguage.Text("Could not initialize the database environment."),
                AppLanguage.Text("An unexpected error occurred while preparing the data environment. Try again."));
        }

        try
        {
            await environment.InitializeAsync(cancellationToken);
            return new(
                true,
                StartupFailureKind.None,
                paths.IsIsolated ? AppLanguage.Text("The isolated database is ready.") : AppLanguage.Text("The production database is ready."),
                AppLanguage.Format($"Database: {environment.DatabasePath}"))
            {
                Warning = lockWarning
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (FurinaDatabaseCompatibilityException exception)
        {
            return new(
                false,
                StartupFailureKind.SchemaIncompatible,
                AppLanguage.Text("The database version is incompatible."),
                AppLanguage.Format($"Found application_id 0x{exception.ActualApplicationId:X8} / schema ") +
                AppLanguage.Format($"{exception.ActualSchemaVersion}. This build supports 0x{exception.SupportedApplicationId:X8} / ") +
                AppLanguage.Format($"schema {exception.SupportedSchemaVersion}. The database is unchanged."));
        }
        catch (InvalidDataException)
        {
            return new(
                false,
                StartupFailureKind.DatabaseOpenFailed,
                AppLanguage.Text("The database structure is incomplete."),
                AppLanguage.Text("The database structure is incomplete or unsupported by this version. The original database is unchanged."));
        }
        catch (UnauthorizedAccessException)
        {
            return new(
                false,
                StartupFailureKind.DatabaseOpenFailed,
                AppLanguage.Text("Could not open the database."),
                AppLanguage.Text("Check permissions for the database and its folder, then try again."));
        }
        catch (IOException)
        {
            return new(
                false,
                StartupFailureKind.DatabaseOpenFailed,
                AppLanguage.Text("Could not open the database."),
                AppLanguage.Text("Another process may be using the database, or the database may be damaged. No data was changed."));
        }
        catch (Exception)
        {
            return new(
                false,
                StartupFailureKind.Unknown,
                AppLanguage.Text("Startup initialization failed."),
                AppLanguage.Text("An unexpected error interrupted startup. Your local records are unchanged. Try again."));
        }
    }
}
