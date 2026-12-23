// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Net;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Infrastructure.MiHoYo;
using FurinaChronicle.Services.HistoryDomains.Collecting;

namespace FurinaChronicle.Infrastructure.HistoryDomains.Collecting;

public sealed class HoYoGameRecordSpiralAbyssSource : ISpiralAbyssSource, IDisposable
{
    private const string AbyssPath = "/game_record/app/genshin/api/spiralAbyss";
    private const string IndexPath = "/game_record/app/genshin/api/index";
    private const int VerificationSubmissionRejected = 10306;
    private readonly HttpClient httpClient;
    private readonly bool ownsClient;
    private readonly MiYouSheSpiralAbyssResponseReader reader;

    public HoYoGameRecordSpiralAbyssSource(TimeProvider timeProvider, HttpClient? httpClient = null)
    {
        ownsClient = httpClient is null;
        this.httpClient = httpClient ?? new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        });
        reader = new(timeProvider);
    }

    public async Task<SpiralAbyssSourceResult> FetchAsync(
        PassportAccount passport, GameRoleNaturalIdentity role,
        SpiralAbyssPeriod period, CancellationToken cancellationToken,
        GameRecordVerificationPrompt? verificationPrompt = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool isOversea = passport.Realm == PassportRealm.Oversea;
        if (!GenshinRecordServers.Supports(role, isOversea))
        {
            return new(SpiralAbyssCollectionStatus.UnsupportedRealm);
        }

        if (passport.Credentials.LToken is not { } token ||
            !GameRecordRequestFactory.IsHeaderToken(token) || !passport.Aid.All(char.IsAsciiDigit))
        {
            return new(SpiralAbyssCollectionStatus.AuthenticationRequired);
        }

        if (period is not (SpiralAbyssPeriod.Current or SpiralAbyssPeriod.Previous))
        {
            throw new ArgumentOutOfRangeException(nameof(period));
        }

        string query = string.Create(CultureInfo.InvariantCulture,
            $"role_id={role.Uid}&schedule_type={(int)period}&server={role.Server}");
        string indexQuery = GameRecordRequestFactory.RoleQuery(role.Uid, role.Server);
        GameRecordVerificationStage? stage = null;
        try
        {
            if (!isOversea && verificationPrompt is not null &&
                (await ReadIndexAsync(null)).ProviderCode == 1034)
            {
                // The account risk gate is exposed on index, even when the
                // subsequent Abyss request would report an account restriction.
                var indexVerification = await GameRecordVerification.VerifyAsync(
                    httpClient, passport, IndexPath, verificationPrompt, cancellationToken);
                stage = indexVerification.Stage;
                if (indexVerification.Proof is not { } indexProof)
                    return VerificationResult(indexVerification);

                var retriedIndex = await ReadIndexAsync(indexProof);
                if (retriedIndex.ProviderCode != 0)
                {
                    return new(SpiralAbyssCollectionStatus.VerificationFailed,
                        HttpStatus: retriedIndex.HttpStatus, ProviderCode: retriedIndex.ProviderCode,
                        VerificationStage: stage,
                        VerificationSessionCookieSent: indexVerification.SessionCookieSent);
                }

                return (await ReadRecordAsync(null)) with
                {
                    VerificationStage = stage,
                    VerificationSessionCookieSent = indexVerification.SessionCookieSent,
                };
            }

            var first = await ReadRecordAsync(null);
            if (first.Status != SpiralAbyssCollectionStatus.VerificationRequired ||
                first.ProviderCode != 1034 || verificationPrompt is null || isOversea)
                return first;

            var verification = await GameRecordVerification.VerifyAsync(
                httpClient, passport, AbyssPath, verificationPrompt, cancellationToken);
            stage = verification.Stage;
            if (verification.Proof is { } proof)
            {
                return (await ReadRecordAsync(proof)) with
                {
                    VerificationStage = stage,
                    VerificationSessionCookieSent = verification.SessionCookieSent,
                };
            }

            if (verification.Status == SpiralAbyssCollectionStatus.VerificationCanceled)
                return first with { Status = verification.Status };

            var failure = VerificationResult(verification);
            if (verification.ProviderCode != VerificationSubmissionRejected ||
                verification.Stage != GameRecordVerificationStage.Submission)
                return failure;

            // An earlier verification in another client may already have been
            // accepted. The original endpoint decides whether there is access.
            try
            {
                var checkedRecord = await ReadRecordAsync(null);
                return checkedRecord.Status is SpiralAbyssCollectionStatus.Received or
                    SpiralAbyssCollectionStatus.Empty or SpiralAbyssCollectionStatus.NotUnlocked
                    ? checkedRecord : failure;
            }
            catch (HttpRequestException)
            {
                return failure;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return failure;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(SpiralAbyssCollectionStatus.Unavailable, VerificationStage: stage);
        }
        catch (HttpRequestException)
        {
            return new(SpiralAbyssCollectionStatus.Unavailable, VerificationStage: stage);
        }

        async Task<SpiralAbyssSourceResult> ReadRecordAsync(string? proof)
        {
            using var request = GameRecordRequestFactory.Create(HttpMethod.Get, isOversea,
                AbyssPath, query, null, passport);
            if (proof is not null) request.Headers.Add("x-rpc-challenge", proof);

            using var timeout = NetworkTimeout(cancellationToken);
            using var response = await httpClient.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            SpiralAbyssSourceResult result = await reader.ReadAsync(response, role, timeout.Token);
            if ((result.Snapshot ?? result.EmptySeason) is { } season && !season.MatchesPeriod(period))
                return new(SpiralAbyssCollectionStatus.InvalidResponse, HttpStatus: result.HttpStatus);
            return result;
        }

        async Task<GameRecordVerification.VerificationExchange> ReadIndexAsync(string? proof)
        {
            using var request = GameRecordRequestFactory.Create(HttpMethod.Get, false,
                IndexPath, indexQuery, null, passport);
            if (proof is not null) request.Headers.Add("x-rpc-challenge", proof);
            return await GameRecordVerification.ReadAsync(httpClient, request, cancellationToken);
        }
    }

    private static SpiralAbyssSourceResult VerificationResult(GameRecordVerification.Outcome outcome) =>
        new(outcome.Status, HttpStatus: outcome.HttpStatus, ProviderCode: outcome.ProviderCode,
            VerificationStage: outcome.Stage, VerificationSessionCookieSent: outcome.SessionCookieSent);

    private static CancellationTokenSource NetworkTimeout(CancellationToken cancellationToken)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        return timeout;
    }

    public void Dispose()
    {
        if (ownsClient) httpClient.Dispose();
    }
}
