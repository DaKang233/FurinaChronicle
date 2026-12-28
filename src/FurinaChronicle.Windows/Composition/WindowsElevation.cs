// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace FurinaChronicle.Windows.Composition;

internal static class WindowsElevation
{
    private const string Marker = "--fc-elevated";

    public static bool RelaunchOrStop(WindowsPaths paths, Func<string, bool> tryRestore)
    {
        using var identity = WindowsIdentity.GetCurrent();
        string ProfileKey() => Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{identity.User?.Value}\n{Path.TrimEndingDirectorySeparator(paths.DataRoot).ToLowerInvariant()}")));

        // UAC can change the user or environment. Never silently open a different profile.
        if (Environment.GetCommandLineArgs() is [_, Marker, var expected])
            return expected != ProfileKey();
        if (paths.ConfigurationError is not null || !new WindowsTraySettings(paths).RunAsAdministrator ||
            new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator) ||
            Environment.ProcessPath is not { } exe ||
            !Path.GetFileName(exe).Equals("FurinaChronicle.Windows.exe", StringComparison.OrdinalIgnoreCase))
            return false;

        if (tryRestore(paths.DataRoot)) return true;
        try
        {
            using var child = Process.Start(new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory,
                Verb = "runas",
                ArgumentList = { Marker, ProfileKey() },
            });
            return child is not null;
        }
        catch (Win32Exception) { return false; }
    }
}
