// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace FurinaChronicle.Windows.Shell;

// The mutex protects the data root before SQLite starts. Activation is optional and never grants
// a second instance permission to open the database.
public sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex mutex;
    private readonly EventWaitHandle? activation;
    private readonly EventWaitHandle? importActivation;
    private RegisteredWaitHandle? listener;
    private RegisteredWaitHandle? importListener;
    private volatile bool disposed;

    private SingleInstanceGuard(Mutex mutex, string name)
    {
        this.mutex = mutex;
        try
        {
            // An activation during startup stays signalled until the window subscribes.
            activation = new EventWaitHandle(false, EventResetMode.AutoReset, $"{name}.Activate.{Environment.ProcessId}");
            importActivation = new EventWaitHandle(false, EventResetMode.AutoReset, $"{name}.Import.{Environment.ProcessId}");
        }
        catch (Exception ex) when (IsIpcError(ex))
        {
            // Keep the mutex even if activation is unavailable. Later launches show the fallback.
        }
    }

    private static string GetInstanceName(string dataRoot)
    {
        string fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataRoot));
        string key = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(fullRoot.ToLowerInvariant())));
        return $@"Local\FurinaChronicle.WinUI.{key}";
    }

    internal static bool TryRestoreOpenWindow(string dataRoot)
    {
        try { return TryActivate(GetInstanceName(dataRoot), import: false); }
        catch (Exception ex) when (IsIpcError(ex)) { return false; }
    }

    public static SingleInstanceGuard? TryAcquire(string dataRoot, bool import = false)
    {
        string name = GetInstanceName(dataRoot);
        try
        {
            var mutex = new Mutex(initiallyOwned: true, name, out bool createdNew);
            if (createdNew) return new SingleInstanceGuard(mutex, name);

            mutex.Dispose();
            if (TryActivate(name, import)) return null;
        }
        catch (Exception ex) when (IsIpcError(ex))
        {
            // A previous version, a shutting-down owner or an inaccessible object can prevent activation.
        }

        _ = MessageBoxW(
            IntPtr.Zero,
            AppLanguage.Text("Could not open the FurinaChronicle window using this data folder.\n") +
            AppLanguage.Text("Open the existing window from the system tray or try again after the other instance exits."),
            "FurinaChronicle",
            0x00000040);
        return null;
    }

    // Called on the UI thread. The callback runs on a worker and dispatches to the window.
    public void Listen(Action restore, Action openImporter)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (activation is null) return;
        listener ??= ThreadPool.RegisterWaitForSingleObject(
            activation, (_, _) => { if (!disposed) restore(); }, null, Timeout.Infinite, executeOnlyOnce: false);
        if (importActivation is not null)
            importListener ??= ThreadPool.RegisterWaitForSingleObject(
                importActivation, (_, _) => { if (!disposed) openImporter(); }, null, Timeout.Infinite, false);
    }

    private static bool TryActivate(string name, bool import)
    {
        Process[] candidates = [.. Process.GetProcessesByName("FurinaChronicle.Windows"),
            .. Process.GetProcessesByName("FurinaChronicle.Importer")];
        string command = import ? "Import" : "Activate";
        try
        {
            foreach (Process candidate in candidates)
            {
                if (!EventWaitHandle.TryOpenExisting($"{name}.{command}.{candidate.Id}", out var signal)) continue;
                using (signal)
                {
                    if (candidate.HasExited) continue;
                    // Only the process serving this data root may take the foreground.
                    _ = AllowSetForegroundWindow(candidate.Id);
                    return signal.Set() && !candidate.HasExited;
                }
            }
            return false;
        }
        finally
        {
            foreach (Process candidate in candidates) candidate.Dispose();
        }
    }

    private static bool IsIpcError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException
            or Win32Exception or InvalidOperationException;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        listener?.Unregister(null);
        importListener?.Unregister(null);
        importActivation?.Dispose();
        activation?.Dispose();
        try
        {
            mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
        }
        mutex.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MessageBoxW(
        IntPtr hWnd,
        string text,
        string caption,
        uint type);
}
