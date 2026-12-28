// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.Collection;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Presentation;

public sealed class AndroidPassportCollectionTests
{
    private const string MainlandUid = "100000001";
    private const string OtherUid = "100000002";
    private const string OverseaUid = "800000001";

    [Fact]
    public async Task DefaultPassportCollectionProposesSelectedRoleWithinCurrentArchiveOnly()
    {
        await using var database = SqliteRepositoryTestContext.Create();
        var selectedPassport = Passport("One");
        var selection = new Selection(new(selectedPassport.Id, MainlandUid));
        var profiles = new Profiles(new PassportGameRole("hk4e_cn", "cn_gf01", MainlandUid, "One", 60, "Mainland"));
        var collection = new PassportCollection(selection, new Accounts(selectedPassport), profiles,
            new PrepareCollectionTarget(database.Archives, database.Accounts));
        var current = SqliteRepositoryTestContext.CreateArchive("Current");
        var other = SqliteRepositoryTestContext.CreateArchive("Other");
        await database.Archives.AddAsync(current);
        await database.Archives.AddAsync(other);
        var foreign = SqliteRepositoryTestContext.CreateAccount(other.Id, MainlandUid, GameServerRegion.ChinaOfficial);
        await database.Accounts.AddAsync(foreign);

        var offline = new PassportCollection(selection, new Accounts(), profiles,
            new PrepareCollectionTarget(database.Archives, database.Accounts));
        Assert.Equal(foreign, await offline.FindDefaultAccountAsync([foreign], CancellationToken.None));

        var result = await collection.ChooseAsync(PassportCollectionAccess.GameRecord, UnexpectedPrompt);
        Assert.Null(result.Error);
        var choice = Assert.IsType<CollectionPassportRole>(result.Choice);
        var pending = await collection.PrepareAsync(current.Id, choice);
        Assert.True(pending.CreateAccount);
        Assert.Equal(current.Id, pending.Account.PlayerArchiveId);
        Assert.Equal(foreign.RoleIdentity, pending.Account.RoleIdentity);
        Assert.NotEqual(foreign.Id, pending.Account.Id);
        Assert.Empty(await database.Accounts.GetByArchiveIdAsync(current.Id));
        var existing = await collection.PrepareAsync(other.Id, choice);
        Assert.False(existing.CreateAccount);
        Assert.Equal(foreign.Id, existing.Account.Id);
        Assert.Empty(profiles.ReadAccounts);
    }

    [Fact]
    public async Task AlwaysAskFiltersUnsupportedPassportsAndDoesNotChangeDefaultSelection()
    {
        var first = Passport("First");
        var second = Passport("Second");
        var overseas = Passport("Overseas", PassportRealm.Oversea);
        var saved = new PassportSelection(first.Id, MainlandUid);
        var selected = new Selection(saved);
        var profiles = new Profiles(new PassportGameRole("hk4e_cn", "cn_gf01", OtherUid, "Second's role", 50, "Mainland"));
        var collection = new PassportCollection(selected, new Accounts(first, second, overseas), profiles, null!, alwaysAsk: () => true);

        var result = await collection.ChooseAsync(PassportCollectionAccess.Gacha, async (items, preferred, token) =>
        {
            Assert.Equal(new[] { first.Id, second.Id }, items.Select(item => item.Id).ToArray());
            Assert.Equal(saved, preferred);
            var profile = await collection.ReadPromptProfileAsync(second.Id, token);
            return new PassportSelection(second.Id, Assert.Single(profile!.Roles).Uid);
        });
        Assert.Null(result.Error);
        Assert.Equal(second.Id, result.Choice?.Passport.Id);
        Assert.Equal(OtherUid, result.Choice?.Identity.Uid);
        Assert.Equal(saved, await selected.LoadAsync());
        Assert.Equal(new[] { second.Id }, profiles.ReadAccounts);
        Assert.True(await collection.VerifyGachaRoleAsync(result.Choice!));
        Assert.Equal(new[] { second.Id, second.Id }, profiles.ReadAccounts);
    }

    [Fact]
    public async Task CancelLeavesDefaultsAndAvoidsProfileRequests()
    {
        var first = Passport("First");
        var saved = new PassportSelection(first.Id, MainlandUid);
        var selected = new Selection(saved);
        var profiles = new Profiles();
        var collection = new PassportCollection(selected, new Accounts(first), profiles, null!, alwaysAsk: () => true);

        var result = await collection.ChooseAsync(PassportCollectionAccess.GameRecord,
            (_, _, _) => Task.FromResult<PassportSelection?>(null));
        Assert.Null(result.Choice);
        Assert.Null(result.Error);
        Assert.Equal(saved, await selected.LoadAsync());
        Assert.Empty(profiles.ReadAccounts);
    }

    [Fact]
    public async Task DefaultDoesNotRedirectMissingPassportOrWrongRealm()
    {
        var first = Passport("First");
        var profiles = new Profiles();
        var selected = new Selection(new(Guid.NewGuid(), MainlandUid));
        var collection = new PassportCollection(selected, new Accounts(first), profiles, null!);

        var result = await collection.ChooseAsync(PassportCollectionAccess.Diary, UnexpectedPrompt);
        Assert.Null(result.Choice);
        Assert.NotNull(result.Error);
        await selected.SaveAsync(new(first.Id, OverseaUid));
        result = await collection.ChooseAsync(PassportCollectionAccess.GameRecord, UnexpectedPrompt);
        Assert.Null(result.Choice);
        Assert.NotNull(result.Error);
        Assert.Empty(profiles.ReadAccounts);
    }

    [Fact]
    public async Task CancellationDuringDefaultLookupDoesNotReturnACollectionTarget()
    {
        using var cancellation = new CancellationTokenSource();
        var passport = Passport("First");
        var profiles = new Profiles();
        var accounts = new Accounts(passport) { OnRead = cancellation.Cancel };
        var collection = new PassportCollection(new Selection(new(passport.Id, MainlandUid)), accounts, profiles, null!);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            collection.ChooseAsync(PassportCollectionAccess.GameRecord, UnexpectedPrompt, cancellation.Token));
        Assert.Empty(profiles.ReadAccounts);
    }

    [Fact]
    public async Task BindingMismatchIsRejectedWithoutChoosingAnotherRole()
    {
        var first = Passport("First");
        var selected = new Selection(new(first.Id, MainlandUid));
        var profiles = new Profiles(new PassportGameRole("hk4e_cn", "cn_gf01", OtherUid, "Other", 60, "Mainland"));
        var collection = new PassportCollection(selected, new Accounts(first), profiles, null!);
        var result = await collection.ChooseAsync(PassportCollectionAccess.Gacha, UnexpectedPrompt);
        Assert.NotNull(result.Choice);
        Assert.Empty(profiles.ReadAccounts);
        Assert.False(await collection.VerifyGachaRoleAsync(result.Choice));

        await collection.ReadProfileAsync(first, includeRoleAvatars: false);
        result = await collection.ChooseAsync(PassportCollectionAccess.GameRecord, UnexpectedPrompt);
        Assert.Equal(MainlandUid, result.Choice?.Identity.Uid);

        // Once the publisher links the original role again, its current reply wins over the display cache.
        profiles.Roles = [new PassportGameRole(" HK4E_CN ", " CN_GF01 ", MainlandUid, "Original role", 60, "Mainland")];
        Assert.True(await collection.VerifyGachaRoleAsync(result.Choice!));
    }

    [Fact]
    public async Task ChooserEnrichesCachedProfileLazilyAndReusesThePortrait()
    {
        var passport = Passport("First");
        var avatar = new Uri("https://upload-bbs.mihoyo.com/avatar.png");
        var profiles = new Profiles(new PassportGameRole("hk4e_cn", "cn_gf01", MainlandUid, "Role", 60, "Mainland"))
        {
            RoleAvatar = avatar,
        };
        var collection = new PassportCollection(new Selection(new(passport.Id, MainlandUid)), new Accounts(passport), profiles, null!);

        var initial = await collection.ReadProfileAsync(passport, includeRoleAvatars: false);
        Assert.Null(Assert.Single(initial.Roles).AvatarUrl);
        Assert.NotNull((await collection.ChooseAsync(PassportCollectionAccess.GameRecord, UnexpectedPrompt)).Choice);
        Assert.Empty(profiles.PortraitAccounts);

        var displayed = await collection.ReadPromptProfileAsync(passport.Id, CancellationToken.None);
        var enriched = await collection.ReadPromptRoleAvatarsAsync(passport.Id, displayed!, CancellationToken.None);
        Assert.Equal(avatar, Assert.Single(enriched.Roles).AvatarUrl);
        var reopened = await collection.ReadPromptProfileAsync(passport.Id, CancellationToken.None);
        Assert.Same(enriched, await collection.ReadPromptRoleAvatarsAsync(passport.Id, reopened!, CancellationToken.None));
        Assert.Equal([passport.Id], profiles.ReadAccounts);
        Assert.Equal([passport.Id], profiles.PortraitAccounts);
    }

    private static PassportAccount Passport(string name, PassportRealm realm = PassportRealm.MainlandChina) =>
        new(Guid.NewGuid(), "1", "fixture-mid", name, PassportLoginMethod.ManualCookie,
            new("synthetic", "synthetic", null, null, null, null, null), PassportDeviceIdentity.Create(),
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, realm);

    private static Task<PassportSelection?> UnexpectedPrompt(IReadOnlyList<CollectionPassportRow> _, PassportSelection? __,
        CancellationToken ___) => throw new InvalidOperationException("Default collection must not open a picker.");

    private sealed class Selection(PassportSelection? current) : IPassportSelectionStore
    {
        public Task<PassportSelection?> LoadAsync(CancellationToken token = default) => Task.FromResult(current);
        public Task SaveAsync(PassportSelection selection, CancellationToken token = default)
        {
            current = selection;
            return Task.CompletedTask;
        }
        public Task ClearAsync(CancellationToken token = default)
        {
            current = null;
            return Task.CompletedTask;
        }
    }

    private sealed class Accounts(params PassportAccount[] items) : IPassportAccountStore
    {
        public Action? OnRead { get; init; }

        public Task<IReadOnlyList<PassportAccount>> GetAllAsync(CancellationToken token = default) => Task.FromResult<IReadOnlyList<PassportAccount>>(items);
        public Task<PassportAccount?> GetByIdAsync(Guid id, CancellationToken token = default)
        {
            OnRead?.Invoke();
            return Task.FromResult(items.FirstOrDefault(item => item.Id == id));
        }
        public Task SaveAsync(PassportAccount account, CancellationToken token = default) => throw new NotSupportedException();
        public Task<bool> TrySaveIfUnchangedAsync(PassportAccount original, PassportAccount updated, CancellationToken token = default) => throw new NotSupportedException();
        public Task DeleteAsync(Guid id, CancellationToken token = default) => throw new NotSupportedException();
    }

    private sealed class Profiles(params PassportGameRole[] roles) : IMiHoYoAccountProfileClient
    {
        public IReadOnlyList<PassportGameRole> Roles { get; set; } = roles;
        public Uri? RoleAvatar { get; init; }
        public List<Guid> ReadAccounts { get; } = [];
        public List<Guid> PortraitAccounts { get; } = [];

        public Task<PassportAccountProfile> GetAsync(PassportAccount account, CancellationToken token = default)
        {
            ReadAccounts.Add(account.Id);
            return Task.FromResult(new PassportAccountProfile(account.DisplayName!, null, Roles));
        }

        public Task<PassportAccountProfile> AddRoleAvatarsAsync(PassportAccount account, PassportAccountProfile profile,
            CancellationToken token = default)
        {
            PortraitAccounts.Add(account.Id);
            return Task.FromResult(profile with { Roles = profile.Roles.Select(role => role with { AvatarUrl = RoleAvatar }).ToArray() });
        }
    }
}
