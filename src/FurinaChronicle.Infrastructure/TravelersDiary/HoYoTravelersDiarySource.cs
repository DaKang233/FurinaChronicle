// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Services.TravelersDiary;

namespace FurinaChronicle.Infrastructure.TravelersDiary;

/// <summary>Collects one complete official availability window for one role.</summary>
public sealed class HoYoTravelersDiarySource : ITravelersDiarySource, IDisposable
{
    internal const int PageSize = 100;
    private const int MaximumPagesPerCurrency = 1_000;
    private const int MaximumResponseBytes = 1024 * 1024;
    private readonly TimeProvider timeProvider;
    private readonly HttpClient client;
    private readonly bool ownsClient;

    public HoYoTravelersDiarySource(TimeProvider timeProvider, HttpClient? httpClient = null)
    {
        this.timeProvider = timeProvider;
        ownsClient = httpClient is null;
        client = httpClient ?? new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        });
    }

    public async Task<DiaryFetchResult> FetchAsync(
        PassportAccount passport, GameRoleNaturalIdentity role,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(passport);
        ArgumentNullException.ThrowIfNull(role);
        cancellationToken.ThrowIfCancellationRequested();
        bool overseas = passport.Realm == PassportRealm.Oversea;
        bool supported = overseas
            ? role.GameBiz == GenshinGameRoleIdentity.GlobalGameBiz &&
              role.Server is "os_usa" or "os_euro" or "os_asia" or "os_cht"
            : role.GameBiz == GenshinGameRoleIdentity.MainlandGameBiz &&
              role.Server is "cn_gf01" or "cn_qd01";
        if (!supported)
            return new(DiaryStatus.UnsupportedRealm);

        string cookie;
        if (PassportCookieComposer.IsHeaderToken(passport.Credentials.LToken))
            cookie = PassportCookieComposer.ForGameRecord(passport, passport.Credentials.LToken!, overseas);
        else if (PassportCookieComposer.IsHeaderToken(passport.Credentials.CookieToken))
            cookie = PassportCookieComposer.ForWebToken(passport, passport.Credentials.CookieToken!);
        else
            return new(DiaryStatus.AuthenticationRequired);

        try
        {
            var session = new Session(client, role, overseas, cookie, cancellationToken);
            DiarySummary first = await session.ReadAsync(0, DiaryJson.Default.DiarySummary);
            var window = new DiaryWindow(first, role, passport.Aid);
            var months = new List<DiaryMonth>();
            foreach (int month in first.OptionalMonth)
            {
                DiarySummary summary = month == first.DataMonth
                    ? first
                    : await session.ReadAsync(month, DiaryJson.Default.DiarySummary);
                window.CheckSummary(summary, month);
                var entries = new List<DiaryEntry>();
                await session.ReadEntriesAsync(window, summary, DiaryCurrency.Primogems,
                    summary.MonthData.CurrentPrimogems, entries);
                await session.ReadEntriesAsync(window, summary, DiaryCurrency.Mora,
                    summary.MonthData.CurrentMora, entries);
                DiaryMonth collected = window.MapMonth(summary, entries, timeProvider.GetUtcNow());
                if (!collected.IsComplete())
                    throw new DiaryReadFailure(DiaryStatus.InvalidResponse);
                months.Add(collected);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return new(DiaryStatus.Received, months);
        }
        catch (DiaryReadFailure failure)
        {
            return new(failure.Status, ProviderCode: failure.ProviderCode);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(DiaryStatus.NetworkError);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            return new(DiaryStatus.NetworkError);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException or OverflowException)
        {
            return new(DiaryStatus.InvalidResponse);
        }
    }

    public void Dispose()
    {
        if (ownsClient) client.Dispose();
    }

    // Only the two official ledger hosts receive the derived session cookie.
    // These event APIs use different hosts and query formats from Game Record.
    private sealed class Session(
        HttpClient client,
        GameRoleNaturalIdentity role,
        bool overseas,
        string cookie,
        CancellationToken cancellationToken)
    {
        public async Task ReadEntriesAsync(
            DiaryWindow window, DiarySummary summary, DiaryCurrency currency,
            long expected, List<DiaryEntry> result)
        {
            long sum = 0;
            DateTime? previous = null;
            for (int page = 1; page <= MaximumPagesPerCurrency; page++)
            {
                DiaryPage next = await ReadAsync(summary.DataMonth,
                    DiaryJson.Default.DiaryPage, currency, page);
                window.CheckPage(next, summary.DataMonth, page, overseas);
                foreach (DiaryAward item in next.List)
                {
                    DiaryEntry entry = window.MapEntry(item, currency, summary.DataMonth);
                    if (entry.Time > previous || entry.Amount > expected - sum)
                        throw new DiaryReadFailure(DiaryStatus.Incomplete);

                    // No transaction IDs are provided. Identical awards in the same
                    // second are separate events and must contribute to the total.
                    previous = entry.Time;
                    sum += entry.Amount;
                    result.Add(entry);
                }

                if (next.List.Length < PageSize)
                {
                    if (sum != expected)
                        throw new DiaryReadFailure(DiaryStatus.Incomplete);
                    return;
                }
            }

            throw new DiaryReadFailure(DiaryStatus.Incomplete);
        }

        public async Task<T> ReadAsync<T>(
            int month, JsonTypeInfo<T> typeInfo, DiaryCurrency? currency = null, int page = 0)
            where T : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var request = new HttpRequestMessage(HttpMethod.Get, Url(month, currency, page));
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.Referrer = new Uri(overseas
                ? "https://act.hoyolab.com/" : "https://webstatic.mihoyo.com/");
            request.Headers.Add("X-Requested-With",
                overseas ? "com.mihoyo.hoyolab" : "com.mihoyo.hyperion");
            request.Headers.Add("Cookie", cookie);

            using HttpResponseMessage response = await client.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw new DiaryReadFailure(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => DiaryStatus.AuthenticationRequired,
                    HttpStatusCode.TooManyRequests => DiaryStatus.RateLimited,
                    HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError => DiaryStatus.NetworkError,
                    _ => DiaryStatus.ProviderError,
                });
            }

            await response.Content.LoadIntoBufferAsync(MaximumResponseBytes, timeout.Token);
            await using Stream body = await response.Content.ReadAsStreamAsync(timeout.Token);
            DiaryEnvelope envelope = await JsonSerializer.DeserializeAsync(
                body, DiaryJson.Default.DiaryEnvelope, timeout.Token) ?? throw new JsonException();
            if (envelope.Retcode != 0)
            {
                throw new DiaryReadFailure(envelope.Retcode switch
                {
                    -100 or 1004 or 10001 => DiaryStatus.AuthenticationRequired,
                    -110 or 10101 => DiaryStatus.RateLimited,
                    _ => DiaryStatus.ProviderError,
                }, envelope.Retcode);
            }

            if (envelope.Data.ValueKind != JsonValueKind.Object)
                throw new JsonException();
            return envelope.Data.Deserialize(typeInfo) ?? throw new JsonException();
        }

        private string Url(int month, DiaryCurrency? currency, int page)
        {
            if (overseas)
            {
                string query = currency is null
                    ? $"month_info?month={month}"
                    : $"month_detail?month={month}&current_page={page}&type={(int)currency}";
                return $"https://sg-hk4e-api.hoyolab.com/event/ysledgeros/{query}" +
                       $"&region={role.Server}&uid={role.Uid}&lang=zh-cn";
            }

            string path = currency is null
                ? $"monthInfo?month={month}"
                : $"monthDetail?page={page}&month={month}&limit={PageSize}&type={(int)currency}";
            return $"https://hk4e-api.mihoyo.com/event/ys_ledger/{path}" +
                   $"&bind_uid={role.Uid}&bind_region={role.Server}" +
                   "&bbs_presentation_style=fullscreen&bbs_auth_required=true&utm_source=bbs&utm_medium=mys&utm_campaign=icon";
        }
    }
}

internal sealed class DiaryReadFailure(DiaryStatus status, int? providerCode = null) : Exception
{
    public DiaryStatus Status { get; } = status;
    public int? ProviderCode { get; } = providerCode;
}
