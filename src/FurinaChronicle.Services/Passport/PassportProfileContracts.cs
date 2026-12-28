// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Diagnostics.CodeAnalysis;
using FurinaChronicle.Core.Passport;

namespace FurinaChronicle.Services.Passport;

public sealed record PassportGameRole(
    string GameBiz,
    string Region,
    string Uid,
    string Nickname,
    int Level,
    string RegionName,
    Uri? AvatarUrl = null)
{
    public string DisplayName =>
        $"{Nickname} · {RegionName} · Lv.{Level} · {Uid}";
}

public sealed record PassportAccountProfile(
    string DisplayName,
    Uri? AvatarUrl,
    IReadOnlyList<PassportGameRole> Roles)
{
    // A login label or AID fallback should not replace a known community nickname.
    public bool HasCommunityNickname { get; init; } = true;
}

public static class PassportAvatar
{
    // Avatars are public CDN assets. Never retain signed query strings or user info.
    public static bool IsTrusted([NotNullWhen(true)] Uri? url) =>
        url is { IsAbsoluteUri: true } && url.IsDefaultPort &&
        url.Scheme == Uri.UriSchemeHttps && url.UserInfo.Length == 0 &&
        url.Query.Length == 0 && url.Fragment.Length == 0 &&
        url.Host is "upload-bbs.mihoyo.com" or "upload-bbs.miyoushe.com" or
            "bbs-static.miyoushe.com" or "img-os-static.hoyolab.com" or
            "upload-os-bbs.hoyolab.com" or "upload-os-bbs.hoyoverse.com" or
            "bbs-api-os-static.hoyoverse.com" or "uploadstatic.mihoyo.com" or
            "act-upload.mihoyo.com" or "act-upload.hoyoverse.com" or
            "act-webstatic.mihoyo.com" or "act-webstatic.hoyoverse.com" or
            "webstatic.mihoyo.com" or "fastcdn.mihoyo.com";
}

public interface IMiHoYoAccountProfileClient
{
    Task<PassportAccountProfile> GetAsync(
        PassportAccount account,
        CancellationToken cancellationToken = default);

    // Only for explicit login / refresh or account selection. Ordinary role checks never fetch extra portraits.
    Task<PassportAccountProfile> GetWithRoleAvatarsAsync(
        PassportAccount account,
        CancellationToken cancellationToken = default) =>
        GetAsync(account, cancellationToken);

    Task<PassportAccountProfile> AddRoleAvatarsAsync(
        PassportAccount account,
        PassportAccountProfile profile,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(profile);

    async Task<IReadOnlyList<PassportGameRole>> GetGameRolesAsync(
        PassportAccount account,
        CancellationToken cancellationToken = default) =>
        (await GetAsync(account, cancellationToken)).Roles;
}

public sealed class PassportProfileRequestException(string operation, int providerCode)
    : InvalidOperationException($"MiHoYo {operation} request failed ({providerCode}).")
{
    public int ProviderCode { get; } = providerCode;
}

public sealed record PassportSelection(
    Guid PassportAccountId,
    string? GameUid);

public interface IPassportSelectionStore
{
    Task<PassportSelection?> LoadAsync(
        CancellationToken cancellationToken = default);

    Task SaveAsync(
        PassportSelection selection,
        CancellationToken cancellationToken = default);

    Task ClearAsync(
        CancellationToken cancellationToken = default);
}
