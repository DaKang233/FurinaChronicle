// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Tests.Presentation.History;

public sealed class CharacterLabelsTests
{
    private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo(AppLanguage.SimplifiedChinese);

    [Theory]
    [InlineData(2000, "Max HP")]
    [InlineData(4, "Base ATK")]
    [InlineData(6, "ATK")]
    [InlineData(20, "CRIT Rate")]
    [InlineData(42, "Hydro DMG Bonus")]
    [InlineData(56, "Cryo RES")]
    [InlineData(999999, "Max Stamina")]
    public void StatsUsePropertyIdsAcrossLanguages(int id, string label)
    {
        Assert.Equal(label, CharacterLabels.Stat(id, "来源名称", "zh-cn"));
        Assert.Equal(label, CharacterLabels.Stat(id, " ", "en"));
        Assert.Equal("Official label", CharacterLabels.Stat(id, "Official label", "en-us"));
        Assert.Equal("未注明语言", CharacterLabels.Stat(id, "未注明语言"));
    }

    [Theory]
    [InlineData(1, "生之花", "Flower of Life")]
    [InlineData(2, "死之羽", "Plume of Death")]
    [InlineData(3, "时之沙", "Sands of Eon")]
    [InlineData(4, "空之杯", "Goblet of Eonothem")]
    [InlineData(5, "理之冠", "Circlet of Logos")]
    public void ArtifactSlotsUseTheGameRecordPosition(int id, string chinese, string english)
    {
        Assert.Equal(english, CharacterLabels.ArtifactSlot(id, chinese, "zh-cn"));
        Assert.Equal(chinese, AppLanguage.Text(english, Chinese));
        Assert.Equal("Original", CharacterLabels.ArtifactSlot(id, "Original", "en"));
    }

    [Theory]
    [InlineData(1, "单手剑", "Sword")]
    [InlineData(10, "法器", "Catalyst")]
    [InlineData(11, "双手剑", "Claymore")]
    [InlineData(12, "弓", "Bow")]
    [InlineData(13, "长柄武器", "Polearm")]
    public void WeaponTypesUseTheirOwnIdSpace(int id, string chinese, string english)
    {
        Assert.Equal(english, CharacterLabels.WeaponType(id, chinese, "zh-Hans"));
        Assert.Equal(chinese, AppLanguage.Text(english, Chinese));
        Assert.Equal("Original", CharacterLabels.WeaponType(id, "Original", "en"));
    }

    [Fact]
    public void UnknownIdsNeverTranslateByMatchingTheSourceLabel()
    {
        Assert.Equal("体力上限", AppLanguage.Text("Max Stamina", Chinese));
        Assert.Equal("生命值上限", CharacterLabels.Stat(9876, "生命值上限", "zh-cn"));
        Assert.Equal("Stat 9876", CharacterLabels.Stat(9876, null, "zh-cn"));
        Assert.Equal("生之花", CharacterLabels.ArtifactSlot(null, "生之花", "zh-cn"));
        Assert.Equal("单手剑", CharacterLabels.WeaponType(2, "单手剑", "zh-cn"));
        Assert.Null(CharacterLabels.WeaponType(null, null));
    }
}
