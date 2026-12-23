// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Infrastructure.MiHoYo;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.Infrastructure.HistoryDomains.Collecting;

/// <summary>
/// Live transport for the theater and the Stygian onslaught. Both use the same
/// Game Record host and cookie but a different path, query and reader.
/// </summary>
public sealed class HoYoGameRecordChallengeModeSource
    : IChallengeModeSource, IDisposable
{
    private const string RoleCombatPath =
        "/game_record/app/genshin/api/role_combat";
    private const string HardChallengePath =
        "/game_record/app/genshin/api/hard_challenge";
    private readonly HttpClient httpClient;
    private readonly bool ownsClient;
    private readonly MiYouSheRoleCombatResponseReader roleCombat;
    private readonly MiYouSheHardChallengeResponseReader hardChallenge;

    public HoYoGameRecordChallengeModeSource(
        TimeProvider timeProvider,
        HttpClient? httpClient = null)
    {
        ownsClient = httpClient is null;
        this.httpClient = httpClient ?? new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression =
                DecompressionMethods.GZip | DecompressionMethods.Deflate,
        });
        roleCombat = new MiYouSheRoleCombatResponseReader(timeProvider);
        hardChallenge = new MiYouSheHardChallengeResponseReader(timeProvider);
    }

    public async Task<ChallengeModeSourceResult> FetchAsync(
        ChallengeMode mode,
        PassportAccount passport,
        GameRoleNaturalIdentity role,
        CancellationToken cancellationToken = default,
        GameRecordVerificationPrompt? verificationPrompt = null)
    {
        ArgumentNullException.ThrowIfNull(passport);
        cancellationToken.ThrowIfCancellationRequested();
        bool isOversea = passport.Realm == PassportRealm.Oversea;
        if (!GenshinRecordServers.Supports(role, isOversea))
        {
            return new(SpiralAbyssCollectionStatus.UnsupportedRealm);
        }
        if (passport.Credentials.LToken is not { } token ||
            !GameRecordRequestFactory.IsHeaderToken(token))
        {
            return new(SpiralAbyssCollectionStatus.AuthenticationRequired);
        }

        (string path, string query) = mode switch
        {
            ChallengeMode.ImaginariumTheater => (
                RoleCombatPath,
                GameRecordRequestFactory.RoleQuery(role.Uid, role.Server) +
                (isOversea ? "&need_detail=true" : "&need_detail=true&active=1")),
            ChallengeMode.StygianOnslaught => (
                HardChallengePath,
                GameRecordRequestFactory.RoleQuery(role.Uid, role.Server) +
                "&need_detail=true"),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
        try
        {
            ChallengeModeSourceResult first = await ReadAsync();
            if (isOversea || verificationPrompt is null ||
                first is not { Status: SpiralAbyssCollectionStatus.VerificationRequired, ProviderCode: 1034 })
                return first;

            var verification = await GameRecordVerification.VerifyAsync(
                httpClient, passport, path, verificationPrompt, cancellationToken);
            return verification.Proof is { } proof
                ? await ReadAsync(proof)
                : new(verification.Status, HttpStatus: verification.HttpStatus,
                    ProviderCode: verification.ProviderCode);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(SpiralAbyssCollectionStatus.Unavailable);
        }
        catch (HttpRequestException)
        {
            return new(SpiralAbyssCollectionStatus.Unavailable);
        }
        catch (ArgumentException)
        {
            return new(SpiralAbyssCollectionStatus.AuthenticationRequired);
        }

        async Task<ChallengeModeSourceResult> ReadAsync(string? proof = null)
        {
            using var request = GameRecordRequestFactory.Create(
                HttpMethod.Get, isOversea, path, query, body: null, passport);
            if (proof is not null)
                request.Headers.Add("x-rpc-challenge", proof);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var response = await httpClient.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            return mode == ChallengeMode.ImaginariumTheater
                ? await roleCombat.ReadWindowAsync(response, timeout.Token)
                : await hardChallenge.ReadWindowAsync(response, timeout.Token);
        }
    }

    public void Dispose()
    {
        if (ownsClient)
        {
            httpClient.Dispose();
        }
    }
}

// The provider also sends a local wall clock without a time zone. Only the
// Unix timestamp identifies the instant. Check the duplicate without using
// the device's time zone to complete a missing timestamp.
internal sealed record ChallengeWallClock(int Year, int Month, int Day, int Hour, int Minute, int Second)
{
    public void Validate(long? seconds)
    {
        if (Year == 0 && Month == 0 && Day == 0 && Hour == 0 && Minute == 0 && Second == 0 &&
            seconds is null or 0) return;
        var clock = new DateTime(Year, Month, Day, Hour, Minute, Second, DateTimeKind.Unspecified);
        if (seconds is not > 0) throw new ArgumentException("Missing challenge timestamp.");
        TimeSpan offset = clock - DateTimeOffset.FromUnixTimeSeconds(seconds.Value).UtcDateTime;
        if (offset.Duration() > TimeSpan.FromHours(14) || offset.Ticks % TimeSpan.TicksPerMinute != 0)
            throw new ArgumentException("Inconsistent challenge timestamp.");
    }
}

// Count source entries, including seasons with explicit no-data flags, before
// projecting the (possibly empty) list of observations to persist.
internal sealed class ChallengeSeasonWindow(bool requireBothSeasons)
{
    private readonly Dictionary<int, (long? Start, long? End)> periods = [];
    public bool IsCovered => !requireBothSeasons || periods.Count == 2;

    public bool TryAdd(int? scheduleId, long? start, long? end)
    {
        if (scheduleId is not > 0 || periods.Count >= 2 || start < 0 || end < 0 ||
            requireBothSeasons && (start is not > 0 || end is not > 0) ||
            start > DateTimeOffset.MaxValue.ToUnixTimeSeconds() || end > DateTimeOffset.MaxValue.ToUnixTimeSeconds() ||
            start > 0 && end > 0 && (end <= start ||
                periods.Values.Any(item => item.Start > 0 && item.End > 0 && start < item.End && item.Start < end)))
            return false;
        return periods.TryAdd(scheduleId.Value, (start, end));
    }
}
