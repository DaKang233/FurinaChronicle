// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.Infrastructure.Passport;

public sealed partial class MiHoYoAccountProfileClient
{
    public async Task<PassportAccountProfile> GetWithRoleAvatarsAsync(
        PassportAccount account,
        CancellationToken cancellationToken = default) =>
        await AddRoleAvatarsAsync(account, await GetAsync(account, cancellationToken), cancellationToken);

    public async Task<PassportAccountProfile> AddRoleAvatarsAsync(
        PassportAccount account, PassportAccountProfile profile,
        CancellationToken cancellationToken = default)
    {
        if (!PassportCookieComposer.IsHeaderToken(account.Credentials.LToken))
            return profile;

        bool oversea = account.Realm == PassportRealm.Oversea;
        string gameBiz = oversea ? GenshinGameRoleIdentity.GlobalGameBiz : GenshinGameRoleIdentity.MainlandGameBiz;
        PassportGameRole[] roles = profile.Roles.ToArray();
        // A single short budget for all optional portraits. The binding list above
        // remains authoritative even if the portrait lookup is unavailable or refused.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        for (int i = 0; i < roles.Length && !budget.IsCancellationRequested; i++)
        {
            PassportGameRole role = roles[i];
            if (role.AvatarUrl is not null || role.GameBiz != gameBiz ||
                !GenshinGameRoleIdentity.TryCreate(role.Uid, GameServerRegion.Unknown, out var identity) ||
                identity.GameBiz != role.GameBiz || identity.Server != role.Region)
                continue;

            try
            {
                roles[i] = role with { AvatarUrl = await ReadRolePortraitAsync(account, identity, budget.Token) };
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or
                PassportProfileRequestException or OperationCanceledException or FormatException or ArgumentException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Skip a missing avatar. Never expose a provider response or authenticated request.
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return profile with { Roles = roles };
    }

    private async Task<Uri?> ReadRolePortraitAsync(
        PassportAccount account, GameRoleNaturalIdentity role, CancellationToken token)
    {
        bool global = account.Realm == PassportRealm.Oversea;
        const string path = "/game_record/app/genshin/api/index";
        string roleQuery = GameRecordRequestFactory.RoleQuery(role.Uid, role.Server);
        string query = $"avatar_list_type=1&{roleQuery}";
        // The current in-game portrait may be an outfit or a custom icon. Only the
        // official game record service receives the UID. Never use a community avatar
        // or guess from a displayed character when the service omits the portrait.
        HttpRequestMessage request;
        if (global)
        {
            request = CreateOverseaRequest($"https://sg-act-public-api.hoyolab.com/event{path}?{query}",
                PassportCookieComposer.ForGameRecord(account, account.Credentials.LToken!, true), account);
            request.Headers.Referrer = new Uri("https://act.hoyolab.com/");
        }
        else request = GameRecordRequestFactory.Create(HttpMethod.Get, false, path, query, null, account);

        try
        {
            using var index = await SendAsync(request, token);
            if (ReadPortrait(index.RootElement, role) is { } icon) return icon;
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)
        {
            // Some regions only provide basic role info. Never retry a login or security challenge here.
        }

        token.ThrowIfCancellationRequested();
        using var basic = await SendAsync(GameRecordRequestFactory.Create(
            HttpMethod.Get, global, "/game_record/app/genshin/api/roleBasicInfo", roleQuery, null, account), token);
        return ReadPortrait(basic.RootElement, role);
    }

    private static Uri? ReadPortrait(JsonElement root, GameRoleNaturalIdentity expected)
    {
        EnsureSuccess(root, "role portrait");
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return null;
        bool hasRole = data.TryGetProperty("role", out var role) && role.ValueKind == JsonValueKind.Object;
        if (!Matches(data) || hasRole && !Matches(role)) throw new JsonException("Mismatched role portrait.");
        return ParseRoleAvatar(data) ?? (hasRole ? ParseRoleAvatar(role) : null);

        bool Matches(JsonElement source) =>
            (OptionalString(source, "role_id") is not { } roleId || roleId == expected.Uid) &&
            (OptionalString(source, "game_uid") is not { } gameUid || gameUid == expected.Uid) &&
            (OptionalString(source, "uid") is not { } uid || uid == expected.Uid) &&
            (OptionalString(source, "server") is not { } server || server == expected.Server) &&
            (OptionalString(source, "game_biz") is not { } biz || biz == expected.GameBiz);
    }

    private static Uri? ParseRoleAvatar(JsonElement data) =>
        ParseAvatar(data, "cur_head_icon_url") ?? ParseAvatar(data, "AvatarUrl") ??
        ParseAvatar(data, "avatar_url") ?? ParseAvatar(data, "game_head_icon");

    private static Uri? ParseAvatar(JsonElement data, string propertyName)
    {
        if (!data.TryGetProperty(propertyName, out JsonElement field) ||
            field.ValueKind != JsonValueKind.String)
            return null;

        string value = field.GetString()!.Trim();
        if (value.StartsWith("//", StringComparison.Ordinal)) value = "https:" + value;
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
            return null;

        // CDN resizing parameters are unnecessary for display and may contain private values.
        var image = new Uri(uri.GetLeftPart(UriPartial.Path));
        return PassportAvatar.IsTrusted(image) ? image : null;
    }
}
