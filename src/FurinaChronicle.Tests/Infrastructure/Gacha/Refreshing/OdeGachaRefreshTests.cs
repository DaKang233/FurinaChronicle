// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text;
using System.Text.Json;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Infrastructure.Gacha.Metadata;
using FurinaChronicle.Infrastructure.Gacha.Refreshing;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Refreshing;
using FurinaChronicle.Services.Gacha.Writing;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Infrastructure.Gacha.Refreshing;

public sealed class OdeGachaRefreshTests
{
    private const string Web = "https://webstatic.mihoyo.com/hk4e/event/e20250716gacha/index.html";
    private static string Source => $"{Web}?authkey={Guid.NewGuid():N}&gacha_type=301&page=3&op_gacha_type=20012";

    [Fact]
    public async Task IncrementalRefreshPagesBothPoolsIndependentlyAndPreservesFieldsAfterReopen()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var archive = SqliteRepositoryTestContext.CreateArchive();
        await db.Archives.AddAsync(archive);
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id, "100000001", GameServerRegion.ChinaOfficial);
        await db.Accounts.AddAsync(account);

        List<(string Pool, string Page, string Cursor)> calls = [];
        using var http = new HttpClient(new Handler(uri =>
        {
            var query = GachaRefreshUrl.ParseQuery(uri.Query);
            string pool = query["gacha_type"];
            if (uri.AbsolutePath.EndsWith("/getGachaLog", StringComparison.Ordinal))
            {
                object[] list = pool == "301" ? [new
                {
                    id = "7", uid = account.Uid, name = "合成武器", item_type = "武器", item_id = "11301",
                    rank_type = "3", time = "2026-12-01 11:10:00", gacha_type = "301", count = "1", lang = "zh-cn"
                }] : [];
                return JsonSerializer.Serialize(new
                {
                    retcode = 0, message = "OK",
                    data = new { page = query["page"], size = "20", total = "0", region = "cn_gf01", list }
                });
            }
            Assert.Equal("public-operation-hk4e.mihoyo.com", uri.Host);
            Assert.Equal("/gacha_info/api/getBeyondGachaLog", uri.AbsolutePath);
            Assert.Equal("zh-cn", query["lang"]);
            Assert.Equal("5", query["size"]);
            Assert.False(query.ContainsKey("op_gacha_type"));
            calls.Add((pool, query["page"], query["end_id"]));
            return (pool, query["end_id"]) switch
            {
                ("1000", "0") => Response(Item(10, rank: 4), Item(9), Item(8), Item(7), Item(6)),
                ("1000", "6") => Response(Item(5)),
                ("2000", "0") => Response(Item(20, 20011, 5), Item(19, 20012, 4), Item(18, 20021, 3), Item(17, 20022, 3)),
                _ => throw new InvalidDataException()
            };
        }));
        using var client = new MiHoYoGachaLogClient(http, minimumRequestInterval: TimeSpan.Zero);
        var refresh = Create(db, client);
        var request = new GachaRefreshRequest(account, GachaRefreshSource.ManualUrl, ManualUrl: Source);
        Assert.Equal(1, (await refresh.ExecuteAsync(request)).InsertedCount);
        var ode = request with { System = GachaSystem.Ode };
        var first = await refresh.ExecuteAsync(ode);
        Assert.Equal(10, first.InsertedCount);
        Assert.Equal(3, first.PageCount);
        Assert.Equal([("1000", "1", "0"), ("1000", "2", "6"), ("2000", "1", "0")], calls);
        calls.Clear();
        var next = await refresh.ExecuteAsync(ode);
        Assert.Equal(0, next.InsertedCount);
        Assert.Equal(2, next.ReachedLocalBoundaryCount);
        Assert.Equal([("1000", "1", "0"), ("2000", "1", "0")], calls);

        await db.Database.DisposeAsync();
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        var records = await new SqliteGachaRecordRepository(reopened).GetRecentAsync(account.Id, 100);
        Assert.Equal(11, records.Count);
        Assert.Contains(records, r => r.ExternalRecordId == "7" && r.System == GachaSystem.Prayer);
        Assert.Contains(records, r => r.ExternalRecordId == "ugc:7" && r.RankType == 2 && r.IsUp == 0);
        var featured = Assert.Single(records, r => r.ExternalRecordId == "ugc:20");
        Assert.Equal(("20011", "2000", "300", 1, "15005", "合成5", "套装"),
            (featured.GachaType, featured.UigfGachaType, featured.ScheduleId, featured.IsUp,
             featured.ItemId, featured.ItemName, featured.ItemType));
    }

    [Fact]
    public async Task UnselectedDiscoveryUsesOdeAndFailureOfSecondPoolLeavesNoParentOrRecords()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var archive = SqliteRepositoryTestContext.CreateArchive();
        await db.Archives.AddAsync(archive);
        List<string> pools = [];
        using var http = new HttpClient(new Handler(uri =>
        {
            string pool = GachaRefreshUrl.ParseQuery(uri.Query)["gacha_type"];
            pools.Add(pool);
            return pool == "1000" ? Response(Item(42)) : Response(Item(45, 2000, 2));
        }));
        using var client = new MiHoYoGachaLogClient(http, minimumRequestInterval: TimeSpan.Zero);
        var service = new RefreshUnselectedGachaRecords(
            new(db.Archives, db.Accounts, TimeProvider.System), Create(db, client));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ExecuteAsync(
            new(GachaRefreshSource.ManualUrl, GachaImportMode.Full, archive.Id, Source, System: GachaSystem.Ode)));
        Assert.Equal(["1000", "1000", "2000"], pools);
        Assert.Empty(await db.Accounts.GetByArchiveIdAsync(archive.Id));
    }

    [Theory]
    [InlineData("600000001", "os_usa", -5)]
    [InlineData("700000001", "os_euro", 1)]
    [InlineData("800000001", "os_asia", 8)]
    public async Task GlobalLogRetainsLanguageAndServerTime(string uid, string server, int offset)
    {
        var item = Item(17, 2000, 5);
        item["uid"] = uid;
        item["region"] = server;
        using var http = new HttpClient(new Handler(uri =>
        {
            Assert.Equal("public-operation-hk4e-sg.hoyoverse.com", uri.Host);
            Assert.Equal("en-us", GachaRefreshUrl.ParseQuery(uri.Query)["lang"]);
            return Response(item);
        }));
        using var client = new MiHoYoGachaLogClient(http);
        var page = await client.GetPageAsync(new("https://gs.hoyoverse.com/?lang=en-us"), "2000", null);
        Assert.Equal(TimeSpan.FromHours(offset), Assert.Single(page.Records).Time.Offset);
        Assert.Null(page.NextEndId);
    }

    [Theory]
    [InlineData("unknown", "value")]
    [InlineData("region", "os_asia")]
    [InlineData("rank_type", "5")]
    [InlineData("op_gacha_type", "2000")]
    [InlineData("op_gacha_type", "20099")]
    [InlineData("schedule_id", null)]
    [InlineData("item_name", " ")]
    [InlineData("id", "ugc:10")]
    [InlineData("id", "12")]
    [InlineData("id", "14")]
    [InlineData("is_up", "2")]
    public async Task InvalidRecordAfterAnOtherwiseValidRecordRejectsEntirePage(string field, string? value)
    {
        var item = Item(10);
        if (value is null) item.Remove(field);
        else item[field] = value;
        using var http = new HttpClient(new Handler(_ => Response(Item(12), item)));
        using var client = new MiHoYoGachaLogClient(http);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.GetPageAsync(new(Web), "1000", null));
    }

    [Theory]
    [InlineData("""{"retcode":0,"message":"OK","data":null}""")]
    [InlineData("""{"retcode":0,"message":"OK","data":{"total":"0"}}""")]
    [InlineData("""{"retcode":0,"message":"OK","data":{"total":"0","list":[],"more":1}}""")]
    [InlineData("""{"retcode":0,"message":"OK","data":{"total":"0","list":[],"list":[]}}""")]
    public async Task BrokenResponseIsNotAnEmptyPage(string json)
    {
        using var http = new HttpClient(new Handler(_ => json));
        using var client = new MiHoYoGachaLogClient(http);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.GetPageAsync(new(Web), "1000", null));
    }

    [Fact]
    public void CacheSearchUsesLatestAuthenticatedUrlForSelectedSystemOnly()
    {
        var ordinary = Source.Replace("e20250716gacha", "e20190909gacha", StringComparison.Ordinal);
        var cache = Encoding.UTF8.GetBytes($"{Source}\0{ordinary}\0{Web}/assets\0");
        var selected = WindowsGachaCacheUrlProvider.FindLastUrl(cache, GachaSystem.Ode);
        Assert.Equal(new Uri(Web).AbsolutePath, new Uri(selected!).AbsolutePath);
        Assert.Equal(new Uri(ordinary).AbsolutePath, new Uri(WindowsGachaCacheUrlProvider.FindLastUrl(cache)!).AbsolutePath);
        Assert.Null(WindowsGachaCacheUrlProvider.FindLastUrl(Encoding.UTF8.GetBytes(ordinary), GachaSystem.Ode));
    }

    private static RefreshGachaRecords Create(SqliteRepositoryTestContext db, IGachaLogClient client) =>
        new(db.Gacha, new CommitGachaRecords(db.AtomicGacha), null!, null!,
            new WindowsGachaCacheUrlProvider(), client, new EmptyGachaItemMetadataProvider());

    private static Dictionary<string, object> Item(int id, int type = 1000, int rank = 2) => new()
    {
        ["uid"] = "100000001", ["region"] = "cn_gf01", ["id"] = id.ToString(),
        ["op_gacha_type"] = type, ["schedule_id"] = "300", ["item_type"] = "套装",
        ["item_id"] = 15000 + rank, ["item_name"] = $"合成{rank}", ["rank_type"] = rank,
        ["is_up"] = rank == 5 ? "1" : "0", ["time"] = "2026-12-01 11:10:00"
    };

    private static string Response(params object[] list) =>
        JsonSerializer.Serialize(new { retcode = 0, message = "OK", data = new { total = "0", list } });

    private sealed class Handler(Func<Uri, string> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(reply(request.RequestUri!), Encoding.UTF8, "application/json")
            });
    }
}
