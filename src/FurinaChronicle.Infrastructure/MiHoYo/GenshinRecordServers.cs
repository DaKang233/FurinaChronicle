// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;

namespace FurinaChronicle.Infrastructure.MiHoYo;

internal static class GenshinRecordServers
{
    internal static bool Supports(GameRoleNaturalIdentity role, bool overseas)
    {
        var server = GenshinServer.FromCode(role.Server);
        if (server is null || server.GameBiz != role.GameBiz)
            return false;

        return overseas
            ? server.Region is GameServerRegion.America or GameServerRegion.Europe or
                GameServerRegion.Asia or GameServerRegion.TaiwanHongKongMacao
            : server.Region is GameServerRegion.ChinaOfficial or GameServerRegion.ChinaBilibili;
    }
}
