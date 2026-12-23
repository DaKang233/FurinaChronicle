// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using static FurinaChronicle.Core.Archives.GenshinGameRoleIdentity;

namespace FurinaChronicle.Core.Archives;

[AttributeUsage(AttributeTargets.Field)]
internal sealed class GenshinServerCodeAttribute : Attribute
{
    public GenshinServerCodeAttribute(string gameBiz, string code) { }
}

public enum GameServerRegion
{
    Unknown = 0,
    [GenshinServerCode(MainlandGameBiz, "cn_gf01")]
    ChinaOfficial = 1,
    [GenshinServerCode(MainlandGameBiz, "cn_qd01")]
    ChinaBilibili = 2,
    [GenshinServerCode(GlobalGameBiz, "os_usa")]
    America = 3,
    [GenshinServerCode(GlobalGameBiz, "os_euro")]
    Europe = 4,
    [GenshinServerCode(GlobalGameBiz, "os_asia")]
    Asia = 5,
    [GenshinServerCode(GlobalGameBiz, "os_cht")]
    TaiwanHongKongMacao = 6,
}

public sealed partial class GenshinServer
{
    private GenshinServer(GameServerRegion region, string gameBiz, string code)
    {
        Region = region;
        GameBiz = gameBiz;
        Code = code;
    }

    public GameServerRegion Region { get; }
    public string GameBiz { get; }
    public string Code { get; }

    public static int? UtcOffsetHours(GameServerRegion region) => region switch
    {
        GameServerRegion.America => -5,
        GameServerRegion.Europe => 1,
        GameServerRegion.ChinaOfficial or GameServerRegion.ChinaBilibili or
            GameServerRegion.Asia or GameServerRegion.TaiwanHongKongMacao => 8,
        _ => null
    };
}
