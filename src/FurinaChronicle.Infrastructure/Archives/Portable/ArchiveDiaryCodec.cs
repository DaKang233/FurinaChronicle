// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using static FurinaChronicle.Infrastructure.Archives.Portable.ArchiveAccountLines;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.Infrastructure.Archives.Portable;

internal static class ArchiveDiaryCodec
{
    internal const string Path = "datasets/travelers-diary.v1.ndjson";
    internal const string Kind = "travelers-diary";
    internal const string Format = "furina-travelers-diary";
    // Unlike a single Gacha history line, a month contains every income entry.
    private const int MaximumMonthBytes = 64 * 1024 * 1024;
    private static readonly byte[] LineFeed = [(byte)'\n'];

    internal static ArchiveDatasetDescriptor? ResolveDataset(ArchiveManifest manifest)
    {
        bool supported = ArchiveVersionDispatcher.IncludesTravelersDiary(manifest.FormatVersion);
        ArchiveDatasetDescriptor[] candidates = manifest.Datasets.Where(d =>
            d.DatasetReference == Kind || d.Kind == Kind || d.Format == Format ||
            d.Paths.Contains(Path, StringComparer.Ordinal)).ToArray();
        if (!supported)
        {
            // Migrate a 1.0 package to a staging view with no diary coverage. In
            // particular, never invent a replacement-authorizing empty dataset.
            if (candidates.Length != 0)
                throw Error(ArchivePackageErrorCode.UnsupportedVersion, "Archive 1.0 cannot contain a diary.");
            return null;
        }
        if (candidates.Length != 1)
            throw Invalid("This Archive must declare exactly one diary dataset.");
        ArchiveDatasetDescriptor dataset = candidates[0];
        if (dataset.FormatVersion != "1.0" &&
            !(ArchiveVersionDispatcher.IncludesAchievements(manifest.FormatVersion) && dataset.FormatVersion == "1.1"))
            throw Error(ArchivePackageErrorCode.UnsupportedVersion, "The diary dataset version is unsupported.");
        if (dataset.DatasetReference != Kind || dataset.Kind != Kind || dataset.Format != Format ||
            !dataset.Required || dataset.Paths is not [Path] || dataset.RecordCounts.Count != 2 ||
            !dataset.RecordCounts.TryGetValue("months", out long months) || months < 0 ||
            !dataset.RecordCounts.TryGetValue("entries", out long entries) || entries < 0)
            throw Invalid("The diary dataset descriptor is invalid.");
        return dataset;
    }

    internal static async Task<(long Months, long Entries, bool IncludesStarward)> WriteAsync(
        Stream output, IArchiveExportSnapshot snapshot, ArchivePortableLimits limits,
        CancellationToken cancellationToken)
    {
        var owners = Owners(snapshot.Catalog);
        var json = CreateContext(limits);
        long months = 0, entries = 0, bytesWritten = 0;
        bool includesStarward = false;
        foreach (var archive in snapshot.Catalog.Archives)
        foreach (var account in archive.Accounts)
        {
            var seen = new HashSet<int>();
            await foreach (DiaryMonth month in snapshot.ReadDiaryMonthsAsync(
                account.AccountReference, cancellationToken).WithCancellation(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!owners.TryGetValue(account.AccountReference, out Owner owner))
                    throw Error(ArchivePackageErrorCode.InvalidReference, "A diary owner is unresolved.");
                if (month is null || !month.IsComplete() || !seen.Add(month.YearMonth))
                    throw Invalid("A diary month is incomplete or duplicated.");
                if (++months > limits.MaximumDomainRecordCount)
                    throw Limit();
                var wire = ArchiveDiaryLine.FromMonth(account.AccountReference, owner.Archive, owner.Role, month);
                includesStarward |= month.StarwardImportedAt.HasValue;
                byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(wire, json.ArchiveDiaryLine);
                bytesWritten += bytes.Length + 1L;
                if (bytes.Length > MaximumMonthBytes || bytesWritten > limits.MaximumEntryBytes)
                    throw Limit();
                await output.WriteAsync(bytes, cancellationToken);
                await output.WriteAsync(LineFeed, cancellationToken);
                entries += month.Entries.Count;
            }
        }
        return (months, entries, includesStarward);
    }

    internal static async Task<(long Months, long Entries)> ReadAsync(
        Stream input, string formatVersion, ArchiveCatalog catalog, IArchivePackageContentSink? sink,
        ArchivePortableLimits limits, CancellationToken cancellationToken)
    {
        var owners = Owners(catalog);
        var seen = new HashSet<(Guid Account, int YearMonth)>();
        var json = CreateContext(limits);
        long entries = 0;
        bool includesStarward = false;
        await foreach (var bytes in ArchiveAccountLines.ReadAsync(input, Path, MaximumMonthBytes, cancellationToken))
        {
            if (seen.Count >= limits.MaximumDomainRecordCount)
                throw Limit();
            var wire = ParseLine(bytes.Span, json);
            if (!Guid.TryParseExact(wire.AccountReference, "D", out Guid account) ||
                wire.AccountReference != account.ToString("D") ||
                !owners.TryGetValue(account, out Owner owner) ||
                wire.ArchiveReference != owner.Archive.ToString("D") ||
                wire.RoleIdentityReference != owner.Role.ToString("D"))
                throw Error(ArchivePackageErrorCode.InvalidReference, "A diary owner does not match the catalog.");
            DiaryMonth month = wire.ToMonth();
            if (month.StarwardImportedAt.HasValue)
            {
                if (formatVersion != "1.1")
                    throw Invalid("Diary 1.0 cannot include Starward records.");
                includesStarward = true;
            }
            if (!seen.Add((account, month.YearMonth)))
                throw Invalid("The diary contains duplicate account months.");
            sink?.AddDiaryMonth(account, month);
            entries += month.Entries.Count;
        }
        if (formatVersion == "1.1" && !includesStarward)
            throw Invalid("Diary 1.1 requires a Starward record.");
        return (seen.Count, entries);
    }

    private static ArchiveDiaryJson CreateContext(ArchivePortableLimits limits) =>
        new(new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            AllowDuplicateProperties = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            MaxDepth = limits.MaximumJsonDepth,
        });

    private static ArchiveDiaryLine ParseLine(ReadOnlySpan<byte> line, ArchiveDiaryJson json)
    {
        try
        {
            return JsonSerializer.Deserialize(line, json.ArchiveDiaryLine)
                ?? throw Invalid("A diary line is empty.");
        }
        catch (JsonException)
        {
            throw Invalid("A diary line is invalid.");
        }
    }

    private static ArchivePackageException Limit() => Error(
        ArchivePackageErrorCode.ResourceLimitExceeded, "The diary exceeds the Archive limit.");

    internal static ArchivePackageException Invalid(string message) =>
        Error(ArchivePackageErrorCode.InvalidPackage, message);

    private static ArchivePackageException Error(ArchivePackageErrorCode code, string message) =>
        new(code, message, Path);
}

[JsonSerializable(typeof(ArchiveDiaryLine))]
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
internal sealed partial class ArchiveDiaryJson : JsonSerializerContext;

internal sealed record ArchiveDiaryLine(
    string ArchiveReference, string AccountReference, string RoleIdentityReference,
    int Year, int Month, DateOnly? AsOf,
    ArchiveDiaryAmounts Total, ArchiveDiaryAmounts Previous, ArchiveDiaryAmounts? Today,
    ArchiveDiaryAmounts? Yesterday, int PrimogemsLevel, int PrimogemsRate, int MoraRate,
    ArchiveDiarySource[] Sources, ArchiveDiaryEntry[] Entries, string? FetchedAt)
{
    // Absent on official records, including in mixed datasets. Explicit null is invalid.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StarwardImportedAt { get; set => field = value ?? throw new JsonException(); }

    internal static ArchiveDiaryLine FromMonth(Guid account, Guid archive, Guid role, DiaryMonth month)
    {
        var wire = new ArchiveDiaryLine(archive.ToString("D"), account.ToString("D"), role.ToString("D"),
            month.Year, month.Month, month.StarwardImportedAt.HasValue ? null : month.AsOf,
            ArchiveDiaryAmounts.FromAmounts(month.Total), ArchiveDiaryAmounts.FromAmounts(month.Previous),
            month.Today is { } today ? ArchiveDiaryAmounts.FromAmounts(today) : null,
            month.Yesterday is { } yesterday ? ArchiveDiaryAmounts.FromAmounts(yesterday) : null,
            month.PrimogemsLevel, month.PrimogemsRate, month.MoraRate,
            month.Sources.Select(s => new ArchiveDiarySource(s.ActionId, s.Action, s.Amount, s.Percent)).ToArray(),
            month.Entries.Select(ArchiveDiaryEntry.FromEntry).ToArray(),
            month.StarwardImportedAt.HasValue ? null : month.FetchedAt.ToString("O", CultureInfo.InvariantCulture));
        if (month.StarwardImportedAt is { } importedAt)
            wire.StarwardImportedAt = importedAt.ToString("O", CultureInfo.InvariantCulture);
        return wire;
    }

    internal DiaryMonth ToMonth()
    {
        if (Sources.Any(s => s is null) || Entries.Any(e => e is null))
            throw ArchiveDiaryCodec.Invalid("A diary month contains a null item.");
        var sources = Sources.Select(s => new DiarySource(s.ActionId, s.Action, s.Amount, s.Percent)).ToArray();
        var entries = Entries.Select(e => e.ToEntry()).ToArray();
        DiaryMonth month = (StarwardImportedAt, AsOf, Today, Yesterday, FetchedAt) switch
        {
            ({ } imported, null, null, null, null) => DiaryMonth.FromStarward(
                Year, Month, Total.ToAmounts(), Previous.ToAmounts(), PrimogemsLevel, PrimogemsRate,
                MoraRate, sources, entries, ParseTimestamp(imported)),
            (null, { } date, { } today, { } yesterday, { } fetched) => new DiaryMonth(
                Year, Month, date, Total.ToAmounts(), Previous.ToAmounts(), today.ToAmounts(),
                yesterday.ToAmounts(), PrimogemsLevel, PrimogemsRate, MoraRate, sources, entries,
                ParseTimestamp(fetched)),
            _ => throw ArchiveDiaryCodec.Invalid("Diary observation fields do not match the record source."),
        };
        if (!month.IsComplete())
            throw ArchiveDiaryCodec.Invalid("A diary month failed verification.");
        return month;
    }

    private static DateTimeOffset ParseTimestamp(string value)
    {
        if (!DateTimeOffset.TryParseExact(value, "O", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTimeOffset timestamp) ||
            timestamp.ToString("O", CultureInfo.InvariantCulture) != value)
            throw ArchiveDiaryCodec.Invalid("A diary timestamp is invalid.");
        return timestamp;
    }
}

internal sealed record ArchiveDiaryAmounts(long Primogems, long Mora)
{
    internal static ArchiveDiaryAmounts FromAmounts(DiaryAmounts amounts) => new(amounts.Primogems, amounts.Mora);
    internal DiaryAmounts ToAmounts() => new(Primogems, Mora);
}

internal sealed record ArchiveDiarySource(int ActionId, string Action, long Amount, int Percent);

internal sealed record ArchiveDiaryEntry(string Currency, int ActionId, string Action, long Amount, string Time)
{
    private const string WallTime = "yyyy-MM-dd HH:mm:ss";

    internal static ArchiveDiaryEntry FromEntry(DiaryEntry entry) => new(
        entry.Currency == DiaryCurrency.Primogems ? "primogems" : "mora",
        entry.ActionId, entry.Action, entry.Amount, entry.Time.ToString(WallTime, CultureInfo.InvariantCulture));

    internal DiaryEntry ToEntry()
    {
        DiaryCurrency currency = Currency switch
        {
            "primogems" => DiaryCurrency.Primogems,
            "mora" => DiaryCurrency.Mora,
            _ => throw ArchiveDiaryCodec.Invalid("A diary currency is invalid."),
        };
        if (!DateTime.TryParseExact(Time, WallTime, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime time)
            || time.ToString(WallTime, CultureInfo.InvariantCulture) != Time)
            throw ArchiveDiaryCodec.Invalid("A diary entry has an invalid wall time.");
        return new DiaryEntry(currency, ActionId, Action, Amount, time);
    }
}
