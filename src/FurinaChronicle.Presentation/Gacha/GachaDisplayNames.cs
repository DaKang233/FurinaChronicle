// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Presentation.Localization;
using NameCatalog = System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyDictionary<string, string>>;

namespace FurinaChronicle.Presentation.Gacha;

public sealed class GachaDisplayNames(Func<GachaGame, CancellationToken, Task<NameCatalog>> load)
{
    private readonly Lazy<Task<NameCatalog?>> prayers = new(() => LoadAsync(load, GachaGame.GenshinImpact));
    private readonly Lazy<Task<NameCatalog?>> odes = new(() => LoadAsync(load, GachaGame.GenshinBeyond));

    public async ValueTask PrepareAsync(GachaGame game, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Catalog(game) is { } catalog)
            await catalog.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    [return: NotNullIfNotNull(nameof(source))]
    public string? Resolve(GachaGame game, string? id, string? source, string? sourceLanguage = null)
    {
        if (string.IsNullOrWhiteSpace(id) || Catalog(game) is not { IsValueCreated: true } catalog ||
            !catalog.Value.IsCompletedSuccessfully || catalog.Value.Result is not { } items ||
            !items.TryGetValue(id.Trim(), out var names))
            return source;

        // Analytics and unpulled featured items use the ID as a placeholder when no name is recorded.
        string? text = sourceLanguage is null && (source == id || source == $"物品 {id}") ? null : source;
        return GameText.ItemName(names, text, sourceLanguage) ?? source;
    }

    public static string RecordName(GachaRecord record, GachaDisplayNames? names, string? fallback = null)
    {
        string? source = string.IsNullOrWhiteSpace(record.ItemName) ? fallback : record.ItemName;
        string? name = names?.Resolve(record.MetadataGame, record.ItemId, source) ?? source;
        return string.IsNullOrWhiteSpace(name)
            ? AppLanguage.Format($"Item {record.ItemId ?? AppLanguage.Text("Unknown")}")
            : name;
    }

    public static string? ItemType(string? type) => type?.Trim().ToLowerInvariant() switch
    {
        "" => null,
        "avatar" or "character" or "角色" => AppLanguage.Text("Character"),
        "weapon" or "武器" => AppLanguage.Text("Weapon"),
        "outfit piece" or "装扮部件" => AppLanguage.Text("Outfit piece"),
        "outfit set" or "装扮套装" => AppLanguage.Text("Outfit set"),
        "套装" when !GameText.PreferSource(AppLanguage.SimplifiedChinese) => AppLanguage.Text("Outfit set"),
        "outfit catalog" or "装扮形录" => AppLanguage.Text("Outfit catalog"),
        "interactive sticker" or "互动表情" => AppLanguage.Text("Interactive sticker"),
        "interactive action" or "互动动作" => AppLanguage.Text("Interactive action"),
        "miliastra wonderland item" or "千星奇域物品" => AppLanguage.Text("Miliastra Wonderland item"),
        _ => type
    };

    private Lazy<Task<NameCatalog?>>? Catalog(GachaGame game) => game switch
    {
        GachaGame.GenshinImpact => prayers,
        GachaGame.GenshinBeyond => odes,
        _ => null
    };

    private static async Task<NameCatalog?> LoadAsync(
        Func<GachaGame, CancellationToken, Task<NameCatalog>> load, GachaGame game)
    {
        try
        {
            // One page leaving must not cancel the embedded catalog load for other pages.
            return await load(game, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException or
            InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException or OverflowException)
        {
            return null;
        }
    }
}
