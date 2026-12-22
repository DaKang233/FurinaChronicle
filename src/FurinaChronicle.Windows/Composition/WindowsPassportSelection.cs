// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.Windows.Composition;

public sealed record CollectionLogin(IsolatedCredentialSummary Account, IReadOnlyList<PassportGameRole> Roles);
public sealed record CollectionChoice(IsolatedCredentialSummary Account, PassportGameRole Role);

// Shared by the shell, login page and all passport collectors on the UI thread.
public sealed class WindowsPassportSelection
{
    private sealed record Preferences(Guid? AccountId, Dictionary<Guid, Guid> RoleIds, bool AlwaysAsk);
    private readonly string path;
    private readonly Action<string> warn;
    private Preferences saved = new(null, [], false);

    public WindowsPassportSelection(string settingsDirectory, Action<string> warn)
    {
        path = Path.Combine(settingsDirectory, "passport-selection.json");
        this.warn = warn;
        try
        {
            if (File.Exists(path))
            {
                saved = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path)) is { RoleIds: not null } value
                    ? value : throw new JsonException();
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            saved = new(null, [], true);
            warn("未能读取上次选择，采集前将询问通行证和角色。");
        }
    }

    public event EventHandler? Changed;
    public IsolatedCredentialSummary? Account { get; private set; }
    public PassportGameRole? Role { get; private set; }
    public IReadOnlyList<PassportGameRole> Roles { get; private set; } = [];

    public bool AlwaysAsk
    {
        get => saved.AlwaysAsk;
        set
        {
            if (saved.AlwaysAsk != value) Save(saved with { AlwaysAsk = value });
        }
    }

    public void Sync(IReadOnlyList<IsolatedCredentialSummary> accounts, Guid? preferredId = null)
    {
        Guid? id = preferredId ?? saved.AccountId;
        // A missing saved account must not redirect a collection to a different login.
        var next = id.HasValue ? accounts.FirstOrDefault(item => item.Id == id)
            : accounts.FirstOrDefault(item => item.IsUsable && RolesFor(item).Count > 0) ?? accounts.FirstOrDefault();
        var roles = saved.RoleIds.Where(pair => accounts.Any(item => item.Id == pair.Key)).ToDictionary();
        SetAccount(next, roles);
    }

    public void SelectAccount(IsolatedCredentialSummary account) => SetAccount(account, new(saved.RoleIds));

    private void SetAccount(IsolatedCredentialSummary? account, Dictionary<Guid, Guid> roles)
    {
        Account = account;
        Roles = account is null ? [] : RolesFor(account);
        Role = account is not null && roles.TryGetValue(account.Id, out Guid previous)
            ? Roles.FirstOrDefault(item => Key(item) == previous)
            : Roles.FirstOrDefault();
        if (account is not null && Role is not null) roles[account.Id] = Key(Role);
        Guid? id = account?.Id ?? (saved.AccountId.HasValue ? Guid.Empty : null);
        if (saved.AccountId != id || saved.RoleIds.Count != roles.Count ||
            roles.Any(pair => saved.RoleIds.GetValueOrDefault(pair.Key) != pair.Value))
        {
            Save(saved with { AccountId = id, RoleIds = roles });
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SelectRole(PassportGameRole role)
    {
        if (Account is null || !Roles.Contains(role) || role == Role) return;
        Role = role;
        Save(saved with { RoleIds = new(saved.RoleIds) { [Account.Id] = Key(role) } });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public static IReadOnlyList<PassportGameRole> RolesFor(IsolatedCredentialSummary account)
    {
        string biz = account.Realm == PassportRealm.Oversea
            ? GenshinGameRoleIdentity.GlobalGameBiz : GenshinGameRoleIdentity.MainlandGameBiz;
        if (account.Roles is { } roles)
        {
            return roles.Where(role => role.GameBiz == biz &&
                    GenshinGameRoleIdentity.TryCreate(role.Uid, GameServerRegion.Unknown, out var natural) &&
                    natural.GameBiz == biz && natural.Server == role.Region)
                .DistinctBy(role => role.Uid).ToArray();
        }

        // Old vault entries (and manual bindings) contain UIDs only.
        List<PassportGameRole> legacy = [];
        foreach (string uid in (account.RoleUids ?? []).Append(account.BoundRoleUid).Distinct())
        {
            if (GenshinGameRoleIdentity.TryCreate(uid, GameServerRegion.Unknown, out var natural) &&
                natural.GameBiz == biz)
                legacy.Add(new(biz, natural.Server, uid, "", 0, natural.Server));
        }
        return legacy;
    }

    public static GameRoleNaturalIdentity Identity(PassportGameRole role) =>
        new(role.GameBiz, role.Region, role.Uid);

    public PassportGameRole? PreferredRole(CollectionLogin login) =>
        saved.RoleIds.TryGetValue(login.Account.Id, out Guid key)
            ? login.Roles.FirstOrDefault(role => Key(role) == key)
            : login.Roles.FirstOrDefault();

    public async Task<(CollectionChoice? Choice, string? Error)> ChooseAsync(
        IReadOnlyList<IsolatedCredentialSummary> accounts,
        Func<IsolatedCredentialSummary, PassportGameRole, bool> eligible,
        Func<IReadOnlyList<CollectionLogin>, Task<CollectionChoice?>> prompt)
    {
        var logins = accounts.Where(item => item.IsUsable)
            .Select(item => new CollectionLogin(item, RolesFor(item).Where(role => eligible(item, role)).ToArray()))
            .Where(item => item.Roles.Count > 0).ToArray();
        if (AlwaysAsk)
        {
            if (logins.Length == 0) return (null, "没有可用的通行证和角色，请到「登录账号」登录或刷新资料。");
            return (await prompt(logins), null);
        }

        if (Account is null || Role is null)
            return (null, "请到「登录账号」选择通行证和绑定角色，未显示角色时请刷新资料。");
        var login = logins.FirstOrDefault(item =>
            item.Account.Id == Account.Id && item.Account.Realm == Account.Realm);
        if (login is null || PreferredRole(login) is not { } role || Identity(role) != Identity(Role))
            return (null, "所选通行证或角色已失效或不支持此项采集，请到「登录账号」刷新资料或重新选择。");
        return (new(login.Account, role), null);
    }

    private static Guid Key(PassportGameRole role) => GameRoleIdentityId.FromNaturalIdentity(Identity(role)).Value;

    private void Save(Preferences value)
    {
        saved = value;
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(value));
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            warn("选择仅在本次运行中生效，请检查本机设置目录的写入权限。");
        }
    }
}
