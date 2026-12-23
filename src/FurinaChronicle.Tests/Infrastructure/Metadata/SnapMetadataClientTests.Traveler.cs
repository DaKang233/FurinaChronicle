// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Infrastructure.Metadata;

namespace FurinaChronicle.Tests.Infrastructure.Metadata;

public sealed partial class SnapMetadataClientTests
{
    [Theory]
    [InlineData("10000005", "anemo", "Wind", 100543, 10067, 10068, 71)]
    [InlineData("10000007", "geo", "Rock", 100555, 10077, 10078, 91)]
    [InlineData("10000005", "electro", "Electric", 100546, 10602, 10605, 101)]
    [InlineData("10000007", "dendro", "Grass", 100557, 10117, 10118, 111)]
    [InlineData("10000005", "hydro", "Water", 100542, 10087, 10088, 61)]
    [InlineData("10000007", "pyro", "Fire", 100551, 10097, 10098, 51)]
    [InlineData("10000005", "cryo", "Ice", 100544, 10127, 10128, 81)]
    public async Task TravelerSelectsKitAndUsesObservedSkillLevel(
        string avatar, string suffix, string element, int normal, int skill, int burst, int firstConstellation)
    {
        string id = $"{avatar}-{suffix}";
        int requests = 0;
        using var http = new HttpClient(new RecordingHandler(request =>
        {
            requests++;
            Assert.Equal($"https://gi.yatta.moe/api/v2/en/avatar/{id}", request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
            return Json(TravelerFixture(id, element, normal, skill, burst, firstConstellation));
        }));
        var observed = new[] { Observed(skill, 2), Observed(burst, 1) };
        using (var reader = new SnapMetadataClient(new(cacheDirectory, BaseAddress, language: "en"), http))
        {
            var result = await reader.ResolveCharacterMechanicsAsync(avatar, observed, CancellationToken.None);
            Assert.NotNull(result);
            Assert.Equal("en", result.Language);
            Assert.Equal([normal, skill, burst], result.Talents.Select(item => item.Id));
            Assert.Equal(new CharacterTalentValue("Fixture DMG", "12.5%"),
                Assert.Single(result.Talents[1].Attributes!));
            Assert.Null(result.Talents[1].Icon);
            Assert.Equal(firstConstellation + 5, result.Constellations[5].Id);
            Assert.Equal(6, result.Constellations[5].Position);
        }

        using var offline = new SnapMetadataClient(new(cacheDirectory, BaseAddress, language: "en"), http);
        Assert.NotNull(await offline.ResolveCharacterMechanicsAsync(avatar, observed, CancellationToken.None));
        Assert.Equal(1, requests);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100540, 10067)]
    [InlineData(10067, 10078)]
    [InlineData(100553, 10068)]
    public async Task TravelerDoesNotGuessAnUnobservedOrConflictingKit(int first, int second)
    {
        using var http = new HttpClient(new RecordingHandler(_ => throw new InvalidOperationException("Unexpected lookup.")));
        using var reader = new SnapMetadataClient(new(cacheDirectory, BaseAddress, language: "en"), http);
        var observed = new[] { first, second }.Where(id => id > 0).Select(id => Observed(id, 1)).ToArray();
        Assert.Null(await reader.ResolveCharacterMechanicsAsync("10000005", observed, CancellationToken.None));
    }

    [Fact]
    public async Task WrongVariantIsDiscardedBeforeTheChineseFallbackIsCached()
    {
        using var http = new HttpClient(new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v2/en/avatar/10000007-pyro" => Json(TravelerFixture("10000007-hydro", "Water", 100552, 10087, 10088, 61)),
            "/api/v2/chs/avatar/10000007-pyro" => Json(TravelerFixture("10000007-pyro", "Fire", 100551, 10097, 10098, 51)),
            _ => throw new InvalidOperationException("Unexpected lookup."),
        }));
        using var reader = new SnapMetadataClient(new(cacheDirectory, BaseAddress, language: "en"), http);
        var observed = new[] { Observed(10097, 2), Observed(10098, 1) };
        var fallback = await reader.ResolveCharacterMechanicsAsync("10000007", observed, CancellationToken.None);
        Assert.NotNull(fallback);
        Assert.Equal("zh-Hans", fallback.Language);
        Assert.Equal([100551, 10097, 10098], fallback.Talents.Select(item => item.Id));
        Assert.Single(Directory.EnumerateFiles(cacheDirectory, "*.json", SearchOption.AllDirectories));
    }

    private static CharacterTalent Observed(int id, int level) => new(id, 1, level, null, null, null, null, null);

    private static string TravelerFixture(string id, string element, int normal, int skill, int burst, int firstConstellation)
    {
        string constellations = string.Join(",", Enumerable.Range(0, 6).Select(position =>
            $$"""
            "{{position}}":{"talentId":{{firstConstellation + position}},"name":"Fixture constellation","description":"Fixture"}
            """));
        return $$"""
            {"data":{"id":"{{id}}","element":"{{element}}","talent":{
              "0":{"skillId":{{normal}},"type":0,"name":"Fixture normal","description":"Fixture"},
              "1":{"skillId":{{skill}},"type":0,"name":"Fixture skill","description":"Fixture","icon":"Ignored",
                "promote":{"2":{"description":["Fixture DMG|{param1:F1P}"],"params":[0.125]} } },
              "3":{"skillId":{{burst}},"type":1,"name":"Fixture burst","description":"Fixture"}
            },"constellation":{ {{constellations}} } } }
            """;
    }
}
