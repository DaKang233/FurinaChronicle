// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.Infrastructure.Archives.Portable;

internal static class ArchiveBagCodec
{
    internal const string Path = "datasets/bag-snapshots.v1.ndjson";
    internal const string Kind = "bag-snapshots";
    internal const string Format = "furina-bag-snapshots";
    private const int HeaderBytes = 16 * 1024;
    private const int MaximumPackBytes = 32 * 1024 * 1024;
    private const int PageLength = 64;
    private static readonly byte[] NewLine = [(byte)'\n'];

    internal static ArchiveDatasetDescriptor? ResolveDataset(ArchiveManifest manifest)
    {
        var matches = manifest.Datasets.Where(d => d.DatasetReference == Kind || d.Kind == Kind ||
            d.Format == Format || d.Paths.Contains(Path, StringComparer.Ordinal)).ToArray();
        if (!ArchiveVersionDispatcher.IncludesBagSnapshots(manifest.FormatVersion))
        {
            if (matches.Length != 0) throw Failure("A pre-1.4 Archive cannot contain bag snapshots.",
                ArchivePackageErrorCode.UnsupportedVersion);
            return null;
        }
        if (matches.Length != 1) throw Failure("The archive must declare one bag snapshots dataset.");
        var dataset = matches[0];
        if (dataset.FormatVersion != ArchiveVersionDispatcher.BagDatasetVersion(manifest.FormatVersion))
            throw Failure("Unsupported bag dataset version.", ArchivePackageErrorCode.UnsupportedVersion);
        if (!dataset.Required || dataset.DatasetReference != Kind || dataset.Kind != Kind || dataset.Format != Format ||
            dataset.Paths is not [Path] || dataset.RecordCounts.Count != 1 ||
            !dataset.RecordCounts.TryGetValue("snapshots", out var count) || count < 0)
            throw Failure("Invalid bag snapshots dataset descriptor.");
        return dataset;
    }

    internal static async Task<long> WriteAsync(Stream output, IArchiveExportSnapshot snapshot,
        ArchivePortableLimits limits, CancellationToken token)
    {
        var owners = ArchiveAccountLines.Owners(snapshot.Catalog);
        var json = Context(limits);
        long size = 0, count = 0;
        foreach (var archive in snapshot.Catalog.Archives)
        foreach (var account in archive.Accounts)
        {
            var seen = new HashSet<Guid>();
            await foreach (var data in snapshot.ReadBagSnapshotsAsync(account.AccountReference, token).WithCancellation(token))
            {
                token.ThrowIfCancellationRequested();
                if (!owners.TryGetValue(account.AccountReference, out var owner))
                    throw Failure("A bag owner is unresolved.", ArchivePackageErrorCode.InvalidReference);
                if (data is null || !seen.Add(data.SnapshotId))
                    throw Failure("Missing or duplicate bag observation.");
                if (++count > limits.MaximumDomainRecordCount) throw Limit();
                var normalized = Normalize(data, account.AccountReference, owner);
                var line = ToLine(normalized, account.AccountReference, owner);
                if (normalized.Entries is not { } entries)
                {
                    await WriteLine(JsonSerializer.SerializeToUtf8Bytes(line, json.ArchiveBagLine));
                    continue;
                }

                long start = size;
                var pack = new ArchiveBagPack(line, entries.Length);
                await WriteLine(JsonSerializer.SerializeToUtf8Bytes(pack, json.ArchiveBagPack));
                for (int index = 0; index < entries.Length;)
                {
                    int length = Math.Min(PageLength, entries.Length - index);
                    byte[] bytes;
                    while (true)
                    {
                        var page = new ArchiveBagPage(line.SnapshotId, index, entries[index..(index + length)]);
                        bytes = JsonSerializer.SerializeToUtf8Bytes(page, json.ArchiveBagPage);
                        if (bytes.Length <= limits.MaximumNdjsonLineBytes) break;
                        if (length == 1) throw Limit();
                        length /= 2;
                    }
                    await WriteLine(bytes);
                    if (size - start > MaximumPackBytes) throw Limit();
                    index += length;
                }
            }
        }
        return count;

        async Task WriteLine(byte[] bytes)
        {
            size += bytes.Length + 1L;
            if (size > limits.MaximumEntryBytes || bytes.Length > limits.MaximumNdjsonLineBytes) throw Limit();
            await output.WriteAsync(bytes, token);
            await output.WriteAsync(NewLine, token);
        }
    }

    internal static async Task<long> ReadAsync(Stream input, ArchiveCatalog catalog, IArchivePackageContentSink? sink,
        string version, ArchivePortableLimits limits, CancellationToken token)
    {
        var owners = ArchiveAccountLines.Owners(catalog);
        var json = Context(limits);
        var seen = new HashSet<(Guid, Guid)>();
        await using var lines = ArchiveAccountLines.ReadAsync(input, Path,
            version == "1.0" ? Math.Min(HeaderBytes, limits.MaximumNdjsonLineBytes) : limits.MaximumNdjsonLineBytes,
            token).GetAsyncEnumerator();
        while (await lines.MoveNextAsync())
        {
            if (seen.Count >= limits.MaximumDomainRecordCount)
                throw Failure("Too many bag observations.", ArchivePackageErrorCode.ResourceLimitExceeded);
            try
            {
                var bytes = lines.Current;
                if (bytes.Length > HeaderBytes) throw Limit();
                var pack = ReadPack(bytes, version, json);
                var line = pack?.Snapshot ?? JsonSerializer.Deserialize(bytes.Span, json.ArchiveBagLine)
                    ?? throw Failure("Missing bag observation.");
                if ((line.Category == (int)BagItemCategory.Pack) != (pack is not null))
                    throw Failure("Invalid bag scope.");
                Guid account = ParseId(line.AccountReference);
                if (!owners.TryGetValue(account, out var owner) || line.ArchiveReference != owner.Archive.ToString("D") ||
                    line.RoleIdentityReference != owner.Role.ToString("D"))
                    throw Failure("A bag owner does not match the catalog.", ArchivePackageErrorCode.InvalidReference);
                BagEntry[]? entries = null;
                if (pack is not null)
                {
                    if (pack.EntryCount is < 1 or > BagInventory.MaximumEntries) throw Limit();
                    entries = new BagEntry[pack.EntryCount];
                    long size = bytes.Length + 1L;
                    for (int index = 0; index < entries.Length;)
                    {
                        if (!await lines.MoveNextAsync()) throw Failure("Missing inventory rows.");
                        size += lines.Current.Length + 1L;
                        if (size > MaximumPackBytes) throw Limit();
                        var page = JsonSerializer.Deserialize(lines.Current.Span, json.ArchiveBagPage);
                        if (page is null || page.SnapshotId != line.SnapshotId || page.FirstIndex != index ||
                            page.Entries.Length is < 1 or > PageLength || page.Entries.Length > entries.Length - index)
                            throw Failure("Invalid inventory sequence.");
                        page.Entries.CopyTo(entries, index);
                        index += page.Entries.Length;
                    }
                }
                var data = new ArchiveBagSnapshot(ParseId(line.SnapshotId), (BagItemCategory)line.Category,
                    line.DeclaredItemIds, (DataOrigin)line.Origin, (DataCompleteness)line.Coverage,
                    ParseTime(line.ObservedAt), ParseTime(line.ImportedAt), line.Materials, entries);
                var observation = data.ToObservation(account, owner.Role);
                if (!seen.Add((account, observation.SnapshotId))) throw Failure("Duplicate bag observation.");
                sink?.AddBagSnapshot(account, ArchiveBagSnapshot.FromObservation(observation));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException or JsonException)
            {
                throw Failure("Invalid bag observation.");
            }
        }
        return seen.Count;
    }

    private static ArchiveBagPack? ReadPack(ReadOnlyMemory<byte> bytes, string version, ArchiveBagJson json)
    {
        if (version != "1.1") return null;
        using var document = JsonDocument.Parse(bytes);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw Failure("Invalid bag observation.");
        if (!document.RootElement.TryGetProperty("snapshot", out _)) return null;
        return JsonSerializer.Deserialize(bytes.Span, json.ArchiveBagPack)
            ?? throw Failure("Missing inventory header.");
    }

    private static ArchiveBagSnapshot Normalize(ArchiveBagSnapshot data, Guid account, ArchiveAccountLines.Owner owner)
    {
        try
        {
            return ArchiveBagSnapshot.FromObservation(data.ToObservation(account, owner.Role));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
        {
            throw Failure("Cannot export an invalid bag observation.");
        }
    }

    private static ArchiveBagLine ToLine(ArchiveBagSnapshot value, Guid account, ArchiveAccountLines.Owner owner) =>
        new(owner.Archive.ToString("D"), account.ToString("D"), owner.Role.ToString("D"),
            value.SnapshotId.ToString("D"), (int)value.Category, value.DeclaredItemIds,
            (int)value.Origin, (int)value.Coverage, value.ObservedAt.ToString("O", CultureInfo.InvariantCulture),
            value.ImportedAt.ToString("O", CultureInfo.InvariantCulture), value.Materials);

    private static ArchivePackageException Limit() =>
        Failure("Bag dataset exceeds size limits.", ArchivePackageErrorCode.ResourceLimitExceeded);

    private static Guid ParseId(string text) =>
        Guid.TryParseExact(text, "D", out var id) && id != Guid.Empty && text == id.ToString("D")
            ? id : throw Failure("Invalid bag reference.");

    private static DateTimeOffset ParseTime(string text) =>
        DateTimeOffset.TryParseExact(text, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) &&
        value.ToString("O", CultureInfo.InvariantCulture) == text
            ? value : throw Failure("Invalid bag observation time.");

    private static ArchivePackageException Failure(string message,
        ArchivePackageErrorCode code = ArchivePackageErrorCode.InvalidPackage) => new(code, message, Path);

    private static ArchiveBagJson Context(ArchivePortableLimits limits) => new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = limits.MaximumJsonDepth,
    });
}

[JsonSerializable(typeof(ArchiveBagLine))]
[JsonSerializable(typeof(ArchiveBagPack))]
[JsonSerializable(typeof(ArchiveBagPage))]
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
internal sealed partial class ArchiveBagJson : JsonSerializerContext;

internal sealed record ArchiveBagLine(string ArchiveReference, string AccountReference, string RoleIdentityReference,
    string SnapshotId, int Category, string[] DeclaredItemIds, int Origin, int Coverage,
    string ObservedAt, string ImportedAt, ArchiveBagQuantity[] Materials);

internal sealed record ArchiveBagPack(ArchiveBagLine Snapshot, int EntryCount);
internal sealed record ArchiveBagPage(string SnapshotId, int FirstIndex, BagEntry[] Entries);
