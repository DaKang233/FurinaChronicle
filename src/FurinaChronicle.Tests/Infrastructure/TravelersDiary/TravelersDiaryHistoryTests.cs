// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Infrastructure.Passport;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Infrastructure.TravelersDiary;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Services.TravelersDiary;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Infrastructure.TravelersDiary;

public sealed class TravelersDiaryHistoryTests
{
    private static async Task<GameAccount> AddAsync(SqliteRepositoryTestContext context, string name)
    {
        var archive = SqliteRepositoryTestContext.CreateArchive(name);
        await context.Archives.AddAsync(archive);
        var account = SqliteRepositoryTestContext.CreateAccount(
            archive.Id, "100000001", GameServerRegion.ChinaOfficial);
        await context.Accounts.AddAsync(account);
        return account;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidVersionTwelveDatabaseDoesNotAdvanceOnUpgrade(bool nameConflict)
    {
        await using var db = SqliteRepositoryTestContext.Create();
        await AddAsync(db, "upgrade");
        await db.Database.DisposeAsync();
        using (var raw = db.OpenRawConnection())
        {
            raw.Execute("DROP TABLE BagSnapshots");
            raw.Execute("DROP TABLE AchievementCorrections");
            raw.Execute("DROP TABLE AchievementRecords");
            raw.Execute("DROP TABLE TravelersDiaryMonths");
            raw.Execute("PRAGMA user_version=12");
            raw.Execute(nameConflict
                ? "CREATE TABLE TravelersDiaryMonths (Unexpected TEXT)"
                : "DROP TABLE OperationCommitResults");
        }
        await using var invalid = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        await Assert.ThrowsAsync<InvalidDataException>(() => invalid.InitializeAsync());
        using var check = db.OpenRawConnection();
        Assert.Equal(12, check.ExecuteScalar<int>("PRAGMA user_version"));
        Assert.Equal(1, check.ExecuteScalar<int>("SELECT COUNT(*) FROM GameAccounts"));
        Assert.Equal(nameConflict ? 1 : 0, check.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM sqlite_master WHERE name='TravelersDiaryMonths'"));
    }

    [Fact]
    public async Task MissingRequiredPayloadFieldCannotBecomeAZeroRateOnReopen()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var a = await AddAsync(db, "storage");
        var store = new SqliteTravelersDiaryStore(db.Database);
        await store.SaveAsync(a.PlayerArchiveId, a.Id, [DiarySample.Create()]);
        using (var raw = db.OpenRawConnection())
        {
            var payload = System.Text.Json.Nodes.JsonNode.Parse(
                raw.ExecuteScalar<string>("SELECT Payload FROM TravelersDiaryMonths"))!.AsObject();
            Assert.True(payload.Remove("MoraRate"));
            raw.Execute("UPDATE TravelersDiaryMonths SET Payload=?", payload.ToJsonString());
        }
        await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => store.ReadAsync(a.Id));
    }

    private static DiaryMonth Previous(DiaryMonth sample) => sample with
    {
        Month = 9,
        Today = new(0, 0),
        Yesterday = new(0, 0),
        Entries = sample.Entries.Select(e => e with { Time = e.Time.AddMonths(-1) }).ToArray(),
    };

    [Fact]
    public async Task MigrationPreservesAccountsAndReopenKeepsRepeatedRewardsAndExpiredMonths()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var a = await AddAsync(db, "archive one");
        var b = await AddAsync(db, "archive two");
        await db.Database.DisposeAsync();
        using (var raw = db.OpenRawConnection())
        {
            raw.Execute("DROP TABLE BagSnapshots");
            raw.Execute("DROP TABLE AchievementCorrections");
            raw.Execute("DROP TABLE AchievementRecords");
            raw.Execute("DROP TABLE TravelersDiaryMonths");
            raw.Execute("PRAGMA user_version=12");
        }
        var original = DiarySample.Create();
        DiaryEntry duplicate = original.Entries.First(x => x.Currency == DiaryCurrency.Mora);
        var month = original with
        {
            Total = original.Total with { Mora = original.Total.Mora + duplicate.Amount },
            Entries = [..original.Entries, duplicate],
        };
        var options = new SqliteDatabaseOptions(db.DatabasePath);
        await using (var migrated = new FurinaDatabase(options))
        {
            var store = new SqliteTravelersDiaryStore(migrated);
            Assert.Empty(await store.ReadAsync(a.Id));
            Assert.NotNull(await new SqliteGameAccountRepository(migrated).GetByIdAsync(b.Id));
            await store.SaveAsync(a.PlayerArchiveId, a.Id, [Previous(original), month]);
            await store.SaveAsync(a.PlayerArchiveId, a.Id, [month]);
            await store.SaveAsync(a.PlayerArchiveId, a.Id, [month with {FetchedAt = month.FetchedAt.AddHours(1)}]);
        }
        await using var reopened = new FurinaDatabase(options);
        var reader = new SqliteTravelersDiaryStore(reopened);
        var months = await reader.ReadAsync(a.Id);
        Assert.Equal([202610, 202609], months.Select(m => m.YearMonth));
        Assert.Equal(month.FetchedAt.AddHours(1).Offset, months[0].FetchedAt.Offset);
        Assert.Equal(month.Entries.ToArray(), months[0].Entries.ToArray());
        Assert.Equal(month.Sources.ToArray(), months[0].Sources.ToArray());
        Assert.Equal(2, months[0].Entries.Count(x => x == duplicate));
        Assert.Empty(await reader.ReadAsync(b.Id));
        using var inspect = db.OpenRawConnection();
        Assert.Equal(FurinaDatabase.CurrentSchemaVersion, inspect.ExecuteScalar<int>("PRAGMA user_version"));
        Assert.Equal("ok", inspect.ExecuteScalar<string>("PRAGMA quick_check"));
    }

    [Fact]
    public async Task PartialStaleCancelledOrMisroutedWindowsCannotChangeTheStoredMonth()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var a = await AddAsync(db, "archive");
        var store = new SqliteTravelersDiaryStore(db.Database);
        var month = DiarySample.Create();
        var previous = Previous(month);
        await store.SaveAsync(a.PlayerArchiveId, a.Id, [month]);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(a.PlayerArchiveId, a.Id,
            [previous, month with { Entries = month.Entries.Skip(1).ToArray() }]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(a.PlayerArchiveId, a.Id,
            [previous, month with {FetchedAt = month.FetchedAt.AddMinutes(-1)}]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(Guid.NewGuid(), a.Id, [previous]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(a.PlayerArchiveId, a.Id,
            [previous], expectedRole: new("hk4e_cn", "cn_gf01", "100000002")));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(
            a.PlayerArchiveId, a.Id, [previous], new CancellationToken(true)));
        Assert.Equal(month.FetchedAt, Assert.Single(await store.ReadAsync(a.Id)).FetchedAt);
        using var raw = db.OpenRawConnection();
        raw.Execute("PRAGMA foreign_keys=ON");
        raw.Execute("DELETE FROM GameAccounts WHERE Id=?", a.Id.ToString("D"));
        Assert.Equal(0, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM TravelersDiaryMonths"));
    }

    [Fact]
    public async Task FirstCollectionCreatesAndSelectsAnIndependentCopyOnlyWithCompleteMonths()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var elsewhere = await AddAsync(db, "other archive");
        var archive = SqliteRepositoryTestContext.CreateArchive("empty");
        await db.Archives.AddAsync(archive);
        var prepare = new PrepareCollectionTarget(db.Archives, db.Accounts);
        var target = await prepare.ExecuteAsync(archive.Id, elsewhere.RoleIdentity!.NaturalIdentity);
        Assert.True(target.CreateAccount);
        var account = target.Account;
        var api = new FakeApi();
        using var auth = new MiHoYoPassportClient();
        var store = new SqliteTravelersDiaryStore(db.Database);
        var state = CreateState(db, store, api, auth);
        var login = CreateLogin();
        await state.SelectArchiveAsync(archive.Id);
        Assert.Null(state.Snapshot.SelectedAccountId);
        Assert.Empty(state.Snapshot.Accounts);

        await state.CollectAsync(login, target: target);
        Assert.NotNull(state.Snapshot.Error);
        Assert.Equal(0, api.Calls);
        api.Bound = true;
        api.NoData = true;
        await state.CollectAsync(login, target: target);
        Assert.NotNull(state.Snapshot.Error);
        api.NoData = false;
        api.Invalid = true;
        await state.CollectAsync(login, target: target);
        Assert.NotNull(state.Snapshot.Error);
        api.Invalid = false;
        using var cancel = new CancellationTokenSource();
        api.OnFetched = cancel.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => state.CollectAsync(login, cancel.Token, target));
        Assert.False(state.Snapshot.IsBusy);
        Assert.Null(state.Snapshot.SelectedAccountId);
        Assert.Empty(await db.Accounts.GetByArchiveIdAsync(archive.Id));

        api.OnFetched = null;
        await state.CollectAsync(login, target: target);
        Assert.Null(state.Snapshot.Error);
        Assert.Equal(account.Id, state.Snapshot.SelectedAccountId);
        Assert.Equal(account.Id, Assert.Single(state.Snapshot.Accounts).Id);
        Assert.Equal(202610, state.Snapshot.SelectedMonth);
        Assert.Equal(74, state.Snapshot.TotalCount);
        Assert.Empty(await store.ReadAsync(elsewhere.Id));
        var repeat = await prepare.ExecuteAsync(archive.Id, elsewhere.RoleIdentity.NaturalIdentity);
        Assert.False(repeat.CreateAccount);
        Assert.Equal(account.Id, repeat.Account.Id);
        await state.CollectAsync(login, target: repeat);
        Assert.Null(state.Snapshot.Error);
        Assert.Single(state.Snapshot.Accounts);
        await db.Database.DisposeAsync();
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        var saved = Assert.Single(await new SqliteGameAccountRepository(reopened).GetByArchiveIdAsync(archive.Id));
        Assert.Equal(account.Id, saved.Id);
        Assert.Equal(elsewhere.RoleIdentity, saved.RoleIdentity);
        Assert.Equal([202610, 202609], (await new SqliteTravelersDiaryStore(reopened).ReadAsync(saved.Id))
            .Select(month => month.YearMonth));
    }

    [Fact]
    public async Task SecondMonthWriteFailureRollsBackNewAccountIdentityAndFirstMonth()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var archive = SqliteRepositoryTestContext.CreateArchive("rollback");
        await db.Archives.AddAsync(archive);
        var original = SqliteRepositoryTestContext.CreateAccount(archive.Id);
        await db.Accounts.AddAsync(original);
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id, "100000001", GameServerRegion.ChinaOfficial);
        var target = new PreparedCollectionTarget(account, CreateAccount: true);
        var api = new FakeApi { Bound = true };
        using var auth = new MiHoYoPassportClient();
        var store = new SqliteTravelersDiaryStore(db.Database);
        var state = CreateState(db, store, api, auth);
        var login = CreateLogin();
        await state.SelectArchiveAsync(archive.Id);
        using var raw = db.OpenRawConnection();
        raw.Execute("""
            CREATE TRIGGER RejectSecondMonth BEFORE INSERT ON TravelersDiaryMonths
            WHEN NEW.YearMonth = 202610 BEGIN SELECT RAISE(ABORT, 'rejected'); END
            """);
        await state.CollectAsync(login, target: target);

        Assert.NotNull(state.Snapshot.Error);
        Assert.Equal(1, api.Calls);
        Assert.Equal(original.Id, state.Snapshot.SelectedAccountId);
        Assert.Equal(original.Id, Assert.Single(await db.Accounts.GetByArchiveIdAsync(archive.Id)).Id);
        Assert.Equal(1, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM GameRoleIdentities"));
        Assert.Equal(0, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM TravelersDiaryMonths"));
        raw.Execute("DROP TRIGGER RejectSecondMonth");
        await state.CollectAsync(login, target: target);
        Assert.Null(state.Snapshot.Error);
        Assert.Equal(account.Id, state.Snapshot.SelectedAccountId);
        Assert.Equal(2, state.Snapshot.Accounts.Count);
        Assert.Equal(2, state.Snapshot.Months.Count);
    }

    [Fact]
    public async Task ConcurrentCopyOrMismatchedTargetCannotAbsorbAnotherAccountsDiary()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var existing = await AddAsync(db, "race");
        var pending = existing with { Id = Guid.NewGuid() };
        var store = new SqliteTravelersDiaryStore(db.Database);
        var role = pending.RoleIdentity!.NaturalIdentity;
        var target = new PreparedCollectionTarget(pending, CreateAccount: true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(
            pending.PlayerArchiveId, pending.Id, [DiarySample.Create()], expectedRole: role, target: target));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(
            existing.PlayerArchiveId, existing.Id, [DiarySample.Create()], expectedRole: role, target: target));
        Assert.Null(await db.Accounts.GetByIdAsync(pending.Id));
        Assert.Empty(await store.ReadAsync(existing.Id));
    }

    private static TravelersDiaryState CreateState(SqliteRepositoryTestContext db,
        SqliteTravelersDiaryStore store, FakeApi source, MiHoYoPassportClient auth)
    {
        var collect = new CollectTravelersDiary(db.Accounts, source, source, store,
            new MainlandPassportClient(auth), new HoYoLabPassportClient(auth), TimeProvider.System);
        return new TravelersDiaryState(new GetPlayerArchives(db.Archives),
            new GetGameAccounts(db.Archives, db.Accounts), store, collect);
    }

    private static PassportAccount CreateLogin() =>
        new(Guid.NewGuid(), "fixture", null, null, PassportLoginMethod.ManualCookie,
            new PassportCredentials(null, null, Guid.NewGuid().ToString("N"), null, null, null, null),
            PassportDeviceIdentity.Create(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

    [Fact]
    public async Task OfflineSelectionPagingFilteringAndExportAlwaysRespectAccountAndFullMonth()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var a = await AddAsync(db, "first");
        var b = await AddAsync(db, "second");
        var source = new FakeApi();
        var store = new SqliteTravelersDiaryStore(db.Database);
        using var auth = new MiHoYoPassportClient();
        var state = CreateState(db, store, source, auth);
        var login = CreateLogin();
        await state.EnterAsync();
        await state.SelectArchiveAsync(a.PlayerArchiveId);
        Assert.Null(state.Snapshot.Current);
        Assert.Equal(0, source.Calls);
        source.Bound = false;
        await state.CollectAsync(login);
        Assert.NotNull(state.Snapshot.Error);
        Assert.Equal(0, source.Calls);
        source.Bound = true;
        await state.CollectAsync(login);
        Assert.Null(state.Snapshot.Error);
        Assert.Equal(1, source.Calls);
        Assert.Equal(202610, state.Snapshot.SelectedMonth);
        Assert.Equal(74, state.Snapshot.TotalCount);
        Assert.Equal(50, state.Snapshot.Calendar!.CoveredDays);
        Assert.Equal(4000m, state.Snapshot.Calendar.Primogems.TotalAmount);
        Assert.True(state.Snapshot.HasNext);
        state.NextPage();
        Assert.True(state.Snapshot.HasPrevious);
        Assert.Equal(TravelersDiaryState.PageSize, state.Snapshot.Offset);
        state.SetFilter(DiaryCurrency.Mora, "地脉");
        Assert.Equal(20, state.Snapshot.TotalCount);
        Assert.All(state.Snapshot.Entries, e => Assert.Equal("地脉之花", e.Action));
        Assert.False(state.Snapshot.HasPrevious);
        Assert.Equal(1600000, state.Snapshot.MoraSources.Sum(s => s.Amount));
        string report = state.ExportMarkdown();
        Assert.Equal(74, report.Split('\n').Count(l => l.StartsWith("| 2026-10-", StringComparison.Ordinal)));
        Assert.Contains("探索奖励", report);
        state.SelectMonth(202609);
        Assert.False(state.Snapshot.Current!.IsCurrentMonth);
        Assert.Equal("", state.Snapshot.Search);
        source.Invalid = true;
        await state.CollectAsync(login);
        Assert.NotNull(state.Snapshot.Error);
        Assert.Equal(202609, state.Snapshot.SelectedMonth);
        var oldCalendar = state.Snapshot.Calendar;
        var october = DiarySample.Create();
        var refreshed = october with
        {
            AsOf = october.AsOf.AddDays(1),
            Today = new(0, 0), Yesterday = october.Today,
            FetchedAt = october.FetchedAt.AddDays(1),
        };
        await store.SaveAsync(a.PlayerArchiveId, a.Id, [refreshed]);
        await state.ReloadAsync();
        Assert.Equal(202609, state.Snapshot.SelectedMonth);
        Assert.NotSame(oldCalendar, state.Snapshot.Calendar);
        Assert.Equal(51, state.Snapshot.Calendar!.CoveredDays);
        Assert.Equal(4000m, state.Snapshot.Calendar.Primogems.TotalAmount);
        await state.SelectArchiveAsync(b.PlayerArchiveId);
        Assert.Equal(b.Id, state.Snapshot.SelectedAccountId);
        Assert.Null(state.Snapshot.Current);
        Assert.Empty(state.Snapshot.Entries);
        Assert.Throws<InvalidOperationException>(state.ExportMarkdown);
        await state.SelectArchiveAsync(a.PlayerArchiveId);
        Assert.Equal(2, state.Snapshot.Months.Count);
        Assert.Equal(2, source.Calls);
    }

    [Fact]
    public async Task ReopenedCalendarDrillsIntoPagedDaysAndStaysScopedToOneAccountCopy()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var a = await AddAsync(db, "calendar");
        var b = await AddAsync(db, "independent copy");
        var sample = DiarySample.Create();
        var reward = sample.Entries.Last(e => e.Action == "地脉之花");
        var today = Assert.IsType<DiaryAmounts>(sample.Today);
        var october = sample with
        {
            Total = sample.Total with { Mora = sample.Total.Mora + reward.Amount * 34 },
            Today = today with { Mora = today.Mora + reward.Amount * 34 },
            Entries = [..sample.Entries, ..Enumerable.Repeat(reward, 34)],
        };
        var december = sample with
        {
            Year = 2025, Month = 12, AsOf = new(2026, 1, 2),
            Entries = sample.Entries.Select(e => e with { Time = e.Time.AddMonths(-10) }).ToArray(),
        };
        await new SqliteTravelersDiaryStore(db.Database).SaveAsync(a.PlayerArchiveId, a.Id,
            [Previous(sample), december, october]);
        await db.Database.DisposeAsync();
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        var archives = new SqlitePlayerArchiveRepository(reopened);
        var accounts = new SqliteGameAccountRepository(reopened);
        var store = new SqliteTravelersDiaryStore(reopened);
        var api = new FakeApi();
        using var auth = new MiHoYoPassportClient();
        var collect = new CollectTravelersDiary(accounts, api, api, store,
            new MainlandPassportClient(auth), new HoYoLabPassportClient(auth), TimeProvider.System);
        var state = new TravelersDiaryState(new GetPlayerArchives(archives),
            new GetGameAccounts(archives, accounts), store, collect);
        await state.SelectArchiveAsync(a.PlayerArchiveId);
        Assert.Equal([2026, 2025], state.Snapshot.CalendarYears);
        var calendar = Assert.IsType<DiaryCalendarYear>(state.Snapshot.Calendar);
        Assert.Equal(50, calendar.CoveredDays);
        Assert.Equal(4000m, calendar.Primogems.TotalAmount);
        Assert.Equal(5240000m, calendar.Mora.TotalAmount);
        state.SetFilter(DiaryCurrency.Primogems, "活动");
        Assert.False(state.OpenCalendarDay(new(2026, 9, 21), DiaryCurrency.Primogems));
        Assert.False(state.OpenCalendarDay(new(2026, 10, 21), DiaryCurrency.Mora));
        Assert.False(state.OpenCalendarDay(new(2025, 12, 20), DiaryCurrency.Mora));
        Assert.False(state.OpenCalendarDay(new(2026, 10, 20), (DiaryCurrency)0));
        Assert.Equal("活动", state.Snapshot.Search);
        Assert.True(state.OpenCalendarDay(new(2026, 10, 20), DiaryCurrency.Mora));
        Assert.Equal("", state.Snapshot.Search);
        Assert.Equal(36, state.Snapshot.TotalCount);
        Assert.Equal(2120000, calendar.Mora.Days[new DateOnly(2026, 10, 20).DayOfYear - 1].Amount);
        Assert.Equal(108, state.ExportMarkdown().Split('\n').Count(l => l.StartsWith("| 2026-10-", StringComparison.Ordinal)));
        state.NextPage();
        Assert.Equal(6, state.Snapshot.Entries.Count);
        state.SetFilter(DiaryCurrency.Mora, "地脉");
        Assert.Equal(35, state.Snapshot.TotalCount);
        Assert.False(state.Snapshot.HasPrevious);
        Assert.All(state.Snapshot.Entries, entry => Assert.Equal(reward, entry));
        state.ClearCalendarDay();
        Assert.Null(state.Snapshot.SelectedDay);
        Assert.Equal("地脉", state.Snapshot.Search);
        Assert.Equal(54, state.Snapshot.TotalCount);
        state.NextPage();
        Assert.True(state.OpenCalendarDay(new(2026, 9, 20), DiaryCurrency.Primogems));
        Assert.Equal(202609, state.Snapshot.SelectedMonth);
        Assert.Equal(new DateOnly(2026, 9, 20), state.Snapshot.SelectedDay);
        Assert.Equal(0, state.Snapshot.Offset);
        Assert.Equal(170, state.Snapshot.Entries.Sum(e => e.Amount));
        state.SetFilter(DiaryCurrency.Mora, null);
        Assert.Equal(80000, state.Snapshot.Entries.Sum(e => e.Amount));
        state.SelectMonth(202610);
        Assert.Null(state.Snapshot.SelectedDay);
        Assert.Same(calendar, state.Snapshot.Calendar);
        state.SelectCalendarYear(2025);
        Assert.Equal(202512, state.Snapshot.SelectedMonth);
        Assert.Equal(31, state.Snapshot.Calendar!.CoveredDays);
        state.SelectCalendarYear(2020);
        Assert.True(state.OpenCalendarDay(new(2025, 12, 20), DiaryCurrency.Primogems));
        state.SelectCalendarYear(2026);
        Assert.Null(state.Snapshot.SelectedDay);
        Assert.Equal(202610, state.Snapshot.SelectedMonth);
        Assert.True(state.OpenCalendarDay(new(2026, 10, 20), DiaryCurrency.Mora));
        await state.SelectArchiveAsync(b.PlayerArchiveId);
        Assert.Null(state.Snapshot.Calendar);
        Assert.Empty(state.Snapshot.CalendarYears);
        Assert.Null(state.Snapshot.SelectedDay);
        Assert.Empty(state.Snapshot.Entries);
        Assert.Equal(0, api.Calls);
    }

    [Fact]
    public void SameCategoryWithDifferentDescriptionsDoesNotMislabelLocalDistribution()
    {
        var m = DiarySample.Create();
        var item = m.Entries.First(x => x.Currency == DiaryCurrency.Mora);
        var split = m with { Entries = m.Entries.Select(e => e == item ? e with { Action = "其他奖励" } : e).ToArray() };
        var groups = DiaryReport.GetMoraSources(split);
        Assert.Equal(item.Amount, groups.Single(s => s.Action == "其他奖励").Amount);
        Assert.Equal(m.Total.Mora, groups.Sum(s => s.Amount));
        Assert.False((m with { Sources = [] }).IsComplete());
        Assert.False((m with { Entries = [..m.Entries, item] }).IsComplete());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ExpiredWebSessionRetriesOnceWithOnlyNewCredentials(bool overseas, bool failsAgain)
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var archive = SqliteRepositoryTestContext.CreateArchive("collection");
        await db.Archives.AddAsync(archive);
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id,
            overseas ? "800000001" : "100000001", overseas ? GameServerRegion.Asia : GameServerRegion.ChinaOfficial);
        await db.Accounts.AddAsync(account);
        var store = new SqliteTravelersDiaryStore(db.Database);
        var source = new FakeApi { Bound = true, Expire = true, FailAgain = failsAgain };
        var handler = new RefreshHandler(overseas);
        using var http = new HttpClient(handler);
        using var auth = new MiHoYoPassportClient(http);
        var collect = new CollectTravelersDiary(db.Accounts, source, source, store,
            new MainlandPassportClient(auth), new HoYoLabPassportClient(auth), TimeProvider.System);
        var login = new PassportAccount(Guid.NewGuid(), "1111", "fixture", null, PassportLoginMethod.QrCode,
            new PassportCredentials("fixture", "old", null, null, null, null, null),
            PassportDeviceIdentity.Create(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
            overseas ? PassportRealm.Oversea : PassportRealm.MainlandChina);
        var result = await collect.ExecuteAsync(archive.Id, account.Id, login);
        Assert.Equal(failsAgain ? DiaryStatus.AuthenticationRequired : DiaryStatus.Saved, result.Status);
        Assert.Equal(2, handler.Calls);
        Assert.Equal(2, source.Calls);
        Assert.Equal(failsAgain ? 0 : 2, (await store.ReadAsync(account.Id)).Count);
        Assert.Equal("old", login.Credentials.LToken);
        Assert.Null(login.Credentials.CookieToken);
    }

    private sealed class RefreshHandler(bool overseas) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            string url = overseas
                ? (Calls == 1 ? MiHoYoPassportClient.OverseaGetLTokenUrl : MiHoYoPassportClient.OverseaGetCookieTokenUrl)
                : MiHoYoPassportClient.ExchangeTokenUrl;
            Assert.Equal(url, request.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"retcode":0,"data":{"cookie_token":"fixture"}}"""),
            });
        }
    }

    private sealed class FakeApi : IMiHoYoAccountProfileClient, ITravelersDiarySource
    {
        public int Calls { get; private set; }
        public bool Bound { get; set; }
        public bool Invalid { get; set; }
        public bool NoData { get; set; }
        public Action? OnFetched { get; set; }
        public bool Expire { get; init; }
        public bool FailAgain { get; init; }
        public Task<PassportAccountProfile> GetAsync(PassportAccount account, CancellationToken cancellationToken = default)
        {
            var role = account.Realm == PassportRealm.Oversea
                ? new PassportGameRole("hk4e_global", "os_asia", "800000001", "fixture", 60, "fixture")
                : new PassportGameRole("hk4e_cn", "cn_gf01", "100000001", "fixture", 60, "fixture");
            return Task.FromResult(new PassportAccountProfile("fixture", null, Bound ? [role] : []));
        }
        public Task<DiaryFetchResult> FetchAsync(PassportAccount passport, GameRoleNaturalIdentity role,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Expire)
            {
                if (Calls == 1)
                    return Task.FromResult(new DiaryFetchResult(DiaryStatus.AuthenticationRequired));
                Assert.Null(passport.Credentials.LToken);
                Assert.Null(passport.Credentials.SToken);
                Assert.NotNull(passport.Credentials.CookieToken);
                if (FailAgain)
                    return Task.FromResult(new DiaryFetchResult(DiaryStatus.AuthenticationRequired));
            }
            if (NoData) return Task.FromResult(new DiaryFetchResult(DiaryStatus.NoData));
            var m = DiarySample.Create();
            OnFetched?.Invoke();
            return Task.FromResult(new DiaryFetchResult(DiaryStatus.Received,
                [Previous(m), Invalid ? m with { Entries = [] } : m]));
        }
    }
}
