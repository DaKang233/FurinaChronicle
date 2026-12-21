// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json.Nodes;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Infrastructure.TravelersDiary;
using FurinaChronicle.Services.TravelersDiary;

namespace FurinaChronicle.Tests.Infrastructure.TravelersDiary;

public sealed class HoYoTravelersDiarySourceTests
{
    private static readonly GameRoleNaturalIdentity Mainland = new("hk4e_cn", "cn_gf01", "100000001");
    private static readonly GameRoleNaturalIdentity Overseas = new("hk4e_global", "os_asia", "800000001");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FetchesAllAdvertisedMonthsAndCurrenciesUsingRealmSpecificQueries(bool overseas)
    {
        GameRoleNaturalIdentity role = overseas ? Overseas : Mainland;
        using var client = Client((request, round) =>
        {
            Uri uri = request.RequestUri!;
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https", uri.Scheme);
            Assert.Equal(overseas ? "sg-hk4e-api.hoyolab.com" : "hk4e-api.mihoyo.com", uri.Host);
            string header = Assert.Single(request.Headers.GetValues("Cookie"));
            Assert.DoesNotContain("stoken", header);
            Assert.Contains("ltoken=", header);
            int month = round <= 3 ? 1 : 12;
            int type = (round - 1) % 3;
            if (overseas)
            {
                Assert.Equal(type == 0 ? "/event/ysledgeros/month_info" : "/event/ysledgeros/month_detail",
                    uri.AbsolutePath);
                Assert.Contains("region=os_asia&uid=800000001&lang=zh-cn", uri.Query);
                if (type > 0) Assert.Contains($"current_page=1&type={type}", uri.Query);
            }
            else
            {
                Assert.Equal(type == 0 ? "/event/ys_ledger/monthInfo" : "/event/ys_ledger/monthDetail",
                    uri.AbsolutePath);
                Assert.Contains("bind_uid=100000001&bind_region=cn_gf01", uri.Query);
                if (type > 0) Assert.Contains($"page=1&month={month}&limit=100&type={type}", uri.Query);
            }

            Assert.Contains($"month={(round == 1 ? 0 : month)}&", uri.Query);
            JsonObject data = type == 0 ? Summary(month) : Page(month, type);
            data["region"] = role.Server;
            data["uid"] = role.Uid;
            data["optional_month"] = new JsonArray(1, 12);
            if (type != 0 && !overseas)
            {
                data["month"] = month;
                data["data_month"] = 1;
            }
            if (type == 0 && overseas)
            {
                var totals = data["month_data"]!.AsObject();
                totals.Remove("primogems_rate");
                totals["primogem_rate"] = -35;
            }
            return Json(data);
        });
        using var source = new HoYoTravelersDiarySource(TimeProvider.System, client);
        DiaryFetchResult result = await source.FetchAsync(Passport(overseas), role);
        Assert.Equal(DiaryStatus.Received, result.Status);
        Assert.Equal(2, result.Months!.Count);
        DiaryMonth january = result.Months.Single(m => m.Month == 1);
        DiaryMonth december = result.Months.Single(m => m.Month == 12);
        Assert.Equal(2026, january.Year);
        Assert.Equal(2025, december.Year);
        Assert.Equal(new DateOnly(2026, 1, 20), january.AsOf);
        Assert.Equal(new DiaryAmounts(20, 4_000_000_000), january.Total);
        Assert.Equal(new DiaryAmounts(32, 400), january.Previous);
        Assert.Equal(-35, january.PrimogemsRate);
        Assert.Equal(new DiarySource(3, "活动", 20, 100), Assert.Single(january.Sources));
        Assert.Contains(december.Entries, x => x.Currency == DiaryCurrency.Mora && x.Amount == 4_000_000_000);
        Assert.All(december.Entries, e => Assert.Equal(DateTimeKind.Unspecified, e.Time.Kind));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task FullPageRequiresNextPageAndPreservesIdenticalAwards(int remainder)
    {
        int calls = 0;
        using var client = Client((_, round) =>
        {
            calls++;
            if (round == 1)
            {
                JsonObject summary = Summary();
                summary["month_data"]!["current_primogems"] = 20 * (100 + remainder);
                summary["month_data"]!["group_by"]![0]!["num"] = 20 * (100 + remainder);
                return Json(summary);
            }
            if (round == 4) return Json(Page(1, 2));
            JsonObject page = Page(1, 1);
            page["page"] = round - 1;
            var rows = page["list"]!.AsArray();
            JsonNode row = rows[0]!;
            rows.Clear();
            for (int i = 0; i < (round == 2 ? 100 : remainder); i++) rows.Add(row.DeepClone());
            return Json(page);
        });
        using var source = new HoYoTravelersDiarySource(TimeProvider.System, client);
        DiaryFetchResult result = await source.FetchAsync(Passport(), Mainland);
        Assert.Equal(DiaryStatus.Received, result.Status);
        Assert.Equal(4, calls);
        Assert.Equal(101 + remainder, Assert.Single(result.Months!).Entries.Count);
    }

    [Theory]
    [InlineData("uid", DiaryStatus.RoleNotBound)]
    [InlineData("aid", DiaryStatus.RoleNotBound)]
    [InlineData("region", DiaryStatus.RoleNotBound)]
    [InlineData("unknown", DiaryStatus.InvalidResponse)]
    [InlineData("duplicate", DiaryStatus.InvalidResponse)]
    [InlineData("missing", DiaryStatus.InvalidResponse)]
    [InlineData("null-totals", DiaryStatus.InvalidResponse)]
    [InlineData("duplicate-month", DiaryStatus.InvalidResponse)]
    [InlineData("missing-current-month", DiaryStatus.Incomplete)]
    [InlineData("invalid-group", DiaryStatus.InvalidResponse)]
    [InlineData("group-sum", DiaryStatus.Incomplete)]
    [InlineData("detail-unknown", DiaryStatus.InvalidResponse)]
    [InlineData("page", DiaryStatus.Incomplete)]
    [InlineData("month", DiaryStatus.Incomplete)]
    [InlineData("wrong-time", DiaryStatus.InvalidResponse)]
    [InlineData("changed-role", DiaryStatus.Incomplete)]
    [InlineData("changed-date", DiaryStatus.Incomplete)]
    [InlineData("changed-window", DiaryStatus.Incomplete)]
    [InlineData("truncated", DiaryStatus.Incomplete)]
    [InlineData("missing-list", DiaryStatus.InvalidResponse)]
    [InlineData("extra-row", DiaryStatus.Incomplete)]
    [InlineData("null-row", DiaryStatus.InvalidResponse)]
    public async Task AnyBrokenResponseDiscardsTheWholeBatch(string problem, DiaryStatus status)
    {
        using var client = Client((_, round) =>
        {
            var data = round == 1 ? Summary() : Page(1, round - 1);
            if (round == 1)
            {
                var month = data["month_data"]!.AsObject();
                switch (problem)
                {
                    case "uid": data["uid"] = 100000002; break;
                    case "aid": data["account_id"] = 2222; break;
                    case "region": data["region"] = "cn_qd01"; break;
                    case "unknown": month["new_counter"] = 0; break;
                    case "duplicate":
                        return new(HttpStatusCode.OK)
                        {
                            Content = new StringContent("{\"retcode\":0,\"retcode\":0,\"data\":" + data + "}")
                        };
                    case "missing": month.Remove("last_primogems"); break;
                    case "null-totals": data["month_data"] = null; break;
                    case "duplicate-month": data["optional_month"] = new JsonArray(1, 1); break;
                    case "missing-current-month": data["optional_month"] = new JsonArray(12); break;
                    case "invalid-group": month["group_by"]![0]!["percent"] = -1; break;
                    case "group-sum": month["group_by"]![0]!["num"] = 21; break;
                }
            }
            if (round == 3)
            {
                var rows = data["list"]!.AsArray();
                switch (problem)
                {
                    case "detail-unknown": rows[0]!["new_detail"] = true; break;
                    case "page": data["page"] = 2; break;
                    case "month": data["data_month"] = 12; break;
                    case "wrong-time": rows[0]!["time"] = "2024-01-01 10:00:00"; break;
                    case "changed-role": data["uid"] = 100000002; break;
                    case "changed-date": data["date"] = "2026-01-21"; break;
                    case "changed-window": data["optional_month"] = new JsonArray(1, 12); break;
                    case "truncated": rows.Clear(); break;
                    case "missing-list": data.Remove("list"); break;
                    case "extra-row": rows.Add(rows[0]!.DeepClone()); break;
                    case "null-row": rows[0] = null; break;
                }
            }
            return Json(data);
        });
        using var source = new HoYoTravelersDiarySource(TimeProvider.System, client);
        DiaryFetchResult result = await source.FetchAsync(Passport(), Mainland);
        Assert.Equal(status, result.Status);
        Assert.Null(result.Months);
    }

    [Theory]
    [InlineData(false, DiaryStatus.NoData, 1)]
    [InlineData(true, DiaryStatus.Received, 3)]
    public async Task ZeroIncomeStillRequiresBothDetailsWhenMonthIsAvailable(
        bool available, DiaryStatus expected, int expectedRequests)
    {
        int requests = 0;
        using var client = Client((_, round) =>
        {
            requests++;
            if (round == 1)
            {
                JsonObject summary = Summary();
                if (!available) summary["optional_month"] = new JsonArray();
                JsonNode totals = summary["month_data"]!;
                totals["current_primogems"] = 0;
                totals["current_mora"] = 0;
                totals["group_by"] = new JsonArray();
                return Json(summary);
            }
            JsonObject page = Page(1, round - 1);
            page["list"] = new JsonArray();
            return Json(page);
        });
        using var source = new HoYoTravelersDiarySource(TimeProvider.System, client);
        DiaryFetchResult result = await source.FetchAsync(Passport(), Mainland);
        Assert.Equal(expected, result.Status);
        Assert.Equal(expectedRequests, requests);
        if (available)
            Assert.Empty(Assert.Single(result.Months!).Entries);
        else
            Assert.Null(result.Months);
    }

    [Fact]
    public async Task FailureInOlderMonthNeverReturnsEarlierResults()
    {
        using var client = Client((_, round) =>
        {
            if (round == 4) return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            JsonObject data = round == 1 ? Summary() : Page(1, round - 1);
            data["optional_month"] = new JsonArray(1, 12);
            return Json(data);
        });
        using var source = new HoYoTravelersDiarySource(TimeProvider.System, client);
        var result = await source.FetchAsync(Passport(), Mainland);
        Assert.Equal(DiaryStatus.RateLimited, result.Status);
        Assert.Null(result.Months);
    }

    [Theory]
    [InlineData(-100, DiaryStatus.AuthenticationRequired)]
    [InlineData(10101, DiaryStatus.RateLimited)]
    [InlineData(999, DiaryStatus.ProviderError)]
    public async Task FailedBusinessResponseExposesOnlyNumericCode(int code, DiaryStatus status)
    {
        using var client = Client((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{"retcode":{{code}},"message":"provider-text","data":null}""")
        });
        using var source = new HoYoTravelersDiarySource(TimeProvider.System, client);
        DiaryFetchResult result = await source.FetchAsync(Passport(), Mainland);
        Assert.Equal(status, result.Status);
        Assert.Equal(code, result.ProviderCode);
        Assert.DoesNotContain("provider-text", result.ToString());
    }

    [Fact]
    public async Task WrongRealmAndMissingDerivedTokensAreRejectedBeforeDispatch()
    {
        using var client = Client((_, _) => throw new InvalidOperationException("Unexpected network request"));
        using var source = new HoYoTravelersDiarySource(TimeProvider.System, client);
        Assert.Equal(DiaryStatus.UnsupportedRealm, (await source.FetchAsync(Passport(), Overseas)).Status);
        Assert.Equal(DiaryStatus.AuthenticationRequired,
            (await source.FetchAsync(Passport(hasTokens: false), Mainland)).Status);
    }

    [Fact]
    public async Task CancellationIsNotAnEmptyOrFailedResponse()
    {
        using var cancellation = new CancellationTokenSource();
        using var client = Client((_, round) =>
        {
            if (round == 2) cancellation.Cancel();
            return Json(round == 1 ? Summary() : Page(1, round - 1));
        });
        using var source = new HoYoTravelersDiarySource(TimeProvider.System, client);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => source.FetchAsync(Passport(), Mainland, cancellation.Token));
    }

    private static JsonObject Summary(int month = 1)
    {
        JsonObject data = Header(month);
        data["data_last_month"] = month == 1 ? 12 : month - 1;
        data["lantern"] = false;
        data["day_data"] = new JsonObject
        {
            ["current_primogems"] = 0, ["current_mora"] = 0, ["last_primogems"] = 0, ["last_mora"] = 0,
        };
        data["month_data"] = new JsonObject
        {
            ["current_primogems"] = 20, ["current_mora"] = "4000000000", ["last_primogems"] = 32,
            ["last_mora"] = 400, ["current_primogems_level"] = 2, ["primogems_rate"] = -35, ["mora_rate"] = 0,
            ["group_by"] = new JsonArray(new JsonObject
            {
                ["action_id"] = 3, ["action"] = "活动", ["num"] = 20, ["percent"] = 100,
            }),
        };
        return data;
    }

    private static JsonObject Page(int month, int currency)
    {
        JsonObject data = Header(month);
        data["page"] = 1;
        data["list"] = new JsonArray(new JsonObject
        {
            ["action_id"] = 3, ["action"] = "活动",
            ["time"] = month == 1 ? "2026-01-01 10:00:00" : "2025-12-31 10:00:00",
            ["num"] = currency == 1 ? 20 : 4_000_000_000L,
        });
        return data;
    }

    private static JsonObject Header(int month) => new()
    {
        ["uid"] = 100000001, ["region"] = "cn_gf01", ["account_id"] = 1111, ["nickname"] = "测试账号",
        ["date"] = "2026-01-20", ["month"] = 1, ["optional_month"] = new JsonArray(1), ["data_month"] = month,
    };

    private static HttpResponseMessage Json(JsonObject data) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(new JsonObject
        {
            ["retcode"] = 0, ["message"] = "OK", ["data"] = data,
        }.ToJsonString()),
    };

    private static PassportAccount Passport(bool overseas = false, bool hasTokens = true) =>
        new(Guid.NewGuid(), "1111", null, null, PassportLoginMethod.ManualCookie,
            new PassportCredentials("unused-fixture", hasTokens ? "fixture" : null, null, null, null, null, null),
            new PassportDeviceIdentity("fixture", null), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
            overseas ? PassportRealm.Oversea : PassportRealm.MainlandChina);

    private static HttpClient Client(Func<HttpRequestMessage, int, HttpResponseMessage> handler) =>
        new(new RecordingHandler(handler));

    private sealed class RecordingHandler(Func<HttpRequestMessage, int, HttpResponseMessage> handler)
        : HttpMessageHandler
    {
        private int round;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request, ++round));
    }
}
