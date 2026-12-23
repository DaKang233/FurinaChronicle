// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Management;

public sealed record SessionLockInfo(
    int ProcessId,
    DateTimeOffset StartedUtc,
    string MachineName,
    string Version,
    string HostKind);

public enum SessionLockState
{
    Acquired = 1,
    RecoveredStale = 2,
    HeldByOther = 3,
    Failed = 4,
    AlreadyHeld = 5
}

public sealed record SessionLockResult(
    SessionLockState State,
    SessionLockInfo? Existing,
    string Message)
{
    public bool Acquired => State is SessionLockState.Acquired or
        SessionLockState.RecoveredStale or SessionLockState.AlreadyHeld;
}

public interface IProcessIdentityPort
{
    int CurrentProcessId { get; }

    DateTimeOffset CurrentProcessStartedUtc { get; }

    string MachineName { get; }

    bool IsProcessAlive(int processId);

    DateTimeOffset? GetProcessStartedUtc(int processId);
}

// Exclusive single-writer lock for a host data directory. The file itself is the lock; metadata
// identifies the owner so a dead/stale owner can be taken over safely and a live owner is refused.
public sealed class SessionLockManager(IProcessIdentityPort process) : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private FileStream? stream;
    private SessionLockInfo? held;

    public SessionLockInfo? Held => held;

    public async Task<SessionLockResult> AcquireAsync(
        string lockPath,
        string version,
        string hostKind,
        CancellationToken cancellationToken = default)
    {
        if (stream is not null)
        {
            return new(SessionLockState.AlreadyHeld, held, AppLanguage.Text("This process already holds the data folder lock."));
        }

        string fullPath = Path.GetFullPath(lockPath);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        SessionLockInfo intended = new(
            process.CurrentProcessId,
            process.CurrentProcessStartedUtc,
            process.MachineName,
            version,
            hostKind);

        try
        {
            stream = new FileStream(
                fullPath,
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.Read,
                4096,
                FileOptions.Asynchronous);
        }
        catch (IOException)
        {
            SessionLockInfo? existing = await TryReadAsync(fullPath, cancellationToken);
            if (existing is not null && process.IsProcessAlive(existing.ProcessId))
            {
                DateTimeOffset? started = process.GetProcessStartedUtc(existing.ProcessId);
                bool sameProcess = started is null ||
                    Math.Abs((started.Value - existing.StartedUtc).TotalSeconds) < 2;
                if (sameProcess)
                {
                    return new(
                        SessionLockState.HeldByOther,
                        existing,
                        AppLanguage.Format($"Process {existing.ProcessId} ({existing.HostKind}) is using the data folder. ") +
                        AppLanguage.Text("Close that instance and try again."));
                }
            }

            return new(
                SessionLockState.HeldByOther,
                existing,
                AppLanguage.Text("Could not lock the data folder. Close other instances that may be using it."));
        }
        catch (Exception)
        {
            return new(
                SessionLockState.Failed,
                null,
                AppLanguage.Text("Could not create the data folder lock. Check folder permissions."));
        }

        SessionLockInfo? previous = await TryReadAsync(fullPath, cancellationToken);
        try
        {
            stream.SetLength(0);
            await JsonSerializer.SerializeAsync(stream, intended, JsonOptions, cancellationToken);
            await stream.FlushAsync(cancellationToken);
            stream.Position = 0;
            held = intended;
            bool stale = previous is not null;
            return new(
                stale ? SessionLockState.RecoveredStale : SessionLockState.Acquired,
                previous,
                stale
                    ? AppLanguage.Format($"Replaced a stale session.lock (previous PID {previous!.ProcessId} on {previous.MachineName}). ") +
                        AppLanguage.Text("This process now holds the lock.")
                    : AppLanguage.Text("Acquired the exclusive data folder lock."));
        }
        catch (Exception)
        {
            try
            {
                await stream.DisposeAsync();
            }
            catch (Exception)
            {
            }

            stream = null;
            return new(
                SessionLockState.Failed,
                previous,
                AppLanguage.Text("Could not write the data folder lock. Check folder permissions."));
        }
    }

    private static async Task<SessionLockInfo?> TryReadAsync(
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var input = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite);
            return await JsonSerializer.DeserializeAsync<SessionLockInfo>(
                input,
                JsonOptions,
                cancellationToken);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        FileStream? current = stream;
        stream = null;
        held = null;
        if (current is null) return;
        string path = current.Name;
        try
        {
            await current.DisposeAsync();
        }
        catch (Exception)
        {
        }

        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception)
        {
        }
    }
}
