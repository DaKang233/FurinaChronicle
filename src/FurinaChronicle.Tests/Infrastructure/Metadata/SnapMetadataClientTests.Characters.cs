// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Metadata;
using FurinaChronicle.Presentation.History;

namespace FurinaChronicle.Tests.Infrastructure.Metadata;

public sealed partial class SnapMetadataClientTests
{
    [Theory]
    [InlineData(false, false, 205101, 8921)]
    [InlineData(true, false, 2051, 8921)]
    [InlineData(false, true, 205101, 892101)]
    [InlineData(true, true, 205101, 892101)]
    public async Task SpecialAndInherentSkillsUseExactObservedIdsBeforeKnownGroups(
        bool hasGroup, bool hasExact, int expectedSpecial, int expectedInherent)
    {
        using var http = new HttpClient(new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/Genshin/EN/Meta.json" => Json("{}"),
            "/Genshin/EN/Avatar/10000089.json" => Json("""
                {"Id":10000089,"SkillDepot":{
                  "SpecialSkills":[{"Id":205101,"GroupId":2051,"Name":"Special","Proud":{
                    "Descriptions":["Healing|{param1:F2P} Max HP+{param2:I}"],
                    "Parameters":[{"Level":1,"Parameters":[0.048,462.2253]}]}}],
                  "Inherents":[{"Id":892101,"GroupId":8921,"Name":"Passive"}]}}
                """),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        }));
        using var snap = new SnapMetadataClient(new(cacheDirectory, BaseAddress, language: "en"), http);
        var observed = new List<CharacterTalent>();
        if (hasGroup)
        {
            observed.Add(new(2051, null, null, null, null, null, null, null));
            observed.Add(new(2051, null, 1, null, null, null, null, null));
            observed.Add(new(8921, CharacterTalent.InherentType, 1, null, null, null, null, null));
        }
        if (hasExact)
        {
            observed.Add(new(205101, null, null, null, null, null, null, null));
            observed.Add(new(892101, CharacterTalent.InherentType, null, null, null, null, null, null));
        }

        var metadata = await snap.ResolveCharacterMechanicsAsync("10000089", observed, CancellationToken.None);
        Assert.Equal([expectedSpecial, expectedInherent], metadata!.Talents.Select(item => item.Id));
        if (hasGroup && !hasExact)
            Assert.Equal(new CharacterTalentValue("Healing", "4.80% Max HP+462"), Assert.Single(metadata.Talents[0].Attributes!));
        else
            Assert.Null(metadata.Talents[0].Attributes);
    }

    [Fact]
    public async Task CharacterTalents_ShowAllLeveledTypesByDefaultAndMergePassiveMetadata()
    {
        using var http = new HttpClient(new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/Genshin/CHS/Meta.json" => Json("""{"Meta":"fixture"}"""),
            "/Genshin/CHS/Avatar/10000089.json" => Json("""
                {"Id":10000089,"SkillDepot":{
                  "Skills":[{"Id":10891,"Name":"Normal"},{"Id":10892,"Name":"Skill"}],
                  "EnergySkill":{"Id":10895,"Name":"Burst"},
                  "SpecialSkills":[{"Id":100,"Name":"Alternate"}],
                  "Inherents":[{"Id":892101,"GroupId":8921,"Name":"Localized static name","Description":"Mechanics"},
                               {"Id":892201,"GroupId":8922,"Name":"First passive"}]}}
                """),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));
        using var snap = new SnapMetadataClient(new(cacheDirectory, BaseAddress), http);
        var metadata = new CompositeDomainMetadataService(snap, new StubGachaMetadata("Fixture", "fixture", 5));
        var detail = new CharacterDetail(
            Name: "Fixture", Element: "Hydro", Rarity: 5, Friendship: null, Ascension: null,
            Icon: "fixture", SideIcon: null, Portrait: null, CardImage: null, IsFeatured: null, WeaponType: null,
            Weapon: null, Constellations: null,
            Talents: [new(10891, CharacterTalent.CombatType, 1, "Normal", null, true, null, null),
                new(8921, CharacterTalent.InherentType, 1, "First passive", null, true, null, null),
                new(9000, 3, 1, "Official extra", null, true, null, null),
                new(9001, null, 2, "Unclassified", null, false, null, null)],
            SelectedStats: null, BaseStats: null, AdvancedStats: null, ElementalStats: null,
            Artifacts: null, Costumes: null, ArtifactRecommendation: null, IsTpsUnlocked: null, WeaponSkin: null);
        var entry = new InventoryStateEntry(InventoryItemKind.Character, "10000089", null, 1, 1, null,
            InventoryFieldCoverage.Level, DataCompleteness.Complete, detail);

        int[] leveledIds = [10891, 8921, 9000, 9001];
        Assert.Equal(leveledIds,
            CharacterDetailPresentation.VisibleTalents(detail, developerMode: false).Select(item => item.Id));
        var enriched = await CharacterDetailPresentation.WithMetadataAsync(entry, metadata);
        Assert.NotNull(enriched);
        Assert.Equal(leveledIds,
            CharacterDetailPresentation.VisibleTalents(enriched, developerMode: false).Select(item => item.Id));
        var all = CharacterDetailPresentation.VisibleTalents(enriched, developerMode: true).ToArray();
        Assert.Equal(8, all.Length);
        var passive = Assert.Single(all, item => item.Id == 8921);
        Assert.Equal(1, passive.Level);
        Assert.Equal("First passive", passive.Name);
        Assert.Equal("Mechanics", passive.Description);
        Assert.DoesNotContain(all, item => item.Id is 892101 or 892201);
        Assert.Contains(all, item => item.Id == 10892 && item.Type == CharacterTalent.CombatType && item.Level is null);
        Assert.Contains(all, item => item.Id == 8922 && item.Level is null);
        Assert.Contains(all, item => item.Id == 100);
        Assert.Contains(all, item => item.Id == 9000);
        Assert.Null(detail.Talents![1].Description);

        var oldDetail = detail with { Talents = [passive with { Level = null }, passive] };
        Assert.Equal(1, Assert.Single(CharacterDetailPresentation.VisibleTalents(oldDetail, developerMode: false)).Level);
        Assert.Equal(1, Assert.Single(CharacterDetailPresentation.VisibleTalents(oldDetail, developerMode: true)).Level);
    }
}
