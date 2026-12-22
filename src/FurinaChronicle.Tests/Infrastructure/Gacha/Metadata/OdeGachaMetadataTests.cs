// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text.Json;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Gacha.Metadata;
using FurinaChronicle.Infrastructure.Gacha.Metadata;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Localization;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Persistence;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Remote;
using FurinaChronicle.Services.Gacha;

namespace FurinaChronicle.Tests.Infrastructure.Gacha.Metadata;

public sealed class OdeGachaMetadataTests : IDisposable
{
    private const GachaGame Game = GachaGame.GenshinBeyond;
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("FurinaOdeMetadata");

    public void Dispose() => directory.Delete(recursive: true);

    [Theory]
    [InlineData("270001", "装扮形录")]
    [InlineData("250401", "互动表情")]
    [InlineData("250101", "互动动作")]
    public async Task OfflineItemTypesUseOfficialOdeTerminology(string id, string expected)
    {
        var options = new GachaMetadataOptions(Path.Combine(directory.FullName, "metadata.db3"));
        await using var database = new GachaMetadataDatabase(options);
        var cache = new CachedGachaItemMetadataProvider(database, options);
        Assert.Equal(expected, (await cache.FindByIdAsync(Game, id))?.ItemType);
    }

    [Fact]
    public async Task OfflineSeedAndVerifiedUpdatesSurviveFailureAndReopen()
    {
        var options = new GachaMetadataOptions(Path.Combine(directory.FullName, "metadata.db3"));
        var http = new Handler();
        using var client = new HttpClient(http);
        using var remote = new GenshinGachaMetadataSource(client);
        var localization = new EmbeddedGachaLocalizationSource();
        var names = await localization.LoadAsync(Game);
        Assert.True(names.Count >= 1965);
        Assert.Equal(15, names["265044"].Count);
        await using (var database = new GachaMetadataDatabase(options))
        {
            var cache = new CachedGachaItemMetadataProvider(database, options);
            Assert.Equal("265044", (await cache.FindByNameAsync(Game, names["265044"]["en"]))?.ItemId);
            Assert.Null(await cache.FindByIdAsync(GachaGame.GenshinImpact, "265044"));
            var provider = new SqliteGachaItemMetadataProvider(database, remote, localization, options, TimeProvider.System);
            var first = await provider.FindByIdAsync(Game, "265044");
            Assert.Equal("女性装扮·「烛影狂欢夜」", first!.Name);
            Assert.Equal(5, first.RankType);
            Assert.Equal("装扮套装", first.ItemType);
            Assert.Equal(4, (await provider.FindByIdAsync(Game, "275016"))?.RankType);
            Assert.Equal(GenshinGachaMetadataSource.OdeItemsUrl, Assert.Single(http.Requests).AbsoluteUri);

            var payload = OdeGachaItems.Items.Select(item => new
            {
                Id = int.Parse(item.ItemId), Name = item.SourceName, RankLevel = item.RankType, Type = 2,
                Icon = Path.GetFileNameWithoutExtension(item.IconUrl!)
            }).Append(new { Id = 999998, Name = "新增物品", RankLevel = 4, Type = 3, Icon = "New_Test_Icon" });
            http.Content = () => new StringContent(JsonSerializer.Serialize(payload));
            Assert.True((await provider.RefreshIfNeededAsync(Game, force: true)).ContentUpdated);
            http.Content = () => new StringContent("[]");
            var refresh = await provider.RefreshIfNeededAsync(Game, force: true);
            Assert.True(refresh.UsedExistingCache);
            Assert.False(refresh.ContentUpdated);
        }
        await using var reopened = new GachaMetadataDatabase(options);
        var stored = new CachedGachaItemMetadataProvider(reopened, options);
        Assert.Equal("新增物品", (await stored.FindByIdAsync(Game, "999998"))?.Name);
        Assert.Equal(15, (await stored.FindByIdAsync(Game, "265044"))!.LocalizedNames!.Count);
        Assert.Null(await stored.FindByIdAsync(GachaGame.GenshinImpact, "999998"));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""[{"Id":265044,"Name":"x","RankLevel":5,"Type":2,"Icon":"../x"}]""")]
    [InlineData("""[{"Id":265044,"Name":"x","RankLevel":5,"Type":2},{"Id":265044,"Name":"y","RankLevel":4,"Type":2}]""")]
    public async Task InvalidOrTruncatedUpdatesAreRejected(string json)
    {
        using var client = new HttpClient(new Handler { Content = () => new StringContent(json) });
        using var source = new GenshinGachaMetadataSource(client);
        await Assert.ThrowsAsync<InvalidDataException>(() => source.FetchAsync(Game));
    }

    [Fact]
    public async Task OdeIconFallbackPreservesGamePartition()
    {
        var http = new Handler();
        http.Content = () => http.Requests.Count == 1 ? null :
            new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        using var client = new HttpClient(http);
        using var cache = new FileGachaItemIconCache(new(directory.FullName), TimeProvider.System, client);
        var item = OdeGachaItems.FindById("265044", "chs")!;
        var path = await cache.GetOrRefreshAsync(Game, item.ItemId, item.IconUrl);
        Assert.True(File.Exists(path));
        Assert.Equal(path, await cache.GetOrRefreshAsync(Game, item.ItemId, item.IconUrl));
        Assert.Null(cache.GetCachedPath(GachaGame.GenshinImpact, item.ItemId));
        Assert.Collection(http.Requests,
            uri => Assert.Equal("static.snaphutaorp.org", uri.Host),
            uri => Assert.Equal("starward-static.scighost.com", uri.Host));
    }

    [Fact]
    public async Task OfficialCatalogUsesSlotsWithoutInferringUpOrGuessingFromSchedule()
    {
        var http = new Handler();
        using var client = new HttpClient(http);
        using var catalog = new YsHelperGachaEventCatalog(new(), new EmptyGachaItemMetadataProvider(),
            new(Path.Combine(directory.FullName, "prayer.json")), TimeProvider.System, client);
        var periods = await catalog.GetAllAsync(Game);
        Assert.Empty(http.Requests);
        Assert.True(periods.Count >= 14);
        Assert.All(periods, period =>
        {
            Assert.Equal(Game, period.Game);
            Assert.Equal(GachaPoolGroup.EventOde, period.PoolGroup);
            var banner = Assert.Single(period.Banners);
            Assert.True(Uri.TryCreate(banner.ImageUrl, UriKind.Absolute, out _));
            Assert.Empty(banner.UpFiveStarItemIds);
            Assert.Empty(banner.UpFourStarItemIds);
            Assert.Equal(2, banner.FeaturedItems.Count(item => item.RankType == 5));
            Assert.Equal(6, banner.FeaturedItems.Count(item => item.RankType == 4));
        });

        var record = new GachaRecord(Guid.NewGuid(), "ugc:1", null, 3,
            DateTimeOffset.Parse("2026-11-03T14:59:59+08:00")) { ScheduleId = "999" };
        string? Banner(string code, int seconds = 0, GameServerRegion region = GameServerRegion.ChinaOfficial) =>
            OdeGachaEventMatcher.Match(record with { GachaType = code, Time = record.Time.AddSeconds(seconds) },
                periods, region)?.Banners.Single().Name;
        Assert.Equal("暄霁霄练", Banner("20011"));
        Assert.Equal("暄霁霄练", Banner("20021"));
        Assert.Equal("幻夜游烛", Banner("20012"));
        Assert.Equal("幻夜游烛", Banner("20022", region: GameServerRegion.ChinaBilibili));
        Assert.Null(Banner("2000"));
        Assert.Null(Banner("1000"));
        Assert.Null(Banner("301"));
        Assert.Null(Banner("20021", 1));
        Assert.Null(Banner("20021", region: GameServerRegion.America));
    }

    private sealed class Handler : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];
        public Func<HttpContent?>? Content { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Requests.Add(request.RequestUri!);
            var content = Content?.Invoke();
            return Task.FromResult(new HttpResponseMessage(content is null ? HttpStatusCode.NotFound : HttpStatusCode.OK)
                { Content = content });
        }
    }
}
