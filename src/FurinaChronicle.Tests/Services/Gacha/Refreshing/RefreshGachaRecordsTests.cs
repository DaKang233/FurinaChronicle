// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Gacha.Metadata;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Persistence;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Gacha.Abstractions;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Refreshing;
using FurinaChronicle.Services.Gacha.Writing;
using FurinaChronicle.Services.Gacha.Metadata;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Services.Gacha.Refreshing;

public sealed class RefreshGachaRecordsTests
{
    private static readonly Guid ArchiveId = Guid.NewGuid();
    private static readonly Guid GameAccountId = Guid.NewGuid();
    private static readonly GameAccount GameAccount = new(
        GameAccountId,
        ArchiveId,
        "123456789",
        GameServerRegion.ChinaOfficial,
        "测试账号",
        false,
        DateTimeOffset.UtcNow,
        DateTimeOffset.UtcNow);
    private static readonly Uri ValidUrl = new(
        "https://public-operation-hk4e.mihoyo.com/gacha_info/api/getGachaLog" +
        "?authkey=abc&auth_appid=webview_gacha&lang=zh-cn");

    [Fact]
    public async Task ExecuteAsync_DefaultIncremental_StopsAtFirstLocalRecord()
    {
        GachaRecord known = Record("100") with
        {
            ItemName = "保留的本地名称",
            RankType = 5
        };
        var repository = new InMemoryGachaRecordRepository([known]);
        var client = new StubGachaLogClient();
        client.Add("301", null, Page(
            Remote("103"),
            Remote("102"),
            Remote("100"),
            Remote("099")));
        var service = CreateService(repository, client);

        GachaRefreshResult result = await service.ExecuteAsync(new GachaRefreshRequest(
            GameAccount,
            GachaRefreshSource.ManualUrl,
            ManualUrl: ValidUrl.AbsoluteUri));

        Assert.Equal(2, result.FetchedCount);
        Assert.Equal(2, result.InsertedCount);
        Assert.Equal(0, result.UpdatedCount);
        Assert.Equal(1, result.ReachedLocalBoundaryCount);
        IReadOnlyList<GachaRecord> stored =
            await repository.GetRecentAsync(GameAccountId, 20);
        Assert.Contains(stored, item => item.ExternalRecordId == "103");
        Assert.All(
            stored.Where(item => item.ExternalRecordId is "102" or "103"),
            item =>
            {
                Assert.Equal(DataOrigin.OfficialApi, item.Provenance.Origin);
                Assert.NotNull(item.Provenance.Timestamps.FetchedAt);
                Assert.Null(item.Provenance.Timestamps.ImportedAt);
                Assert.NotNull(item.Provenance.AcquisitionBatchId);
                Assert.Null(item.Provenance.Source);
            });
        Assert.Contains(stored, item =>
            item.ExternalRecordId == "100" &&
            item.ItemName == "保留的本地名称" &&
            item.RankType == 5);
        Assert.DoesNotContain(stored, item => item.ExternalRecordId == "099");
        Assert.Single(client.Calls, call => call.GachaType == "301");
    }

    [Fact]
    public async Task ExecuteAsync_FullRefresh_DoesNotStopAtLocalRecord()
    {
        var repository = new InMemoryGachaRecordRepository(
        [
            Record("100") with
            {
                ItemName = "不准确的旧名称",
                RankType = 5
            }
        ]);
        var client = new StubGachaLogClient();
        client.Add("301", null, new GachaRemotePage(
            [Remote("103"), Remote("100")],
            "100"));
        client.Add("301", "100", new GachaRemotePage(
            [Remote("099")],
            NextEndId: null));
        var service = CreateService(repository, client);

        GachaRefreshResult result = await service.ExecuteAsync(new GachaRefreshRequest(
            GameAccount,
            GachaRefreshSource.ManualUrl,
            GachaImportMode.Full,
            ManualUrl: ValidUrl.AbsoluteUri));

        Assert.Equal(3, result.FetchedCount);
        Assert.Equal(2, result.InsertedCount);
        Assert.Equal(1, result.UpdatedCount);
        Assert.Equal(0, result.DuplicateCount);
        Assert.Equal(0, result.ReachedLocalBoundaryCount);
        Assert.Equal(2, client.Calls.Count(call => call.GachaType == "301"));
        IReadOnlyList<GachaRecord> stored =
            await repository.GetRecentAsync(GameAccountId, 20);
        Assert.Contains(stored, item =>
            item.ExternalRecordId == "100" &&
            item.ItemName == "Item 100" &&
            item.RankType == 3 &&
            item.Provenance.Origin == DataOrigin.OfficialApi);
        AcquisitionBatchId?[] batchIds = stored
            .Select(item => item.Provenance.AcquisitionBatchId)
            .Distinct()
            .ToArray();
        Assert.Single(batchIds);
        Assert.NotNull(batchIds[0]);
    }

    [Theory]
    [InlineData("repeat-page", "descending ID")]
    [InlineData("repeat-pool", "Duplicate Gacha record")]
    [InlineData("pool-mismatch", "requested pool")]
    [InlineData("wrong-uid", "does not match the target")]
    [InlineData("cursor-mismatch", "Invalid Gacha page cursor")]
    [InlineData("empty-wrong-region", "expected server region")]
    [InlineData("complete", null)]
    public async Task ExecuteAsync_ValidatesAllPoolsAndPagesBeforeCommitting(string scenario, string? error)
    {
        await using var context = SqliteRepositoryTestContext.Create();
        PlayerArchive archive = SqliteRepositoryTestContext.CreateArchive();
        GameAccount account = SqliteRepositoryTestContext.CreateAccount(
            archive.Id, uid: GameAccount.Uid, region: GameAccount.ServerRegion);
        await context.Archives.AddAsync(archive);
        await context.Accounts.AddAsync(account);
        var client = new StubGachaLogClient();
        var service = CreateSqliteService(context, client);
        var request = new GachaRefreshRequest(
            account, GachaRefreshSource.ManualUrl, GachaImportMode.Full, ManualUrl: ValidUrl.AbsoluteUri);

        client.Add("301", null, Page(Remote("102") with { ItemName = "原记录" }));
        await service.ExecuteAsync(request);
        var previous = Assert.Single(await context.Gacha.GetRecentAsync(account.Id, 10));

        client.Add("301", null, new GachaRemotePage(
            [Remote("103") with { GachaType = "400" }, Remote("102")],
            scenario == "cursor-mismatch" ? "103" : "102"));
        client.Add("301", "102", Page(Remote(scenario == "repeat-page" ? "102" : "101")));
        client.Add("302", null, Page(Remote(scenario == "repeat-pool" ? "101" : "105") with
        {
            GachaType = scenario == "pool-mismatch" ? "301" : "302",
            Uid = scenario == "wrong-uid" ? "223456789" : GameAccount.Uid
        }));
        client.Add("200", null, Page() with
        {
            ReportedRegion = scenario == "empty-wrong-region"
                ? GameServerRegion.ChinaBilibili
                : GameServerRegion.ChinaOfficial
        });

        if (error is not null)
        {
            var failure = await Assert.ThrowsAsync<InvalidDataException>(() => service.ExecuteAsync(request));
            Assert.Contains(error, failure.Message);
            Assert.Equal(previous, Assert.Single(await context.Gacha.GetRecentAsync(account.Id, 10)));
            Assert.Single(await context.AtomicGacha.GetHistoryAsync(archive.Id, 10));
            return;
        }

        GachaRefreshResult result = await service.ExecuteAsync(request);
        Assert.Equal(3, result.InsertedCount);
        Assert.Equal(1, result.UpdatedCount);
        Assert.Equal(6, result.PageCount);
        var stored = await context.Gacha.GetRecentAsync(account.Id, 10);
        Assert.Equal(4, stored.Count);
        Assert.Contains(stored, item =>
            item.ExternalRecordId == "103" && item.GachaType == "400" && item.UigfGachaType == "301");
        Assert.Single(stored.Select(item => item.Provenance.AcquisitionBatchId).Distinct());
        Assert.Equal(2, (await context.AtomicGacha.GetHistoryAsync(archive.Id, 10)).Count);
    }

    [Theory]
    [InlineData("400", "301", true)]
    [InlineData("301", "302", false)]
    public async Task ExecuteAsync_LocalOverlapMustMatchCanonicalPool(
        string localPool, string requestedPool, bool mayStop)
    {
        var repository = new InMemoryGachaRecordRepository(
            [(Remote("102") with { GachaType = localPool }).ToDomain(GameAccountId)]);
        var client = new StubGachaLogClient();
        client.Add(requestedPool, null, new GachaRemotePage(
            [Remote("103") with { GachaType = requestedPool }, Remote("102") with { GachaType = requestedPool }],
            "102"));
        var service = CreateService(repository, client);
        var request = new GachaRefreshRequest(GameAccount, GachaRefreshSource.ManualUrl, ManualUrl: ValidUrl.AbsoluteUri);

        if (mayStop)
        {
            var result = await service.ExecuteAsync(request);
            Assert.Equal(1, result.ReachedLocalBoundaryCount);
            Assert.Equal(1, result.InsertedCount);
            Assert.Single(client.Calls, call => call.GachaType == requestedPool);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<InvalidDataException>(() => service.ExecuteAsync(request));
            Assert.Contains("different pool", failure.Message);
            Assert.Equal("102", Assert.Single(await repository.GetRecentAsync(GameAccountId, 10)).ExternalRecordId);
        }
    }

    [Fact]
    public async Task ExecuteAsync_ValidatesTheTailOfTheIncrementalBoundaryPage()
    {
        var repository = new InMemoryGachaRecordRepository([Record("102")]);
        var client = new StubGachaLogClient();
        client.Add("301", null, Page(Remote("103"), Remote("102"), Remote("101") with { Uid = "223456789" }));
        var service = CreateService(repository, client);

        await Assert.ThrowsAsync<InvalidDataException>(() => service.ExecuteAsync(new GachaRefreshRequest(
            GameAccount, GachaRefreshSource.ManualUrl, ManualUrl: ValidUrl.AbsoluteUri)));

        Assert.Equal("102", Assert.Single(await repository.GetRecentAsync(GameAccountId, 10)).ExternalRecordId);
    }

    [Fact]
    public async Task ExecuteAsync_AllPoolsReturnEmptyPagesWithoutChangingExistingFacts()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        PlayerArchive archive = SqliteRepositoryTestContext.CreateArchive();
        GameAccount account = SqliteRepositoryTestContext.CreateAccount(
            archive.Id, uid: GameAccount.Uid, region: GameAccount.ServerRegion);
        await context.Archives.AddAsync(archive);
        await context.Accounts.AddAsync(account);
        var client = new StubGachaLogClient();
        var service = CreateSqliteService(context, client);
        var request = new GachaRefreshRequest(
            account, GachaRefreshSource.ManualUrl, GachaImportMode.Full, ManualUrl: ValidUrl.AbsoluteUri);
        client.Add("301", null, Page(Remote("102")));
        await service.ExecuteAsync(request);
        var previous = Assert.Single(await context.Gacha.GetRecentAsync(account.Id, 10));

        client.Add("301", null, Page());
        var result = await service.ExecuteAsync(request);

        Assert.Equal(5, result.PageCount);
        Assert.Equal(0, result.FetchedCount);
        Assert.Equal(previous, Assert.Single(await context.Gacha.GetRecentAsync(account.Id, 10)));
        Assert.Single(await context.AtomicGacha.GetHistoryAsync(archive.Id, 10));
    }

    [Fact]
    public async Task ExecuteAsync_CancellationAfterAValidPageLeavesNoFacts()
    {
        var repository = new InMemoryGachaRecordRepository([]);
        var client = new StubGachaLogClient();
        client.Add("301", null, Page(Remote("102")));
        using var cancellation = new CancellationTokenSource();
        var progress = new CaptureProgress<GachaRefreshProgress>(update =>
        {
            if (update is { Stage: GachaRefreshProgressStage.PageReceived, GachaType: "301" })
                cancellation.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateService(repository, client).ExecuteAsync(
            new GachaRefreshRequest(GameAccount, GachaRefreshSource.ManualUrl, ManualUrl: ValidUrl.AbsoluteUri),
            progress,
            cancellation.Token));

        Assert.Single(client.Calls);
        Assert.Empty(await repository.GetRecentAsync(GameAccountId, 10));
    }

    [Fact]
    public async Task UnknownLocalPoolDoesNotProveAnIncrementalBoundary()
    {
        var repository = new InMemoryGachaRecordRepository([Record("102") with { GachaType = null, UigfGachaType = null }]);
        var client = new StubGachaLogClient();
        client.Add("301", null, new GachaRemotePage([Remote("103"), Remote("102")], "102"));
        client.Add("301", "102", Page(Remote("101")));

        var result = await CreateService(repository, client).ExecuteAsync(new GachaRefreshRequest(
            GameAccount, GachaRefreshSource.ManualUrl, ManualUrl: ValidUrl.AbsoluteUri));

        Assert.Equal(0, result.ReachedLocalBoundaryCount);
        Assert.Contains(("301", "102"), client.Calls);
        Assert.Contains(await repository.GetRecentAsync(GameAccountId, 10), item => item.ExternalRecordId == "101");
    }

    [Fact]
    public async Task ExecuteAsync_ProgressReportsPoolAndNewPageRecords()
    {
        var repository = new InMemoryGachaRecordRepository([]);
        var client = new StubGachaLogClient();
        client.Add("301", null, Page(Remote("103"), Remote("102")));
        var service = CreateService(repository, client);
        var reported = new List<GachaRefreshProgress>();
        var progress = new CaptureProgress<GachaRefreshProgress>(reported.Add);

        await service.ExecuteAsync(
            new GachaRefreshRequest(
                GameAccount,
                GachaRefreshSource.ManualUrl,
                ManualUrl: ValidUrl.AbsoluteUri),
            progress);

        GachaRefreshProgress requesting = Assert.Single(reported, item =>
            item.GachaType == "301" &&
            item.Page == 1 &&
            item.Stage == GachaRefreshProgressStage.RequestingPage);
        Assert.Empty(requesting.Records);
        GachaRefreshProgress received = Assert.Single(reported, item =>
            item.GachaType == "301" &&
            item.Page == 1 &&
            item.Stage == GachaRefreshProgressStage.PageReceived);
        Assert.Equal(2, received.FetchedCount);
        Assert.Equal(
            ["103", "102"],
            received.Records.Select(record => record.ExternalRecordId));
    }

    [Theory]
    [InlineData(GachaSystem.Prayer, "301,302,500,100,200")]
    [InlineData(GachaSystem.Ode, "1000,2000")]
    public async Task ExecuteAsync_STokenSource_LoadsPassportAccountAndUsesProvider(
        GachaSystem system, string pools)
    {
        var repository = new InMemoryGachaRecordRepository([]);
        PassportAccount passportAccount = Passport(Guid.NewGuid().ToString("N"));
        var passportStore = new StubPassportStore(passportAccount);
        var sTokenProvider = new StubSTokenProvider();
        var client = new StubGachaLogClient();
        var service = new RefreshGachaRecords(
            repository,
            new RepositoryCommitter(repository),
            passportStore,
            sTokenProvider,
            new StubWindowsProvider(false),
            client,
            new StubMetadataProvider());

        await service.ExecuteAsync(new GachaRefreshRequest(
            GameAccount,
            GachaRefreshSource.SToken,
            PassportAccountId: passportAccount.Id,
            System: system));

        Assert.Equal(pools.Split(','), client.Calls.Select(call => call.GachaType));
        Assert.Same(passportAccount, sTokenProvider.PassportAccount);
        Assert.Same(GameAccount, sTokenProvider.GameAccount);
    }

    [Fact]
    public async Task ExecuteAsync_WindowsCacheOnUnsupportedPlatform_ThrowsClearError()
    {
        var repository = new InMemoryGachaRecordRepository([]);
        var service = new RefreshGachaRecords(
            repository,
            new RepositoryCommitter(repository),
            new StubPassportStore(),
            new StubSTokenProvider(),
            new StubWindowsProvider(false),
            new StubGachaLogClient(),
            new StubMetadataProvider());

        PlatformNotSupportedException exception =
            await Assert.ThrowsAsync<PlatformNotSupportedException>(() =>
                service.ExecuteAsync(new GachaRefreshRequest(
                    GameAccount,
                    GachaRefreshSource.WindowsWebCache,
                    GameInstallationPath: "C:\\Games\\Genshin Impact")));

        Assert.Contains("only on Windows", exception.Message);
    }

    [Fact]
    public async Task ExecuteAsync_ResponseFromAnotherUid_IsRejectedWithoutSaving()
    {
        var repository = new InMemoryGachaRecordRepository([]);
        var client = new StubGachaLogClient();
        client.Add("301", null, Page(Remote("103") with { Uid = "223456789" }));
        var service = CreateService(repository, client);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            service.ExecuteAsync(new GachaRefreshRequest(
                GameAccount,
                GachaRefreshSource.ManualUrl,
                ManualUrl: ValidUrl.AbsoluteUri)));

        Assert.Equal(0, await repository.CountAsync(GameAccountId));
    }

    [Fact]
    public async Task ExecuteAsync_MissingItemId_CompletesItFromItemName()
    {
        var repository = new InMemoryGachaRecordRepository([]);
        var client = new StubGachaLogClient();
        client.Add(
            "301",
            null,
            Page(Remote("103") with
            {
                ItemName = "芙宁娜",
                ItemId = null,
                ItemType = "Avatar",
                RankType = 5
            }));
        var service = CreateService(repository, client);

        await service.ExecuteAsync(new GachaRefreshRequest(
            GameAccount,
            GachaRefreshSource.ManualUrl,
            ManualUrl: ValidUrl.AbsoluteUri));

        GachaRecord stored = Assert.Single(
            await repository.GetRecentAsync(GameAccountId, 20));
        Assert.Equal("10000089", stored.ItemId);
    }

    [Fact]
    public async Task ExecuteAsync_OfficialRefresh_PersistsProvenanceThroughSqliteRepository()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        PlayerArchive archive = SqliteRepositoryTestContext.CreateArchive();
        GameAccount account = SqliteRepositoryTestContext.CreateAccount(
            archive.Id,
            uid: GameAccount.Uid,
            region: GameAccount.ServerRegion);
        await context.Archives.AddAsync(archive);
        await context.Accounts.AddAsync(account);
        var client = new StubGachaLogClient();
        client.Add("301", null, Page(Remote("1001")));
        var service = CreateSqliteService(context, client);

        await service.ExecuteAsync(new GachaRefreshRequest(
            account,
            GachaRefreshSource.ManualUrl,
            ManualUrl: ValidUrl.AbsoluteUri));

        GachaRecord stored = Assert.Single(
            await context.Gacha.GetRecentAsync(account.Id, 10));
        Assert.Equal(DataOrigin.OfficialApi, stored.Provenance.Origin);
        Assert.NotNull(stored.Provenance.Timestamps.FetchedAt);
        Assert.Null(stored.Provenance.Timestamps.ImportedAt);
        Assert.NotNull(stored.Provenance.AcquisitionBatchId);
        Assert.Null(stored.Provenance.Source);
    }

    [Fact]
    public async Task ExecuteAsync_NewTargetCreatesArchiveAccountAndFactsAtomically()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        PlayerArchive archive =
            SqliteRepositoryTestContext.CreateArchive("刷新新档案");
        GameAccount account = SqliteRepositoryTestContext.CreateAccount(
            archive.Id,
            uid: GameAccount.Uid,
            region: GameAccount.ServerRegion);
        var client = new StubGachaLogClient();
        client.Add("301", null, Page(Remote("1002")));
        var service = CreateSqliteService(context, client);

        GachaRefreshResult result = await service.ExecuteAsync(
            new GachaRefreshRequest(
                account,
                GachaRefreshSource.ManualUrl,
                ManualUrl: ValidUrl.AbsoluteUri,
                ArchiveToCreate: archive,
                AccountToCreate: account));

        Assert.Equal(1, result.InsertedCount);
        Assert.Equal(archive, await context.Archives.GetByIdAsync(archive.Id));
        Assert.Equal(account, await context.Accounts.GetByIdAsync(account.Id));
        Assert.Single(await context.Gacha.GetRecentAsync(account.Id, 10));
        using SQLite.SQLiteConnection raw = context.OpenRawConnection();
        Assert.Equal(0, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM UndoMaterials;"));
    }

    [Fact]
    public async Task DiscoverIdentityAsync_UsesFirstNonEmptyPoolToFindUid()
    {
        var client = new StubGachaLogClient();
        client.Add("302", null, Page(Remote("103") with { GachaType = "302" }));
        var service = CreateService(
            new InMemoryGachaRecordRepository([]),
            client);

        GachaRefreshIdentity identity = await service.DiscoverIdentityAsync(
            new GachaRefreshDiscoveryRequest(
                GachaRefreshSource.ManualUrl,
                ManualUrl: ValidUrl.AbsoluteUri));

        Assert.Equal(GameAccount.Uid, identity.Uid);
        Assert.Equal(GameServerRegion.ChinaOfficial, identity.ServerRegion);
        Assert.Equal(["301", "302"], client.Calls.Select(call => call.GachaType));
    }

    [Theory]
    [InlineData(GameServerRegion.ChinaOfficial)]
    [InlineData(GameServerRegion.ChinaBilibili)]
    public async Task DiscoverIdentityAsync_RegionOnEmptyPageMustMatchTheLaterIdentity(GameServerRegion emptyRegion)
    {
        var client = new StubGachaLogClient();
        client.Add("301", null, Page() with { ReportedRegion = emptyRegion });
        client.Add("302", null, Page(Remote("103") with { GachaType = "302" }) with
        {
            ReportedRegion = GameServerRegion.ChinaOfficial
        });
        var service = CreateService(new InMemoryGachaRecordRepository([]), client);
        var request = new GachaRefreshDiscoveryRequest(GachaRefreshSource.ManualUrl, ManualUrl: ValidUrl.AbsoluteUri);

        if (emptyRegion == GameServerRegion.ChinaOfficial)
        {
            var identity = await service.DiscoverIdentityAsync(request);
            Assert.Equal(GameAccount.Uid, identity.Uid);
            Assert.Equal(GameServerRegion.ChinaOfficial, identity.ServerRegion);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<InvalidDataException>(() => service.DiscoverIdentityAsync(request));
            Assert.Contains("expected server region", failure.Message);
        }
        Assert.Equal(["301", "302"], client.Calls.Select(call => call.GachaType));
    }

    [Theory]
    [InlineData("http://public-operation-hk4e.mihoyo.com/gacha_info/api/getGachaLog?authkey=a")]
    [InlineData("https://evil.example/getGachaLog?authkey=a")]
    [InlineData("https://public-operation-hk4e.mihoyo.com/gacha_info/api/getGachaLog")]
    public void ManualUrl_InvalidInput_IsRejected(string value)
    {
        Assert.Throws<FormatException>(() => GachaRefreshUrl.Parse(value));
    }

    [Fact]
    public async Task OptionalMetadataFailureDoesNotDiscardNewOfficialFacts()
    {
        var repository = new InMemoryGachaRecordRepository([]);
        var client = new StubGachaLogClient();
        client.Add("301", null, Page(Remote("991") with { ItemId = null, ItemName = "合成未解析角色" }));
        var service = new RefreshGachaRecords(repository, new RepositoryCommitter(repository),
            new StubPassportStore(), new StubSTokenProvider(), new StubWindowsProvider(false), client,
            new UnavailableMetadata());
        var result = await service.ExecuteAsync(new GachaRefreshRequest(GameAccount,
            GachaRefreshSource.ManualUrl, ManualUrl: ValidUrl.AbsoluteUri));
        Assert.Equal(1, result.InsertedCount);
        var stored = Assert.Single(await repository.GetRecentAsync(GameAccountId, 10));
        Assert.Null(stored.ItemId);
        Assert.Equal("合成未解析角色", stored.ItemName);
        Assert.Equal(DataOrigin.OfficialApi, stored.Provenance.Origin);
    }

    private sealed class UnavailableMetadata : IGachaItemMetadataProvider
    {
        public ValueTask<GachaItemMetadata?> FindByIdAsync(GachaGame game, string itemId, CancellationToken cancellationToken = default) =>
            throw new GachaMetadataUnavailableException("Synthetic metadata outage", new IOException());
        public ValueTask<GachaItemMetadata?> FindByNameAsync(GachaGame game, string itemName, CancellationToken cancellationToken = default) =>
            throw new GachaMetadataUnavailableException("Synthetic metadata outage", new IOException());
    }

    private static RefreshGachaRecords CreateService(
        InMemoryGachaRecordRepository repository,
        StubGachaLogClient client)
    {
        return new RefreshGachaRecords(
            repository,
            new RepositoryCommitter(repository),
            new StubPassportStore(),
            new StubSTokenProvider(),
            new StubWindowsProvider(false),
            client,
            new StubMetadataProvider());
    }

    private static RefreshGachaRecords CreateSqliteService(
        SqliteRepositoryTestContext context, StubGachaLogClient client) =>
        new(context.Gacha, new CommitGachaRecords(context.AtomicGacha), new StubPassportStore(),
            new StubSTokenProvider(), new StubWindowsProvider(false), client, new StubMetadataProvider());

    private static GachaRecord Record(string id)
    {
        return Remote(id).ToDomain(GameAccountId);
    }

    private static GachaRemoteRecord Remote(string id)
    {
        return new GachaRemoteRecord(
            GameAccount.Uid,
            id,
            $"Item {id}",
            id,
            "Weapon",
            3,
            "301",
            new DateTimeOffset(2026, 8, 26, 10, 0, 0, TimeSpan.FromHours(8)));
    }

    private static GachaRemotePage Page(params GachaRemoteRecord[] records)
    {
        return new GachaRemotePage(records, NextEndId: null);
    }

    private static PassportAccount Passport(string sToken)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new PassportAccount(
            Guid.NewGuid(),
            "12345",
            "mid",
            null,
            PassportLoginMethod.MobileCaptcha,
            new PassportCredentials(
                sToken,
                null,
                null,
                now,
                null,
                null,
                now),
            PassportDeviceIdentity.Create(),
            now,
            now);
    }

    private sealed class StubGachaLogClient : IGachaLogClient
    {
        private readonly Dictionary<(string, string?), GachaRemotePage> pages = [];

        public List<(string GachaType, string? EndId)> Calls { get; } = [];

        public void Add(string type, string? endId, GachaRemotePage page)
        {
            pages[(type, endId)] = page;
        }

        public Task<GachaRemotePage> GetPageAsync(
            Uri sourceUrl,
            string gachaType,
            string? endId,
            CancellationToken cancellationToken = default,
            int page = 1)
        {
            Calls.Add((gachaType, endId));
            return Task.FromResult(
                pages.GetValueOrDefault((gachaType, endId)) ??
                new GachaRemotePage([], null));
        }
    }

    private sealed class CaptureProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private sealed class RepositoryCommitter(
        InMemoryGachaRecordRepository repository)
        : ICommitGachaRecords
    {
        public async Task<CommitGachaRecordsResult> ExecuteAsync(
            CommitGachaRecordsRequest request,
            CancellationToken cancellationToken = default)
        {
            GachaSaveResult saved = await repository.SaveBatchAsync(
                request.Records,
                cancellationToken,
                request.ConflictPolicy);
            return new CommitGachaRecordsResult(
                ChangeExecutionStatus.Applied,
                ChangeSetId: null,
                saved.InsertedCount,
                saved.UpdatedCount,
                saved.DuplicateCount,
                ConflictCount: 0,
                SuppressedCount: 0);
        }
    }

    private sealed class StubMetadataProvider : IGachaItemMetadataProvider
    {
        public ValueTask<GachaItemMetadata?> FindByIdAsync(
            GachaGame game,
            string itemId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<GachaItemMetadata?>(null);
        }

        public ValueTask<GachaItemMetadata?> FindByNameAsync(
            GachaGame game,
            string itemName,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GachaItemMetadata? result = itemName == "芙宁娜"
                ? new(
                    game,
                    "10000089",
                    itemName,
                    "Avatar",
                    5,
                    "https://example.test/furina.png")
                : null;
            return ValueTask.FromResult(result);
        }
    }

    private sealed class StubSTokenProvider : ISTokenGachaUrlProvider
    {
        public PassportAccount? PassportAccount { get; private set; }

        public GameAccount? GameAccount { get; private set; }

        public Task<Uri> CreateAsync(
            PassportAccount passportAccount,
            GameAccount gameAccount,
            CancellationToken cancellationToken = default)
        {
            PassportAccount = passportAccount;
            GameAccount = gameAccount;
            return Task.FromResult(ValidUrl);
        }
    }

    private sealed class StubWindowsProvider(bool isSupported)
        : IWindowsGachaCacheUrlProvider
    {
        public bool IsSupported => isSupported;

        public Task<Uri> FindAsync(
            string gameInstallationPath,
            GameServerRegion region,
            CancellationToken cancellationToken = default,
            GachaSystem system = GachaSystem.Prayer)
        {
            return Task.FromResult(ValidUrl);
        }
    }

    private sealed class StubPassportStore(params PassportAccount[] accounts)
        : IPassportAccountStore
    {
        private readonly Dictionary<Guid, PassportAccount> values =
            accounts.ToDictionary(account => account.Id);

        public Task<IReadOnlyList<PassportAccount>> GetAllAsync(
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<PassportAccount>>(
                values.Values.ToArray());
        }

        public Task<PassportAccount?> GetByIdAsync(
            Guid accountId,
            CancellationToken cancellationToken = default)
        {
            values.TryGetValue(accountId, out PassportAccount? account);
            return Task.FromResult(account);
        }

        public Task SaveAsync(
            PassportAccount account,
            CancellationToken cancellationToken = default)
        {
            values[account.Id] = account;
            return Task.CompletedTask;
        }

        public Task<bool> TrySaveIfUnchangedAsync(
            PassportAccount original,
            PassportAccount updated,
            CancellationToken cancellationToken = default)
        {
            if (!values.TryGetValue(original.Id, out PassportAccount? current) ||
                current.UpdatedAt != original.UpdatedAt)
            {
                return Task.FromResult(false);
            }

            values[updated.Id] = updated;
            return Task.FromResult(true);
        }

        public Task DeleteAsync(
            Guid accountId,
            CancellationToken cancellationToken = default)
        {
            values.Remove(accountId);
            return Task.CompletedTask;
        }
    }
}
