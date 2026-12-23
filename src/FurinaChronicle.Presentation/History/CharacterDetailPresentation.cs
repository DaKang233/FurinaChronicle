// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Services.Abstractions;

namespace FurinaChronicle.Presentation.History;

public sealed record CharacterStatView(int Id, string Name, string? Base, string? Bonus, string Total, string? Icon)
{
    public string? SignedBonus => string.IsNullOrWhiteSpace(Bonus) ? null :
        Bonus.StartsWith('+') || Bonus.StartsWith('-') ? Bonus : "+" + Bonus;
}

public static class CharacterDetailPresentation
{
    private static readonly JsonSerializerOptions ClipboardJson = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public static IReadOnlyList<InventoryStateEntry> Characters(ItemStateObservation observation) =>
        observation.Entries.OrderByDescending(entry => entry.Level)
            .ThenBy(Name, StringComparer.CurrentCulture).ToArray();

    public static string Name(InventoryStateEntry entry) =>
        First(entry.CharacterDetail?.Name, entry.CharacterDetail?.Roster?.Name) ?? entry.TypeId;

    public static string? First(params string?[] values) => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    public static string? Mechanics(string? description, CharacterEnhancement? enhancement)
    {
        if (enhancement?.Description is not { Length: > 0 } enhanced || enhanced == description)
            return description;
        string label = enhancement.IsEnhanced == true ? "强化效果（已强化）" : "强化效果";
        return string.Join("\n\n", new[] { description, label + "\n" + enhanced }.Where(text => !string.IsNullOrWhiteSpace(text)));
    }

    public static string Level(int? level) => level is int number ? $"Lv. {number}" : "等级未知";

    public static IEnumerable<CharacterTalent> VisibleTalents(CharacterDetail detail, bool developerMode) =>
        PreferLeveledTalents(detail.Talents ?? []).Where(item => developerMode || item.Level is not null);

    private static IEnumerable<CharacterTalent> PreferLeveledTalents(IEnumerable<CharacterTalent> talents) =>
        talents.GroupBy(item => item.Id).Select(group => group.FirstOrDefault(item => item.Level is not null) ?? group.First());

    public static string Ascension(int? stage) => stage is >= 0 and <= 6
        ? new string('✦', stage.Value) + new string('✧', 6 - stage.Value)
        : stage is int number ? $"突破 {number} 阶" : "突破未知";

    public static string Rarity(int? rarity) => rarity is > 0 and <= 5 ? new string('★', rarity.Value) : string.Empty;

    public static string StatName(int propertyId, CharacterResponseMetadata? metadata) =>
        StatLabel(propertyId, Lookup(propertyId, metadata));

    private static string StatLabel(int propertyId, CharacterPropertyMetadata? property) =>
        !string.IsNullOrWhiteSpace(property?.Name) ? property.Name : propertyId switch
        {
            1 => "基础生命值", 2 or 3 => "生命值", 2000 => "生命值上限",
            4 => "基础攻击力", 5 or 6 or 2001 => "攻击力",
            7 => "基础防御力", 8 or 9 or 2002 => "防御力",
            20 => "暴击率", 22 => "暴击伤害", 23 => "元素充能效率",
            26 => "治疗加成", 27 => "受治疗加成", 28 => "元素精通",
            29 => "物理抗性", 30 => "物理伤害加成",
            80 => "冷却缩减", 81 => "护盾强效",
            _ => CharacterElement.PropertyName(propertyId) ?? $"属性 {propertyId}",
        };

    public static string? ElementIcon(string? element) => CharacterElement.FromName(element)?.IconKey;

    public static string? ElementAssetName(string? element) =>
        ElementIcon(element) is { } key ? $"ui_gcg_buff_common_element_{key}.png" : null;

    public static Uri? ArtworkUri(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.UserInfo.Length == 0 && uri.IsDefaultPort &&
        (uri.Host == "enka.network" || uri.Host.EndsWith(".mihoyo.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".hoyolab.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".hoyoverse.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".yuanshen.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".miyoushe.com", StringComparison.OrdinalIgnoreCase)) ? uri : null;

    public static IReadOnlyList<CharacterStatView> Overview(CharacterDetail detail, CharacterResponseMetadata? metadata)
    {
        int elementProperty = CharacterElement.FromName(detail.Element)?.DamagePropertyId ?? 30;
        int[] ids = [2000, 2001, 2002, 28, elementProperty, 20, 22, 26, 27, 23];
        var stats = AllGroups(detail).SelectMany(section => section.Stats)
            .GroupBy(stat => stat.PropertyId).ToDictionary(group => group.Key, group => group.First());
        return ids.Select(id => Project(stats.GetValueOrDefault(id) ?? new(id, null, null, null), metadata)).ToArray();
    }

    public static IEnumerable<(string Name, IReadOnlyList<CharacterStat> Stats)> AllGroups(CharacterDetail detail)
    {
        if (detail.BaseStats is { Count: > 0 } basic) yield return ("基础属性", basic);
        if (detail.AdvancedStats is { Count: > 0 } advanced) yield return ("进阶属性", advanced);
        if (detail.ElementalStats is { Count: > 0 } elemental) yield return ("元素属性", elemental);
        if (detail.SelectedStats is { Count: > 0 } selected)
        {
            var known = (detail.BaseStats ?? []).Concat(detail.AdvancedStats ?? [])
                .Concat(detail.ElementalStats ?? []).Select(stat => stat.PropertyId).ToHashSet();
            var remaining = selected.Where(stat => !known.Contains(stat.PropertyId)).ToArray();
            if (remaining.Length > 0) yield return ("其他属性", remaining);
        }
    }

    public static CharacterStatView Project(CharacterStat stat, CharacterResponseMetadata? metadata)
    {
        var property = Lookup(stat.PropertyId, metadata);
        bool split = stat.PropertyId is >= 2000 and <= 2002;
        return new(stat.PropertyId, StatLabel(stat.PropertyId, property),
            split ? First(stat.Base) : null, split ? First(stat.Bonus) : null,
            First(stat.Total, stat.Base) ?? "—", property?.Icon);
    }

    public static IReadOnlyList<CharacterStatView> WeaponStats(CharacterWeaponDetail weapon, CharacterResponseMetadata? metadata) =>
        new[] { weapon.MainStat, weapon.SecondaryStat }.OfType<CharacterStat>()
            .Select(stat => Project(stat, metadata)).ToArray();

    public static string Export(ItemStateObservation observation, InventoryStateEntry? character = null) =>
        JsonSerializer.Serialize(new
        {
            observed_at = observation.Provenance.Timestamps.ObservedAt,
            source = observation.Provenance.Source?.Provider,
            properties = observation.CharacterMetadata?.Properties,
            characters = character is null ? Characters(observation) : [character],
        }, ClipboardJson);

    public static async Task<CharacterDetail?> WithMetadataAsync(InventoryStateEntry entry, IDomainMetadataService metadata,
        CancellationToken cancellationToken = default)
    {
        if (entry.CharacterDetail is not { } detail) return null;
        string? name = First(detail.Name, detail.Roster?.Name);
        string? icon = First(detail.Icon, detail.Roster?.Icon);
        int? rarity = detail.Rarity ?? detail.Roster?.Rarity;
        if (name is null || icon is null || rarity is null)
        {
            var avatar = await metadata.ResolveItemAsync(InventoryItemKind.Character, entry.TypeId, cancellationToken);
            name ??= avatar?.Name;
            icon ??= avatar?.IconUrl;
            rarity ??= avatar?.Rarity;
        }

        var weapon = detail.Weapon;
        if (weapon is { } equipped && (First(equipped.Name) is null || First(equipped.Icon) is null || equipped.Rarity is null))
        {
            var item = await metadata.ResolveItemAsync(InventoryItemKind.Weapon,
                equipped.Id.ToString(CultureInfo.InvariantCulture), cancellationToken);
            weapon = equipped with { Name = First(equipped.Name, item?.Name), Icon = First(equipped.Icon, item?.IconUrl),
                Rarity = equipped.Rarity ?? item?.Rarity };
        }
        var talents = PreferLeveledTalents(detail.Talents ?? []).ToArray();
        var constellations = detail.Constellations ?? [];
        var fallback = await metadata.ResolveCharacterMechanicsAsync(entry.TypeId, talents, cancellationToken);
        if (fallback is not null)
        {
            var metadataTalents = PreferLeveledTalents(fallback.Talents).ToDictionary(item => item.Id);
            var observedIds = talents.Select(item => item.Id).ToHashSet();
            talents = talents.Select(item => metadataTalents.TryGetValue(item.Id, out var meta)
                ? item with { Name = First(item.Name, meta.Name), Icon = First(item.Icon, meta.Icon),
                    Type = item.Type ?? meta.Type,
                    Description = First(item.Description, meta.Description), Attributes = item.Attributes is { Count: > 0 } ? item.Attributes : meta.Attributes }
                : item).Concat(metadataTalents.Values.Where(item => !observedIds.Contains(item.Id))).ToArray();
            var metadataConstellations = fallback.Constellations.DistinctBy(item => item.Id).ToDictionary(item => item.Id);
            constellations = constellations.Select(item => metadataConstellations.TryGetValue(item.Id, out var meta)
                ? item with { Name = First(item.Name, meta.Name), Icon = First(item.Icon, meta.Icon),
                    Description = First(item.Description, meta.Description), Position = item.Position ?? meta.Position }
                : item).Concat(fallback.Constellations.Where(item => !constellations.Any(observed => observed.Id == item.Id ||
                    observed.Position is not null && observed.Position == item.Position))).ToArray();
        }
        return detail with { Name = name, Icon = icon, Rarity = rarity, Weapon = weapon, Talents = talents,
            Constellations = constellations.Select(item => item.Unlocked is null && item.Position is int slot && entry.Progression is int count
                ? item with { Unlocked = slot <= count } : item).ToArray() };
    }

    private static CharacterPropertyMetadata? Lookup(int id, CharacterResponseMetadata? metadata) =>
        metadata?.Properties?.GetValueOrDefault(id.ToString(CultureInfo.InvariantCulture));
}
