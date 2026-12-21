// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace FurinaChronicle.Infrastructure.ThirdParty;

public static partial class StarwardReader
{
    // Match Starward's AppConfig.CheckEnviroment without invoking its configuration
    // loader: that loader tests write permissions and may open or migrate the source.
    public static IEnumerable<string> DetectPaths()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddFolder(string? folder)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder) ||
                folder.StartsWith(@"\\", StringComparison.Ordinal)) return;
            string file = Path.Combine(folder, "StarwardDatabase.db");
            if (File.Exists(file)) candidates.Add(Path.GetFullPath(file));
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Starward", writable: false);
            AddFolder((key?.GetValue("UserDataFolder") as string)?.Trim());
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            // A portable installation need not register a data folder.
        }
        foreach (var location in new[] { Environment.SpecialFolder.LocalApplicationData,
                     Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.MyDocuments })
            AddFolder(Path.Combine(Environment.GetFolderPath(location), "Starward"));

        // The portable launcher keeps its application in a versioned child directory.
        foreach (Process app in Process.GetProcessesByName("Starward"))
        {
            using (app)
            {
                try
                {
                    if (app.MainModule?.FileName is not string executable ||
                        executable.StartsWith(@"\\", StringComparison.Ordinal) ||
                        Path.GetDirectoryName(executable) is not string folder)
                        continue;
                    AddFolder(folder);
                    if (Path.GetDirectoryName(folder) is not string parent) continue;
                    AddFolder(parent);
                    if (!File.Exists(Path.Combine(parent, "Starward.exe")) &&
                        !File.Exists(Path.Combine(parent, "version.ini"))) continue;
                    string config = Path.Combine(parent, "config.ini");
                    if (!File.Exists(config) || new FileInfo(config).Length > 65536) continue;
                    const string prefix = "UserDataFolder=";
                    string? path = File.ReadLines(config).FirstOrDefault(line =>
                        line.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..].Trim();
                    if (!string.IsNullOrWhiteSpace(path)) AddFolder(Path.GetFullPath(path, parent));
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or
                    UnauthorizedAccessException or IOException or ArgumentException or NotSupportedException)
                {
                    // Ignore installations that exited, are inaccessible or have a malformed config.
                }
            }
        }
        return candidates;
    }
}
