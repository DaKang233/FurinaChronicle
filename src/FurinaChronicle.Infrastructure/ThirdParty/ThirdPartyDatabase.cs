// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using SQLite;

namespace FurinaChronicle.Infrastructure.ThirdParty;

public sealed record ThirdPartyFile(ThirdPartySource Source, string Path)
{
    public string Label => $"{ThirdPartyDatabase.Name(Source)}   ·   {System.IO.Path.GetFileName(Path)}";
}

public sealed record ThirdPartyScan(ThirdPartyFile File, IReadOnlyList<ThirdPartyGroup> Groups,
    IReadOnlyDictionary<string, int> Skipped);

public static class ThirdPartyDatabase
{
    private const long MaximumBytes = 2L * 1024 * 1024 * 1024;
    public static string Name(ThirdPartySource source) => source switch
    {
        ThirdPartySource.Hutao => "胡桃",
        ThirdPartySource.Starward => "Starward",
        ThirdPartySource.Fufu => "FufuLauncher",
        _ => throw new ArgumentOutOfRangeException(nameof(source))
    };

    public static IReadOnlyList<ThirdPartyFile> Detect()
    {
        ThirdPartySnapshot.CleanAbandoned();
        var result = new List<ThirdPartyFile>();
        foreach (var source in Enum.GetValues<ThirdPartySource>())
        {
            try
            {
                var files = source switch
                {
                    ThirdPartySource.Hutao => HutaoReader.DetectPaths(),
                    ThirdPartySource.Starward => StarwardReader.DetectPaths(),
                    _ => FufuReader.DetectPaths(),
                };
                result.AddRange(files.Where(File.Exists).Select(Path.GetFullPath)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Take(100).Select(path => new ThirdPartyFile(source, path)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
                System.Security.SecurityException or System.Text.Json.JsonException) { /* Manual selection stays available. */ }
        }
        return result;
    }

    public static Task<ThirdPartyScan> ScanAsync(ThirdPartyFile file, CancellationToken token = default) =>
        Task.Run(async () =>
        {
            token.ThrowIfCancellationRequested();
            string origin = Path.GetFullPath(file.Path);
            try
            {
                // No SQLite connection (including a read-only one) ever opens the original.
                using var snapshot = new ThirdPartySnapshot();
                using var db = await OpenSnapshotAsync(snapshot, origin, token);
                var output = new ThirdPartyBuffer(db, file.Source, DateTimeOffset.UtcNow);
                bool matched = file.Source switch
                {
                    ThirdPartySource.Hutao => await HutaoReader.ReadAsync(db, output, token),
                    ThirdPartySource.Starward => await StarwardReader.ReadAsync(db, output, token),
                    ThirdPartySource.Fufu => await FufuReader.ReadAsync(db, output, token),
                    _ => false
                };
                if (!matched) throw new InvalidDataException("未找到所选程序的记录表，请核对来源、文件和版本。");
                token.ThrowIfCancellationRequested();
                return new ThirdPartyScan(file, output.Groups.Where(g => Enum.GetValues<ThirdPartyDomain>()
                    .Any(d => g.Count(d) != 0)).ToArray(), output.Skipped);
            }
            catch (Exception error) when (error is SQLiteException or IOException or UnauthorizedAccessException)
            {
                throw new InvalidDataException("数据库无法安全读取。请退出来源程序，确认文件可读且未损坏后重试。");
            }
        }, token);

    internal static async Task<SQLiteConnection> OpenSnapshotAsync(
        ThirdPartySnapshot snapshot, string origin, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await SnapshotAsync(origin, snapshot.DatabasePath, token);
        token.ThrowIfCancellationRequested();
        var db = new SQLiteConnection(snapshot.DatabasePath, SQLiteOpenFlags.ReadOnly | SQLiteOpenFlags.FullMutex);
        try
        {
            db.Execute("PRAGMA trusted_schema = OFF");
            db.Execute("PRAGMA query_only = ON");
            db.Execute("PRAGMA temp_store = MEMORY");
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private static FileStream OpenSource(string path) => new(path, FileMode.Open, FileAccess.Read,
        FileShare.ReadWrite | FileShare.Delete, 131072, FileOptions.Asynchronous | FileOptions.SequentialScan);

    private static async Task SnapshotAsync(string origin, string copy, CancellationToken token)
    {
        const string busy = "读取期间来源库正在变化，请关闭来源程序后重试。";
        if (File.Exists(origin + "-journal")) throw new InvalidDataException(busy);
        bool hasWal = File.Exists(origin + "-wal");
        string[] parts = hasWal ? ["", "-wal"] : [""];
        foreach (var suffix in parts)
        {
            await using var input = OpenSource(origin + suffix);
            long length = input.Length;
            if (length > MaximumBytes) throw new InvalidDataException("数据库或 WAL 超过 2 GiB，请先整理来源库。");
            if (suffix == "")
            {
                var header = new byte[16];
                await input.ReadExactlyAsync(header, token);
                if (!header.AsSpan().SequenceEqual("SQLite format 3\0"u8))
                    throw new InvalidDataException("请选择未加密的 SQLite 数据库。");
                input.Position = 0;
            }
            await using var output = new FileStream(copy + suffix, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                131072, FileOptions.Asynchronous);
            var buffer = new byte[131072];
            while (length > 0)
            {
                int read = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(length, buffer.Length)), token);
                if (read == 0) throw new InvalidDataException(busy);
                await output.WriteAsync(buffer.AsMemory(0, read), token);
                length -= read;
            }
        }
        // A live checkpoint may rewrite the main database and remove or rotate the WAL.
        // Never replay a mixture of two revisions, or carry over a foreign shared-memory file.
        foreach (var suffix in parts)
        {
            await using var original = OpenSource(origin + suffix);
            await using var snapshot = File.OpenRead(copy + suffix);
            if (original.Length != snapshot.Length) throw new InvalidDataException(busy);
            byte[] baseline = await SHA256.HashDataAsync(snapshot, token);
            byte[] current = await SHA256.HashDataAsync(original, token);
            if (!baseline.SequenceEqual(current))
                throw new InvalidDataException(busy);
        }
        if (File.Exists(origin + "-journal") || hasWal != File.Exists(origin + "-wal"))
            throw new InvalidDataException(busy);
    }
}
