// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.Services.Archives.Portable;

public static class ArchiveVersionDispatcher
{
    public static ArchiveFormatVersion RequireSupportedArchive(
        string version)
    {
        ArchiveFormatVersion parsed;
        try
        {
            parsed = ArchiveFormatVersion.Parse(version);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException)
        {
            throw new ArchivePackageException(
                ArchivePackageErrorCode.UnsupportedVersion,
                "The Archive format version is invalid.",
                innerException: exception);
        }

        if (version is not ("1.0" or "1.1" or "1.2" or "1.3" or "1.4" or "1.5"))
        {
            throw new ArchivePackageException(
                ArchivePackageErrorCode.UnsupportedVersion,
                $"Archive version {parsed} is not supported.");
        }

        return parsed;
    }

    // Archive 1.0 has no diary scope. Keep this distinction all the way through
    // planning and apply, even when both versions stage zero diary months.
    public static bool IncludesTravelersDiary(string version) =>
        RequireSupportedArchive(version).Minor >= 1;

    public static bool IncludesAchievements(string version) =>
        RequireSupportedArchive(version).Minor >= 2;

    public static bool IncludesOdes(string version) =>
        RequireSupportedArchive(version).Minor >= 3;

    public static bool IncludesBagSnapshots(string version) =>
        RequireSupportedArchive(version).Minor >= 4;

    public static bool IncludesInventory(string version) =>
        RequireSupportedArchive(version).Minor >= 5;

    public static string BagDatasetVersion(string archiveVersion) =>
        IncludesInventory(archiveVersion) ? "1.1" : "1.0";

    public static string GachaHistoryVersion(string archiveVersion) =>
        IncludesOdes(archiveVersion) ? "1.1" : "1.0";

    public static bool IsKnownDataset(
        string format,
        string version) =>
        (format, version) switch
        {
            ("furina-archive-catalog", "1.0") => true,
            ("uigf", "v4.2") => true,
            ("furina-archive-gacha-history", "1.0" or "1.1") => true,
            ("furina-achievements", "1.0") => true,
            ("furina-bag-snapshots", "1.0" or "1.1") => true,
            ("furina-travelers-diary", "1.0" or "1.1") => true,
            ("furina-domain-history", "1.0" or "1.1" or "1.2" or "1.3" or "1.4" or "1.5" or "1.6") => true,
            ("furina-portable-settings", "1.0") => true,
            _ => false,
        };
}
