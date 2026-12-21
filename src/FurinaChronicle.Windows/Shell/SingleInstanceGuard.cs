// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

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
    private RegisteredWaitHandle? listener;
    private volatile bool disposed;

    private SingleInstanceGuard(Mutex mutex, string name)
    {
        this.mutex = mutex;
        try
        {
            // An activation during startup stays signalled until the window subscribes.
            activation = new EventWaitHandle(false, EventResetMode.AutoReset, $"{name}.Activate.{Environment.ProcessId}");
        }
        catch (Exception ex) when (IsIpcError(ex))
        {
            // Keep the mutex even if activation is unavailable. Later launches show the fallback.
        }
    }

    public static SingleInstanceGuard? TryAcquire(string dataRoot)
    {
        string fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataRoot));
        string key = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(fullRoot.ToLowerInvariant())));
        string name = $@"Local\FurinaChronicle.WinUI.{key}";
        try
        {
            var mutex = new Mutex(initiallyOwned: true, name, out bool createdNew);
            if (createdNew) return new SingleInstanceGuard(mutex, name);

            mutex.Dispose();
            if (TryActivate(name)) return null;
        }
        catch (Exception ex) when (IsIpcError(ex))
        {
            // A previous version, a shutting-down owner or an inaccessible object can prevent activation.
        }

        _ = MessageBoxW(
            IntPtr.Zero,
            "无法打开正在使用当前数据目录的 FurinaChronicle 窗口。\n" +
            "请从系统托盘打开已有窗口，或待原程序退出后重试。本实例不会写入任何数据。",
            "FurinaChronicle",
            0x00000040);
        return null;
    }

    // Called on the UI thread. The callback runs on a worker and dispatches to the window.
    public void Listen(Action restore)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (activation is null) return;
        listener ??= ThreadPool.RegisterWaitForSingleObject(
            activation, (_, _) => { if (!disposed) restore(); }, null, Timeout.Infinite, executeOnlyOnce: false);
    }

    private static bool TryActivate(string name)
    {
        using Process current = Process.GetCurrentProcess();
        Process[] candidates = Process.GetProcessesByName(current.ProcessName);
        try
        {
            foreach (Process candidate in candidates)
            {
                if (!EventWaitHandle.TryOpenExisting($"{name}.Activate.{candidate.Id}", out var signal)) continue;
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
