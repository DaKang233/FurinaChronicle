// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Infrastructure.Gacha.Metadata;
using System.Net;
using System.Net.Http.Headers;

namespace FurinaChronicle.Tests.Infrastructure.Gacha.Metadata;

public sealed class FileGachaItemIconCacheTests
{
    private static readonly byte[] OnePixelPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Wl2n7sAAAAASUVORK5CYII=");

    [Fact]
    public async Task GetOrRefreshAsync_ReusesSameItemFileUntilExpired()
    {
        string directory = CreateTemporaryDirectory();
        var clock = new MutableTimeProvider(
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        int requests = 0;
        using var client = new HttpClient(new StubHandler(_ =>
        {
            Interlocked.Increment(ref requests);
            return ImageResponse();
        }));
        using var cache = new FileGachaItemIconCache(
            new GachaItemIconCacheOptions(directory),
            clock,
            client);
        try
        {
            string? first = await cache.GetOrRefreshAsync(
                GachaGame.GenshinImpact,
                "10000089",
                "//example.test/first.png");
            clock.Advance(TimeSpan.FromDays(29));
            string? second = await cache.GetOrRefreshAsync(
                GachaGame.GenshinImpact,
                "10000089",
                "https://example.test/changed.png");

            Assert.NotNull(first);
            Assert.Equal(first, second);
            Assert.True(File.Exists(first));
            Assert.Equal(first, cache.GetCachedPath(GachaGame.GenshinImpact, "10000089"));
            Assert.Equal(1, requests);

            await cache.ClearAsync();
            Assert.False(File.Exists(first));
            Assert.Null(cache.GetCachedPath(GachaGame.GenshinImpact, "10000089"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task GetOrRefreshAsync_ExpiredRefreshFailureUsesOldFile()
    {
        string directory = CreateTemporaryDirectory();
        var clock = new MutableTimeProvider(
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        int requests = 0;
        using var client = new HttpClient(new StubHandler(_ =>
        {
            int requestNumber = Interlocked.Increment(ref requests);
            return requestNumber == 1
                ? ImageResponse()
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }));
        using var cache = new FileGachaItemIconCache(
            new GachaItemIconCacheOptions(directory),
            clock,
            client);
        try
        {
            string? first = await cache.GetOrRefreshAsync(
                GachaGame.GenshinImpact,
                "10000089",
                "https://example.test/icon.png");
            clock.Advance(TimeSpan.FromDays(31));
            Assert.Null(cache.GetCachedPath(GachaGame.GenshinImpact, "10000089", freshOnly: true));
            Assert.Equal(first, cache.GetCachedPath(GachaGame.GenshinImpact, "10000089"));
            string? afterFailure = await cache.GetOrRefreshAsync(
                GachaGame.GenshinImpact,
                "10000089",
                "https://example.test/icon.png");

            Assert.NotNull(first);
            Assert.Equal(first, afterFailure);
            Assert.True(File.Exists(first));
            Assert.Equal(2, requests);
            Assert.Equal(OnePixelPng, await File.ReadAllBytesAsync(first));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task GetOrRefreshAsync_ConcurrentSameItemDownloadsOnce()
    {
        string directory = CreateTemporaryDirectory();
        int requests = 0;
        using var client = new HttpClient(new StubHandler(_ =>
        {
            Interlocked.Increment(ref requests);
            return ImageResponse();
        }));
        using var cache = new FileGachaItemIconCache(
            new GachaItemIconCacheOptions(directory),
            TimeProvider.System,
            client);
        try
        {
            Task<string?>[] calls = Enumerable.Range(0, 8)
                .Select(_ => cache.GetOrRefreshAsync(
                    GachaGame.GenshinImpact,
                    "10000089",
                    "https://example.test/icon.png"))
                .ToArray();

            string?[] paths = await Task.WhenAll(calls);

            Assert.Single(paths.Distinct(StringComparer.Ordinal));
            Assert.Equal(1, requests);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task OverlappingClearsCompleteAfterActiveDownloads()
    {
        string directory = CreateTemporaryDirectory();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var handler = new BlockingHandler(expectedRequests: 4);
        using var client = new HttpClient(handler);
        using var cache = new FileGachaItemIconCache(
            new GachaItemIconCacheOptions(directory),
            TimeProvider.System,
            client);
        var operations = new List<Task>();
        try
        {
            for (int itemId = 1; itemId <= 4; itemId++)
            {
                operations.Add(cache.GetOrRefreshAsync(
                    GachaGame.GenshinImpact, itemId.ToString(),
                    "https://example.test/icon.png", timeout.Token));
            }
            await handler.AllStarted.WaitAsync(timeout.Token);
            operations.Add(cache.ClearAsync(timeout.Token));
            operations.Add(cache.ClearAsync(timeout.Token));
            handler.CompleteDownloads();

            await Task.WhenAll(operations);
            Assert.Empty(Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories));
            string? reloaded = await cache.GetOrRefreshAsync(
                GachaGame.GenshinImpact, "1", "https://example.test/icon.png", timeout.Token);
            Assert.NotNull(reloaded);
            Assert.Equal(OnePixelPng, await File.ReadAllBytesAsync(reloaded, timeout.Token));
        }
        finally
        {
            await timeout.CancelAsync();
            try
            {
                await Task.WhenAll(operations);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
            }
            Directory.Delete(directory, recursive: true);
        }
    }

    private static HttpResponseMessage ImageResponse()
    {
        var content = new ByteArrayContent(OnePixelPng);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = content
        };
    }

    private static string CreateTemporaryDirectory()
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            "FurinaChronicleTests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed class StubHandler(
        Func<HttpRequestMessage, HttpResponseMessage> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(handler(request));
        }
    }

    private sealed class BlockingHandler(int expectedRequests) : HttpMessageHandler
    {
        private readonly TaskCompletionSource allStarted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource completeDownloads =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int startedRequests;

        public Task AllStarted => allStarted.Task;

        public void CompleteDownloads() => completeDownloads.SetResult();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref startedRequests) == expectedRequests)
                allStarted.SetResult();

            await completeDownloads.Task.WaitAsync(cancellationToken);
            return ImageResponse();
        }
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow)
        : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;

        public void Advance(TimeSpan interval) => utcNow += interval;
    }
}
