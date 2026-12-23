// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Gacha.Metadata;
using FurinaChronicle.Infrastructure.Gacha.Refreshing;
using FurinaChronicle.Infrastructure.Gacha.Uigf.V4_2;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Exporting;
using FurinaChronicle.Services.Gacha.Refreshing;
using FurinaChronicle.Services.Gacha.Writing;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Infrastructure.Gacha.Refreshing;

public sealed class PrayerGachaRefreshTests
{
    private static readonly Uri MainlandUrl = new("https://webstatic.mihoyo.com/?region=cn_gf01");
    private static readonly Uri GlobalUrl = new("https://gs.hoyoverse.com/?lang=en");

    [Theory]
    [InlineData("100000001", "cn_gf01", 8)]
    [InlineData("500000001", "cn_qd01", 8)]
    [InlineData("600000001", "os_usa", -5)]
    [InlineData("700000001", "os_euro", 1)]
    [InlineData("1800000001", "os_asia", 8)]
    [InlineData("900000001", "os_cht", 8)]
    public async Task ValidRecordsRetainOfficialValuesAndAcceptAnExplicitlyBlankItemId(string uid, string region, int offset)
    {
        bool mainland = region.StartsWith("cn_", StringComparison.Ordinal);
        JsonObject first = Item(31, "400");
        first["uid"] = uid;
        first["item_id"] = "";
        first["lang"] = mainland ? "zh-cn" : "en-us";
        JsonObject second = (JsonObject)first.DeepClone();
        second["id"] = 30;
        second["item_id"] = 11301;
        second["rank_type"] = 3;
        second["count"] = 2;
        using HttpClient http = Http(_ => Payload(1, region, first, second).ToJsonString());
        using var client = new MiHoYoGachaLogClient(http);

        Uri url = mainland ? new($"https://webstatic.mihoyo.com/?region={region}") : GlobalUrl;
        GachaRemotePage response = await client.GetPageAsync(url, "301", null);

        Assert.Null(response.NextEndId);
        Assert.Collection(response.Records, oldRecord =>
        {
            Assert.Equal(uid, oldRecord.Uid);
            Assert.Equal("31", oldRecord.ExternalRecordId);
            Assert.Equal("400", oldRecord.GachaType);
            Assert.Equal(new DateTimeOffset(2026, 12, 1, 11, 10, 0, TimeSpan.FromHours(offset)), oldRecord.Time);
            Assert.Equal(TimeSpan.FromHours(offset), oldRecord.Time.Offset);
            Assert.Null(oldRecord.ItemId);
            Assert.Equal("合成武器", oldRecord.ItemName);
            Assert.Equal(mainland ? "zh-cn" : "en-us", oldRecord.ReportedLanguage);
            Assert.Equal("武器", oldRecord.ItemType);
            Assert.Equal(3, oldRecord.RankType);
            Assert.Equal(1, oldRecord.Count);
        }, secondRecord =>
        {
            Assert.Equal("11301", secondRecord.ItemId);
            Assert.Equal(2, secondRecord.Count);
        });
    }

    [Fact]
    public async Task CurrentAndLegacyPoolFieldsPreserveTheRawAndNormalizedTypes()
    {
        JsonObject legacy = Item(31, "301");
        JsonObject current = Item(30, "400");
        current["op_gacha_type"] = "400";
        JsonObject currentNumeric = Item(29, "301");
        currentNumeric["op_gacha_type"] = 301;
        JsonObject secondBanner = Item(28, "400");
        secondBanner["op_gacha_type"] = "301";
        using HttpClient http = Http(_ => Payload(1, "cn_gf01", legacy, current, currentNumeric, secondBanner).ToJsonString());
        using var client = new MiHoYoGachaLogClient(http);

        GachaRemotePage response = await client.GetPageAsync(MainlandUrl, "301", null);

        Assert.Equal(["301", "400", "301", "400"], response.Records.Select(record => record.GachaType));
        Assert.All(response.Records, record => Assert.Equal("301", record.ToDomain(Guid.NewGuid()).UigfGachaType));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("\"\"")]
    [InlineData("\"0301\"")]
    [InlineData("\"302\"")]
    [InlineData("\"400\"")]
    [InlineData("301.0")]
    public async Task PresentOperationPoolMustMatchTheRawOrNormalizedPool(string value)
    {
        JsonObject item = Item(31, "301");
        item["op_gacha_type"] = JsonNode.Parse(value);
        await Reject(Payload(1, "cn_gf01", item).ToJsonString());
    }

    [Fact]
    public async Task KnownOperationPoolDoesNotHideAnAdditionalUnknownField()
    {
        JsonObject item = Item(31, "301");
        item["op_gacha_type"] = "301";
        item["unknown_field"] = 1;
        await Reject(Payload(1, "cn_gf01", item).ToJsonString());
    }

    [Fact]
    public async Task FullPageUsesLastRawIdAndZeroTotalDoesNotPreventFollowingPage()
    {
        using HttpClient http = Http(uri =>
        {
            IReadOnlyDictionary<string, string> query = GachaRefreshUrl.ParseQuery(uri.Query);
            JsonObject response = (query["page"], query["end_id"]) switch
            {
                ("1", "0") => Payload(1, "cn_gf01",
                    Enumerable.Range(1, 20).Reverse().Select(id => Item(id, "301")).ToArray()),
                ("2", "1") => Payload(2, "cn_gf01"),
                _ => throw new InvalidOperationException("Unexpected test page.")
            };
            return response.ToJsonString();
        });
        using var client = new MiHoYoGachaLogClient(http, minimumRequestInterval: TimeSpan.Zero);
        GachaRemotePage first = await client.GetPageAsync(MainlandUrl, "301", null);
        Assert.Equal(20, first.Records.Count);
        Assert.Equal("1", first.NextEndId);
        GachaRemotePage terminal = await client.GetPageAsync(MainlandUrl, "301", first.NextEndId, page: 2);
        Assert.Empty(terminal.Records);
        Assert.Null(terminal.NextEndId);
    }

    [Theory]
    [InlineData("retcode")]
    [InlineData("message")]
    [InlineData("data")]
    [InlineData("page")]
    [InlineData("size")]
    [InlineData("total")]
    [InlineData("region")]
    [InlineData("list")]
    [InlineData("uid")]
    [InlineData("gacha_type")]
    [InlineData("item_id")]
    [InlineData("count")]
    [InlineData("time")]
    [InlineData("name")]
    [InlineData("lang")]
    [InlineData("item_type")]
    [InlineData("rank_type")]
    [InlineData("id")]
    public async Task MissingAndNullFieldsRejectTheWholePage(string field)
    {
        foreach (bool remove in new[] { true, false })
        {
            JsonObject item = Item(4, "301");
            JsonObject response = Payload(1, "cn_gf01", Item(5, "301"), item);
            JsonObject owner = response.ContainsKey(field) ? response
                : ((JsonObject)response["data"]!).ContainsKey(field) ? (JsonObject)response["data"]!
                : item;
            if (remove)
                Assert.True(owner.Remove(field));
            else
                owner[field] = null;
            await Reject(response.ToJsonString());
        }
    }

    [Theory]
    [InlineData("uid", "\"100000002\"")]
    [InlineData("uid", "\"500000001\"")]
    [InlineData("id", "\"0\"")]
    [InlineData("id", "\"5\"")]
    [InlineData("id", "\"6\"")]
    [InlineData("id", "\"18446744073709551616\"")]
    [InlineData("id", "4.0")]
    [InlineData("gacha_type", "\"302\"")]
    [InlineData("gacha_type", "\"999\"")]
    [InlineData("item_id", "{}")]
    [InlineData("item_id", "\"0\"")]
    [InlineData("count", "\"0\"")]
    [InlineData("count", "2147483648")]
    [InlineData("count", "true")]
    [InlineData("rank_type", "6")]
    [InlineData("rank_type", "2")]
    [InlineData("time", "\"2026-02-30 12:00:00\"")]
    [InlineData("time", "\"0001-01-01 00:00:00\"")]
    [InlineData("lang", "\"en-us\"")]
    [InlineData("item_type", "\" \"")]
    [InlineData("name", "123")]
    [InlineData("unrecognizedField", "\"synthetic-unknown-value\"")]
    public async Task InvalidSecondRecordRejectsTheWholePage(string field, string jsonValue)
    {
        JsonObject item = Item(4, "301");
        item[field] = JsonNode.Parse(jsonValue);
        string payload = Payload(1, "cn_gf01", Item(5, "301"), item).ToJsonString();
        InvalidDataException error = await Reject(payload);
        Assert.DoesNotContain("synthetic-unknown-value", error.Message);
        Assert.DoesNotContain("unrecognizedField", error.Message);
    }

    [Theory]
    [InlineData("""{"retcode":0,"message":"OK","data":{"page":"1","size":"20","total":"0","region":"cn_gf01","list":[],"extra":false}}""")]
    [InlineData("""{"retcode":0,"message":"OK","data":{"page":"1","size":"20","total":"0","region":"cn_gf01","list":[],"list":[]}}""")]
    [InlineData("""{"retcode":0,"message":"OK","data":{"page":"1","size":"20","total":"0","region":"cn_gf01","list":{}}}""")]
    [InlineData("""{"retcode":0,"message":"OK","data":{"page":"1","size":"20","total":"0","region":"cn_gf01","list":[]},"extra":false}""")]
    [InlineData("""{"retcode":0,"message":"OK","data":{"page":"0","size":"6","total":"0","region":"cn_gf01","list":[]}}""")]
    [InlineData("""{"retcode":0,"message":"OK","data":{"page":"1","size":"20","total":"1","region":"cn_gf01","list":[]}}""")]
    [InlineData("""{"retcode":0,"message":"OK","data":{"page":"1","size":"20","total":"0","region":"cn_qd01","list":[]}}""")]
    [InlineData("""{"retcode":0,"message":"OK","data":{"page":"1","size":"20","total":"0","region":"os_euro","list":[]}}""")]
    public async Task InvalidEnvelopeOrPageCannotBeTreatedAsAnEmptyPool(string payload) =>
        await Reject(payload);

    [Fact]
    public async Task CursorsCannotRepeatAndPageCapacityIsEnforced()
    {
        await Reject(Payload(2, "cn_gf01", Item(5, "301")).ToJsonString(), endId: "5", page: 2);
        await Reject(Payload(2, "cn_gf01").ToJsonString(), endId: "5", page: 3);
        await Reject(Payload(1, "cn_gf01",
            Enumerable.Range(1, 21).Reverse().Select(id => Item(id, "301")).ToArray()).ToJsonString());
    }

    [Fact]
    public async Task EmptyResponsesStillEnforceTheTransportAndBodyChecks()
    {
        using HttpClient http = Http(_ => Payload(1, "cn_gf01").ToJsonString() + new string(' ', 256 * 1024));
        using var client = new MiHoYoGachaLogClient(http);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetPageAsync(MainlandUrl, "301", null));
        await Reject("""{"retcode":0,"message":"OK","data":{"page":"1","size":"20","total":"0","region":"cn_gf01","list":[""");
    }

    [Fact]
    public async Task FailedLaterPoolLeavesEarlierRecordsAndProvenanceUnchangedAfterReopen()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var archive = SqliteRepositoryTestContext.CreateArchive();
        await db.Archives.AddAsync(archive);
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id, "100000001", GameServerRegion.ChinaOfficial);
        await db.Accounts.AddAsync(account);
        bool laterPoolFails = false;
        using HttpClient http = Http(uri =>
        {
            IReadOnlyDictionary<string, string> query = GachaRefreshUrl.ParseQuery(uri.Query);
            string pool = query["gacha_type"];
            JsonObject payload = pool switch
            {
                "301" when laterPoolFails => Payload(1, "cn_gf01", Item(52, "400"), Item(41, "301")),
                "301" => Payload(1, "cn_gf01", Item(41, "400")),
                "302" when laterPoolFails => Payload(1, "cn_gf01", Item(16, "302")),
                _ => Payload(1, "cn_gf01")
            };
            foreach (JsonNode? item in payload["data"]!["list"]!.AsArray())
                item!["op_gacha_type"] = item["gacha_type"]!.DeepClone();
            if (pool == "302" && laterPoolFails)
                payload["data"]!["list"]![0]!["future_field"] = true;
            return payload.ToJsonString();
        });
        using var client = new MiHoYoGachaLogClient(http, minimumRequestInterval: TimeSpan.Zero);
        var refresh = new RefreshGachaRecords(db.Gacha, new CommitGachaRecords(db.AtomicGacha), null!, null!,
            new WindowsGachaCacheUrlProvider(), client, new EmptyGachaItemMetadataProvider());
        var request = new GachaRefreshRequest(account, GachaRefreshSource.ManualUrl, GachaImportMode.Full,
            ManualUrl: $"{MainlandUrl}&authkey=synthetic");

        Assert.Equal(1, (await refresh.ExecuteAsync(request)).InsertedCount);
        GachaRecord before = Assert.Single(await db.Gacha.GetRecentAsync(account.Id, 10));
        laterPoolFails = true;
        await Assert.ThrowsAsync<InvalidDataException>(() => refresh.ExecuteAsync(request));

        await db.Database.DisposeAsync();
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        GachaRecord record = Assert.Single(await new SqliteGachaRecordRepository(reopened).GetRecentAsync(account.Id, 10));
        Assert.Equal(("41", "400", "301", "11301", "合成武器", "武器", 3, 1),
            (record.ExternalRecordId, record.GachaType, record.UigfGachaType, record.ItemId,
                record.ItemName, record.ItemType, record.RankType, record.Count));
        Assert.Equal(TimeSpan.FromHours(8), record.Time.Offset);
        Assert.Equal(DataOrigin.OfficialApi, record.Provenance.Origin);
        Assert.Equal(before.Provenance, record.Provenance);

        using var export = new MemoryStream();
        await new UigfV42GachaWriter(new EmptyGachaItemMetadataProvider()).WriteAsync(
            export, new(record.Time, [new(account, 8, [record])]), UigfV42ExportOptions.Compatible);
        export.Position = 0;
        var parsed = await new UigfV42GachaReader().ReadAsync(export);
        Assert.Empty(parsed.Errors);
        var exportedRecord = Assert.Single(Assert.Single(parsed.Accounts).Records);
        Assert.Equal((record.ExternalRecordId, record.GachaType, record.UigfGachaType, record.ItemId,
                record.ItemName, record.ItemType, record.RankType, record.Count, record.Time.Offset),
            (exportedRecord.ExternalRecordId, exportedRecord.GachaType, exportedRecord.UigfGachaType,
                exportedRecord.ItemId, exportedRecord.ItemName, exportedRecord.ItemType, exportedRecord.RankType,
                exportedRecord.Count, exportedRecord.Time.Offset));
    }

    private static async Task<InvalidDataException> Reject(string payload, string? endId = null, int page = 1)
    {
        using HttpClient http = Http(_ => payload);
        using var client = new MiHoYoGachaLogClient(http);
        return await Assert.ThrowsAsync<InvalidDataException>(() =>
            client.GetPageAsync(MainlandUrl, "301", endId, page: page));
    }

    private static JsonObject Item(int id, string pool) => new()
    {
        ["uid"] = "100000001", ["id"] = id.ToString(CultureInfo.InvariantCulture), ["gacha_type"] = pool,
        ["item_id"] = "11301", ["count"] = "1", ["time"] = "2026-12-01 11:10:00",
        ["name"] = "合成武器", ["lang"] = "zh-cn", ["item_type"] = "武器", ["rank_type"] = "3"
    };

    private static JsonObject Payload(int page, string region, params JsonObject[] items) => new()
    {
        ["retcode"] = 0, ["message"] = "OK",
        ["data"] = new JsonObject
        {
            ["page"] = page.ToString(CultureInfo.InvariantCulture), ["size"] = "20", ["total"] = "0",
            ["region"] = region, ["list"] = new JsonArray(items)
        }
    };

    private static HttpClient Http(Func<Uri, string> reply) => new(new Handler(reply));

    private sealed class Handler(Func<Uri, string> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(reply(request.RequestUri!), Encoding.UTF8, "application/json")
            });
    }
}
