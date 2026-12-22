// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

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
        CancellationToken cancellationToken = default)
    {
        PassportAccountProfile profile = await GetAsync(account, cancellationToken);
        if (!PassportCookieComposer.IsHeaderToken(account.Credentials.LToken))
            return profile;

        bool oversea = account.Realm == PassportRealm.Oversea;
        string gameBiz = oversea ? GenshinGameRoleIdentity.GlobalGameBiz : GenshinGameRoleIdentity.MainlandGameBiz;
        PassportGameRole[] roles = profile.Roles.ToArray();
        // A single short budget for all optional portraits. The binding list above
        // remains authoritative even if roleBasicInfo is unavailable or refused.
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
                var request = GameRecordRequestFactory.Create(
                    HttpMethod.Get, oversea, "/game_record/app/genshin/api/roleBasicInfo",
                    GameRecordRequestFactory.RoleQuery(identity.Uid, identity.Server), null, account);
                using JsonDocument document = await SendAsync(request, budget.Token);
                JsonElement root = document.RootElement;
                EnsureSuccess(root, "role portrait");
                if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                    roles[i] = role with { AvatarUrl = ParseRoleAvatar(data) };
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
