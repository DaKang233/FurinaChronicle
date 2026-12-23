// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Management;

public enum StartupFailureKind
{
    None = 0,
    DirectoryNotWritable = 1,
    DatabaseOpenFailed = 2,
    SchemaIncompatible = 3,
    Unknown = 4,
    SessionBusy = 5,
    ProductionAdoptionRequired = 6
}

public sealed record StartupProbeResult(
    bool Succeeded,
    StartupFailureKind FailureKind,
    string Status,
    string? Detail)
{
    public string? Warning { get; init; }
}

// Platform hosts implement this probe. The isolated WinUI host checks the writable preview
// directory and opens/validates the isolated SQLite database; it never discovers production
// paths or credentials.
public interface IStartupProbe
{
    Task<StartupProbeResult> RunAsync(CancellationToken cancellationToken = default);
}

public sealed record StartupSnapshot(
    bool IsReady,
    bool IsBusy,
    StartupFailureKind FailureKind,
    string Status,
    string? Detail,
    bool CanRetry)
{
    public string? Warning { get; init; }

    public bool HasFailed => !IsReady && !IsBusy && FailureKind != StartupFailureKind.None;

    public string FailureKindLabel => FailureKind switch
    {
        StartupFailureKind.DirectoryNotWritable => AppLanguage.Text("Data directory is not writable"),
        StartupFailureKind.DatabaseOpenFailed => AppLanguage.Text("Couldn't open the isolated database"),
        StartupFailureKind.SchemaIncompatible => AppLanguage.Text("Incompatible database version"),
        StartupFailureKind.Unknown => AppLanguage.Text("Unknown startup error"),
        StartupFailureKind.SessionBusy => AppLanguage.Text("Data directory is in use"),
        StartupFailureKind.ProductionAdoptionRequired => AppLanguage.Text("Existing data needs to be adopted"),
        _ => AppLanguage.Text("Ready")
    };
}

// Startup is a state machine: initialize, classify failures, allow explicit retry. Metadata or
// network failures are intentionally absent from this gate so local pages stay usable offline.
public sealed class StartupState(IStartupProbe probe)
{
    public StartupSnapshot Snapshot { get; private set; } =
        new(false, false, StartupFailureKind.None, AppLanguage.Text("Preparing the isolated database…"), null, false);

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        Snapshot = Snapshot with
        {
            IsBusy = true,
            IsReady = false,
            FailureKind = StartupFailureKind.None,
            Status = AppLanguage.Text("Checking the data directory and opening the isolated database…"),
            Detail = null,
            CanRetry = false
        };
        try
        {
            StartupProbeResult result = await probe.RunAsync(cancellationToken);
            Snapshot = new StartupSnapshot(
                result.Succeeded,
                false,
                result.FailureKind,
                result.Status,
                result.Detail,
                !result.Succeeded)
            {
                Warning = result.Warning
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            Snapshot = new StartupSnapshot(
                false,
                false,
                StartupFailureKind.Unknown,
                AppLanguage.Text("Startup could not complete."),
                AppLanguage.Text("Initialization failed. Try again."),
                true);
        }
    }
}
