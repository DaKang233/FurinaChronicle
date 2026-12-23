// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Metadata;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Metadata;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Abstractions;

namespace FurinaChronicle.Tests.Presentation.History;

public sealed class GameTextTests
{
    [Theory]
    [InlineData("zh-cn", "zh-Hans", "官方原名", "官方原名")]
    [InlineData("zh-Hans", "en", "官方原名", "Furina")]
    [InlineData("en_US", "en-GB", "Official spelling", "Official spelling")]
    [InlineData("en", "zh-Hans", "Furina", "芙宁娜")]
    [InlineData("zh-tw", "zh-Hans", "芙寧娜", "芙宁娜")]
    [InlineData("ja", "de", "フリーナ", "Furina")]
    [InlineData(null, "en", "  芙宁娜 ", "Furina")]
    [InlineData(null, "en", "  Furina ", "  Furina ")]
    [InlineData(null, "en", "玩家自定义", "玩家自定义")]
    [InlineData(null, "en", null, "Furina")]
    public void LocalizesOnlyWithinAnAlreadyIdentifiedItem(
        string? language, string target, string? source, string expected)
    {
        var names = EmbeddedDisplayNames.Get(DisplayNameKind.Character, "10000089");
        Assert.Equal(expected, GameText.ItemName(names, source, language, target));
    }

    [Fact]
    public void MissingEnglishUsesChineseAndDoesNotMaskTheOfficialChineseSpelling()
    {
        var names = new Dictionary<string, string> { ["chs"] = "简中", ["en"] = " " };
        Assert.Equal("简中", GameText.ItemName(names, "原文", "ja", "en"));
        Assert.Equal("简中", GameText.ItemName(names, null, null, "ko"));
        Assert.Equal("原文", GameText.ItemName(names, "原文", "zh-cn", "en"));
        Assert.Equal("官方", GameText.Select("官方", "zh-cn", "静态译名", "zh-Hans"));
        Assert.Equal("Official", GameText.Select("Official", "en", "Metadata", "en"));
        Assert.Equal("原文", GameText.Select("原文", null, "Metadata", "en"));
        Assert.Null(GameText.RecordLanguage(new(DataOrigin.StandardImport, source: new("miyoushe"))));
        Assert.Null(GameText.RecordLanguage(new(DataOrigin.OfficialApi, source: new("other"))));
    }

    [Theory]
    [InlineData(DisplayNameKind.Character, 124)]
    [InlineData(DisplayNameKind.Weapon, 256)]
    [InlineData(DisplayNameKind.Artifact, 4380)]
    [InlineData(DisplayNameKind.ArtifactSet, 67)]
    public void OfflineCatalogHasBothLanguagesForEveryIncludedId(DisplayNameKind category, int expected)
    {
        var names = EmbeddedDisplayNames.Items(category).ToArray();
        Assert.Equal(expected, names.Length);
        Assert.All(names, row =>
        {
            Assert.False(string.IsNullOrWhiteSpace(row.Value["chs"]));
            Assert.False(string.IsNullOrWhiteSpace(row.Value["en"]));
        });
        Assert.Null(EmbeddedDisplayNames.Get(category, "0"));
    }

    [Fact]
    public async Task OfflineTeamNamesUseTheCharacterIdAndKeepOfficialEnemyAndBlessingText()
    {
        var stage = new ChallengeStageResult("1", 1, OccurrenceTime.Unknown,
            [new("10000089", "芙宁娜", null, 90, 5, element: "水"), new("11501", "未收录角色", null, null, null)],
            ["原始祝福效果"], [new("原始敌方名称", 100, null)]);
        var observation = new ChallengeObservation(ChallengeObservationId.New(), Guid.NewGuid(),
            ChallengeMode.ImaginariumTheater, "37", null, null, DataCompleteness.Complete, [],
            new(DataOrigin.OfficialApi, source: new("miyoushe")), [stage]);
        var view = await HistoryObservationViewBuilder.ChallengeAsync(observation, new EmbeddedDisplayNames(), "fixture");
        Assert.Contains("Furina", view.Detail);
        Assert.Contains("Hydro", view.Detail);
        Assert.Contains("原始敌方名称", view.Detail);
        Assert.Contains("原始祝福效果", view.Detail);
        var team = Assert.Single(Assert.Single(Assert.Single(view.DetailSections).Battles).Groups, g => g.Title == "Team");
        Assert.Equal(["Furina", "未收录角色"], team.Portraits.Select(p => p.ShortName));
        Assert.Equal("芙宁娜", stage.Participants[0].Name);
    }

    [Theory]
    [InlineData("miyoushe")]
    [InlineData("hoyolab")]
    public async Task CharacterDisplayLocalizesStaticTextAndPreservesSavedStateAndClipboard(string provider)
    {
        var detail = new CharacterDetail(
            "芙宁娜", "Hydro", 5, 10, 6, "official-avatar", null, null, null, null, 1,
            new(11513, "静水流涌之辉", "official-weapon", 1, "单手剑", 5, 90, 2, 6, null, null, null),
            [new(891, 1, "命座名", "official-constellation", true, "命座描述")],
            [new(10892, 1, 10, "孤心沙龙", "official-talent", true, "机制原文",
                [new("伤害", "12.50%"), new("持续时间", "30秒"), new("固定数值", "20.00"),
                 new("不同倍率", "17%"), new("不同单位", "10%"), new("无法核实", "随等级而变")],
                new(true, true, "强化原文")),
             new(10895, 1, 1, "爆发", null, false, "原文", [new("不可按行猜测", "10")]),
             new(3001, 2, 1, "未知技能", null, false, "未知机制", null)],
            null, [new(2000, "15307", "24180", "39487")], null, null,
            [new(32544, 1, "生之花", "黄金乐曲的变奏", "official-artifact", 5, 20, new(15032, "黄金剧团", null),
                 new(2, "4780", null), [new(20, "10.5%", 3)]),
             new(9999999, 8, "原部位", "未知圣遗物", null, null, null, null, null, null)],
            null, null, null, null);
        var entry = new InventoryStateEntry(InventoryItemKind.Character, "10000089", null, 1, 90, 1,
            InventoryFieldCoverage.Level, DataCompleteness.Complete, detail);
        var observation = new ItemStateObservation(ItemObservationId.New(), Guid.NewGuid(), entry.Kind,
            DataCompleteness.Complete, [entry], new(DataOrigin.OfficialApi, source: new(provider)),
            new(new Dictionary<string, CharacterPropertyMetadata> { ["2000"] = new(2000, "生命上限", "hp-icon", null) },
                null, null, null, null));
        var metadata = new Mechanics();
        var original = CharacterDetailPresentation.Export(observation);
        string? language = GameText.RecordLanguage(observation.Provenance);
        Assert.Equal("Furina", CharacterDetailPresentation.DisplayName(entry, metadata, language));
        var view = await CharacterDetailPresentation.WithMetadataAsync(entry, metadata, sourceLanguage: language);
        Assert.NotNull(view);
        Assert.Equal("Furina", view.Name);
        Assert.Equal("official-avatar", view.Icon);
        Assert.Equal("Splendor of Tranquil Waters", view.Weapon!.Name);
        Assert.Equal("Sword", view.Weapon.TypeName);
        Assert.Equal("official-weapon", view.Weapon.Icon);
        var flower = view.Artifacts![0];
        Assert.Equal("Golden Song's Variation", flower.Name);
        Assert.Equal("Golden Troupe", flower.Set!.Name);
        Assert.Equal("Flower of Life", flower.SlotName);
        Assert.Equal("official-artifact", flower.Icon);
        Assert.Same(detail.Artifacts![0].SubStats, flower.SubStats);
        Assert.Equal("未知圣遗物", view.Artifacts[1].Name);
        Assert.Equal("原部位", view.Artifacts[1].SlotName);
        var properties = CharacterDetailPresentation.DisplayProperties(observation);
        Assert.Equal(new CharacterStatView(2000, "Max HP", "15307", "24180", "39487", "hp-icon"),
            CharacterDetailPresentation.Overview(view, properties)[0]);
        Assert.Equal("official-constellation", view.Constellations![0].Icon);
        Assert.True(view.Constellations[0].Unlocked);
        Assert.Equal("C1", view.Constellations[0].Name);
        Assert.Equal("C1 text", view.Constellations[0].Description);
        var skill = view.Talents![0];
        Assert.Equal("Salon Solitaire", skill.Name);
        Assert.Equal("Skill text", skill.Description);
        Assert.Equal("强化原文", skill.Enhancement!.Description);
        Assert.Equal(10, skill.Level);
        Assert.Equal("official-talent", skill.Icon);
        Assert.Equal(new CharacterTalentValue("Damage", "12.50%"), skill.Attributes![0]);
        Assert.Equal(new CharacterTalentValue("Duration", "30s"), skill.Attributes[1]);
        Assert.Equal(new CharacterTalentValue("Value", "20.00"), skill.Attributes[2]);
        Assert.Equal(detail.Talents![0].Attributes!.Skip(3), skill.Attributes.Skip(3));
        Assert.Same(detail.Talents[1].Attributes, view.Talents[1].Attributes);
        Assert.Same(detail.Talents[2], view.Talents[2]);
        Assert.Contains("Furina", (await CharacterObservationCard.FromObservationAsync(observation, metadata)).Detail);
        Assert.Equal(original, CharacterDetailPresentation.Export(observation));
        Assert.Contains("机制原文", original);
        Assert.DoesNotContain("Salon Solitaire", original);
        var same = await CharacterDetailPresentation.WithMetadataAsync(entry, metadata, sourceLanguage: "en-us");
        Assert.Equal(detail.Talents[0], same!.Talents![0]);
        Assert.Equal(detail.Constellations![0], same.Constellations![0]);
    }

    private sealed class Mechanics : IDomainMetadataService
    {
        public IReadOnlyDictionary<string, string>? GetDisplayNames(DisplayNameKind kind, string typeId) =>
            EmbeddedDisplayNames.Get(kind, typeId);

        public ValueTask<DomainItemMetadata?> ResolveItemAsync(InventoryItemKind kind, string typeId,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("Unexpected network lookup.");

        public ValueTask<ChallengeScheduleMetadata?> ResolveScheduleAsync(ChallengeMode mode, string seasonId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public ValueTask<CharacterMechanicsMetadata?> ResolveCharacterMechanicsAsync(
            string typeId, IReadOnlyList<CharacterTalent> observedTalents, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<CharacterMechanicsMetadata?>(new(
                [new(10892, 1, null, "Salon Solitaire", "static-icon", null, "Skill text",
                    [new("Damage", "12.5%"), new("Duration", "30s"), new("Value", "20"),
                     new("Changed", "18%"), new("Different unit", "10"), new("Unknown", "Changes")]),
                 new(10895, 1, null, null, null, null, null, [new("Other", "10"), new("Extra", "20")])],
                [new(891, 1, "C1", "static-icon", false, "C1 text")], "en"));
    }
}
