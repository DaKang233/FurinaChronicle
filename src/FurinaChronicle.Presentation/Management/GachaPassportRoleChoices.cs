// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Passport;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Management;

internal static class GachaPassportRoleChoices
{
    internal static IReadOnlyList<GachaSTokenRoleChoice> From(IReadOnlyList<IsolatedCredentialSummary> stored) =>
        stored.Where(item => item.IsUsable)
            .SelectMany(item => (item.Roles?.Select(role => role.Uid) ?? (item.RoleUids ?? []).Append(item.BoundRoleUid))
                .Distinct(StringComparer.Ordinal)
                .Where(uid => Matches(item, uid))
                .Select(uid => new GachaSTokenRoleChoice(item.Id, uid, AppLanguage.Format($"{item.Nickname ?? item.Label ?? AppLanguage.Text("Passport")} · UID {uid}"))))
            .ToArray();

    internal static bool Matches(IsolatedCredentialSummary item, string uid)
    {
        if (!item.CanRefreshGacha || item.Realm != PassportRealm.MainlandChina ||
            !GenshinGameRoleIdentity.TryCreate(uid, GameServerRegion.Unknown, out var identity) ||
            identity.GameBiz != GenshinGameRoleIdentity.MainlandGameBiz)
            return false;
        // A refreshed list (including an empty list) supersedes legacy UID-only bindings.
        return item.Roles is { } roles
            ? roles.Any(role => role.Uid == uid && role.GameBiz == identity.GameBiz && role.Region == identity.Server)
            : item.MatchesRole(uid);
    }
}
