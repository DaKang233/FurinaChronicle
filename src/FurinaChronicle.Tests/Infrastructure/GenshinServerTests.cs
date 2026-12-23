// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Infrastructure.MiHoYo;

namespace FurinaChronicle.Tests.Infrastructure;

public sealed class GenshinServerTests
{
    [Theory]
    [InlineData(GameServerRegion.ChinaOfficial, "cn_gf01", false, 8)]
    [InlineData(GameServerRegion.ChinaBilibili, "cn_qd01", false, 8)]
    [InlineData(GameServerRegion.America, "os_usa", true, -5)]
    [InlineData(GameServerRegion.Europe, "os_euro", true, 1)]
    [InlineData(GameServerRegion.Asia, "os_asia", true, 8)]
    [InlineData(GameServerRegion.TaiwanHongKongMacao, "os_cht", true, 8)]
    public void BothDirectionsShareOneDefinitionAndCollectionChecksTheRealm(
        GameServerRegion region, string code, bool overseas, int hours)
    {
        var known = Assert.IsType<GenshinServer>(GenshinServer.FromRegion(region));
        Assert.Same(known, GenshinServer.FromCode(code));
        Assert.Equal(region, known.Region);
        Assert.Equal(code, known.Code);
        Assert.Equal(hours, GenshinServer.UtcOffsetHours(region));
        var role = new GameRoleNaturalIdentity(overseas ? "hk4e_global" : "hk4e_cn", code, "001234567");
        Assert.Equal(role.GameBiz, known.GameBiz);
        Assert.True(GenshinRecordServers.Supports(role, overseas));
        Assert.False(GenshinRecordServers.Supports(role, !overseas));
        var wrongGame = new GameRoleNaturalIdentity(overseas ? "hk4e_cn" : "hk4e_global", code, role.Uid);
        Assert.False(GenshinRecordServers.Supports(wrongGame, overseas));
        Assert.False(GenshinRecordServers.Supports(wrongGame, !overseas));
    }

    [Fact]
    public void UnknownValuesDoNotResolveOrGuessAnOffset()
    {
        foreach (var region in new[] { GameServerRegion.Unknown, (GameServerRegion)99 })
        {
            Assert.Null(GenshinServer.FromRegion(region));
            Assert.Null(GenshinServer.UtcOffsetHours(region));
        }
        foreach (string? code in new[] { null, "", "cn_future", "OS_ASIA", "cn_gf01 ", " os_euro" })
            Assert.Null(GenshinServer.FromCode(code));
        Assert.False(GenshinRecordServers.Supports(
            new GameRoleNaturalIdentity("hk4e_cn", "cn_future", "100000001"), false));
    }
}
