// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Passport;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Windows.Composition;

namespace FurinaChronicle.Tests.Presentation;

public sealed class WindowsPassportSelectionTests : IDisposable
{
    private readonly DirectoryInfo sandbox = Directory.CreateTempSubdirectory("FurinaPassportSelection-");
    private readonly List<string> warnings = [];
    private static readonly PassportGameRole First = new("hk4e_cn", "cn_gf01", "100000001", "角色一", 30, "天空岛");
    private static readonly PassportGameRole Second = First with { Uid = "100000002", Nickname = "角色二" };
    private static readonly PassportGameRole Other = new("hk4e_global", "os_asia", "800000001", "角色三", 42, "Asia");

    private WindowsPassportSelection Open() => new(sandbox.FullName, warnings.Add);
    private static IsolatedCredentialSummary Login(params PassportGameRole[] roles) =>
        new(Guid.NewGuid(), null, "***", "", DateTimeOffset.UtcNow, true, null,
            Nickname: "相同昵称", Roles: roles);
    private static Task<CollectionChoice?> Unexpected(IReadOnlyList<CollectionLogin> _) =>
        throw new InvalidOperationException("The default workflow must not display a prompt.");

    [Fact]
    public async Task DefaultUsesBothIdentitiesAcrossRestartAndDisplayChanges()
    {
        var a = Login(First, Second);
        var b = Login(Second);
        var selection = Open();
        selection.Sync([a, b]);
        selection.SelectRole(Second);
        selection.SelectAccount(b);
        selection.SelectAccount(a);
        var updated = a with { Roles = [First, Second with { Nickname = "改名", Level = 60 }] };
        var reopened = Open();
        reopened.Sync([b, updated]);
        Assert.False(reopened.AlwaysAsk);
        var (choice, error) = await reopened.ChooseAsync([b, updated], (_, _) => true, Unexpected);
        Assert.Null(error);
        Assert.Equal(a.Id, choice!.Account.Id);
        Assert.Equal(Second.Uid, choice.Role.Uid);
        Assert.Equal("改名", choice.Role.Nickname);
        var json = File.ReadAllText(Path.Combine(sandbox.FullName, "passport-selection.json"));
        Assert.DoesNotContain(Second.Uid, json);
        Assert.DoesNotContain("相同昵称", json);
        Assert.Empty(warnings);
    }

    [Fact]
    public async Task AlwaysAskEvenWithOneLoginAndNeverPersistOverridesOrCancellation()
    {
        var a = Login(First, Second);
        var b = Login(Other) with { Realm = PassportRealm.Oversea };
        var selection = Open();
        selection.Sync([a, b]);
        selection.AlwaysAsk = true;
        var reopened = Open();
        reopened.Sync([a, b]);
        int prompts = 0;
        var (choice, error) = await reopened.ChooseAsync([a, b], (_, _) => true, logins =>
        {
            prompts++;
            Assert.Equal(2, logins[0].Roles.Count);
            var role = Assert.Single(logins[1].Roles);
            Assert.Equal(Other, role);
            return Task.FromResult<CollectionChoice?>(new(logins[1].Account, role));
        });
        Assert.Null(error);
        Assert.Equal(b.Id, choice!.Account.Id);
        Assert.Equal(Other, choice.Role);
        var cancelled = await reopened.ChooseAsync([a, b], (account, _) => account.Id == a.Id, logins =>
        {
            prompts++;
            Assert.Single(logins);
            return Task.FromResult<CollectionChoice?>(null);
        });
        Assert.Null(cancelled.Choice);
        Assert.Null(cancelled.Error);
        Assert.Equal(2, prompts);
        Assert.Equal(First, reopened.Role);
        reopened.AlwaysAsk = false;
        var after = Open();
        after.Sync([b, a]);
        Assert.Equal(a, after.Account);
        Assert.Equal(First, after.Role);
        Assert.False(after.AlwaysAsk);
    }

    [Fact]
    public async Task StaleOrUnsupportedLoginNeverFallsThroughToSameUidOrAnotherRole()
    {
        var a = Login(First, Second);
        var b = Login(First, Second);
        var selection = Open();
        selection.Sync([a, b]);
        var invalid = await selection.ChooseAsync([a with { IsUsable = false }, b], (_, _) => true, Unexpected);
        Assert.Null(invalid.Choice);
        Assert.NotNull(invalid.Error);
        Assert.Null((await selection.ChooseAsync([a, b], (_, r) => r == Second, Unexpected)).Choice);
        var changed = a with { Roles = [Second] };
        selection.Sync([changed, b]);
        Assert.Null(selection.Role);
        Assert.Null((await selection.ChooseAsync([changed, b], (_, _) => true, Unexpected)).Choice);
        selection.Sync([b]);
        var after = Open();
        after.Sync([b]);
        Assert.Null(after.Account);
        Assert.Null((await after.ChooseAsync([b], (_, _) => true, Unexpected)).Choice);
        after.SelectAccount(b);
        Assert.Equal(First, after.Role);
    }

    [Fact]
    public void EmptyOfficialBindingsSupersedeLegacyUidsAndRejectOtherGamesOrRegions()
    {
        var a = Login() with { Roles = null, RoleUids = [First.Uid, Other.Uid], BoundRoleUid = First.Uid };
        var role = Assert.Single(WindowsPassportSelection.RolesFor(a));
        Assert.Equal(WindowsPassportSelection.Identity(First), WindowsPassportSelection.Identity(role));
        Assert.Empty(WindowsPassportSelection.RolesFor(a with { Roles = [] }));
        Assert.Empty(WindowsPassportSelection.RolesFor(a with
        {
            Roles = [Other, First with { GameBiz = "other" }, First with { Region = "cn_qd01" }]
        }));
        Assert.Equal(Other, Assert.Single(WindowsPassportSelection.RolesFor(
            Login(Other) with { Realm = PassportRealm.Oversea })));
    }

    [Fact]
    public void CorruptPreferencesRequireConfirmation()
    {
        File.WriteAllText(Path.Combine(sandbox.FullName, "passport-selection.json"), "{");
        var selection = Open();
        selection.Sync([Login(First)]);
        Assert.True(selection.AlwaysAsk);
        Assert.Single(warnings);
    }

    public void Dispose() => sandbox.Delete(recursive: true);
}
