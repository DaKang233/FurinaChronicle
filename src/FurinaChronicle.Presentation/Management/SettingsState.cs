// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Services.History;

using static FurinaChronicle.Presentation.Localization.AppLanguage;

namespace FurinaChronicle.Presentation.Management;

public enum SettingsTheme
{
    FollowSystem = 0,
    Light = 1,
    Dark = 2
}

public interface ISettingsAppearanceStore
{
    Task<SettingsTheme> LoadThemeAsync(CancellationToken cancellationToken = default);

    Task SaveThemeAsync(SettingsTheme theme, CancellationToken cancellationToken = default);
}

public interface ISettingsStoragePort
{
    string DataRootPath { get; }

    string DatabasePath { get; }

    string CacheDirectoryPath { get; }

    long? GetDatabaseSizeBytes();

    long? GetCacheSizeBytes();

    Task ClearIconCacheAsync(CancellationToken cancellationToken = default);

    Task<string> ExportDiagnosticsAsync(
        string versionText,
        string phaseLabel,
        string commit,
        CancellationToken cancellationToken = default);
}

public interface ISettingsHistoryPort
{
    Task<IReadOnlyList<PlayerArchive>> GetArchivesAsync(CancellationToken cancellationToken = default);

    Task<int> GetUndoLimitAsync(Guid archiveId, CancellationToken cancellationToken = default);

    Task<UndoLimitChangeResult> SetUndoLimitAsync(
        Guid archiveId,
        int limit,
        CancellationToken cancellationToken = default);
}

public interface ISettingsApplicationPort
{
    string VersionText { get; }

    string PhaseLabel { get; }

    string Commit { get; }

    string LicenseText { get; }

    string ThirdPartyNoticesText { get; }
}

public sealed record SettingsSnapshot
{
    public SettingsTheme Theme { get; init; } = SettingsTheme.FollowSystem;
    public IReadOnlyList<PlayerArchive> Archives { get; init; } = [];
    public Guid? SelectedArchiveId { get; init; }
    public int UndoLimit { get; init; }
    public string DataRootPath { get; init; } = string.Empty;
    public string DatabasePath { get; init; } = string.Empty;
    public string CacheDirectoryPath { get; init; } = string.Empty;
    public long? DatabaseSizeBytes { get; init; }
    public long? CacheSizeBytes { get; init; }
    public string VersionText { get; init; } = string.Empty;
    public string PhaseLabel { get; init; } = string.Empty;
    public string Commit { get; init; } = string.Empty;
    public bool IsBusy { get; init; }
    public string Status { get; init; } = Text("Settings not loaded");
    public string? Error { get; init; }

    public PlayerArchive? SelectedArchive =>
        Archives.FirstOrDefault(archive => archive.Id == SelectedArchiveId);

    public string ThemeLabel => Theme switch
    {
        SettingsTheme.Light => Text("Light"),
        SettingsTheme.Dark => Text("Dark"),
        _ => Text("System default")
    };

    public string DatabaseSizeText => FormatSize(DatabaseSizeBytes);

    public string CacheSizeText => FormatSize(CacheSizeBytes);

    private static string FormatSize(long? bytes) => bytes switch
    {
        null => Text("Unknown"),
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
        _ => $"{bytes / (1024.0 * 1024.0):F1} MB"
    };
}

public sealed record SettingsActionResult(bool Succeeded, string Message);

// Settings page state. Appearance is persisted through the host port (isolated settings file);
// undo retention uses the same operation-history service as the history page, so both pages show
// one source of truth. Storage actions only touch caches for the isolated preview environment.
public sealed class SettingsState(
    ISettingsAppearanceStore appearance,
    ISettingsStoragePort storage,
    ISettingsHistoryPort history,
    ISettingsApplicationPort application)
{
    private Guid? preferredArchiveId;

    public SettingsSnapshot Snapshot { get; private set; } = new();

    public string LicenseText => application.LicenseText;

    public string ThirdPartyNoticesText => application.ThirdPartyNoticesText;

    public Task EnterAsync(CancellationToken cancellationToken = default) =>
        ReloadAsync(Text("Settings loaded."), cancellationToken);

    public async Task<SettingsActionResult> SetThemeAsync(
        SettingsTheme theme,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(theme))
        {
            return new(false, Text("Unsupported appearance setting."));
        }

        try
        {
            await appearance.SaveThemeAsync(theme, cancellationToken);
            Set(Snapshot with
            {
                Theme = theme,
                Status = Format($"Appearance changed to {new SettingsSnapshot { Theme = theme }.ThemeLabel}."),
                Error = null
            });
            return new(true, Snapshot.Status);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            string message = ManagementTexts.DescribeOperationFailure(exception);
            Set(Snapshot with { Error = message });
            return new(false, message);
        }
    }

    public Task SelectArchiveAsync(Guid archiveId, CancellationToken cancellationToken = default)
    {
        preferredArchiveId = archiveId;
        return ReloadAsync(null, cancellationToken);
    }

    public async Task<SettingsActionResult> SetUndoLimitAsync(
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.SelectedArchiveId is not Guid archiveId)
        {
            return new(false, Text("Select an archive first."));
        }

        if (limit is < 0 or > 1000)
        {
            string message = Text("Enter a whole number from 0 to 1,000 for the undo limit.");
            Set(Snapshot with { Error = message });
            return new(false, message);
        }

        try
        {
            UndoLimitChangeResult result = await history.SetUndoLimitAsync(
                archiveId,
                limit,
                cancellationToken);
            Set(Snapshot with
            {
                UndoLimit = result.CurrentLimit,
                Status = result.EvictedChangeSetIds.Count == 0
                    ? Format($"Undo limit set to {result.CurrentLimit}.")
                    : Format($"Undo limit set to {result.CurrentLimit}. Removed {result.EvictedChangeSetIds.Count} older undo entries."),
                Error = null
            });
            return new(true, Snapshot.Status);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            string message = ManagementTexts.DescribeOperationFailure(exception);
            Set(Snapshot with { Error = message });
            return new(false, message);
        }
    }

    public async Task<SettingsActionResult> ClearIconCacheAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            await storage.ClearIconCacheAsync(cancellationToken);
            RefreshStorage();
            Set(Snapshot with
            {
                Status = Text("Cleared the icon cache."),
                Error = null
            });
            return new(true, Snapshot.Status);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            string message = ManagementTexts.DescribeOperationFailure(exception);
            Set(Snapshot with { Error = message });
            return new(false, message);
        }
    }

    public async Task<SettingsActionResult> ExportDiagnosticsAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            string fileName = await storage.ExportDiagnosticsAsync(
                Snapshot.VersionText,
                Snapshot.PhaseLabel,
                Snapshot.Commit,
                cancellationToken);
            string message = Format($"Diagnostics exported to {fileName}. Gacha records, credentials, and full user paths are excluded.");
            Set(Snapshot with { Status = message, Error = null });
            return new(true, message);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            string message = ManagementTexts.DescribeOperationFailure(exception);
            Set(Snapshot with { Error = message });
            return new(false, message);
        }
    }

    private async Task ReloadAsync(string? operationStatus, CancellationToken cancellationToken)
    {
        Set(Snapshot with { IsBusy = true, Status = Text("Loading settings…"), Error = null });
        try
        {
            SettingsTheme theme = await appearance.LoadThemeAsync(cancellationToken);
            IReadOnlyList<PlayerArchive> archives = await history.GetArchivesAsync(cancellationToken);
            Guid? archiveId = preferredArchiveId is Guid preferred &&
                archives.Any(archive => archive.Id == preferred)
                ? preferred
                : archives.FirstOrDefault()?.Id;
            preferredArchiveId = archiveId;
            int undoLimit = archiveId is Guid selected
                ? await history.GetUndoLimitAsync(selected, cancellationToken)
                : 0;
            long? databaseSize = storage.GetDatabaseSizeBytes();
            long? cacheSize = storage.GetCacheSizeBytes();
            Set(new SettingsSnapshot
            {
                Theme = theme,
                Archives = archives,
                SelectedArchiveId = archiveId,
                UndoLimit = undoLimit,
                DataRootPath = storage.DataRootPath,
                DatabasePath = storage.DatabasePath,
                CacheDirectoryPath = storage.CacheDirectoryPath,
                DatabaseSizeBytes = databaseSize,
                CacheSizeBytes = cacheSize,
                VersionText = application.VersionText,
                PhaseLabel = application.PhaseLabel,
                Commit = application.Commit,
                Status = operationStatus ??
                    Text("Settings loaded.")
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
                Status = Text("Couldn't load settings."),
                Error = ManagementTexts.DescribeOperationFailure(exception)
            });
        }
    }

    private void RefreshStorage()
    {
        Set(Snapshot with
        {
            DatabaseSizeBytes = storage.GetDatabaseSizeBytes(),
            CacheSizeBytes = storage.GetCacheSizeBytes()
        });
    }

    private void Set(SettingsSnapshot snapshot) => Snapshot = snapshot;
}
