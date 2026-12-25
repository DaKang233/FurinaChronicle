// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FurinaChronicle.Windows.FileFlowValidation;

internal sealed class ValidationPaths
{
    public const string RunVariable = "FURINA_PHASE8C6_WINUI_RUN";
    public const string RootName = "FurinaChronicle.Phase8C6.WinUI";
    private const FileAttributes RejectedAttributes =
        FileAttributes.ReparsePoint | FileAttributes.Device | FileAttributes.Offline;

    public ValidationPaths(string localAppData, string? run)
    {
        if (!Guid.TryParseExact(run, "D", out Guid id) || id == Guid.Empty)
        {
            throw new InvalidOperationException($"Set {RunVariable} to a nonempty GUID (D format).");
        }
        if (!Path.IsPathFullyQualified(localAppData) ||
            (OperatingSystem.IsWindows() && (localAppData.Length < 3 || localAppData[1] != ':' ||
                localAppData.AsSpan(2).Contains(':'))))
        {
            throw new IOException("The LocalAppData directory is not available.");
        }
        string local = Path.GetFullPath(localAppData);
        string volume = Path.GetPathRoot(local)!;
        if (OperatingSystem.IsWindows() &&
            (volume.Length != 3 || volume[1] != ':' || new DriveInfo(volume).DriveType != DriveType.Fixed))
        {
            throw new IOException("Validation requires a fixed local drive.");
        }
        Root = Path.Combine(local, RootName, id.ToString("D"));
    }

    public string Root { get; }
    public string Exchange => Path.Combine(Root, "exchange");
    private string Runtime => Path.Combine(Root, "runtime");
    public string Database => Path.Combine(Runtime, "phase8c6-winui-validation.db3");
    public string Scratch => Path.Combine(Runtime, "scratch");
    public string RestoreScratch => Path.Combine(Scratch, "transaction-state");
    public string Logs => Path.Combine(Runtime, "logs");

    public void Prepare()
    {
        RequireDirectory(Runtime, create: true);
        foreach (string suffix in new[] { "", "-wal", "-shm", "-journal", ".initialize.lock" })
        {
            if (ReadAttributes(Database + suffix) is { } flags && flags.HasFlag(FileAttributes.Directory))
            {
                throw new IOException("A validation database file or sidecar is a directory.");
            }
        }
        ValidateRuntimeTree(Runtime);
        RequireDirectory(Exchange, create: true);
        RequireDirectory(Scratch, create: true);
        RequireDirectory(Logs, create: true);
    }

    // Check the returned path without opening/creating a target outside the dedicated exchange.
    public string ValidateExchangePath(string path, bool mustExist) =>
        ValidateFileIn(path, Exchange, mustExist);

    public string ValidateStagedExport(string path, bool mustExist) =>
        ValidateFileIn(path, Scratch, mustExist);

    private static string ValidateFileIn(string path, string directory, bool mustExist)
    {
        const string message = "Choose a regular .fca file directly in the validation exchange directory.";
        // Require the same canonical directory string returned by the local picker; do not
        // resolve arbitrary paths, alternate streams, device namespaces, or nested folders.
        if (!Path.IsPathFullyQualified(path) ||
            !string.Equals(Path.GetDirectoryName(path), directory, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException(message);
        }
        string name = Path.GetFileName(path);
        if (!name.EndsWith(".fca", StringComparison.OrdinalIgnoreCase) ||
            name.Length <= 4 || !char.IsAsciiLetterOrDigit(name[0]) ||
            !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') ||
            IsDeviceName(name.Split('.')[0]))
        {
            throw new IOException(message);
        }
        RequireDirectory(directory, create: false);
        string canonical = Path.Combine(directory, name);
        if (!string.Equals(canonical, path, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException(message);
        }
        FileAttributes? attributes = ReadAttributes(canonical);
        if (attributes is { } flags)
        {
            ValidateRegularFile(canonical, flags);
        }
        else if (mustExist)
        {
            throw new FileNotFoundException(message);
        }
        return canonical;
    }

    private static bool IsDeviceName(string name) => name.ToUpperInvariant() switch
    {
        "CON" or "PRN" or "AUX" or "NUL" => true,
        var s when s.Length == 4 && (s.StartsWith("COM", StringComparison.Ordinal) ||
            s.StartsWith("LPT", StringComparison.Ordinal)) && char.IsAsciiDigit(s[3]) => true,
        _ => false
    };

    private static void RequireDirectory(string path, bool create)
    {
        string? parent = Path.GetDirectoryName(path);
        if (parent is not null) RequireDirectory(parent, create);
        FileAttributes? flags = ReadAttributes(path);
        if (flags is null && create && parent is not null)
        {
            Directory.CreateDirectory(path);
            flags = File.GetAttributes(path);
        }
        if (flags is not { } attributes || !attributes.HasFlag(FileAttributes.Directory) ||
            (attributes & RejectedAttributes) != 0)
        {
            throw new IOException("Validation requires ordinary local directories without links or placeholders.");
        }
    }

    private static void ValidateRuntimeTree(string directory)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
        {
            FileAttributes attributes = File.GetAttributes(entry);
            if ((attributes & RejectedAttributes) != 0)
            {
                throw new IOException("Validation runtime must not contain links or placeholders.");
            }
            if (attributes.HasFlag(FileAttributes.Directory)) ValidateRuntimeTree(entry);
            else ValidateRegularFile(entry, attributes);
        }
    }

    private static void ValidateRegularFile(string path, FileAttributes attributes)
    {
        if ((attributes & (RejectedAttributes | FileAttributes.Directory)) != 0)
        {
            throw new IOException("Validation requires a regular local file without links or placeholders.");
        }
        if (!OperatingSystem.IsWindows()) return;
        using SafeFileHandle file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (!GetFileInformationByHandle(file, out FileInformation info) || info.LinkCount != 1)
        {
            throw new IOException("Validation requires a file with exactly one directory entry.");
        }
    }

    private static FileAttributes? ReadAttributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation info);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerial;
        public uint SizeHigh;
        public uint SizeLow;
        public uint LinkCount;
        public uint IndexHigh;
        public uint IndexLow;
    }
}
