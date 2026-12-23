// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Metadata;
using FurinaChronicle.Presentation.History;

namespace FurinaChronicle.Tests.Infrastructure.Metadata;

public sealed partial class SnapMetadataClientTests
{
    private const string ChineseAvatar = """
        {"Id":10000089,"Name":"角色","SkillDepot":{"Skills":[{"Id":10891,"Name":"攻击"}]}}
        """;

    [Fact]
    public async Task EnglishAndChineseCanShareAManifestHashAndReopenOfflineWithoutMixingText()
    {
        var requests = new List<string>();
        using var http = new HttpClient(new RecordingHandler(request =>
        {
            string path = request.RequestUri!.AbsolutePath;
            requests.Add(path);
            return path switch
            {
                "/Genshin/CHS/Meta.json" or "/Genshin/EN/Meta.json" => Json("{}"),
                "/Genshin/CHS/Avatar/10000089.json" => Json(ChineseAvatar),
                "/Genshin/EN/Avatar/10000089.json" => Json("""
                    {"Id":10000089,"Name":"Character","SkillDepot":{
                      "Skills":[{"Id":10891,"Name":"Attack","Description":"Deals damage.","Proud":{
                        "Descriptions":["Damage|{param1:F1P}"],"Parameters":[{"Level":1,"Parameters":[0.125]}]}}],
                      "Inherents":[{"Id":892101,"GroupId":8921,"Name":"Passive"}],
                      "Talents":[{"Id":891,"Name":"First","Description":"Adds a charge."}]}}
                    """),
                "/Genshin/EN/Weapon.json" => Json("""[{"Id":11501,"Name":"Sword"}]"""),
                "/Genshin/CHS/Weapon.json" => Json("""[{"Id":11501,"Name":"剑"}]"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        }));
        using (var original = new SnapMetadataClient(new(cacheDirectory, BaseAddress), http))
        {
            Assert.Equal("角色", (await original.ResolveAvatarAsync("10000089"))!.Name);
            Assert.Equal("剑", (await original.ResolveWeaponAsync("11501"))!.Name);
        }
        Assert.True(File.Exists(Path.Combine(cacheDirectory, "current-version.txt")));
        using (var english = new SnapMetadataClient(new(cacheDirectory, BaseAddress, language: "en"), http))
        {
            var avatar = await english.ResolveAvatarAsync("10000089");
            Assert.Equal("en", avatar!.Language);
            Assert.Equal("Character", avatar.Name);
            var weapon = await english.ResolveWeaponAsync("11501");
            Assert.Equal("en", weapon!.Language);
            Assert.Equal("Sword", weapon.Name);
        }
        Assert.Equal(6, requests.Count);
        using var offline = new HttpClient(new RecordingHandler(_ => throw new InvalidOperationException("Unexpected network access.")));
        using var reopened = new SnapMetadataClient(new(cacheDirectory, BaseAddress, language: "en"), offline);
        var mechanics = await reopened.ResolveCharacterMechanicsAsync("10000089",
            [new(10891, CharacterTalent.CombatType, 1, null, null, null, null, null)], CancellationToken.None);
        Assert.Equal("en", mechanics!.Language);
        Assert.Equal("Deals damage.", mechanics.Talents[0].Description);
        Assert.Equal(new CharacterTalentValue("Damage", "12.5%"), Assert.Single(mechanics.Talents[0].Attributes!));
        Assert.Equal(8921, mechanics.Talents[1].Id);
        Assert.Equal("Adds a charge.", Assert.Single(mechanics.Constellations).Description);
        Assert.Equal("Sword", (await reopened.ResolveWeaponAsync("11501"))!.Name);
        using var chinese = new SnapMetadataClient(new(cacheDirectory, BaseAddress), offline);
        Assert.Equal("角色", (await chinese.ResolveAvatarAsync("10000089"))!.Name);
        Assert.Equal("剑", (await chinese.ResolveWeaponAsync("11501"))!.Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{")]
    [InlineData("""{"Id":10000089,"SkillDepot":{"Skills":[null]}}""")]
    [InlineData("""{"Id":10000090,"Name":"Other","SkillDepot":{"Skills":[{"Id":10891,"Name":"Other"}]}}""")]
    public async Task MissingInvalidOrMismatchedEnglishRowsUseChineseAndIdentifyTheFallback(string? avatar)
    {
        using var http = new HttpClient(new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/Genshin/CHS/Meta.json" or "/Genshin/EN/Meta.json" => Json("{}"),
            "/Genshin/EN/Avatar/10000089.json" when avatar is not null => Json(avatar),
            "/Genshin/CHS/Avatar/10000089.json" => Json(ChineseAvatar),
            "/Genshin/EN/Weapon.json" => Json("""[{"Id":11502,"Name":"Other"}]"""),
            "/Genshin/CHS/Weapon.json" => Json("""[{"Id":11501,"Name":"剑"}]"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        }));
        using var snap = new SnapMetadataClient(new(cacheDirectory, BaseAddress, language: "en"), http);

        var item = await snap.ResolveAvatarAsync("10000089");
        Assert.Equal("zh-Hans", item!.Language);
        Assert.Equal("角色", item.Name);
        var mechanics = await snap.ResolveCharacterMechanicsAsync("10000089", [], CancellationToken.None);
        Assert.Equal("zh-Hans", mechanics!.Language);
        Assert.Equal("攻击", Assert.Single(mechanics.Talents).Name);
        var weapon = await snap.ResolveWeaponAsync("11501");
        Assert.Equal("zh-Hans", weapon!.Language);
        Assert.Equal("剑", weapon.Name);
        Assert.Null(await snap.ResolveWeaponAsync("11503"));
    }

    [Fact]
    public async Task BlankPassiveUsesChineseOnlyForMissingFieldsAndKeepsObservedNames()
    {
        using var http = new HttpClient(new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/Genshin/CHS/Meta.json" or "/Genshin/EN/Meta.json" => Json("{}"),
            "/Genshin/EN/Avatar/10000052.json" => Json("""
                {"Id":10000052,"SkillDepot":{
                  "EnergySkill":{"Id":10525,"Name":"Burst","Description":"Burst description"},
                  "Inherents":[{"Id":522301,"GroupId":5223,"Name":"","Description":""}],
                  "Talents":[{"Id":521,"Name":"First","Description":""}]}}
                """),
            "/Genshin/CHS/Avatar/10000052.json" => Json("""
                {"Id":10000052,"SkillDepot":{
                  "EnergySkill":{"Id":10525,"Name":"爆发","Description":"爆发描述"},
                  "Inherents":[{"Id":522301,"GroupId":5223,"Name":"暂缺","Description":"无法参与料理"}],
                  "Talents":[{"Id":521,"Name":"命座","Description":"命座描述"}]}}
                """),
            _ => throw new InvalidOperationException("Unexpected lookup.")
        }));
        using var snap = new SnapMetadataClient(new(cacheDirectory, BaseAddress, language: "en"), http);
        var metadata = new CompositeDomainMetadataService(snap, new StubGachaMetadata("fixture", "fixture", 5));
        var detail = new CharacterDetail(
            "雷电将军", "雷", 5, null, null, "official", null, null, null, null, null, null,
            [new(521, 1, "命座", "official", true, null)],
            [new(10525, 1, 10, "爆发", "official", true, "原文", null),
             new(5223, 2, 1, "官方名称", "official", true, null, null)],
            null, null, null, null, null, null, null, null, null);
        var entry = new InventoryStateEntry(InventoryItemKind.Character, "10000052", null, 1, 90, 1,
            InventoryFieldCoverage.Level, DataCompleteness.Complete, detail);
        var display = await CharacterDetailPresentation.WithMetadataAsync(entry, metadata, sourceLanguage: "zh-cn");
        Assert.NotNull(display);
        var passive = Assert.Single(display.Talents!, item => item.Id == 5223);
        Assert.Equal("官方名称", passive.Name);
        Assert.Equal("无法参与料理", passive.Description);
        var burst = Assert.Single(display.Talents!, item => item.Id == 10525);
        Assert.Equal("Burst", burst.Name);
        Assert.Equal("Burst description", burst.Description);
        Assert.Equal("official", burst.Icon);
        Assert.Equal("First", Assert.Single(display.Constellations!).Name);
        Assert.Equal("命座描述", display.Constellations![0].Description);
    }

    [Fact]
    public async Task UnavailableEnglishManifestReusesOriginalChineseCache()
    {
        using var online = new HttpClient(new RecordingHandler(request =>
            Json(request.RequestUri!.Segments.Last() == "Meta.json" ? "{}" : ChineseAvatar)));
        using (var original = new SnapMetadataClient(new(cacheDirectory, BaseAddress), online))
            Assert.NotNull(await original.ResolveAvatarAsync("10000089"));

        using var offline = new HttpClient(new RecordingHandler(request =>
        {
            Assert.Equal("/Genshin/EN/Meta.json", request.RequestUri!.AbsolutePath);
            throw new HttpRequestException("offline");
        }));
        using var snap = new SnapMetadataClient(new(cacheDirectory, BaseAddress, language: "en"), offline);
        var mechanics = await snap.ResolveCharacterMechanicsAsync("10000089", [], CancellationToken.None);
        Assert.Equal("zh-Hans", mechanics!.Language);
        Assert.Equal("攻击", Assert.Single(mechanics.Talents).Name);
    }

    [Fact]
    public async Task EnglishItemLanguageDoesNotChangeChallengeScheduleLookups()
    {
        using var http = new HttpClient(new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/Genshin/CHS/Meta.json" => Json("{}"),
            "/Genshin/CHS/HardChallengeSchedule.json" => Json("""[{"Id":8,"Name":"一期"}]"""),
            _ => throw new InvalidOperationException("Unexpected request.")
        }));
        using var snap = new SnapMetadataClient(new(cacheDirectory, BaseAddress, language: "en"), http);
        Assert.Equal("一期", (await snap.ResolveScheduleAsync(ChallengeMode.StygianOnslaught, "8"))!.Name);
    }
}
