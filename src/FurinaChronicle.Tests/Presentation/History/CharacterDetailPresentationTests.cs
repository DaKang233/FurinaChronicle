// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Presentation.History;

namespace FurinaChronicle.Tests.Presentation.History;

public sealed class CharacterDetailPresentationTests
{
    [Theory]
    [InlineData("火", "Pyro", "fire", 40, 50)]
    [InlineData("雷", "Electro", "electric", 41, 51)]
    [InlineData("水", "Hydro", "water", 42, 52)]
    [InlineData("草", "Dendro", "grass", 43, 53)]
    [InlineData("风", "Anemo", "wind", 44, 54)]
    [InlineData("岩", "Geo", "rock", 45, 55)]
    [InlineData("冰", "Cryo", "ice", 46, 56)]
    public void ElementAliasesSelectTheSameIconAndDamageStat(string name, string code, string key, int damage, int resistance)
    {
        foreach (string value in new[] { name, code, key.ToUpperInvariant() })
        {
            Assert.Equal(key, CharacterDetailPresentation.ElementIcon(value));
            Assert.Equal($"ui_gcg_buff_common_element_{key}.png", CharacterDetailPresentation.ElementAssetName(value));
            var detail = Detail(value) with { ElementalStats = [new(damage, null, null, "46.6%")] };
            var stat = CharacterDetailPresentation.Overview(detail, null)[4];
            Assert.Equal(damage, stat.Id);
            Assert.Equal(code + " DMG Bonus", stat.Name);
            Assert.Equal("46.6%", stat.Total);
            Assert.Null(stat.Icon);
        }
        Assert.Equal(code + " RES", CharacterDetailPresentation.StatName(resistance, null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unknown")]
    public void UnknownElementLeavesTheIconBlankAndKeepsThePhysicalDamageSlot(string? element)
    {
        Assert.Null(CharacterDetailPresentation.ElementAssetName(element));
        var stats = CharacterDetailPresentation.Overview(Detail(element), null);
        Assert.Equal([2000, 2001, 2002, 28, 30, 20, 22, 26, 27, 23], stats.Select(stat => stat.Id));
        Assert.Equal("Physical DMG Bonus", stats[4].Name);
        Assert.All(stats, stat => Assert.Equal("—", stat.Total));
    }

    [Fact]
    public void LabelsAndIconsPreferObservedMetadataIndependentlyAndOnlyTotalsSplitBaseAndBonus()
    {
        const string icon = "https://act-webstatic.mihoyo.com/props/hydro.png";
        var metadata = new CharacterResponseMetadata(new Dictionary<string, CharacterPropertyMetadata>
        {
            ["42"] = new(42, " ", icon, null),
            ["2000"] = new(2000, "生命上限", null, null),
        }, null, null, null, null);
        var health = CharacterDetailPresentation.Project(new(2000, "101", "8", "109"), metadata);
        Assert.Equal("生命上限", health.Name);
        Assert.Equal("101", health.Base);
        Assert.Equal("+8", health.SignedBonus);
        Assert.Null(health.Icon);
        Assert.Equal(health.Name, CharacterDetailPresentation.StatName(2000, metadata));
        var hydro = CharacterDetailPresentation.Project(new(42, "0.0%", "46.6%", "46.6%"), metadata);
        Assert.Equal("Hydro DMG Bonus", hydro.Name);
        Assert.Equal(icon, hydro.Icon);
        Assert.Null(hydro.Base);
        Assert.Null(hydro.SignedBonus);
        Assert.Equal("Stat 9999", CharacterDetailPresentation.StatName(9999, metadata));
    }

    [Fact]
    public void WeaponStatsPreserveOrderAndOmitMissingValues()
    {
        var weapon = new CharacterWeaponDetail(1, null, null, null, null, null, null, null, null, null,
            new(4, "510", null, null), new(22, null, null, "88.2%"));
        var stats = CharacterDetailPresentation.WeaponStats(weapon, null);
        Assert.Equal([4, 22], stats.Select(stat => stat.Id));
        Assert.Equal("510", stats[0].Total);
        Assert.Equal("88.2%", stats[1].Total);
        Assert.Equal(22, Assert.Single(CharacterDetailPresentation.WeaponStats(weapon with { MainStat = null }, null)).Id);
        Assert.Empty(CharacterDetailPresentation.WeaponStats(weapon with { MainStat = null, SecondaryStat = null }, null));
    }

    [Theory]
    [InlineData("https://enka.network/ui/icon.png")]
    [InlineData("https://a.mihoyo.com/icon.png")]
    [InlineData("https://a.hoyolab.com/icon.png")]
    [InlineData("https://a.hoyoverse.com/icon.png")]
    [InlineData("https://a.yuanshen.com/icon.png")]
    [InlineData("https://a.miyoushe.com/icon.png")]
    public void CharacterArtworkKeepsKnownSources(string url) =>
        Assert.Equal(url, CharacterDetailPresentation.ArtworkUri(url)?.AbsoluteUri);

    [Theory]
    [InlineData(null)]
    [InlineData("icon.png")]
    [InlineData("http://a.mihoyo.com/icon.png")]
    [InlineData("https://a.mihoyo.com.invalid/icon.png")]
    [InlineData("https://notmihoyo.com/icon.png")]
    [InlineData("https://cdn.enka.network/icon.png")]
    [InlineData("https://test@enka.network/icon.png")]
    [InlineData("https://enka.network:444/icon.png")]
    public void CharacterArtworkRejectsUnknownSources(string? url) =>
        Assert.Null(CharacterDetailPresentation.ArtworkUri(url));

    private static CharacterDetail Detail(string? element) => new(
        Name: null, Element: element, Rarity: null, Friendship: null, Ascension: null,
        Icon: null, SideIcon: null, Portrait: null, CardImage: null, IsFeatured: null, WeaponType: null,
        Weapon: null, Constellations: null, Talents: null, SelectedStats: null, BaseStats: null,
        AdvancedStats: null, ElementalStats: null, Artifacts: null, Costumes: null,
        ArtifactRecommendation: null, IsTpsUnlocked: null, WeaponSkin: null);
}
