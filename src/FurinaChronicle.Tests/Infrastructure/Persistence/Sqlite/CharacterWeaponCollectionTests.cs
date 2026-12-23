// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using System.Net.Http.Headers;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

public sealed class CharacterWeaponCollectionTests
{
    private const string RosterBody = """
        {
          "retcode": 0,
          "message": "OK",
          "data": {
            "list": [
              {
                "id": 10000093,
                "level": 90,
                "actived_constellation_num": 0,
                "weapon": { "id": 11501, "level": 90, "affix_level": 5 }
              },
              {
                "id": 10000103,
                "level": 80,
                "actived_constellation_num": 2,
                "weapon": { "id": 11501, "level": 80, "affix_level": 1 }
              },
              {
                "id": 10000106,
                "level": 90,
                "actived_constellation_num": 1,
                "weapon": { "id": 14501, "level": 90, "affix_level": 5 }
              }
            ]
          }
        }
        """;

    [Fact]
    public async Task FirstRosterCreatesOnlyTheSelectedArchiveCopyAndReplaysAfterReopen()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var other = await AddAccountAsync(context, "other");
        var target = await FirstCollectionFixture.PrepareAsync(context);
        var account = target.Account;
        Assert.NotEqual(other.Id, account.Id);
        Assert.Equal(other.RoleIdentity, account.RoleIdentity);
        var source = new TestSource(RosterBody);
        var collector = CreateCollector(context, source, account);
        var passport = CreatePassport();

        var first = await collector.ExecuteAsync(account.PlayerArchiveId, account.Id, passport, target: target);
        await FirstCollectionFixture.AssertCreatedAsync(context, target, first.Commit);
        await context.Database.Connection.CloseAsync();
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
        await FirstCollectionFixture.AssertAccountAsync(reopened, target);
        var store = new SqliteGachaAtomicChangeStore(reopened);
        var accounts = new SqliteGameAccountRepository(reopened);
        var next = await new PrepareCollectionTarget(new SqlitePlayerArchiveRepository(reopened), accounts)
            .ExecuteAsync(account.PlayerArchiveId, account.RoleIdentity!.NaturalIdentity);
        Assert.False(next.CreateAccount);
        var profile = new TestProfile(new("hk4e_cn", "cn_gf01", account.Uid, "fixture", 60, "fixture"));
        var replay = await new CollectCharacterWeapon(accounts, profile, source, store, source.Time)
            .ExecuteAsync(account.PlayerArchiveId, account.Id, passport, target: next);
        Assert.Equal(ChangeExecutionStatus.NoOp, replay.Commit?.Status);
        Assert.Empty(await store.GetItemObservationsAsync(other.Id));
        var rows = await store.GetItemObservationsAsync(account.Id);
        Assert.Equal(2, rows.Count);
        Assert.Equal(3, Assert.Single(rows, row => row.Kind == InventoryItemKind.Character).Entries.Count);
        Assert.Equal(2, Assert.Single(rows, row => row.Kind == InventoryItemKind.Weapon).Entries.Count);
        Assert.All(rows, row => Assert.Equal(account.Id, row.GameAccountId));
    }

    [Theory]
    [InlineData("""{"retcode":0,"data":{"list":[]}}""", CharacterWeaponCollectionStatus.Empty)]
    [InlineData("""{"retcode":5003}""", CharacterWeaponCollectionStatus.AccessDenied)]
    [InlineData("""{"retcode":0,"data":{"list":[{"id":0}]}}""", CharacterWeaponCollectionStatus.InvalidResponse)]
    [InlineData(null, CharacterWeaponCollectionStatus.RoleNotBound)]
    public async Task FailedFirstRosterLeavesNoAccount(string? body, CharacterWeaponCollectionStatus expected)
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await FirstCollectionFixture.PrepareAsync(context);
        var source = new TestSource(body ?? RosterBody);
        var mismatch = expected == CharacterWeaponCollectionStatus.RoleNotBound;
        var collector = CreateCollector(context, source, target.Account, mismatch ? "cn_qd01" : "cn_gf01");
        var result = await collector.ExecuteAsync(
            target.Account.PlayerArchiveId, target.Account.Id, CreatePassport(), target: target);

        Assert.Equal(expected, result.Status);
        Assert.Null(result.Commit);
        Assert.Equal(mismatch ? 0 : 1, source.RequestCount);
        await FirstCollectionFixture.AssertEmptyAsync(context, target);
    }

    [Fact]
    public async Task SameUidUnresolvedAccountPreventsFirstRosterFromAttachingOrCreatingACopy()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await FirstCollectionFixture.PrepareAsync(context);
        var account = target.Account;
        var unresolved = SqliteRepositoryTestContext.CreateAccount(
            account.PlayerArchiveId, account.Uid, GameServerRegion.Unknown, isPlaceholder: true);
        await context.Accounts.AddAsync(unresolved);

        var prepare = new PrepareCollectionTarget(context.Archives, context.Accounts);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            prepare.ExecuteAsync(account.PlayerArchiveId, account.RoleIdentity!.NaturalIdentity));
        var stale = await CreateCollector(context, new TestSource(RosterBody), account)
            .ExecuteAsync(account.PlayerArchiveId, account.Id, CreatePassport(), target: target);
        Assert.Equal(ChangeExecutionStatus.Conflict, stale.Commit?.Status);
        var remaining = Assert.Single(await context.Accounts.GetByArchiveIdAsync(account.PlayerArchiveId));
        Assert.Equal(unresolved.Id, remaining.Id);
        Assert.Null(remaining.RoleIdentity);
        Assert.Empty(await context.AtomicGacha.GetItemObservationsAsync(remaining.Id));
        Assert.Empty(await context.AtomicGacha.GetItemObservationsAsync(account.Id));
    }

    [Fact]
    public async Task SyntheticHttp_StoresCharacterAndAggregatedWeaponObservations()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "target");
        TestSource source = new TestSource(RosterBody);
        CollectCharacterWeapon collect = CreateCollector(context, source, target);
        PassportAccount passport = CreatePassport();

        Assert.Equal(
            ChangeExecutionStatus.Applied,
            (await collect.ExecuteAsync(target.PlayerArchiveId, target.Id, passport))
                .Commit?.Status);
        Assert.Equal(
            ChangeExecutionStatus.NoOp,
            (await collect.ExecuteAsync(target.PlayerArchiveId, target.Id, passport))
                .Commit?.Status);
        source.Body = RosterBody.Replace("\"level\": 80", "\"level\": 81", StringComparison.Ordinal);
        Assert.Equal(
            ChangeExecutionStatus.Applied,
            (await collect.ExecuteAsync(target.PlayerArchiveId, target.Id, passport))
                .Commit?.Status);

        await using var reopened = new FurinaDatabase(
            new SqliteDatabaseOptions(context.DatabasePath));
        var store = new SqliteGachaAtomicChangeStore(reopened);
        var observations = await store.GetItemObservationsAsync(target.Id);
        Assert.Equal(3, observations.Count);

        ItemStateObservation characters = observations
            .Where(observation => observation.Kind == InventoryItemKind.Character)
            .OrderByDescending(observation =>
                observation.Provenance.Timestamps.ObservedAt)
            .First();
        Assert.Equal(DataCompleteness.Complete, characters.CollectionCompleteness);
        Assert.Equal(3, characters.Entries.Count);
        Assert.Equal(
            81,
            Assert.Single(
                characters.Entries,
                entry => entry.TypeId == "10000103").Level);
        InventoryStateEntry banner = Assert.Single(
            characters.Entries,
            entry => entry.TypeId == "10000093");
        Assert.Equal(1, banner.Quantity);
        Assert.Equal(90, banner.Level);
        Assert.Equal(0, banner.Progression);
        Assert.Equal(
            InventoryFieldCoverage.Level | InventoryFieldCoverage.Progression,
            banner.FieldCoverage);

        ItemStateObservation weapons = Assert.Single(
            observations,
            observation => observation.Kind == InventoryItemKind.Weapon);
        Assert.Equal(DataCompleteness.Partial, weapons.CollectionCompleteness);
        Assert.Equal(2, weapons.Entries.Count);
        InventoryStateEntry duplicated = Assert.Single(
            weapons.Entries,
            entry => entry.TypeId == "11501");
        Assert.Equal(2, duplicated.Quantity);
        Assert.Null(duplicated.Level);
        Assert.Null(duplicated.Progression);
        Assert.Equal(InventoryFieldCoverage.Quantity, duplicated.FieldCoverage);
        InventoryStateEntry single = Assert.Single(
            weapons.Entries,
            entry => entry.TypeId == "14501");
        Assert.Equal(1, single.Quantity);
        Assert.Equal(90, single.Level);
        Assert.Equal(DataCompleteness.Complete, single.FieldCompleteness);
        Assert.All(
            observations,
            observation =>
            {
                Assert.Equal(target.Id, observation.GameAccountId);
                Assert.Equal(DataOrigin.OfficialApi, observation.Provenance.Origin);
                Assert.Equal("miyoushe", observation.Provenance.Source?.Provider);
                Assert.Equal(
                    observation.Provenance.Timestamps.ObservedAt,
                    observation.Provenance.Timestamps.FetchedAt);
            });
    }

    [Fact]
    public async Task RoleMismatchStopsBeforeRequest()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "target");
        TestSource source = new TestSource(RosterBody);
        CollectCharacterWeapon collect = CreateCollector(
            context, source, target, region: "cn_qd01");

        Assert.Equal(
            CharacterWeaponCollectionStatus.RoleNotBound,
            (await collect.ExecuteAsync(
                target.PlayerArchiveId, target.Id, CreatePassport())).Status);
        Assert.Equal(0, source.RequestCount);
        Assert.Empty(await context.AtomicGacha.GetItemObservationsAsync(target.Id));
    }

    [Fact]
    public async Task RiskAndEmptyBodiesNeverWriteObservations()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        GameAccount target = await AddAccountAsync(context, "target");
        TestSource risk = new TestSource("""{"retcode":5003}""");
        CollectCharacterWeapon collect = CreateCollector(context, risk, target);

        Assert.Equal(
            CharacterWeaponCollectionStatus.AccessDenied,
            (await collect.ExecuteAsync(
                target.PlayerArchiveId, target.Id, CreatePassport())).Status);
        Assert.Empty(await context.AtomicGacha.GetItemObservationsAsync(target.Id));

        TestSource empty = new TestSource(
            """{"retcode":0,"data":{"list":[]}}""");
        collect = CreateCollector(context, empty, target);
        Assert.Equal(
            CharacterWeaponCollectionStatus.Empty,
            (await collect.ExecuteAsync(
                target.PlayerArchiveId, target.Id, CreatePassport())).Status);
        Assert.Empty(await context.AtomicGacha.GetItemObservationsAsync(target.Id));
    }

    [Fact]
    public async Task MalformedAndOversizedBodiesAreRejected()
    {
        var reader = new MiYouSheCharacterWeaponResponseReader(TimeProvider.System);
        using var malformed = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"retcode":0,"data":{"list":[{"id":0}]}}"""),
        };
        Assert.Equal(
            CharacterWeaponCollectionStatus.InvalidResponse,
            (await reader.ReadAsync(malformed)).Status);
        using var oversized = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(new string(' ', 2 * 1024 * 1024 + 1)),
        };
        Assert.Equal(
            CharacterWeaponCollectionStatus.InvalidResponse,
            (await reader.ReadAsync(oversized)).Status);
        using var rateLimited = new HttpResponseMessage(
            HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("{}"),
        };
        rateLimited.Headers.RetryAfter = new RetryConditionHeaderValue(
            TimeSpan.FromSeconds(15));
        CharacterWeaponSourceResult limited = await reader.ReadAsync(rateLimited);
        Assert.Equal(CharacterWeaponCollectionStatus.RateLimited, limited.Status);
        Assert.Equal(TimeSpan.FromSeconds(15), limited.RetryAfter);
    }

    [Theory]
    [InlineData(-100, CharacterWeaponCollectionStatus.AuthenticationRequired)]
    [InlineData(5003, CharacterWeaponCollectionStatus.VerificationRequired)]
    public async Task RoleBindingRejectionReportsCodeWithoutReadingOrSavingDetails(
        int code, CharacterWeaponCollectionStatus expected)
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var target = await AddAccountAsync(context, "target");
        var source = new TestSource(RosterBody);
        var profile = new TestProfile(new PassportGameRole("hk4e_cn", "cn_gf01", target.Uid, "fixture", 60, "fixture"), code);
        var collector = new CollectCharacterWeapon(context.Accounts, profile, source, context.AtomicGacha, source.Time);

        var result = await collector.ExecuteAsync(target.PlayerArchiveId, target.Id, CreatePassport());

        Assert.Equal(expected, result.Status);
        Assert.Equal(code, result.ProviderCode);
        Assert.Equal(0, source.RequestCount);
        Assert.Empty(await context.AtomicGacha.GetItemObservationsAsync(target.Id));
    }

    private static CollectCharacterWeapon CreateCollector(
        SqliteRepositoryTestContext context,
        TestSource source,
        GameAccount target,
        string region = "cn_gf01") =>
        new(
            context.Accounts,
            new TestProfile(new PassportGameRole(
                "hk4e_cn", region, target.Uid, "fixture", 60, "fixture")),
            source,
            context.AtomicGacha,
            source.Time);

    private static async Task<GameAccount> AddAccountAsync(
        SqliteRepositoryTestContext context,
        string name)
    {
        PlayerArchive archive = SqliteRepositoryTestContext.CreateArchive(name);
        await context.Archives.AddAsync(archive);
        GameAccount account = SqliteRepositoryTestContext.CreateAccount(
            archive.Id, "100000001", GameServerRegion.ChinaOfficial);
        await context.Accounts.AddAsync(account);
        return account;
    }

    private static PassportAccount CreatePassport() =>
        new(
            Guid.NewGuid(), "fixture", null, null,
            PassportLoginMethod.ManualCookie,
            new PassportCredentials(
                null, "fixture", "fixture", null, null, null, null),
            PassportDeviceIdentity.Create(),
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch);

    private sealed class TestProfile(PassportGameRole role, int? bindingError = null)
        : IMiHoYoAccountProfileClient
    {
        public Task<PassportAccountProfile> GetAsync(
            PassportAccount account,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new PassportAccountProfile("fixture", null, [role]));

        public Task<IReadOnlyList<PassportGameRole>> GetGameRolesAsync(
            PassportAccount account,
            CancellationToken cancellationToken = default) =>
            bindingError is int code
                ? Task.FromException<IReadOnlyList<PassportGameRole>>(new PassportProfileRequestException("game roles", code))
                : Task.FromResult<IReadOnlyList<PassportGameRole>>([role]);
    }

    private sealed class TestSource(string body) : ICharacterWeaponSource
    {
        public string Body { get; set; } = body;
        public TestTime Time { get; } = new();
        public int RequestCount { get; private set; }

        public Task<CharacterWeaponSourceResult> FetchAsync(
            PassportAccount passport,
            GameRoleNaturalIdentity role,
            CancellationToken cancellationToken = default,
            GameRecordVerificationPrompt? verificationPrompt = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequestCount++;
            Time.Now = Time.Now.AddSeconds(1);
            using var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Body),
            };
            return new MiYouSheCharacterWeaponResponseReader(Time)
                .ReadAsync(response, cancellationToken);
        }
    }

    private sealed class TestTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } =
            DateTimeOffset.FromUnixTimeSeconds(1794100000);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
