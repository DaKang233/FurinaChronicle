// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Infrastructure.MiHoYo;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.Infrastructure.HistoryDomains.Collecting;

/// <summary>
/// Live character and equipped-weapon transport over the Game Record service.
/// A request blocked by a card challenge is retried once with the provider's proof.
/// </summary>
public sealed partial class HoYoGameRecordCharacterWeaponSource
    : ICharacterWeaponSource, IDisposable
{
    private const string Host = "https://api-takumi-record.mihoyo.com";
    private const string OverseaHost = "https://bbs-api-os.hoyolab.com";
    private const string CharacterPath = "/game_record/app/genshin/api/character/list";
    private const string DetailPath = "/game_record/app/genshin/api/character/detail";
    private const int DetailBatchSize = 32;
    private const string OverseaAppVersion = "2.54.0";
    private const string AppVersion = "2.115.0";
    private const string GameRecordSalt = "xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs";
    private const string OverseaGameRecordSalt = "h4c1d6ywfq5bsbnbhm1bzq7bxzzv6srt";
    private readonly HttpClient httpClient;
    private readonly bool ownsClient;
    private readonly MiYouSheCharacterWeaponResponseReader reader;
    private readonly MiYouSheCharacterDetailResponseReader detailReader = new();
    private readonly TimeProvider timeProvider;

    public HoYoGameRecordCharacterWeaponSource(
        TimeProvider timeProvider,
        HttpClient? httpClient = null)
    {
        this.timeProvider = timeProvider;
        ownsClient = httpClient is null;
        this.httpClient = httpClient ?? new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression =
                DecompressionMethods.GZip | DecompressionMethods.Deflate,
        });
        reader = new MiYouSheCharacterWeaponResponseReader(timeProvider);
    }

    public async Task<CharacterWeaponSourceResult> FetchAsync(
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
            return new(CharacterWeaponCollectionStatus.UnsupportedRealm);
        }

        if (passport.Credentials.LToken is not { } token ||
            !IsHeaderToken(token) || !passport.Aid.All(char.IsAsciiDigit))
        {
            return new(CharacterWeaponCollectionStatus.AuthenticationRequired);
        }

        string body = JsonSerializer.Serialize(new
        {
            role_id = role.Uid,
            server = role.Server,
            sort_type = 1,
        });
        string cookie = BuildCookie(passport, token, isOversea);
        try
        {
            CharacterWeaponSourceResult rosterResult = await ReadCharacterAsync(
                CharacterPath, body, passport, cookie, isOversea, TimeSpan.FromSeconds(20),
                reader.ReadAsync, result => result.ProviderCode,
                failure => new(CharacterVerificationStatus(failure), HttpStatus: failure.HttpStatus,
                    ProviderCode: failure.ProviderCode), verificationPrompt, cancellationToken);
            if (isOversea || rosterResult.Status != CharacterWeaponCollectionStatus.Received)
                return rosterResult;

            return await FetchDetailsAsync(passport, role, cookie, rosterResult, verificationPrompt, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(CharacterWeaponCollectionStatus.Unavailable);
        }
        catch (HttpRequestException)
        {
            return new(CharacterWeaponCollectionStatus.Unavailable);
        }
    }

    private async Task<CharacterWeaponSourceResult> FetchDetailsAsync(
        PassportAccount passport, GameRoleNaturalIdentity role, string cookie,
        CharacterWeaponSourceResult rosterResult, GameRecordVerificationPrompt? verificationPrompt,
        CancellationToken cancellationToken)
    {
        if (rosterResult.Snapshot is not { } snapshot || rosterResult.Roster is not { Count: > 0 and <= 400 } roster)
            return new(CharacterWeaponCollectionStatus.InvalidResponse);

        var characters = new List<InventoryStateEntry>(roster.Count);
        CharacterResponseMetadata? metadata = null;
        foreach (int[] batch in roster.Keys.Chunk(DetailBatchSize))
        {
            string body = JsonSerializer.Serialize(new
            {
                role_id = role.Uid,
                server = role.Server,
                sort_type = 1,
                character_ids = batch,
            });
            var result = await ReadCharacterAsync(DetailPath, body, passport, cookie, false,
                TimeSpan.FromSeconds(30), detailReader.ReadAsync, item => item.ProviderCode,
                failure => new(CharacterVerificationStatus(failure), failure.HttpStatus, failure.ProviderCode),
                verificationPrompt, cancellationToken);
            if (result.Status != CharacterWeaponCollectionStatus.Received)
                return new(result.Status, RetryAfter: result.RetryAfter,
                    HttpStatus: result.HttpStatus, ProviderCode: result.ProviderCode);

            if (result.Entries is not { } entries || !batch.ToHashSet().SetEquals(entries.Keys) ||
                !TryMergeMetadata(ref metadata, result.Metadata))
                return new(CharacterWeaponCollectionStatus.InvalidResponse, HttpStatus: result.HttpStatus);

            foreach (int id in batch)
            {
                var entry = entries[id];
                characters.Add(new(InventoryItemKind.Character, id.ToString(CultureInfo.InvariantCulture),
                    instanceId: null, quantity: 1, entry.Level, entry.ConstellationCount,
                    InventoryFieldCoverage.Level | InventoryFieldCoverage.Progression,
                    FurinaChronicle.Core.Records.DataCompleteness.Complete,
                    entry.Detail with { Roster = roster[id], Ascension = entry.Detail.Ascension ?? roster[id].Ascension }));
            }
        }

        if (characters.Any(entry => entry.CharacterDetail?.Ascension is null))
        {
            var calculator = await FetchAscensionAsync(passport, role, cancellationToken);
            for (int index = 0; index < characters.Count; index++)
            {
                var entry = characters[index];
                if (!int.TryParse(entry.TypeId, CultureInfo.InvariantCulture, out int id) ||
                    !calculator.TryGetValue(id, out var evidence) || entry.CharacterDetail is not { } detail)
                    continue;
                characters[index] = new(entry.Kind, entry.TypeId, entry.InstanceId, entry.Quantity, entry.Level,
                    entry.Progression, entry.FieldCoverage, entry.FieldCompleteness,
                    detail with { Ascension = detail.Ascension ?? evidence.Stage, AscensionEvidence = evidence });
            }
        }

        return rosterResult with
        {
            Roster = null,
            Snapshot = snapshot with
            {
                Characters = characters,
                CharacterMetadata = metadata,
                FetchedAt = timeProvider.GetUtcNow(),
            },
        };
    }

    private async Task<T> ReadCharacterAsync<T>(
        string path, string body, PassportAccount passport, string cookie, bool isOversea, TimeSpan deadline,
        Func<HttpResponseMessage, CancellationToken, Task<T>> read, Func<T, int?> providerCode,
        Func<GameRecordVerification.Outcome, T> verificationFailure, GameRecordVerificationPrompt? prompt,
        CancellationToken cancellationToken)
    {
        T first = await ReadAsync(null);
        if (isOversea || prompt is null || providerCode(first) != 1034) return first;

        // Both character POST operations use the roster scope, even when the
        // challenge interrupted one batch of the detail request.
        var verification = await GameRecordVerification.VerifyAsync(
            httpClient, passport, CharacterPath, prompt, cancellationToken);
        return verification.Proof is { } proof
            ? await ReadAsync(proof)
            : verificationFailure(verification);

        async Task<T> ReadAsync(string? proof)
        {
            using var request = CreateRequest(path, body, passport, cookie, isOversea);
            if (proof is not null) request.Headers.Add("x-rpc-challenge", proof);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(deadline);
            using var response = await httpClient.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            return await read(response, timeout.Token);
        }
    }

    private static CharacterWeaponCollectionStatus CharacterVerificationStatus(GameRecordVerification.Outcome failure) =>
        failure.Status switch
        {
            SpiralAbyssCollectionStatus.VerificationCanceled => CharacterWeaponCollectionStatus.VerificationCanceled,
            SpiralAbyssCollectionStatus.Unavailable => CharacterWeaponCollectionStatus.Unavailable,
            _ => CharacterWeaponCollectionStatus.VerificationFailed,
        };

    private static bool TryMergeMetadata(ref CharacterResponseMetadata? current, CharacterResponseMetadata? incoming)
    {
        if (incoming is null) return true;
        if (current is null)
        {
            current = incoming;
            return true;
        }
        if (!TryMerge(current.Properties, incoming.Properties, out var properties) ||
            !TryMerge(current.ArtifactWiki, incoming.ArtifactWiki, out var artifacts) ||
            !TryMerge(current.WeaponWiki, incoming.WeaponWiki, out var weapons) ||
            !TryMerge(current.AvatarWiki, incoming.AvatarWiki, out var avatars) ||
            current.ArtifactPropertyOptions is { } existing && incoming.ArtifactPropertyOptions is { } options &&
                JsonSerializer.Serialize(existing) != JsonSerializer.Serialize(options))
            return false;

        current = new(properties, current.ArtifactPropertyOptions ?? incoming.ArtifactPropertyOptions,
            artifacts, weapons, avatars);
        return true;
    }

    private static bool TryMerge<T>(IReadOnlyDictionary<string, T>? first, IReadOnlyDictionary<string, T>? second,
        out IReadOnlyDictionary<string, T>? result)
    {
        result = first ?? second;
        if (first is null || second is null) return true;
        var merged = new SortedDictionary<string, T>(StringComparer.Ordinal);
        foreach (var pair in first) merged.Add(pair.Key, pair.Value);
        foreach (var pair in second)
        {
            if (merged.TryGetValue(pair.Key, out var existing) &&
                !EqualityComparer<T>.Default.Equals(existing, pair.Value))
                return false;
            merged[pair.Key] = pair.Value;
        }
        result = merged;
        return true;
    }

    private static string BuildCookie(
        PassportAccount passport,
        string token,
        bool isOversea)
    {
        return PassportCookieComposer.ForGameRecord(passport, token, isOversea);
    }

    private static HttpRequestMessage CreateRequest(
        string path,
        string body,
        PassportAccount passport,
        string cookie,
        bool isOversea)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            (isOversea ? OverseaHost : Host) + path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        string version = isOversea ? OverseaAppVersion : AppVersion;
        string clientName = isOversea ? "miHoYoBBSOversea" : "miHoYoBBS";
        if (isOversea)
        {
            request.Headers.Add("x-rpc-language", "zh-cn");
        }
        else
        {
            request.Headers.Referrer = new Uri("https://webstatic.mihoyo.com/");
        }
        request.Headers.Add("x-rpc-client_type", "5");
        request.Headers.Add("x-rpc-app_version", version);
        request.Headers.UserAgent.ParseAdd(
            $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) {clientName}/{version}");
        request.Headers.Add("x-rpc-device_id", passport.Device.DeviceId);
        if (passport.Device.DeviceFingerprint is { } fingerprint &&
            IsHeaderToken(fingerprint))
        {
            request.Headers.Add("x-rpc-device_fp", fingerprint);
        }

        // The reference client signs the request URI only for this POST; the
        // JSON body is not part of the Gen 2 checksum.
        request.Headers.Add(
            "DS",
            MiHoYoRequestSigning.CreateDsGen2(
                isOversea ? OverseaGameRecordSalt : GameRecordSalt,
                body: string.Empty,
                query: string.Empty,
                numericNonce: true));
        request.Headers.Add("Cookie", cookie);
        return request;
    }

    private static bool IsHeaderToken(string value) =>
        value.Length > 0 && value.All(character =>
            character is >= '!' and <= '~' and not ('"' or ',' or ';' or '\\'));

    public void Dispose()
    {
        if (ownsClient)
        {
            httpClient.Dispose();
        }
    }
}
