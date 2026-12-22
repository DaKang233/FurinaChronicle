// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Net;
using System.Text;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Infrastructure.Passport;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.Tests.Infrastructure.Passport;

public sealed class MiHoYoAccountProfileClientTests
{
    [Fact]
    public async Task GetAsync_ParsesProfileAndGameRoles()
    {
        var requests = new ConcurrentBag<HttpRequestMessage>();
        var handler = new StubHttpHandler(request =>
        {
            requests.Add(request);
            string json = request.RequestUri!.AbsoluteUri.StartsWith(
                MiHoYoAccountProfileClient.UserProfileUrl,
                StringComparison.Ordinal)
                ? """
                  {
                    "retcode": 0,
                    "message": "OK",
                    "data": {
                      "user_info": {
                        "nickname": "芙宁娜",
                        "avatar_url": "https://upload-bbs.miyoushe.com/avatar.png?x-oss-process=image/resize,w_120"
                      }
                    }
                  }
                  """
                : """
                  {
                    "retcode": 0,
                    "message": "OK",
                    "data": {
                      "list": [{
                        "game_biz": "hk4e_cn",
                        "region": "cn_gf01",
                        "game_uid": "100000001",
                        "nickname": "旅行者",
                        "level": 60,
                        "region_name": "天空岛服"
                      }]
                    }
                  }
                  """;
            return Task.FromResult(JsonResponse(json));
        });
        using var httpClient = new HttpClient(handler);
        using var client = new MiHoYoAccountProfileClient(httpClient);
        PassportAccount account = CreateAccount();

        var profile = await client.GetAsync(account);

        Assert.Equal("芙宁娜", profile.DisplayName);
        Assert.True(profile.HasCommunityNickname);
        Assert.Equal("https://upload-bbs.miyoushe.com/avatar.png", profile.AvatarUrl!.AbsoluteUri);
        var role = Assert.Single(profile.Roles);
        Assert.Equal("100000001", role.Uid);
        Assert.Equal("旅行者", role.Nickname);
        Assert.Equal(60, role.Level);
        Assert.Equal(2, requests.Count);
        Assert.All(requests, request =>
        {
            string cookie = request.Headers.GetValues("Cookie").Single();
            Assert.Contains("stuid=12345", cookie, StringComparison.Ordinal);
            Assert.Contains("stoken=stoken-value", cookie, StringComparison.Ordinal);
            Assert.Equal(
                "stabledevice",
                request.Headers.GetValues("x-rpc-device_id").Single());
        });
    }

    [Fact]
    public async Task GetGameRolesAsync_FallsBackToCookieRolesAndKeepsNumericRejection()
    {
        var requested = new List<string>();
        using var httpClient = new HttpClient(new StubHttpHandler(request =>
        {
            requested.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(JsonResponse(
                """{"retcode":-100,"message":"untrusted server text"}"""));
        }));
        using var client = new MiHoYoAccountProfileClient(httpClient);

        var error = await Assert.ThrowsAsync<PassportProfileRequestException>(
            () => client.GetGameRolesAsync(CreateAccount()));

        Assert.Equal(-100, error.ProviderCode);
        Assert.DoesNotContain("untrusted server text", error.Message);
        Assert.Equal(
            new[]
            {
                MiHoYoAccountProfileClient.GameRolesUrl,
                MiHoYoAccountProfileClient.CookieGameRolesUrl,
            },
            requested);
    }

    [Fact]
    public async Task GetGameRolesAsync_AcceptsCookieFallbackWhenSTokenEndpointRefused()
    {
        using var httpClient = new HttpClient(new StubHttpHandler(request =>
        {
            string url = request.RequestUri!.AbsoluteUri;
            return Task.FromResult(JsonResponse(
                url == MiHoYoAccountProfileClient.GameRolesUrl
                    ? """{"retcode":-100,"message":"登录状态失效"}"""
                    : """{"retcode":0,"data":{"list":[{"game_biz":"hk4e_cn","region":"cn_gf01","game_uid":"100000001","nickname":"旅行者","level":60}]}}"""));
        }));
        using var client = new MiHoYoAccountProfileClient(httpClient);

        var roles = await client.GetGameRolesAsync(CreateAccount());

        Assert.Equal("100000001", Assert.Single(roles).Uid);
    }

    [Fact]
    public async Task GetGameRolesAsync_RequestsTheSTokenEndpointWithTheRootSession()
    {
        HttpRequestMessage? captured = null;
        using var httpClient = new HttpClient(new StubHttpHandler(request =>
        {
            captured = request;
            return Task.FromResult(JsonResponse(
                """{"retcode":0,"data":{"list":[]}}"""));
        }));
        using var client = new MiHoYoAccountProfileClient(httpClient);

        await client.GetGameRolesAsync(CreateAccount());

        Assert.NotNull(captured);
        Assert.Equal(
            MiHoYoAccountProfileClient.GameRolesUrl,
            captured!.RequestUri!.AbsoluteUri);
        Assert.Equal(
            "2",
            Assert.Single(captured.Headers.GetValues("x-rpc-client_type")));
        Assert.Equal(
            "https://app.mihoyo.com/",
            captured.Headers.Referrer!.AbsoluteUri);
        string cookie = Assert.Single(captured.Headers.GetValues("Cookie"));
        Assert.Contains("stoken=stoken-value", cookie);
        Assert.Contains("stuid=12345", cookie);
        Assert.DoesNotContain("ltoken", cookie);
        Assert.Single(captured.Headers.GetValues("DS"));
    }

    [Fact]
    public async Task GetAsync_KeepsRolesWhenTheProfileRequestIsRefused()
    {
        using var httpClient = new HttpClient(new StubHttpHandler(request =>
        {
            string url = request.RequestUri!.AbsoluteUri;
            if (url.StartsWith(
                MiHoYoAccountProfileClient.UserProfileUrl,
                StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(
                    """{"retcode":-100,"message":"登录失效，请重新登录"}"""));
            }

            return Task.FromResult(JsonResponse(
                """{"retcode":0,"data":{"list":[{"game_biz":"hk4e_cn","region":"cn_gf01","game_uid":"100000001","nickname":"旅行者","level":60}]}}"""));
        }));
        using var client = new MiHoYoAccountProfileClient(httpClient);

        var profile = await client.GetAsync(CreateAccount());

        // The cosmetic half degrades; the role list still decides the sign-in.
        Assert.Equal("米游社用户 12345", profile.DisplayName);
        Assert.False(profile.HasCommunityNickname);
        Assert.Null(profile.AvatarUrl);
        Assert.Equal("100000001", Assert.Single(profile.Roles).Uid);
    }

    [Theory]
    [InlineData(PassportRealm.MainlandChina, "100000001", "cn_gf01", "api-takumi-record.mihoyo.com")]
    [InlineData(PassportRealm.Oversea, "800000001", "os_asia", "bbs-api-os.hoyolab.com")]
    public async Task ExplicitProfile_UsesRoleBasicInfoWhenIndexOmitsTheGenshinPortrait(
        PassportRealm realm, string uid, string server, string recordHost)
    {
        var requests = new List<HttpRequestMessage>();
        using var httpClient = new HttpClient(new StubHttpHandler(request =>
        {
            requests.Add(request);
            string path = request.RequestUri!.AbsolutePath;
            string json = path.Contains("/binding/", StringComparison.Ordinal)
                ? $$$"""
                  {"retcode":0,"data":{"list":[
                    {"game_uid":"{{{uid}}}","region":"{{{server}}}","nickname":"旅行者","level":55},
                    {"game_biz":"hkrpg_cn","game_uid":"100000002","region":"cn_gf01"},
                    {"game_uid":"100000003","region":"cn_gf01","game_head_icon":"https://act-webstatic.mihoyo.com/old.png"}
                  ]}}
                  """
                : path.EndsWith("/index", StringComparison.Ordinal)
                    ? """{"retcode":0,"data":{"role":{"level":55}}}"""
                : path.EndsWith("/roleBasicInfo", StringComparison.Ordinal)
                    ? """{"retcode":0,"data":{"AvatarUrl":"https://act-webstatic.mihoyo.com/new.png","nickname":"其他","level":1}}"""
                    : """{"retcode":0,"data":{"user_info":{"nickname":"社群","avatar":{"url":"//upload-os-bbs.hoyolab.com/p.png"}}}}""";
            return Task.FromResult(JsonResponse(json));
        }));
        using var client = new MiHoYoAccountProfileClient(httpClient);

        var profile = await client.GetWithRoleAvatarsAsync(CreateAccount(realm));

        Assert.Equal(4, requests.Count);
        HttpRequestMessage portrait = requests[^1];
        Assert.Equal($"https://{recordHost}/game_record/app/genshin/api/roleBasicInfo?role_id={uid}&server={server}",
            portrait.RequestUri!.AbsoluteUri);
        Assert.DoesNotContain("stoken", Assert.Single(portrait.Headers.GetValues("Cookie")));
        Assert.Single(portrait.Headers.GetValues("DS"));
        Assert.Equal("https://upload-os-bbs.hoyolab.com/p.png", profile.AvatarUrl!.AbsoluteUri);
        Assert.Equal("https://act-webstatic.mihoyo.com/new.png", profile.Roles[0].AvatarUrl!.AbsoluteUri);
        Assert.Equal("旅行者", profile.Roles[0].Nickname);
        Assert.Equal(55, profile.Roles[0].Level);
        Assert.Null(profile.Roles[1].AvatarUrl);
        Assert.Equal("https://act-webstatic.mihoyo.com/old.png", profile.Roles[2].AvatarUrl!.AbsoluteUri);
    }

    [Theory]
    [InlineData(PassportRealm.MainlandChina, "100000001", "cn_gf01", "https://api-takumi-record.mihoyo.com")]
    [InlineData(PassportRealm.Oversea, "800000001", "os_asia", "https://sg-act-public-api.hoyolab.com/event")]
    public async Task ExplicitProfile_UsesCurrentInGamePortraitBeforeRoleAndCommunityAvatars(
        PassportRealm realm, string uid, string server, string recordBase)
    {
        var requests = new List<HttpRequestMessage>();
        using var http = new HttpClient(new StubHttpHandler(request =>
        {
            requests.Add(request);
            string path = request.RequestUri!.AbsolutePath;
            return Task.FromResult(JsonResponse(path.Contains("/binding/", StringComparison.Ordinal)
                ? $$$"""{"retcode":0,"data":{"list":[{"game_uid":"{{{uid}}}","region":"{{{server}}}","nickname":"旅行者"}]}}"""
                : path.EndsWith("/index", StringComparison.Ordinal)
                    ? """
                      {"retcode":0,"data":{
                        "cur_head_icon_url":"https://act-webstatic.mihoyo.com/game_record/genshin/portrait.png?size=44",
                        "role":{"AvatarUrl":"https://act-webstatic.mihoyo.com/old.png","nickname":"旧名","level":20},
                        "avatars":[{"icon":"https://act-webstatic.mihoyo.com/unrelated.png"}]}}
                      """
                    : """{"retcode":0,"data":{"user_info":{"avatar_url":"https://upload-bbs.mihoyo.com/community.png"}}}"""));
        }));
        using var client = new MiHoYoAccountProfileClient(http);

        var profile = await client.GetWithRoleAvatarsAsync(CreateAccount(realm));

        Assert.Equal(3, requests.Count);
        var index = requests[^1];
        Assert.Equal($"{recordBase}/game_record/app/genshin/api/index?avatar_list_type=1&role_id={uid}&server={server}",
            index.RequestUri!.AbsoluteUri);
        Assert.DoesNotContain("stoken", Assert.Single(index.Headers.GetValues("Cookie")));
        if (realm == PassportRealm.MainlandChina) Assert.Single(index.Headers.GetValues("DS"));
        else Assert.Equal("https://act.hoyolab.com/", index.Headers.Referrer!.AbsoluteUri);
        Assert.Equal("https://upload-bbs.mihoyo.com/community.png", profile.AvatarUrl!.AbsoluteUri);
        var role = Assert.Single(profile.Roles);
        Assert.Equal("旅行者", role.Nickname);
        Assert.Equal("https://act-webstatic.mihoyo.com/game_record/genshin/portrait.png", role.AvatarUrl!.AbsoluteUri);
    }

    [Theory]
    [InlineData("AvatarUrl", "100000001", true)]
    [InlineData("game_head_icon", "100000001", true)]
    [InlineData("game_head_icon", "100000002", false)]
    public async Task ExplicitProfile_RejectsUntrustedOrMismatchedPortraitsAndReadsNestedRole(
        string field, string uid, bool valid)
    {
        int requests = 0;
        using var http = new HttpClient(new StubHttpHandler(request =>
        {
            requests++;
            string path = request.RequestUri!.AbsolutePath;
            return Task.FromResult(JsonResponse(path.Contains("/binding/", StringComparison.Ordinal)
                ? """{"retcode":0,"data":{"list":[{"game_uid":"100000001","region":"cn_gf01"}]}}"""
                : path.EndsWith("/index", StringComparison.Ordinal)
                    ? $$$$"""
                      {"retcode":0,"data":{"cur_head_icon_url":"https://untrusted.example/invalid.png",
                       "role":{"role_id":"{{{{uid}}}}","{{{{field}}}}":"//act-webstatic.mihoyo.com/portrait.png"}}}
                      """
                    : """{"retcode":0,"data":{"user_info":{"nickname":"社群"}}}"""));
        }));
        using var client = new MiHoYoAccountProfileClient(http);

        var profile = await client.GetWithRoleAvatarsAsync(CreateAccount());

        Assert.Equal(3, requests);
        Assert.Equal(valid ? "https://act-webstatic.mihoyo.com/portrait.png" : null,
            Assert.Single(profile.Roles).AvatarUrl?.AbsoluteUri);
    }

    [Fact]
    public async Task ExplicitProfile_PortraitFailureKeepsTheBindingAndSkipsUntrustedImages()
    {
        var requests = new List<string>();
        using var httpClient = new HttpClient(new StubHttpHandler(request =>
        {
            string path = request.RequestUri!.AbsolutePath;
            requests.Add(path);
            return Task.FromResult(JsonResponse(
                path.Contains("/binding/", StringComparison.Ordinal)
                    ? """{"retcode":0,"data":{"list":[{"game_uid":"100000001","region":"cn_gf01","avatar_url":"file:///local.png"}]}}"""
                    : path.EndsWith("/index", StringComparison.Ordinal)
                        ? """{"retcode":-100}"""
                        : """{"retcode":0,"data":{"user_info":{"nickname":"社群","avatar_url":"https://upload-bbs.mihoyo.com.example.test/p.png"}}}"""));
        }));
        using var client = new MiHoYoAccountProfileClient(httpClient);

        var profile = await client.GetWithRoleAvatarsAsync(CreateAccount());

        Assert.Equal(3, requests.Count);
        Assert.Equal("社群", profile.DisplayName);
        Assert.Null(profile.AvatarUrl);
        Assert.Null(Assert.Single(profile.Roles).AvatarUrl);
    }

    [Fact]
    public async Task ExplicitProfile_WithoutDerivedSessionNeverRequestsRoleBasicInfo()
    {
        var account = CreateAccount();
        account = account.WithCredentials(
            new PassportCredentials(Guid.NewGuid().ToString("N"), null, null, account.UpdatedAt, null, null, null),
            account.UpdatedAt);
        int requests = 0;
        using var httpClient = new HttpClient(new StubHttpHandler(request =>
        {
            requests++;
            return Task.FromResult(JsonResponse(request.RequestUri!.AbsolutePath.Contains("/binding/", StringComparison.Ordinal)
                ? """{"retcode":0,"data":{"list":[{"game_uid":"100000001","region":"cn_gf01"}]}}"""
                : """{"retcode":0,"data":{"user_info":{"nickname":"社群"}}}"""));
        }));
        using var client = new MiHoYoAccountProfileClient(httpClient);

        var profile = await client.GetWithRoleAvatarsAsync(account);

        Assert.Equal(2, requests);
        Assert.Equal("社群", profile.DisplayName);
        Assert.Null(Assert.Single(profile.Roles).AvatarUrl);
    }

    [Fact]
    public async Task ExplicitProfile_CallerCancellationDuringPortraitLookupPropagates()
    {
        using var cancellation = new CancellationTokenSource();
        using var httpClient = new HttpClient(new StubHttpHandler(request =>
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/index", StringComparison.Ordinal))
            {
                cancellation.Cancel();
                return Task.FromCanceled<HttpResponseMessage>(cancellation.Token);
            }
            return Task.FromResult(JsonResponse(path.Contains("/binding/", StringComparison.Ordinal)
                ? """{"retcode":0,"data":{"list":[{"game_uid":"100000001","region":"cn_gf01"}]}}"""
                : """{"retcode":0,"data":{"user_info":{"nickname":"社群"}}}"""));
        }));
        using var client = new MiHoYoAccountProfileClient(httpClient);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetWithRoleAvatarsAsync(CreateAccount(), cancellation.Token));
    }

    [Theory]
    [InlineData("image.jpg")]
    [InlineData("http://upload-bbs.mihoyo.com/p.png")]
    [InlineData("https://user@upload-bbs.mihoyo.com/p.png")]
    [InlineData("https://upload-bbs.mihoyo.com:8443/p.png")]
    [InlineData("https://upload-bbs.mihoyo.com/p.png?extra=1")]
    [InlineData("https://upload-bbs.mihoyo.com/p.png#fragment")]
    public void AvatarValidation_OnlyAcceptsCleanPublicCdnUris(string address)
    {
        Assert.False(PassportAvatar.IsTrusted(new Uri(address, UriKind.RelativeOrAbsolute)));
    }

    private static PassportAccount CreateAccount(PassportRealm realm = PassportRealm.MainlandChina)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new PassportAccount(
            Guid.NewGuid(),
            "12345",
            "mid-value",
            null,
            PassportLoginMethod.MobileCaptcha,
            new PassportCredentials(
                "stoken-value",
                "ltoken-value",
                "cookie-token-value",
                now,
                now,
                now,
                now),
            new PassportDeviceIdentity("stable-device", null),
            now,
            now,
            realm);
    }

    private static HttpResponseMessage JsonResponse(string json)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    private sealed class StubHttpHandler(
        Func<HttpRequestMessage, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return responder(request);
        }
    }
}
