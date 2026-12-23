// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Metadata;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Abstractions;
using FurinaChronicle.Infrastructure.Metadata;

namespace FurinaChronicle.Infrastructure.Gacha.Metadata.Localization;

public sealed class EmbeddedGachaLocalizationSource : IGachaLocalizationSource
{
    public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> LoadDisplayAsync(
        GachaGame game, CancellationToken cancellationToken = default) =>
        LoadWithCurrentPrayerItemsAsync(game, cancellationToken);

    public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> LoadLegacyImportAsync(
        GachaGame game, CancellationToken cancellationToken = default) =>
        LoadWithCurrentPrayerItemsAsync(game, cancellationToken);

    private async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> LoadWithCurrentPrayerItemsAsync(
        GachaGame game, CancellationToken cancellationToken = default)
    {
        var catalog = await LoadAsync(game, cancellationToken);
        if (game != GachaGame.GenshinImpact) return catalog;

        // Fill missing item IDs with the pinned character and weapon catalog.
        // Preserve the corresponding names and language variants for existing IDs.
        var combined = new Dictionary<string, IReadOnlyDictionary<string, string>>(catalog, StringComparer.Ordinal);
        foreach (var pair in EmbeddedDisplayNames.Items(DisplayNameKind.Character)
            .Concat(EmbeddedDisplayNames.Items(DisplayNameKind.Weapon)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            combined.TryAdd(pair.Key, pair.Value);
        }
        return combined;
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> LoadAsync(
        GachaGame game,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (game == GachaGame.GenshinBeyond)
        {
            return OdeGachaItems.Names;
        }
        if (game != GachaGame.GenshinImpact)
        {
            throw new NotSupportedException(
                $"Localization source does not support game {game}.");
        }

        await using Stream stream = EmbeddedMetadata.Open(EmbeddedMetadata.GachaLocalizations);

        using JsonDocument document =
            await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken);

        var namesByItemId =
            new Dictionary<string, Dictionary<string, string>>(
                StringComparer.Ordinal);

        foreach (JsonProperty languageProperty in
            document.RootElement.EnumerateObject())
        {
            cancellationToken.ThrowIfCancellationRequested();

            string language = languageProperty.Name.Trim().ToLowerInvariant();
            if (languageProperty.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (JsonProperty nameProperty in
                languageProperty.Value.EnumerateObject())
            {
                string? itemId = ReadItemId(nameProperty.Value);
                string localizedName = nameProperty.Name.Trim();

                if (itemId is null || localizedName.Length == 0)
                {
                    continue;
                }

                if (!namesByItemId.TryGetValue(
                    itemId,
                    out Dictionary<string, string>? names))
                {
                    names = new Dictionary<string, string>(
                        StringComparer.OrdinalIgnoreCase);
                    namesByItemId.Add(itemId, names);
                }

                names[language] = localizedName;
            }
        }

        return namesByItemId.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyDictionary<string, string>)pair.Value,
            StringComparer.Ordinal);
    }

    private static string? ReadItemId(JsonElement value)
    {
        string? itemId = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()?.Trim(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };

        return itemId is not null &&
            itemId.All(char.IsAsciiDigit) &&
            long.TryParse(
                itemId,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out _)
            ? itemId
            : null;
    }
}
