// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Services.Passport;
using static FurinaChronicle.Infrastructure.HistoryDomains.Collecting.GameRecordRequestFactory;

namespace FurinaChronicle.Infrastructure.HistoryDomains.Collecting;

internal static class GameRecordVerification
{
    private const string VerificationPath = "/game_record/app/card/wapi/";
    private static readonly Uri VerificationSubmissionUri = new(Host + VerificationPath + "verifyVerification");

    // The index endpoint answers a full profile document; the abyss payload is
    // smaller, but both are bounded so a runaway response fails predictably.
    private const int MaxVerificationResponseBytes = 4 * 1024 * 1024;
    /// <summary>
    /// Cookies set by infrastructure in front of the API (for example the
    /// Aliyun WAF) are echoed on every response and are not a verification
    /// session. Counting them would report that a session was carried when the
    /// service never issued one.
    /// </summary>
    private static readonly HashSet<string> NonSessionCookieNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "acw_tc", "aliyungf_tc",
    };

    /// <summary>
    /// One credential is sent under both its v1 and v2 cookie names, so a value
    /// rotated by the registration response has to replace every name in its
    /// group; leaving a stale sibling would let the service keep reading the
    /// old token.
    /// </summary>
    private static readonly string[][] CredentialCookieAliases =
    [
        ["stoken", "stoken_v2"],
        ["ltoken", "ltoken_v2"],
        ["cookie_token", "cookie_token_v2"],
        ["account_id", "account_id_v2"],
        ["ltuid", "ltuid_v2"],
        ["stuid"],
        ["mid", "ltmid_v2", "account_mid_v2"],
    ];

    private static readonly JsonSerializerOptions VerificationJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };
    internal static async Task<Outcome> VerifyAsync(
        HttpClient httpClient, PassportAccount passport, string scopePath,
        GameRecordVerificationPrompt prompt, CancellationToken cancellationToken)
    {
        string scopes = Host + scopePath;
        string cookie = PassportCookieComposer.ForGameRecord(passport, passport.Credentials.LToken!, isOversea: false);
        using var registration = Create(HttpMethod.Get, false, VerificationPath + "createVerification",
            "is_high=true", null, passport, cookie);
        AddVerificationScope(registration, scopes);
        var verificationCookies = new CookieContainer();
        var registrationResult = await ReadStageAsync(registration, verificationCookies);
        if (registrationResult is null)
            return new(SpiralAbyssCollectionStatus.Unavailable, GameRecordVerificationStage.Registration);
        if (registrationResult.Data is not { Gt: { } gt, Challenge: { } initial } ||
            string.IsNullOrWhiteSpace(gt) || string.IsNullOrWhiteSpace(initial))
        {
            return new(SpiralAbyssCollectionStatus.VerificationFailed, GameRecordVerificationStage.Registration,
                registrationResult.HttpStatus, registrationResult.ProviderCode);
        }

        PassportGeetestResult? answer = await prompt(
            new(string.Empty, gt, initial, IsOversea: false), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (answer is null)
            return new(SpiralAbyssCollectionStatus.VerificationCanceled, GameRecordVerificationStage.Registration);

        if (string.IsNullOrWhiteSpace(answer.Challenge) || string.IsNullOrWhiteSpace(answer.Validate) ||
            string.IsNullOrWhiteSpace(answer.Seccode))
        {
            return new(SpiralAbyssCollectionStatus.VerificationFailed, GameRecordVerificationStage.Submission);
        }

        string body = JsonSerializer.Serialize(new
        {
            geetest_challenge = answer.Challenge,
            geetest_validate = answer.Validate,
            geetest_seccode = answer.Seccode,
        });
        (string submissionCookies, bool sessionCookieSent) = MergeVerificationCookies(cookie, verificationCookies);
        using var submission = Create(HttpMethod.Post, false, VerificationPath + "verifyVerification",
            "", body, passport, submissionCookies, signBody: true);
        AddVerificationScope(submission, scopes);
        var result = await ReadStageAsync(submission);
        if (result is null)
            return new(SpiralAbyssCollectionStatus.Unavailable, GameRecordVerificationStage.Submission,
                SessionCookieSent: sessionCookieSent);
        return result.Data?.Challenge is { } proof && IsHeaderToken(proof)
            ? new(SpiralAbyssCollectionStatus.Received, GameRecordVerificationStage.Retry,
                Proof: proof, SessionCookieSent: sessionCookieSent)
            : new(SpiralAbyssCollectionStatus.VerificationFailed, GameRecordVerificationStage.Submission,
                result.HttpStatus, result.ProviderCode, SessionCookieSent: sessionCookieSent);

        async Task<VerificationExchange?> ReadStageAsync(
            HttpRequestMessage request, CookieContainer? registrationCookies = null)
        {
            try
            {
                return await ReadAsync(httpClient, request, cancellationToken, registrationCookies);
            }
            catch (HttpRequestException)
            {
                return null;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return null;
            }
        }
    }

    internal sealed record Outcome(
        SpiralAbyssCollectionStatus Status,
        GameRecordVerificationStage Stage,
        int? HttpStatus = null,
        int? ProviderCode = null,
        string? Proof = null,
        bool? SessionCookieSent = null);

    internal static async Task<VerificationExchange> ReadAsync(
        HttpClient httpClient, HttpRequestMessage request, CancellationToken cancellationToken,
        CookieContainer? registrationCookies = null)
    {
        using var timeout = NetworkTimeout(cancellationToken);
        using var response = await httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (registrationCookies is not null &&
            response.Headers.TryGetValues("Set-Cookie", out var cookieHeaders))
        {
            foreach (string header in cookieHeaders)
            {
                try
                {
                    registrationCookies.SetCookies(request.RequestUri!, header);
                }
                catch (CookieException)
                {
                    // Ignore malformed response cookies.
                }
            }
        }

        if (!response.IsSuccessStatusCode)
        {
            return new((int)response.StatusCode);
        }

        try
        {
            // The index endpoint doubles as the captcha gate and answers a full
            // profile document, which is far larger than a verification body.
            await response.Content.LoadIntoBufferAsync(
                MaxVerificationResponseBytes, timeout.Token);
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var envelope = await JsonSerializer.DeserializeAsync<VerificationEnvelope>(
                stream, VerificationJson, timeout.Token);
            return new((int)response.StatusCode, envelope?.Retcode,
                envelope?.Retcode == 0 ? envelope.Data : null);
        }
        catch (JsonException)
        {
            return new((int)response.StatusCode);
        }
    }

    private static (string Cookies, bool ContainsSessionCookie) MergeVerificationCookies(
        string accountCookies, CookieContainer verificationCookies)
    {
        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string pair in accountCookies.Split(
            ';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int separator = pair.IndexOf('=', StringComparison.Ordinal);
            if (separator > 0)
            {
                merged[pair[..separator]] = pair[(separator + 1)..];
            }
        }

        bool containsSessionCookie = false;
        List<string> rotated = [];
        foreach (Cookie issued in verificationCookies.GetCookies(VerificationSubmissionUri).Cast<Cookie>())
        {
            if (string.IsNullOrEmpty(issued.Name))
            {
                continue;
            }

            // The registration response may rotate a passport cookie. The
            // reference client shares one cookie container across registration
            // and submission, so the freshly issued value wins.
            bool differs = !merged.TryGetValue(issued.Name, out string? previous) ||
                !string.Equals(previous, issued.Value, StringComparison.Ordinal);
            merged[issued.Name] = issued.Value;
            if (differs)
            {
                rotated.Add(issued.Name);
                if (!NonSessionCookieNames.Contains(issued.Name))
                {
                    containsSessionCookie = true;
                }
            }
        }

        foreach (string name in rotated)
        {
            foreach (string[] group in CredentialCookieAliases)
            {
                if (!group.Contains(name, StringComparer.OrdinalIgnoreCase) ||
                    !merged.TryGetValue(name, out string? value))
                {
                    continue;
                }

                foreach (string alias in group)
                {
                    if (!string.Equals(alias, name, StringComparison.OrdinalIgnoreCase) &&
                        merged.ContainsKey(alias))
                    {
                        merged[alias] = value;
                    }
                }
            }
        }

        return (string.Join("; ", merged.Select(pair => $"{pair.Key}={pair.Value}")),
            containsSessionCookie);
    }

    private static void AddVerificationScope(
        HttpRequestMessage request, string challengePath)
    {
        request.Headers.Add("x-rpc-challenge_game", "2");
        request.Headers.Add("x-rpc-challenge_path", challengePath);
    }

    private static CancellationTokenSource NetworkTimeout(CancellationToken cancellationToken)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        return timeout;
    }

    internal sealed record VerificationExchange(
        int HttpStatus, int? ProviderCode = null, VerificationData? Data = null);

    private sealed record VerificationEnvelope(int? Retcode, VerificationData? Data);
    internal sealed record VerificationData(string? Gt, string? Challenge);
}
