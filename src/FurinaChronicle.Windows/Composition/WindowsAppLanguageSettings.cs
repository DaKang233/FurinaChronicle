// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Security;
using FurinaChronicle.Presentation.Localization;
using Microsoft.Win32;

namespace FurinaChronicle.Windows.Composition;

internal sealed class WindowsAppLanguageSettings
{
    private const string RegistryPath = @"Software\FurinaChronicle";
    private const string RegistryValue = "AppLanguage";
    private readonly string? profilePath;
    private readonly bool invalidProfile;

    public WindowsAppLanguageSettings(WindowsPaths paths)
    {
        if (paths.IsIsolated ||
            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(WindowsPaths.ProductionDirectoryVariable)))
        {
            profilePath = Path.Combine(paths.SettingsDirectory, AppLanguage.PreferenceName + ".txt");
            invalidProfile = paths.ConfigurationError is not null;
        }
    }

    public string? Read()
    {
        if (invalidProfile)
            return null;

        try
        {
            if (profilePath is not null)
                return File.Exists(profilePath) ? File.ReadAllText(profilePath).Trim() : null;

            using RegistryKey currentUser = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using RegistryKey? key = currentUser.OpenSubKey(RegistryPath);
            return key?.GetValue(RegistryValue, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
        {
            return null;
        }
    }

    public void Save(string preference)
    {
        if (invalidProfile)
            throw new IOException("The app language preference directory is unavailable.");

        if (profilePath is null)
        {
            using RegistryKey currentUser = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using RegistryKey key = currentUser.CreateSubKey(RegistryPath);
            key.SetValue(RegistryValue, preference, RegistryValueKind.String);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(profilePath)!);
        string temporary = profilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, preference);
            File.Move(temporary, profilePath, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
