// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.App.Collection;

public enum PassportCollectionAccess { Gacha, GameRecord, Diary }

public sealed record CollectionPassportRow(Guid Id, string Name, PassportRealm Realm, Uri? AvatarUrl);
public sealed record CollectionPassportRole(PassportAccount Passport, GameRoleNaturalIdentity Identity);

public sealed class PassportCollection(
    IPassportSelectionStore selections,
    IPassportAccountStore accounts,
    IMiHoYoAccountProfileClient profiles,
    PrepareCollectionTarget prepare,
    Func<bool>? alwaysAsk = null)
{
    public const string AlwaysAskPreference = "collection-always-ask-passport";
    private readonly ConcurrentDictionary<Guid, PassportAccountProfile> displayProfiles = new();

    public static string PassportType(PassportRealm realm) => realm == PassportRealm.Oversea
        ? AppLanguage.Text("HoYoverse Passport") : AppLanguage.Text("miHoYo Passport");

    public async Task<PassportAccountProfile> ReadProfileAsync(
        PassportAccount account, bool includeRoleAvatars, CancellationToken token = default)
    {
        var profile = includeRoleAvatars ? await profiles.GetWithRoleAvatarsAsync(account, token)
            : await profiles.GetAsync(account, token);
        var roles = profile.Roles.Select(role => TryIdentity(role.Uid, account.Realm, out var identity) && Matches(role, identity)
                ? role with { Uid = identity.Uid, GameBiz = identity.GameBiz, Region = identity.Server }
                : null)
            .OfType<PassportGameRole>()
            .GroupBy(role => role.Uid, StringComparer.Ordinal)
            .Where(group => group.Count() == 1).Select(group => group.Single()).ToArray();
        profile = profile with { Roles = roles };
        return displayProfiles.AddOrUpdate(account.Id, profile, (_, previous) => profile with
        {
            Roles = roles.Select(role => role.AvatarUrl is null &&
                previous.Roles.FirstOrDefault(old => old.Uid == role.Uid) is { AvatarUrl: not null } old
                ? role with { AvatarUrl = old.AvatarUrl } : role).ToArray(),
        });
    }

    public async Task<PassportAccountProfile?> ReadPromptProfileAsync(
        Guid accountId, CancellationToken token)
    {
        if (await accounts.GetByIdAsync(accountId, token) is not { } account) return null;
        if (displayProfiles.TryGetValue(accountId, out var cached)) return cached;
        return await ReadProfileAsync(account, includeRoleAvatars: false, token);
    }

    public async Task<PassportAccountProfile> ReadPromptRoleAvatarsAsync(
        Guid accountId, PassportAccountProfile profile, CancellationToken token)
    {
        if (profile.Roles.All(role => PassportAvatar.IsTrusted(role.AvatarUrl)) ||
            await accounts.GetByIdAsync(accountId, token) is not { } account)
            return profile;

        var withAvatars = await profiles.AddRoleAvatarsAsync(account, profile, token);
        token.ThrowIfCancellationRequested();
        displayProfiles.TryUpdate(accountId, withAvatars, profile);
        return withAvatars;
    }

    public async Task<(CollectionPassportRole? Choice, string? Error)> ChooseAsync(
        PassportCollectionAccess access,
        Func<IReadOnlyList<CollectionPassportRow>, PassportSelection?, CancellationToken, Task<PassportSelection?>> prompt,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var selection = await selections.LoadAsync(token);
        if (alwaysAsk?.Invoke() == true)
        {
            var available = (await accounts.GetAllAsync(token)).Where(account => CanCollect(account, access))
                .Select(ToRow).ToArray();
            if (available.Length == 0)
                return (null, AppLanguage.Text("No signed-in passport supports this collection. Check Accounts."));
            selection = await prompt(available, selection, token);
            token.ThrowIfCancellationRequested();
            if (selection is null) return (null, null);
            if (!available.Any(item => item.Id == selection.PassportAccountId) ||
                !displayProfiles.TryGetValue(selection.PassportAccountId, out var prompted) ||
                !prompted.Roles.Any(role => role.Uid == selection.GameUid))
                return Unavailable();
        }

        if (selection?.GameUid is not { } uid || selection.PassportAccountId == Guid.Empty)
            return (null, AppLanguage.Text("Select a HoYoverse account and Genshin Impact character in Accounts."));
        var passport = await accounts.GetByIdAsync(selection.PassportAccountId, token);
        if (passport is null || !CanCollect(passport, access) || !TryIdentity(uid, passport.Realm, out var identity))
            return Unavailable();

        token.ThrowIfCancellationRequested();
        return (new(passport, identity), null);
    }

    public async Task<bool> VerifyGachaRoleAsync(CollectionPassportRole choice, CancellationToken token = default)
    {
        var passport = await accounts.GetByIdAsync(choice.Passport.Id, token);
        if (passport is null || !CanCollect(passport, PassportCollectionAccess.Gacha)) return false;

        // Unlike the game-record and diary collectors, the gacha URL generator
        // needs the binding checked by its caller before requesting the history URL.
        var identity = choice.Identity;
        return (await profiles.GetGameRolesAsync(passport, token)).Count(role => Matches(role, identity)) == 1;
    }

    public async Task<GameAccount?> FindDefaultAccountAsync(IReadOnlyList<GameAccount> items, CancellationToken token)
    {
        if (items.Count == 0 || await selections.LoadAsync(token) is not { GameUid: { } uid } ||
            !GenshinGameRoleIdentity.TryCreate(uid, GameServerRegion.Unknown, out var identity)) return null;
        return items.FirstOrDefault(account => account.RoleIdentity?.NaturalIdentity == identity);
    }

    public Task<PreparedCollectionTarget> PrepareAsync(Guid archiveId, CollectionPassportRole choice, CancellationToken token = default) =>
        prepare.ExecuteAsync(archiveId, choice.Identity, token);

    public void ForgetProfile(Guid accountId) => displayProfiles.TryRemove(accountId, out _);

    private CollectionPassportRow ToRow(PassportAccount account)
    {
        displayProfiles.TryGetValue(account.Id, out var profile);
        return new(account.Id, profile?.DisplayName ?? account.DisplayName ?? AppLanguage.Format($"AID {account.Aid}"),
            account.Realm, profile?.AvatarUrl);
    }

    private static bool CanCollect(PassportAccount account, PassportCollectionAccess access) => access switch
    {
        PassportCollectionAccess.Gacha => account.Realm == PassportRealm.MainlandChina &&
            account.Credentials.SToken is not null && account.Mid is not null,
        PassportCollectionAccess.Diary => account.Credentials.LToken is not null || account.Credentials.CookieToken is not null,
        _ => account.Credentials.LToken is not null,
    };

    private static bool TryIdentity(string uid, PassportRealm realm, [NotNullWhen(true)] out GameRoleNaturalIdentity? identity) =>
        GenshinGameRoleIdentity.TryCreate(uid, GameServerRegion.Unknown, out identity) &&
        identity.GameBiz == (realm == PassportRealm.Oversea ? GenshinGameRoleIdentity.GlobalGameBiz : GenshinGameRoleIdentity.MainlandGameBiz);

    private static bool Matches(PassportGameRole role, GameRoleNaturalIdentity identity) =>
        role.Uid.Trim() == identity.Uid &&
        string.Equals(role.GameBiz.Trim(), identity.GameBiz, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(role.Region.Trim(), identity.Server, StringComparison.OrdinalIgnoreCase);

    private static (CollectionPassportRole? Choice, string? Error) Unavailable() =>
        (null, AppLanguage.Text("The selected passport or character no longer supports this collection. Refresh it in Accounts."));
}
