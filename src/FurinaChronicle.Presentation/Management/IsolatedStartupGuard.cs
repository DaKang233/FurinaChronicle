// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Management;

// Pure path pre-flight for the isolated preview root. It must run before the database object is
// constructed: FurinaDatabase creates its parent directory in its constructor, and an unprevented
// IOException there (for example when FURINA_UI1_DIRECTORY points at an existing file) escapes
// the WinUI launch path and terminates the process before the startup page can render.
public static class IsolatedStartupGuard
{
    public static StartupProbeResult CheckAndPrepare(
        string rootDirectory,
        string directoryVariableName)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
        {
            return new(
                false,
                StartupFailureKind.DirectoryNotWritable,
                AppLanguage.Text("The isolated data folder is unavailable."),
                AppLanguage.Format($"Set {directoryVariableName} to a writable folder."));
        }

        if (File.Exists(rootDirectory))
        {
            return new(
                false,
                StartupFailureKind.DirectoryNotWritable,
                AppLanguage.Text("The isolated data folder is not writable."),
                AppLanguage.Format($"{directoryVariableName} points to a file, '{rootDirectory}'. ") +
                AppLanguage.Text("Choose a writable folder."));
        }

        try
        {
            Directory.CreateDirectory(rootDirectory);
            string probePath = Path.Combine(
                rootDirectory,
                $".ui4-write-probe-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probePath, "ok");
            File.Delete(probePath);
            return new(true, StartupFailureKind.None, AppLanguage.Text("The isolated data folder is writable."), null);
        }
        catch (UnauthorizedAccessException)
        {
            return new(
                false,
                StartupFailureKind.DirectoryNotWritable,
                AppLanguage.Text("The isolated data folder is not writable."),
                AppLanguage.Format($"Could not write to '{rootDirectory}'. Check access to {directoryVariableName}."));
        }
        catch (IOException)
        {
            return new(
                false,
                StartupFailureKind.DirectoryNotWritable,
                AppLanguage.Text("Could not access the isolated data folder or its drive."),
                AppLanguage.Format($"Could not write to '{rootDirectory}'. Check {directoryVariableName} and the drive."));
        }
        catch (Exception)
        {
            return new(
                false,
                StartupFailureKind.Unknown,
                AppLanguage.Text("The isolated data folder failed validation."),
                AppLanguage.Format($"Could not verify '{rootDirectory}'. Check the path and try again."));
        }
    }
}
