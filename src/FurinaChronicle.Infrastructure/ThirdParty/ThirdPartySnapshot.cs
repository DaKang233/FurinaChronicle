// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.Infrastructure.ThirdParty;

// A private, per-user scratch area. A crash releases the exclusive lease, so a later
// importer can remove just the known database files without touching an active scan.
internal sealed class ThirdPartySnapshot : IDisposable
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "FurinaChronicle.ThirdParty");
    private readonly FileStream lease;
    private readonly string marker;
    public string DatabasePath { get; }

    internal ThirdPartySnapshot(string? directory = null)
    {
        directory ??= Root;
        var folder = Directory.CreateDirectory(directory);
        if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("临时目录不能是链接。");
        CleanAbandoned(directory);
        string prefix = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        marker = prefix + ".lease";
        lease = new FileStream(marker, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        DatabasePath = prefix + ".db";
    }

    internal static void CleanAbandoned(string? directory = null)
    {
        directory ??= Root;
        try
        {
            if (!Directory.Exists(directory) || File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint)) return;
            foreach (var path in Directory.EnumerateFiles(directory, "*.lease"))
            {
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out _)) continue;
                try
                {
                    if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) continue;
                    // A live lease denies this open. Once released, let its owner finish deleting
                    // the empty marker even when another reader is already checking it.
                    using (var guard = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete))
                    {
                        if (guard.Length != 0 || !DeleteDatabase(Path.ChangeExtension(path, ".db"))) continue;
                    }
                    File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool DeleteDatabase(string path)
    {
        bool removed = true;
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            try { File.Delete(path + suffix); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { removed = false; }
        }
        return removed;
    }

    public void Dispose()
    {
        bool removed;
        using (lease) removed = DeleteDatabase(DatabasePath);
        if (!removed) throw new InvalidDataException("临时副本被占用，请关闭占用后重新检测以清理副本。");
        File.Delete(marker);
    }
}
