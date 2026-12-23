// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Services.Gacha.Refreshing;

namespace FurinaChronicle.Infrastructure.Gacha.Refreshing;

public sealed partial class MiHoYoGachaLogClient : IGachaLogClient, IDisposable
{
    private const int PrayerPageSize = 20;
    private const int OdePageSize = 5;
    private const int MaxPrayerResponseBytes = 256 * 1024;
    private readonly HttpClient httpClient;
    private readonly bool ownsHttpClient;
    private readonly TimeProvider timeProvider;
    private readonly TimeSpan minimumRequestInterval;
    private readonly IReadOnlyList<TimeSpan> rateLimitRetryDelays;
    private readonly SemaphoreSlim requestGate = new(1, 1);
    private DateTimeOffset? lastRequestAt;

    public MiHoYoGachaLogClient(
        HttpClient? httpClient = null,
        TimeProvider? timeProvider = null,
        TimeSpan? minimumRequestInterval = null,
        IReadOnlyList<TimeSpan>? rateLimitRetryDelays = null)
    {
        this.httpClient = httpClient ?? new HttpClient(new HttpClientHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false
        })
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        ownsHttpClient = httpClient is null;
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.minimumRequestInterval = minimumRequestInterval ??
            TimeSpan.FromMilliseconds(1500);
        this.rateLimitRetryDelays = rateLimitRetryDelays ??
            [
                TimeSpan.FromSeconds(2),
                TimeSpan.FromSeconds(5),
                TimeSpan.FromSeconds(10)
            ];
    }

    public async Task<GachaRemotePage> GetPageAsync(
        Uri sourceUrl,
        string gachaType,
        string? endId,
        CancellationToken cancellationToken = default,
        int page = 1)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(gachaType);
        bool ode = GachaSystems.SystemFor(gachaType) == GachaSystem.Ode;
        Uri requestUrl = BuildRequestUrl(sourceUrl, gachaType, endId, page);
        await requestGate.WaitAsync(cancellationToken);
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                await WaitForRequestSlotAsync(cancellationToken);
                lastRequestAt = timeProvider.GetUtcNow();
                using HttpResponseMessage response = await httpClient.GetAsync(
                    requestUrl,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken);
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException(
                        $"Gacha request failed with HTTP status {(int)response.StatusCode}.",
                        inner: null, response.StatusCode);
                if (!ode)
                    await response.Content.LoadIntoBufferAsync(MaxPrayerResponseBytes, cancellationToken);
                await using Stream stream = await response.Content.ReadAsStreamAsync(
                    cancellationToken);
                using JsonDocument document = await JsonDocument.ParseAsync(
                    stream,
                    new JsonDocumentOptions { AllowDuplicateProperties = false },
                    cancellationToken: cancellationToken);
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("retcode", out var code) || code.ValueKind != JsonValueKind.Number ||
                    !code.TryGetInt32(out int retcode))
                    throw new InvalidDataException("Missing Gacha response status.");
                if (retcode == -110 && attempt < rateLimitRetryDelays.Count)
                {
                    await Task.Delay(
                        rateLimitRetryDelays[attempt],
                        timeProvider,
                        cancellationToken);
                    continue;
                }

                if (retcode != 0)
                {
                    throw new InvalidOperationException($"MiHoYo Gacha request failed ({retcode}).");
                }

                return ode
                    ? ParseOdePage(root, GachaSystems.NormalizeType(gachaType), requestUrl.Host, endId)
                    : ParsePrayerPage(root, gachaType, requestUrl, endId, page);
            }
        }
        catch (JsonException)
        {
            throw new InvalidDataException("Malformed Gacha response.");
        }
        finally
        {
            requestGate.Release();
        }
    }

    private async Task WaitForRequestSlotAsync(
        CancellationToken cancellationToken)
    {
        if (lastRequestAt is not DateTimeOffset previous)
        {
            return;
        }

        TimeSpan remaining = minimumRequestInterval -
            (timeProvider.GetUtcNow() - previous);
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining, timeProvider, cancellationToken);
        }
    }

    internal static Uri BuildRequestUrl(
        Uri sourceUrl,
        string gachaType,
        string? endId,
        int page = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(page);
        bool ode = GachaSystems.SystemFor(gachaType) == GachaSystem.Ode;
        if (endId is not null && !TryReadUnsignedDecimal(endId, out _))
            throw new ArgumentException("Expected a decimal Gacha cursor.", nameof(endId));
        IReadOnlyDictionary<string, string> sourceQuery =
            GachaRefreshUrl.ParseQuery(sourceUrl.Query);
        bool oversea = sourceUrl.Host.Contains("hoyoverse", StringComparison.OrdinalIgnoreCase) ||
            sourceQuery.TryGetValue("game_biz", out string? gameBiz) &&
            string.Equals(gameBiz, "hk4e_global", StringComparison.OrdinalIgnoreCase);
        string host = oversea ? "public-operation-hk4e-sg.hoyoverse.com" : "public-operation-hk4e.mihoyo.com";
        string operation = ode ? "getBeyondGachaLog" : "getGachaLog";

        var query = new Dictionary<string, string>(sourceQuery, StringComparer.OrdinalIgnoreCase)
        {
            ["gacha_type"] = ode ? GachaSystems.NormalizeType(gachaType) : gachaType,
            ["page"] = page.ToString(CultureInfo.InvariantCulture),
            ["size"] = (ode ? OdePageSize : PrayerPageSize).ToString(CultureInfo.InvariantCulture),
            ["end_id"] = string.IsNullOrWhiteSpace(endId) ? "0" : endId
        };
        query.Remove("op_gacha_type");
        query.TryAdd("lang", "zh-cn");
        string queryText = string.Join(
            "&",
            query.Select(pair =>
                $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
        return new Uri($"https://{host}/gacha_info/api/{operation}?{queryText}");
    }

    private static int? ParseInt(string? value)
    {
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result)
            ? result
            : null;
    }

    private static DateTimeOffset ParseTime(string value, string uid)
    {
        if (!DateTime.TryParseExact(
            value,
            "yyyy-MM-dd HH:mm:ss",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out DateTime localTime))
        {
            throw new InvalidDataException("Unsupported gacha record time.");
        }

        TimeSpan offset = GameServerRegionResolver.Resolve(uid) switch
        {
            GameServerRegion.America => TimeSpan.FromHours(-5),
            GameServerRegion.Europe => TimeSpan.FromHours(1),
            _ => TimeSpan.FromHours(8)
        };
        long utcTicks = localTime.Ticks - offset.Ticks;
        if (utcTicks < DateTime.MinValue.Ticks || utcTicks > DateTime.MaxValue.Ticks)
            throw new InvalidDataException("Gacha record time is outside the supported range.");
        return new DateTimeOffset(localTime, offset);
    }

    public void Dispose()
    {
        requestGate.Dispose();
        if (ownsHttpClient)
        {
            httpClient.Dispose();
        }
    }
}
