// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Gacha;

namespace FurinaChronicle.Tests.Core.Gacha;

public sealed class GachaPoolGroupResolverTests
{
    [Fact]
    public void EventCatalogsAcceptOnlyTheirOwnScheduledPools()
    {
        static GachaPoolGroup[] Groups(GachaGame game) => Enum.GetValues<GachaPoolGroup>()
            .Where(group => GachaPoolGroupResolver.HasEventPeriods(group, game)).ToArray();

        Assert.Equal(GachaGame.GenshinImpact, GachaSystem.Prayer.GetMetadataGame());
        Assert.Equal(GachaGame.GenshinBeyond, GachaSystem.Ode.GetMetadataGame());
        Assert.Equal([GachaPoolGroup.CharacterEvent, GachaPoolGroup.WeaponEvent, GachaPoolGroup.Chronicled],
            Groups(GachaGame.GenshinImpact));
        Assert.Equal([GachaPoolGroup.EventOde], Groups(GachaGame.GenshinBeyond));
        Assert.Empty(Groups(GachaGame.HonkaiStarRail));
        Assert.Empty(Groups(GachaGame.ZenlessZoneZero));
    }

    [Fact]
    public void EveryDeclaredCodeRoundTripsWithinItsOwnSystem()
    {
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in Enum.GetValues<GachaPoolGroup>().Where(g => g != GachaPoolGroup.Unknown))
        {
            var definition = GachaPoolGroupResolver.RequireDefinition(group);
            Assert.NotEmpty(definition.Types);
            foreach (var code in definition.Types)
            {
                Assert.True(unique.Add(code));
                Assert.Equal(group, GachaPoolGroupResolver.FromType(code));
                Assert.Equal(definition.System, GachaSystems.SystemFor(code));
                Assert.Equal(definition.QueryType, GachaSystems.NormalizeType(code));
            }
        }
        Assert.Equal(["100", "1000", "200", "2000", "20011", "20012", "20021", "20022", "301", "302", "400", "500"],
            unique.Order(StringComparer.Ordinal));
        Assert.Null(GachaPoolGroupResolver.Definition(GachaPoolGroup.Unknown));
        Assert.Throws<ArgumentOutOfRangeException>(() => GachaPoolGroupResolver.RequireDefinition(GachaPoolGroup.Unknown));
        Assert.Equal("999", GachaSystems.NormalizeType("999"));
    }

    [Theory]
    [InlineData(null, "1000", GachaPoolGroup.StandardOde)]
    [InlineData(" ", " 20011 ", GachaPoolGroup.EventOde)]
    [InlineData("2000", "20022", GachaPoolGroup.EventOde)]
    [InlineData("301", "301", GachaPoolGroup.CharacterEvent)]
    [InlineData("301", "400", GachaPoolGroup.CharacterEvent)]
    [InlineData(null, "400", GachaPoolGroup.CharacterEvent)]
    [InlineData("302", "302", GachaPoolGroup.WeaponEvent)]
    [InlineData("200", "200", GachaPoolGroup.Standard)]
    [InlineData("100", "100", GachaPoolGroup.Novice)]
    [InlineData("500", "500", GachaPoolGroup.Chronicled)]
    [InlineData(null, "999", GachaPoolGroup.Unknown)]
    public void Resolve_MapsRawTypesToDisplayGroups(
        string? uigfType,
        string? gachaType,
        GachaPoolGroup expected)
    {
        Assert.Equal(
            expected,
            GachaPoolGroupResolver.Resolve(uigfType, gachaType));
    }
}
