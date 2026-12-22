// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Gacha.Metadata;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Abstractions;

namespace FurinaChronicle.Infrastructure.Gacha.Metadata;

// The material catalog contains non-gacha items as well. A catalog entry can
// describe a known ID, but never proves a pull, availability or a featured rate.
internal static class OdeGachaItems
{
    internal const string IconRoot = "https://static.snaphutaorp.org/static/raw/BeyondItemIcon/";
    private const string AlternateRoot = "https://starward-static.scighost.com/game-assets/genshin/beyond/";
    private static readonly Lazy<Snapshot> Baseline = new(ReadBaseline);
    private sealed record Snapshot(
        Dictionary<string, GachaMetadataSourceItem> Items,
        Dictionary<string, IReadOnlyDictionary<string, string>> Names,
        Dictionary<string, string?> UniqueIds);

    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Names => Baseline.Value.Names;
    public static IReadOnlyList<GachaMetadataSourceItem> Items => Baseline.Value.Items.Values.ToArray();

    public static GachaItemMetadata? FindById(string id, string language)
    {
        if (!Baseline.Value.Items.TryGetValue(id, out var item)) return null;
        var names = Names[id];
        return new(GachaGame.GenshinBeyond, id, names.GetValueOrDefault(language, item.SourceName),
            item.ItemType, item.RankType, item.IconUrl, names);
    }

    public static GachaItemMetadata? FindByName(string name, string language) =>
        Baseline.Value.UniqueIds.GetValueOrDefault(name) is { } id ? FindById(id, language) : null;

    internal static Uri? AlternateIcon(Uri source)
    {
        if (!source.AbsoluteUri.StartsWith(IconRoot, StringComparison.Ordinal)) return null;
        string file = source.AbsoluteUri[IconRoot.Length..];
        return file.EndsWith(".png", StringComparison.Ordinal) && IsIconName(file[..^4])
            ? new Uri(AlternateRoot + file) : null;
    }

    private static bool IsIconName(string value) =>
        value.Length is > 0 and <= 160 && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    internal static GachaMetadataSourceItem Create(int id, string name, int type, int rank, string? icon)
    {
        if (id is < 100000 or > 999999 || string.IsNullOrWhiteSpace(name) || name.Length > 256 ||
            type <= 0 || rank is < 2 or > 5 || (!string.IsNullOrEmpty(icon) && !IsIconName(icon)))
            throw new InvalidDataException("Invalid Miliastra material.");
        string category = type switch
        {
            1 => "装扮部件", 2 => "装扮套装", 3 => "装扮形录", 5 => "互动表情", 6 => "互动动作", _ => "千星奇域物品"
        };
        return new(id.ToString(CultureInfo.InvariantCulture), name.Trim(), category, rank,
            string.IsNullOrEmpty(icon) ? null : IconRoot + icon + ".png");
    }

    private static Snapshot ReadBaseline()
    {
        using var stream = typeof(OdeGachaItems).Assembly.GetManifestResourceStream(
            "FurinaChronicle.Infrastructure.Gacha.Metadata.Assets.genshin-ode-items.v1.json")
            ?? throw new InvalidDataException("The Miliastra item catalog is missing.");
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        var rows = root.GetProperty("Items");
        if (root.GetProperty("Version").GetInt32() != 1 || root.GetProperty("Revision").GetString()?.Length != 40 ||
            rows.GetArrayLength() == 0 || rows.GetArrayLength() != root.GetProperty("Count").GetInt32())
            throw new InvalidDataException("Invalid Miliastra catalog header.");

        var snapshot = new Snapshot(new(StringComparer.Ordinal), new(StringComparer.Ordinal),
            new(StringComparer.OrdinalIgnoreCase));
        foreach (var row in rows.EnumerateArray())
        {
            var names = row.GetProperty("Names").EnumerateObject().ToDictionary(
                field => field.Name, field => field.Value.GetString()!, StringComparer.OrdinalIgnoreCase);
            var item = Create(row.GetProperty("Id").GetInt32(), names["chs"], row.GetProperty("Type").GetInt32(),
                row.GetProperty("RankLevel").GetInt32(), row.GetProperty("Icon").GetString());
            snapshot.Items.Add(item.ItemId, item);
            snapshot.Names.Add(item.ItemId, names);
            foreach (string name in names.Values)
            {
                if (!snapshot.UniqueIds.TryAdd(name, item.ItemId) && snapshot.UniqueIds[name] != item.ItemId)
                    snapshot.UniqueIds[name] = null;
            }
        }
        return snapshot;
    }
}
