// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Collections.Frozen;
using System.Text.Json;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Metadata;
using FurinaChronicle.Services.Abstractions;

namespace FurinaChronicle.Infrastructure.Metadata;

public sealed class EmbeddedDisplayNames : IDomainMetadataService
{
    private static readonly Lazy<Dictionary<(DisplayNameKind Kind, string Id), IReadOnlyDictionary<string, string>>> Catalog =
        new(ReadOptional);

    public IReadOnlyDictionary<string, string>? GetDisplayNames(DisplayNameKind kind, string typeId) => Get(kind, typeId);

    public ValueTask<DomainItemMetadata?> ResolveItemAsync(InventoryItemKind kind, string typeId,
        CancellationToken cancellationToken = default) => ValueTask.FromResult<DomainItemMetadata?>(null);

    public ValueTask<ChallengeScheduleMetadata?> ResolveScheduleAsync(ChallengeMode mode, string seasonId,
        CancellationToken cancellationToken = default) => ValueTask.FromResult<ChallengeScheduleMetadata?>(null);

    internal static IReadOnlyDictionary<string, string>? Get(DisplayNameKind kind, string id) =>
        Catalog.Value.GetValueOrDefault((kind, id));

    internal static IEnumerable<KeyValuePair<string, IReadOnlyDictionary<string, string>>> Items(DisplayNameKind kind) =>
        Catalog.Value.Where(entry => entry.Key.Kind == kind)
            .Select(entry => KeyValuePair.Create(entry.Key.Id, entry.Value));

    private static Dictionary<(DisplayNameKind, string), IReadOnlyDictionary<string, string>> ReadOptional()
    {
        try { return Read(); }
        catch (Exception exception) when (exception is InvalidDataException or IOException or JsonException or
            InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException)
        {
            return [];
        }
    }

    private static Dictionary<(DisplayNameKind, string), IReadOnlyDictionary<string, string>> Read()
    {
        using var stream = EmbeddedMetadata.Open(EmbeddedMetadata.DisplayNames);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (root.GetProperty("Version").GetInt32() != 1 || root.GetProperty("Revision").GetString()?.Length != 40)
            throw new InvalidDataException("Invalid display name catalog header.");

        var catalog = new Dictionary<(DisplayNameKind, string), IReadOnlyDictionary<string, string>>();
        foreach (var row in root.GetProperty("Entries").EnumerateArray())
        {
            if (!Enum.TryParse<DisplayNameKind>(row.GetProperty("Kind").GetString(), out var kind) || !Enum.IsDefined(kind))
                throw new InvalidDataException("Invalid display name category.");
            var names = row.GetProperty("Names").EnumerateObject()
                .ToFrozenDictionary(field => field.Name, field => field.Value.GetString()!, StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(names.GetValueOrDefault("chs")) || names.Values.Any(string.IsNullOrWhiteSpace))
                throw new InvalidDataException("Missing display name.");
            foreach (var id in row.GetProperty("Ids").EnumerateArray())
                if (id.GetInt32() <= 0 || !catalog.TryAdd((kind, id.GetRawText()), names))
                    throw new InvalidDataException("Invalid or duplicate display name ID.");
        }
        return catalog;
    }
}
