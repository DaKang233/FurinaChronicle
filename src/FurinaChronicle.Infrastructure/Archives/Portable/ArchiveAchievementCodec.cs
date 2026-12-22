// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.Infrastructure.Archives.Portable;

internal static class ArchiveAchievementCodec
{
    internal const string Path = "datasets/achievements.v1.ndjson";
    internal const string Kind = "achievements";
    internal const string Format = "furina-achievements";
    private const int MaximumLineBytes = 16 * 1024;
    private static readonly byte[] LineFeed = [(byte)'\n'];

    internal static ArchiveDatasetDescriptor? ResolveDataset(ArchiveManifest manifest)
    {
        ArchiveDatasetDescriptor[] candidates = manifest.Datasets.Where(d =>
            d.DatasetReference == Kind || d.Kind == Kind || d.Format == Format ||
            d.Paths.Contains(Path, StringComparer.Ordinal)).ToArray();
        if (!ArchiveVersionDispatcher.IncludesAchievements(manifest.FormatVersion))
        {
            if (candidates.Length != 0)
                throw Error(ArchivePackageErrorCode.UnsupportedVersion, "This Archive version cannot contain achievements.");
            return null;
        }
        if (candidates.Length != 1)
            throw Invalid("Archive 1.2 and later must declare exactly one achievements dataset.");
        ArchiveDatasetDescriptor dataset = candidates[0];
        if (dataset.FormatVersion != "1.0")
            throw Error(ArchivePackageErrorCode.UnsupportedVersion, "Unsupported achievements dataset version.");
        if (dataset.DatasetReference != Kind || dataset.Kind != Kind || dataset.Format != Format ||
            !dataset.Required || dataset.Paths is not [Path] || dataset.RecordCounts.Count != 1 ||
            !dataset.RecordCounts.TryGetValue("records", out long records) || records < 0)
            throw Invalid("Invalid achievements dataset descriptor.");
        return dataset;
    }

    internal static async Task<long> WriteAsync(
        Stream output, IArchiveExportSnapshot snapshot, ArchivePortableLimits limits,
        CancellationToken cancellationToken)
    {
        var owners = ArchiveAccountLines.Owners(snapshot.Catalog);
        var json = CreateContext(limits);
        long count = 0, bytesWritten = 0;
        foreach (var archive in snapshot.Catalog.Archives)
        foreach (var account in archive.Accounts)
        {
            var seen = new HashSet<int>();
            await foreach (var record in snapshot.ReadAchievementsAsync(
                account.AccountReference, cancellationToken).WithCancellation(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!owners.TryGetValue(account.AccountReference, out var owner))
                    throw Error(ArchivePackageErrorCode.InvalidReference, "An achievement owner is unresolved.");
                if (record is null || !record.IsValid() || !seen.Add(record.Id))
                    throw Invalid("An achievement is invalid or duplicated.");
                var wire = ArchiveAchievementLine.FromRecord(account.AccountReference, owner, record);
                byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(wire, json.ArchiveAchievementLine);
                bytesWritten += bytes.Length + 1L;
                if (++count > limits.MaximumDomainRecordCount || bytes.Length > MaximumLineBytes ||
                    bytesWritten > limits.MaximumEntryBytes)
                    throw Limit();
                await output.WriteAsync(bytes, cancellationToken);
                await output.WriteAsync(LineFeed, cancellationToken);
            }
        }
        return count;
    }

    internal static async Task<long> ReadAsync(
        Stream input, ArchiveCatalog catalog, IArchivePackageContentSink? sink,
        ArchivePortableLimits limits, CancellationToken cancellationToken)
    {
        var owners = ArchiveAccountLines.Owners(catalog);
        var seen = new HashSet<(Guid Account, int AchievementId)>();
        var json = CreateContext(limits);
        await foreach (var bytes in ArchiveAccountLines.ReadAsync(input, Path, MaximumLineBytes, cancellationToken))
        {
            if (seen.Count >= limits.MaximumDomainRecordCount) throw Limit();
            ArchiveAchievementLine wire;
            try
            {
                wire = JsonSerializer.Deserialize(bytes.Span, json.ArchiveAchievementLine)
                    ?? throw Invalid("An achievement line is empty.");
            }
            catch (JsonException)
            {
                throw Invalid("An achievement line is invalid.");
            }
            if (!Guid.TryParseExact(wire.AccountReference, "D", out Guid account) ||
                wire.AccountReference != account.ToString("D") ||
                !owners.TryGetValue(account, out var owner) ||
                wire.ArchiveReference != owner.Archive.ToString("D") ||
                wire.RoleIdentityReference != owner.Role.ToString("D"))
                throw Error(ArchivePackageErrorCode.InvalidReference, "An achievement owner does not match the catalog.");
            var record = wire.ToRecord();
            if (!seen.Add((account, record.Id)))
                throw Invalid("Duplicate achievement for one account.");
            sink?.AddAchievement(account, record);
        }
        return seen.Count;
    }

    private static ArchiveAchievementJson CreateContext(ArchivePortableLimits limits) =>
        new(new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            AllowDuplicateProperties = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            MaxDepth = limits.MaximumJsonDepth,
        });

    private static ArchivePackageException Limit() =>
        Error(ArchivePackageErrorCode.ResourceLimitExceeded, "Achievement data exceeds the Archive limit.");

    internal static ArchivePackageException Invalid(string message) =>
        Error(ArchivePackageErrorCode.InvalidPackage, message);

    private static ArchivePackageException Error(ArchivePackageErrorCode code, string message) =>
        new(code, message, Path);
}

[JsonSerializable(typeof(ArchiveAchievementLine))]
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
internal sealed partial class ArchiveAchievementJson : JsonSerializerContext;

internal sealed record ArchiveAchievementLine(
    string ArchiveReference, string AccountReference, string RoleIdentityReference,
    int Id, long Current, int Status, string? CompletedAt, string RecordedAt, int Origin,
    string? CollectorVersion, string? GameVersion)
{
    internal static ArchiveAchievementLine FromRecord(
        Guid account, ArchiveAccountLines.Owner owner, AchievementRecord record) =>
        new(owner.Archive.ToString("D"), account.ToString("D"), owner.Role.ToString("D"),
            record.Id, record.Current, (int)record.Status,
            record.CompletedAt?.ToString("O", CultureInfo.InvariantCulture),
            record.RecordedAt.ToString("O", CultureInfo.InvariantCulture), (int)record.Origin,
            record.CollectorVersion, record.GameVersion);

    internal AchievementRecord ToRecord()
    {
        var record = new AchievementRecord(Id, Current, (AchievementStatus)Status,
            CompletedAt is null ? null : ParseTime(CompletedAt), ParseTime(RecordedAt),
            (DataOrigin)Origin, CollectorVersion, GameVersion);
        return record.IsValid() ? record : throw ArchiveAchievementCodec.Invalid("Invalid achievement record.");
    }

    private static DateTimeOffset ParseTime(string value) =>
        DateTimeOffset.TryParseExact(value, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) &&
        time.ToString("O", CultureInfo.InvariantCulture) == value
            ? time : throw ArchiveAchievementCodec.Invalid("Invalid achievement time.");
}
