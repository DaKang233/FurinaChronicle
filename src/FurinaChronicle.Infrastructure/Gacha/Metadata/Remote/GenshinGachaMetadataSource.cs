// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Abstractions;

namespace FurinaChronicle.Infrastructure.Gacha.Metadata.Remote;

// Only public catalogs are requested. Never include a record, UID, or login
// headers in this client. Each system has a distinct SQLite snapshot.
public sealed class GenshinGachaMetadataSource : IGachaMetadataRemoteSource, IDisposable
{
    public const string OdeItemsUrl =
        "https://raw.githubusercontent.com/SnapHutaoRemasteringProject/Snap.Metadata/main/Genshin/CHS/BeyondItem.json";
    private readonly GenshinCalculatorMetadataSource calculator;
    private readonly HttpClient client;
    private readonly bool ownsClient;

    public GenshinGachaMetadataSource(HttpClient? httpClient = null)
    {
        calculator = new GenshinCalculatorMetadataSource(httpClient);
        ownsClient = httpClient is null;
        client = httpClient ?? new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(6)
        };
    }

    public Task<IReadOnlyList<GachaMetadataSourceItem>> FetchAsync(
        GachaGame game, CancellationToken cancellationToken = default) =>
        game == GachaGame.GenshinBeyond ? FetchOdeAsync(cancellationToken) : calculator.FetchAsync(game, cancellationToken);

    private async Task<IReadOnlyList<GachaMetadataSourceItem>> FetchOdeAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        token = timeout.Token;
        using var request = new HttpRequestMessage(HttpMethod.Get, OdeItemsUrl);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(4 * 1024 * 1024, token).ConfigureAwait(false);
        using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
        Dictionary<string, GachaMetadataSourceItem> items = [];
        foreach (var row in document.RootElement.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            int rank = row.GetProperty("RankLevel").GetInt32();
            string? name = row.TryGetProperty("Name", out var value) ? value.GetString() : null;
            if (rank < 2 || string.IsNullOrWhiteSpace(name)) continue;
            var item = OdeGachaItems.Create(row.GetProperty("Id").GetInt32(), name,
                row.GetProperty("Type").GetInt32(), rank,
                row.TryGetProperty("Icon", out var icon) ? icon.GetString() : null);
            if (!items.TryAdd(item.ItemId, item))
                throw new InvalidDataException("Duplicate Miliastra item ID.");
        }
        if (OdeGachaItems.Names.Keys.Any(id => !items.ContainsKey(id)))
            throw new InvalidDataException("The Miliastra catalog is incomplete.");
        return items.Values.ToArray();
    }

    public void Dispose()
    {
        calculator.Dispose();
        if (ownsClient) client.Dispose();
    }
}
