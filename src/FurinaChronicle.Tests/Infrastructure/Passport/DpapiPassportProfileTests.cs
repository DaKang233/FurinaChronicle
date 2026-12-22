// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Windows.Composition;

namespace FurinaChronicle.Tests.Infrastructure.Passport;

public sealed class DpapiPassportProfileTests : IDisposable
{
    private readonly string filePath = Path.Combine(
        Directory.CreateTempSubdirectory("fc-passport-test-").FullName, "vault.bin");

    [Fact]
    public async Task ReopenAndTokenRenewal_PreserveProfileButNeverRestoreRemovedRoles()
    {
        if (!OperatingSystem.IsWindows()) return;

        var store = new DpapiPassportCredentialStore(filePath);
        var now = DateTimeOffset.UtcNow;
        var account = new PassportAccount(
            Guid.NewGuid(), "12345", null, "本地备注", PassportLoginMethod.ManualCookie,
            new PassportCredentials(null, Guid.NewGuid().ToString("N"), null, null, now, null, now),
            new PassportDeviceIdentity(Guid.NewGuid().ToString("D"), null), now, now, PassportRealm.Oversea);
        await store.SaveAsync(account);
        Assert.Null(Assert.Single(await store.ListAsync()).Roles);
        var role = new PassportGameRole("hk4e_global", "os_asia", "800000001", "旅行者", 56, "亚洲服",
            new Uri("https://act-webstatic.hoyoverse.com/avatar.png"));
        var profile = new PassportAccountProfile("昵称", new Uri("https://upload-os-bbs.hoyolab.com/avatar.png"),
            [role, role with { GameBiz = "hkrpg_global", Uid = "800000002" }]);
        await store.UpdateProfileAsync(account, profile);
        var renewed = account.WithCredentials(
            account.Credentials.WithDerivedTokens(Guid.NewGuid().ToString("N"), null, now.AddHours(1)),
            now.AddHours(1));
        Assert.True(await store.TrySaveIfUnchangedAsync(account, renewed));
        await store.UpdateProfileAsync(account, new("过期", null, []));

        store = new DpapiPassportCredentialStore(filePath);
        var summary = Assert.Single(await store.ListAsync());
        Assert.Equal(PassportRealm.Oversea, summary.Realm);
        Assert.Equal("本地备注", summary.Label);
        Assert.Equal("昵称", summary.Nickname);
        Assert.Equal(profile.AvatarUrl, summary.AvatarUrl);
        Assert.Equal(role, Assert.Single(summary.Roles!));
        Assert.Equal(role.Uid, Assert.Single(summary.RoleUids!));
        Assert.False(summary.IsManualBinding);
        Assert.False(summary.CanRefreshGacha);

        await store.UpdateProfileAsync(renewed, new("本地备注", null,
            [role with { Level = 57, AvatarUrl = null }]) { HasCommunityNickname = false });
        summary = Assert.Single(await store.ListAsync());
        Assert.Equal("昵称", summary.Nickname);
        Assert.Equal(profile.AvatarUrl, summary.AvatarUrl);
        Assert.Equal(role with { Level = 57 }, Assert.Single(summary.Roles!));
        await store.UpdateRolesAsync(renewed, []);
        summary = Assert.Single(await new DpapiPassportCredentialStore(filePath).ListAsync());
        Assert.Empty(summary.Roles!);
        Assert.Empty(summary.RoleUids!);
        Assert.False(summary.MatchesRole(role.Uid));
        Assert.Equal("昵称", summary.Nickname);
    }

    [Fact]
    public async Task LegacyVault_ManualUidWorksUntilVerifiedRolesReplaceIt()
    {
        if (!OperatingSystem.IsWindows()) return;

        const string uid = "100000001";
        var now = DateTimeOffset.UtcNow;
        var legacy = new
        {
            Id = Guid.NewGuid(), Aid = uid, DeviceId = Guid.NewGuid().ToString("D"),
            SToken = Guid.NewGuid().ToString("N"), CreatedAt = now, UpdatedAt = now, IsUsable = true
        };
        byte[] encrypted = ProtectedData.Protect(
            JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Entries = new[] { legacy } }),
            Encoding.UTF8.GetBytes("FurinaChronicle.UI4.WinUI.Credentials.v1"),
            DataProtectionScope.CurrentUser);
        await File.WriteAllBytesAsync(filePath, encrypted);
        var store = new DpapiPassportCredentialStore(filePath);
        var account = Assert.Single(await store.GetAllAsync());
        Assert.Null(store.LoadWarning);
        var summary = Assert.Single(await store.ListAsync());
        Assert.True(summary.IsManualBinding);
        Assert.True(summary.MatchesRole(uid));
        Assert.Null(summary.Roles);

        var role = new PassportGameRole("hk4e_cn", "cn_gf01", "100000002", "新角色", 55, "天空岛服");
        await store.UpdateRolesAsync(account, [role]);
        await store.SaveAsync(account.WithCredentials(account.Credentials, now.AddMinutes(1)));
        summary = Assert.Single(await new DpapiPassportCredentialStore(filePath).ListAsync());
        Assert.False(summary.IsManualBinding);
        Assert.Empty(summary.BoundRoleUid);
        Assert.False(summary.MatchesRole(uid));
        Assert.True(summary.MatchesRole(role.Uid));
    }

    public void Dispose()
    {
        File.Delete(filePath);
        Directory.Delete(Path.GetDirectoryName(filePath)!);
    }
}
