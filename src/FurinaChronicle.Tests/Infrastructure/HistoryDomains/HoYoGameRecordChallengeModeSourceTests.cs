// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json.Nodes;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Infrastructure.HistoryDomains;

public sealed class HoYoGameRecordChallengeModeSourceTests
{
    private const string TheaterBody = """
        {
          "retcode": 0,
          "data": {
            "data": [
              {
                "schedule": {
                  "schedule_id": 37,
                  "start_time": 1794000000,
                  "end_time": 1795000000
                },
                "stat": { "difficulty_id": 4, "medal_num": 1, "max_round_id": 2, "tarot_finished_cnt": 0 },
                "detail": {
                  "rounds_data": [
                    {
                      "round_id": 1,
                      "is_get_medal": true,
                      "finish_time": 1794100000,
                      "avatars": [
                        {
                          "avatar_id": 10000093,
                          "name": "闲云",
                          "image": "https://example.invalid/avatar.png",
                          "level": 90,
                          "rarity": 5
                        }
                      ],
                      "choice_cards": [ { "name": "元素战技强化", "desc": "战技效果说明" } ],
                      "splendour_buff": {
                        "summary": { "desc": "合成祝福摘要" },
                        "buffs": [
                          { "name": "合成祝福", "level": 2,
                            "level_effect": [{ "desc": "效果一" }, { "desc": "效果二" }] }
                        ]
                      },
                      "buffs": [ { "name": "元素爆发强化" } ],
                      "enemies": [
                        {
                          "name": "深渊法师",
                          "icon": "https://example.invalid/enemy.png",
                          "level": 90
                        }
                      ]
                    },
                    { "round_id": 2, "is_get_medal": false, "finish_time": 1794200000, "avatars": [{"avatar_id":10000093}] }
                  ]
                },
                "has_data": true, "has_detail_data": true
              },
              {
                "schedule": {"schedule_id": 36,"start_time":1793000000,"end_time":1793999999},
                "has_data": false, "has_detail_data": false
              }
            ],
            "is_unlock": true
          }
        }
        """;

    private const string StygianBody = """
        {
          "retcode": 0,
          "data": {
            "data": [
              {
                "schedule": {
                  "schedule_id": 5,
                  "start_time": 1794000000,
                  "end_time": 1795000000
                },
                "single": {
                  "best": { "difficulty": 6, "second": 120 },
                  "challenge": [
                    {
                      "name": "怪物A",
                      "second": 60,
                      "teams": [
                        {
                          "avatar_id": 10000093,
                          "side_icon": "https://example.invalid/side.png",
                          "level": 90,
                          "rank": 6
                        }
                      ],
                      "monster": {
                        "monster_id": 101, "name": "怪物A",
                        "level": 90,
                        "icon": "https://example.invalid/monster.png"
                      }
                    },
                    { "name": "怪物B", "second": 40, "teams": [{"avatar_id":10000001}],
                      "monster": {"monster_id":102,"name":"怪物B"} },
                    { "name": "怪物C", "second": 20, "teams": [{"avatar_id":10000002}],
                      "monster": {"monster_id":103,"name":"怪物C"} }
                  ],
                  "has_data": true
                },
                "mp": { "has_data": false }
              },
              {
                "schedule": {"schedule_id": 4,"start_time":"1793000000","end_time":"1793999999"},
                "single": { "has_data": false }, "mp": { "has_data": false }
              }
            ],
            "is_unlock": true
          }
        }
        """;

    private static readonly GameRoleNaturalIdentity Role =
        new("hk4e_cn", "cn_gf01", "100000001");

    [Fact]
    public async Task TheaterUsesRoleCombatAndMapsRounds()
    {
        using var client = new HttpClient(new RecordingHandler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(
                "/game_record/app/genshin/api/role_combat",
                request.RequestUri!.AbsolutePath);
            Assert.Equal(
                "?role_id=100000001&server=cn_gf01&need_detail=true&active=1",
                request.RequestUri.Query);
            Assert.Equal("5", Assert.Single(request.Headers.GetValues("x-rpc-client_type")));
            string cookie = Assert.Single(request.Headers.GetValues("Cookie"));
            Assert.Contains("ltuid=1111", cookie);
            Assert.Contains("ltoken=fixture", cookie);
            Assert.Contains("ltoken_v2=fixture", cookie);
            Assert.Equal(3, Assert.Single(request.Headers.GetValues("DS")).Split(',').Length);
            return Json(TheaterBody);
        }));
        using var source = new HoYoGameRecordChallengeModeSource(
            TimeProvider.System, client);

        ChallengeModeSourceResult result = await source.FetchAsync(
            ChallengeMode.ImaginariumTheater, Passport(), Role);

        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        Assert.Equal(200, result.HttpStatus);
        Assert.Empty(result.AdditionalSnapshots);
        ChallengeModeSnapshot snapshot = Assert.IsType<ChallengeModeSnapshot>(
            result.Snapshot);
        Assert.Equal(ChallengeMode.ImaginariumTheater, snapshot.Mode);
        Assert.Equal("37", snapshot.SeasonId);
        Assert.Equal(4, snapshot.Difficulty);
        Assert.Equal(1, snapshot.MedalCount);
        Assert.Equal(2, snapshot.Stages.Count);
        ChallengeStageResult first = snapshot.Stages[0];
        Assert.Equal("1", first.StageId);
        Assert.Equal(1, first.Score);
        Assert.Equal(
            DateTimeOffset.FromUnixTimeSeconds(1794100000),
            first.CompletedAt.Start);
        Assert.Equal(TimePrecision.Second, first.CompletedAt.Precision);
        Assert.Equal(0, snapshot.Stages[1].Score);
        ChallengeStageResult detailed = snapshot.Stages[0];
        ChallengeParticipant participant = Assert.Single(detailed.Participants);
        Assert.Equal("10000093", participant.Id);
        Assert.Equal("闲云", participant.Name);
        Assert.Equal(90, participant.Level);
        Assert.Equal(5, participant.Rarity);
        Assert.Equal([
            "元素战技强化：战技效果说明",
            "元素爆发强化",
            "祝福总览：合成祝福摘要",
            "合成祝福 Lv.2：效果一\n效果二",
        ], detailed.Buffs);
        Assert.Equal("深渊法师", Assert.Single(detailed.Enemies).Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StygianUsesHardChallengeAndMapsMonsterSeconds(bool includeNullEntry)
    {
        using var client = new HttpClient(new RecordingHandler(request =>
        {
            Assert.Equal(
                "/game_record/app/genshin/api/hard_challenge",
                request.RequestUri!.AbsolutePath);
            Assert.Equal(
                "?role_id=100000001&server=cn_gf01&need_detail=true",
                request.RequestUri.Query);
            return Json(includeNullEntry
                ? StygianBody.Replace("\"data\": [", "\"data\": [null,", StringComparison.Ordinal)
                : StygianBody);
        }));
        using var source = new HoYoGameRecordChallengeModeSource(
            TimeProvider.System, client);

        ChallengeModeSourceResult result = await source.FetchAsync(
            ChallengeMode.StygianOnslaught, Passport(), Role);

        if (includeNullEntry)
        {
            Assert.Equal(SpiralAbyssCollectionStatus.InvalidResponse, result.Status);
            Assert.Null(result.Snapshot);
            return;
        }
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        Assert.Empty(result.AdditionalSnapshots);
        ChallengeModeSnapshot snapshot = Assert.IsType<ChallengeModeSnapshot>(
            result.Snapshot);
        Assert.Equal(ChallengeMode.StygianOnslaught, snapshot.Mode);
        Assert.Equal("5", snapshot.SeasonId);
        Assert.Equal(6, snapshot.Difficulty);
        Assert.Null(snapshot.MedalCount);
        Assert.Equal(3, snapshot.Stages.Count);
        Assert.Equal("101", snapshot.Stages[0].StageId);
        Assert.Equal(60, snapshot.Stages[0].Score);
        Assert.Equal(OccurrenceTime.Unknown, snapshot.Stages[0].CompletedAt);
        Assert.Equal("10000093", Assert.Single(snapshot.Stages[0].Participants).Id);
        Assert.Equal("怪物A", Assert.Single(snapshot.Stages[0].Enemies).Name);
        Assert.Empty(snapshot.Stages[0].Buffs);
    }

    [Theory]
    [InlineData(ChallengeMode.ImaginariumTheater)]
    [InlineData(ChallengeMode.StygianOnslaught)]
    public async Task ProductionWindowDistinguishesMissingPeriodsFromExplicitlyEmptyPeriods(ChallengeMode mode)
    {
        var root = JsonNode.Parse(mode == ChallengeMode.ImaginariumTheater ? TheaterBody : StygianBody)!;
        var entries = root["data"]!["data"]!.AsArray();
        using var client = new HttpClient(new RecordingHandler(_ => Json(root.ToJsonString())));
        using var source = new HoYoGameRecordChallengeModeSource(TimeProvider.System, client);
        async Task ExpectNoObservation(SpiralAbyssCollectionStatus expected)
        {
            var result = await source.FetchAsync(mode, Passport(), Role);
            Assert.Equal(expected, result.Status);
            Assert.Null(result.Snapshot);
            Assert.Empty(result.AdditionalSnapshots);
        }

        var previous = entries[1]!;
        entries.RemoveAt(1);
        await ExpectNoObservation(SpiralAbyssCollectionStatus.IncompleteSeason);
        entries.Add(previous);
        var schedule = previous["schedule"]!;
        schedule.AsObject().Remove("start_time");
        await ExpectNoObservation(SpiralAbyssCollectionStatus.InvalidResponse);
        schedule["start_time"] = 1793000000;
        schedule["end_time"] = 1794000001;
        await ExpectNoObservation(SpiralAbyssCollectionStatus.InvalidResponse);
        schedule["end_time"] = 1793999999;
        var empty = previous.DeepClone();
        empty["schedule"] = entries[0]!["schedule"]!.DeepClone();
        entries[0] = empty;
        await ExpectNoObservation(SpiralAbyssCollectionStatus.Empty);
        entries.Clear();
        await ExpectNoObservation(SpiralAbyssCollectionStatus.IncompleteSeason);
        root["data"]!["is_unlock"] = false;
        await ExpectNoObservation(SpiralAbyssCollectionStatus.NotUnlocked);
    }

    [Theory]
    [InlineData(ChallengeMode.ImaginariumTheater, "role_combat")]
    [InlineData(ChallengeMode.StygianOnslaught, "hard_challenge")]
    public async Task OverseasRequestsDetailsForTheEntireReturnedWindow(ChallengeMode mode, string endpoint)
    {
        var role = new GameRoleNaturalIdentity("hk4e_global", "os_asia", "800000001");
        var passport = new PassportAccount(Guid.NewGuid(), "1111", "fixture-mid", null,
            PassportLoginMethod.OverseaPassword, Passport().Credentials, PassportDeviceIdentity.Create(),
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, PassportRealm.Oversea);
        int requests = 0;
        using var client = new HttpClient(new RecordingHandler(request =>
        {
            requests++;
            Assert.Equal($"https://bbs-api-os.hoyolab.com/game_record/app/genshin/api/{endpoint}" +
                "?role_id=800000001&server=os_asia&need_detail=true", request.RequestUri!.AbsoluteUri);
            return Json(CompleteChallengeFixture.Response(mode));
        }));
        using var source = new HoYoGameRecordChallengeModeSource(TimeProvider.System, client);
        ChallengeModeSourceResult result = await source.FetchAsync(mode, passport, role);
        Assert.Equal(SpiralAbyssCollectionStatus.Received, result.Status);
        Assert.Single(result.AdditionalSnapshots);
        Assert.Equal(1, requests);
    }

    [Theory]
    [InlineData(ChallengeMode.ImaginariumTheater)]
    [InlineData(ChallengeMode.StygianOnslaught)]
    public async Task MissingLTokenIsRejectedBeforeSending(ChallengeMode mode)
    {
        using var client = new HttpClient(new RecordingHandler(
            _ => throw new InvalidOperationException("Unexpected network request.")));
        using var source = new HoYoGameRecordChallengeModeSource(
            TimeProvider.System, client);

        Assert.Equal(
            SpiralAbyssCollectionStatus.AuthenticationRequired,
            (await source.FetchAsync(mode, Passport(null), Role)).Status);
    }

    [Theory]
    [InlineData(0, SpiralAbyssCollectionStatus.IncompleteSeason)]
    [InlineData(5003, SpiralAbyssCollectionStatus.AccessDenied)]
    [InlineData(1034, SpiralAbyssCollectionStatus.VerificationRequired)]
    [InlineData(10101, SpiralAbyssCollectionStatus.RateLimited)]
    [InlineData(1, SpiralAbyssCollectionStatus.SourceRejected)]
    public async Task MapsBusinessResult(
        int retcode,
        SpiralAbyssCollectionStatus expected)
    {
        string body = "{\"retcode\":" + retcode +
            ",\"data\":{\"data\":[],\"is_unlock\":true}}";
        using var client = new HttpClient(new RecordingHandler(_ => Json(body)));
        using var source = new HoYoGameRecordChallengeModeSource(
            TimeProvider.System, client);

        ChallengeModeSourceResult result = await source.FetchAsync(
            ChallengeMode.ImaginariumTheater, Passport(), Role);

        Assert.Equal(expected, result.Status);
    }

    [Theory]
    [InlineData(ChallengeMode.ImaginariumTheater, "role_combat", SpiralAbyssCollectionStatus.Received)]
    [InlineData(ChallengeMode.StygianOnslaught, "hard_challenge", SpiralAbyssCollectionStatus.Received)]
    [InlineData(ChallengeMode.ImaginariumTheater, "role_combat", SpiralAbyssCollectionStatus.VerificationCanceled)]
    [InlineData(ChallengeMode.StygianOnslaught, "hard_challenge", SpiralAbyssCollectionStatus.VerificationCanceled)]
    [InlineData(ChallengeMode.StygianOnslaught, "hard_challenge", SpiralAbyssCollectionStatus.VerificationRequired)]
    public async Task VerificationRetriesOnlyTheOriginalRequestAfterManualCompletion(
        ChallengeMode mode, string endpoint, SpiralAbyssCollectionStatus expected)
    {
        const string host = "https://api-takumi-record.mihoyo.com";
        string scope = $"{host}/game_record/app/genshin/api/{endpoint}";
        string query = "?role_id=100000001&server=cn_gf01&need_detail=true";
        if (mode == ChallengeMode.ImaginariumTheater)
            query += "&active=1";
        int requests = 0;
        int prompts = 0;
        using var client = new HttpClient(new RecordingHandler(request =>
        {
            switch (++requests)
            {
                case 1:
                    Assert.Equal(HttpMethod.Get, request.Method);
                    Assert.Equal(scope + query, request.RequestUri!.AbsoluteUri);
                    Assert.False(request.Headers.Contains("x-rpc-challenge"));
                    return Json("""{"retcode":1034}""");
                case 2:
                    Assert.Equal(HttpMethod.Get, request.Method);
                    Assert.EndsWith("/createVerification", request.RequestUri!.AbsolutePath);
                    Assert.Equal(scope, Assert.Single(request.Headers.GetValues("x-rpc-challenge_path")));
                    return Json("""{"retcode":0,"data":{"gt":"fixture-gt","challenge":"fixture-initial"}}""");
                case 3:
                    Assert.Equal(1, prompts);
                    Assert.Equal(HttpMethod.Post, request.Method);
                    Assert.EndsWith("/verifyVerification", request.RequestUri!.AbsolutePath);
                    Assert.Equal(scope, Assert.Single(request.Headers.GetValues("x-rpc-challenge_path")));
                    return Json("""{"retcode":0,"data":{"challenge":"fixture-proof"}}""");
                case 4:
                    Assert.Equal(HttpMethod.Get, request.Method);
                    Assert.Equal(scope + query, request.RequestUri!.AbsoluteUri);
                    Assert.Equal("fixture-proof", Assert.Single(request.Headers.GetValues("x-rpc-challenge")));
                    return Json(expected == SpiralAbyssCollectionStatus.VerificationRequired
                        ? """{"retcode":1034}"""
                        : mode == ChallengeMode.ImaginariumTheater ? TheaterBody : StygianBody);
                default:
                    throw new InvalidOperationException("Unexpected verification request.");
            }
        }));
        using var source = new HoYoGameRecordChallengeModeSource(TimeProvider.System, client);

        ChallengeModeSourceResult result = await source.FetchAsync(mode, Passport(), Role,
            verificationPrompt: (challenge, _) =>
            {
                prompts++;
                Assert.Equal("fixture-gt", challenge.Gt);
                Assert.Equal("fixture-initial", challenge.Challenge);
                return Task.FromResult<PassportGeetestResult?>(
                    expected == SpiralAbyssCollectionStatus.VerificationCanceled
                        ? null : new("fixture-answer", "fixture-validation", "fixture-seccode"));
            });

        Assert.Equal(expected, result.Status);
        Assert.Equal(1, prompts);
        Assert.Equal(expected == SpiralAbyssCollectionStatus.VerificationCanceled ? 2 : 4, requests);
        if (expected == SpiralAbyssCollectionStatus.Received)
            Assert.Equal(mode, Assert.IsType<ChallengeModeSnapshot>(result.Snapshot).Mode);
        else
            Assert.Null(result.Snapshot);
    }

    [Fact]
    public async Task AccountRiskDoesNotRequestVerificationForTheChallengeEndpoint()
    {
        int requests = 0;
        using var client = new HttpClient(new RecordingHandler(_ =>
        {
            requests++;
            return Json("""{"retcode":5003}""");
        }));
        using var source = new HoYoGameRecordChallengeModeSource(TimeProvider.System, client);

        ChallengeModeSourceResult result = await source.FetchAsync(
            ChallengeMode.ImaginariumTheater, Passport(), Role,
            verificationPrompt: (_, _) => throw new InvalidOperationException("Unexpected verification prompt."));

        Assert.Equal(SpiralAbyssCollectionStatus.AccessDenied, result.Status);
        Assert.Equal(5003, result.ProviderCode);
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task TransportFailureIsReportedAsUnavailable()
    {
        using var client = new HttpClient(new RecordingHandler(
            _ => throw new HttpRequestException("fixture")));
        using var source = new HoYoGameRecordChallengeModeSource(
            TimeProvider.System, client);

        Assert.Equal(
            SpiralAbyssCollectionStatus.Unavailable,
            (await source.FetchAsync(
                ChallengeMode.StygianOnslaught, Passport(), Role)).Status);
    }

    private static HttpResponseMessage Json(string content) =>
        new(HttpStatusCode.OK) { Content = new StringContent(content) };

    private static PassportAccount Passport(string? lToken = "fixture") =>
        new(
            Guid.NewGuid(), "1111", null, null, PassportLoginMethod.ManualCookie,
            new PassportCredentials(
                null, lToken, "fixture-cookie", null, null, null, null),
            new PassportDeviceIdentity("fixture-device", "fixture-fingerprint"),
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

    private sealed class RecordingHandler(
        Func<HttpRequestMessage, HttpResponseMessage> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(send(request));
    }
}
