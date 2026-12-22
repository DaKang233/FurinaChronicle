// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Infrastructure.Metadata;

namespace FurinaChronicle.Tests.Infrastructure.Metadata;

public sealed partial class SnapMetadataClientTests
{
    [Fact]
    public async Task ItemAndScheduleTablesAcceptMixedCaseAndQuotedNumbers()
    {
        using var http = new HttpClient(new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/Genshin/CHS/Meta.json" => Json("""{"Meta":"fixture"}"""),
            "/Genshin/CHS/Avatar/10000089.json" => Json("""
                {"id":"10000089","NAME":"角色","quality":"5",
                 "skillDepot":{"skills":[{"id":"100","name":"技能","proud":{
                     "descriptions":["倍率|{param1:F1P}"],
                     "parameters":[{"level":"2","parameters":["0.125"]}]}}]}}
                """),
            "/Genshin/CHS/Weapon.json" => Json("""[{"id":"11501","name":"武器","rankLevel":"4"}]"""),
            "/Genshin/CHS/RoleCombatSchedule.json" => Json("""
                [{"id":"8","elements":["2","2","4"],"initialAvatars":["10000089"]}]
                """),
            "/Genshin/CHS/HardChallengeSchedule.json" => Json("""[{"id":"8","name":"幽境"}]"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        }));
        using var snap = new SnapMetadataClient(new(cacheDirectory, BaseAddress), http);

        var avatar = await snap.ResolveAvatarAsync("10000089");
        Assert.Equal("角色", avatar!.Name);
        Assert.Equal(5, avatar.Rarity);
        var mechanics = await snap.ResolveCharacterMechanicsAsync("10000089",
            [new(100, CharacterTalent.CombatType, 2, null, null, null, null, null)], CancellationToken.None);
        var talent = Assert.Single(mechanics!.Talents);
        Assert.Equal(new CharacterTalentValue("倍率", "12.5%"), Assert.Single(talent.Attributes!));
        Assert.Equal(4, (await snap.ResolveWeaponAsync("11501"))!.Rarity);
        var theater = await snap.ResolveScheduleAsync(ChallengeMode.ImaginariumTheater, "8");
        Assert.Equal([2, 4], theater!.Theater!.AllowedElements);
        Assert.Equal("10000089", Assert.Single(theater.Theater.InitialAvatarIds));
        Assert.Equal("幽境", (await snap.ResolveScheduleAsync(ChallengeMode.StygianOnslaught, "8"))!.Name);
    }

    [Fact]
    public async Task GeneratedTableReadersKeepTheFirstUsableRowForEachPositiveId()
    {
        using var http = new HttpClient(new RecordingHandler(request =>
            Json(request.RequestUri!.Segments.Last() switch
            {
                "Weapon.json" => """
                    [null,{"Id":11501,"Name":" "},{"Id":11501,"Name":"甲"},{"Id":11501,"Name":"乙"}]
                    """,
                "HardChallengeSchedule.json" => """
                    [null,{"Id":-1,"Name":"无效"},{"Id":8,"Name":"一期"},{"Id":8,"Name":"重复"}]
                    """,
                _ => "{}"
            })));
        using var snap = new SnapMetadataClient(new(cacheDirectory, BaseAddress), http);
        Assert.Equal("甲", (await snap.ResolveWeaponAsync("11501"))!.Name);
        Assert.Equal("一期", (await snap.ResolveScheduleAsync(ChallengeMode.StygianOnslaught, "8"))!.Name);
        Assert.Null(await snap.ResolveScheduleAsync(ChallengeMode.StygianOnslaught, "9"));
    }

    [Fact]
    public async Task AbyssTablesAcceptQuotedIdsAndLongCountsInNestedWaves()
    {
        var files = new Dictionary<string, string>
        {
            ["Meta.json"] = """{"Meta":"fixture"}""",
            ["TowerSchedule.json"] = """[{"id":"9","floorIds":["11"]}]""",
            ["TowerFloor.json"] = """[{"id":"11","index":"12","levelGroupId":"13"}]""",
            ["TowerLevel.json"] = """
                [{"id":"14","groupId":"13","index":"1","firstWaves":[
                    {"type":"11","monsters":[{"id":"105","count":"3000000000"}]}]}]
                """,
            ["Monster.json"] = """[{"id":"15","describeId":"105","name":"测试敌人"}]"""
        };
        using var http = AbyssHttp(files);
        using var snap = new SnapMetadataClient(new(cacheDirectory, BaseAddress), http);
        var schedule = await snap.ResolveScheduleAsync(ChallengeMode.SpiralAbyss, "9");
        var chamber = Assert.Single(Assert.Single(schedule!.Abyss!.Floors).Chambers);
        var monster = Assert.Single(Assert.Single(chamber.Upper.Waves).Monsters);
        Assert.Equal("测试敌人", monster.Name);
        Assert.Equal(3_000_000_000L, monster.Count);
    }

    [Theory]
    [InlineData(31, "Snap.Metadata")]
    [InlineData(32, "GenshinCalculator")]
    public async Task AvatarDepthLimitCountsTheOuterObjectAndKeepsFallback(int nestedArrays, string expectedSource)
    {
        string payload = "{\"Name\":\"角色\",\"Extra\":" +
            new string('[', nestedArrays) + "0" + new string(']', nestedArrays) + "}";
        using var http = new HttpClient(new RecordingHandler(request =>
            Json(request.RequestUri!.Segments.Last() == "Meta.json" ? "{}" : payload)));
        using var snap = new SnapMetadataClient(new(cacheDirectory, BaseAddress), http);
        var composite = new CompositeDomainMetadataService(snap, new StubGachaMetadata("备用名称", "fixture", 5));

        var item = await composite.ResolveItemAsync(InventoryItemKind.Character, "10000089");
        Assert.Equal(expectedSource, item!.Source);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"Name":"角色","Quality":"bad"}""")]
    public async Task InvalidAvatarDataRemainsOptional(string malformed)
    {
        using var http = new HttpClient(new RecordingHandler(request =>
            Json(request.RequestUri!.Segments.Last() == "Meta.json" ? "{}" : malformed)));
        using var snap = new SnapMetadataClient(new(cacheDirectory, BaseAddress), http);

        Assert.Null(await snap.ResolveAvatarAsync("10000089"));
        var composite = new CompositeDomainMetadataService(snap, new StubGachaMetadata("备用名称", "fixture", 5));
        var item = await composite.ResolveItemAsync(InventoryItemKind.Character, "10000089");
        Assert.Equal("备用名称", item!.Name);
        Assert.Equal("GenshinCalculator", item.Source);
    }
}
