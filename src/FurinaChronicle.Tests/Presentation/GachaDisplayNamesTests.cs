// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Gacha.Metadata;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Gacha.Metadata;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Localization;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Analytics;
using FurinaChronicle.Services.Gacha.Refreshing;
using FurinaChronicle.Services.Gacha.Writing;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;
using NameCatalog = System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyDictionary<string, string>>;

namespace FurinaChronicle.Tests.Presentation;

public sealed class GachaDisplayNamesTests
{
    [Theory]
    [InlineData(GachaSystem.Prayer, "301", "10000089", "芙宁娜", "Furina", "角色", "Character")]
    [InlineData(GachaSystem.Ode, "20022", "250001", "强曜片形", "Radiant Shard", "千星奇域物品", "Miliastra Wonderland item")]
    public async Task DisplayLocalizesTheStoredIdAcrossViewsWithoutChangingTheRecord(
        GachaSystem system, string pool, string id, string original, string expected, string type, string expectedType)
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var archive = SqliteRepositoryTestContext.CreateArchive();
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id);
        await db.Archives.AddAsync(archive);
        await db.Accounts.AddAsync(account);
        var time = DateTimeOffset.Parse("2026-03-16T13:15:00+08:00");
        var input = new GachaRemoteRecord(account.Uid, "123", original, id, type, 5, pool, time,
            ScheduleId: system == GachaSystem.Ode ? "65" : null);
        var result = await new CommitGachaRecords(db.AtomicGacha).ExecuteAsync(new(
            OperationId.New(), DataChangeOperationKind.Import, DataOrigin.UserEntered, "fixture",
            time, time, [input.ToDomain(account.Id)], GachaRecordConflictPolicy.PreserveExisting, true, CaptureUndo: false));
        Assert.Equal(ChangeExecutionStatus.Applied, result.Status);
        var names = new GachaDisplayNames(new EmbeddedGachaLocalizationSource().LoadDisplayAsync);
        var source = new ServiceGachaReadOnlySource(new(db.Archives), new(db.Archives, db.Accounts),
            new(db.Gacha), db.Database.InitializeAsync, _ => null,
            new BuildGachaAnalytics(db.Gacha, new EmptyGachaItemMetadataProvider()), displayNames: names);
        var query = new GachaRecordQuery([account.Id], System: system);
        GachaRecord before = Assert.Single(await db.Gacha.QueryAsync(query));
        var page = await source.GetPageAsync(query, 1, 25, new Dictionary<Guid, string>(), default);
        var detail = Assert.Single(page.Rows);
        Assert.Equal(expected, detail.Name);
        Assert.Equal(expectedType, detail.ItemType);
        Assert.Equal(before.ExternalRecordId, detail.Reference!.Value.ExternalRecordId);
        Assert.Equal(system.GetMetadataGame(), detail.Image.Game);
        Assert.Equal(id, detail.Image.ResourceKey);

        Task<GachaReadOnlyPage> Read(GachaReadOnlyView view, bool aggregate = false) =>
            source.GetAnalysisAsync(query, view, [new(account.Id, "fixture") { Region = account.ServerRegion }],
                1, 25, new(null, true), aggregate, default);
        var item = Assert.Single((await Read(GachaReadOnlyView.Items)).Rows);
        Assert.Equal(expected, item.Name);
        Assert.Equal("1", item.CountText);
        var overview = Assert.Single((await Read(GachaReadOnlyView.Overview)).Rows).Overview!;
        Assert.Equal(expected, Assert.Single(overview.VisibleItems).Name);
        Assert.Equal(1, Assert.Single(overview.VisibleItems).IntervalPulls);
        var aggregate = Assert.Single((await Read(GachaReadOnlyView.Overview, true)).Rows).Overview!;
        Assert.Equal(expected, Assert.Single(aggregate.VisibleItems).Name);
        if (system == GachaSystem.Ode)
        {
            var history = Assert.Single((await Read(GachaReadOnlyView.History)).Rows).History!;
            Assert.Equal(expected, Assert.Single(history.VisibleItems).Name);
            Assert.Equal($"{expected} × 1", history.ItemsText);
        }
        var refresh = new GachaRefreshDisplayState("fixture", names: names);
        refresh.Apply(new(pool, 1, 1, GachaRefreshProgressStage.PageReceived, [input]));
        Assert.Equal(expected, Assert.Single(refresh.Items).Name);
        Assert.Equal(before, Assert.Single(await db.Gacha.QueryAsync(query)));
        Assert.Equal(original, before.ItemName);
    }

    [Fact]
    public async Task FeaturedAndObtainedItemsUseTheirOwnIdsBeforeSelectingText()
    {
        var names = new GachaDisplayNames(new EmbeddedGachaLocalizationSource().LoadDisplayAsync);
        await names.PrepareAsync(GachaGame.GenshinImpact);
        Assert.Equal("Whitelake Frostfeather", names.Resolve(GachaGame.GenshinImpact, "11520", "白湖冬羽"));
        var start = DateTimeOffset.UnixEpoch;
        var period = new GachaEventPeriod("1", GachaGame.GenshinImpact, "1.0", 1, GachaPoolGroup.CharacterEvent,
            start, start.AddDays(1), new HashSet<GameServerRegion>(),
            [new("banner", "fixture", 301, null, null, ["10000089", "10000016"], [])], "fixture", "fixture");
        var obtained = new GachaHistoryPeriod(period, GachaEventMatchQuality.Verified, start, start,
            period.PoolGroup, "fixture", 2, [], [new("芙宁娜", "10000089", null, 5, 1), new("芙宁娜", "99999999", null, 5, 1)]);
        var card = new GachaHistoryCard(period, obtained, _ => null, names);
        Assert.Equal(new[] { "Furina", "Diluc" }, card.FeaturedItems.Select(item => item.Name));
        Assert.Equal(new[] { "1", "0" }, card.FeaturedItems.Select(item => item.CountText));
        Assert.Equal(new[] { "Furina", "芙宁娜" }, card.VisibleItems.Select(item => item.Name));
        Assert.Equal("芙宁娜", obtained.Items[0].ItemName);
    }

    [Fact]
    public async Task SameIdInDifferentCatalogsIsIsolatedAndCustomOrUnresolvedTextSurvives()
    {
        int loads = 0;
        var names = new GachaDisplayNames((game, _) =>
        {
            loads++;
            return Task.FromResult<NameCatalog>(new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["1"] = new Dictionary<string, string>
                {
                    ["chs"] = "同名",
                    ["en"] = game == GachaGame.GenshinImpact ? "Sword" : "Gloves"
                }
            });
        });
        await names.PrepareAsync(GachaGame.GenshinImpact);
        await names.PrepareAsync(GachaGame.GenshinImpact);
        await names.PrepareAsync(GachaGame.GenshinBeyond);
        Assert.Equal(2, loads);
        Assert.Equal("Sword", names.Resolve(GachaGame.GenshinImpact, "1", "同名"));
        Assert.Equal("Gloves", names.Resolve(GachaGame.GenshinBeyond, "1", "同名"));
        Assert.Equal("Gloves", names.Resolve(GachaGame.GenshinBeyond, "1", null));
        Assert.Equal("Sword", names.Resolve(GachaGame.GenshinImpact, "1", "物品 1"));
        Assert.Equal(" Sword ", names.Resolve(GachaGame.GenshinImpact, "1", " Sword "));
        Assert.Equal("自定义", names.Resolve(GachaGame.GenshinImpact, "1", "自定义"));
        Assert.Equal("同名", names.Resolve(GachaGame.GenshinImpact, null, "同名"));
        Assert.Equal("同名", names.Resolve(GachaGame.HonkaiStarRail, "1", "同名"));
    }

    [Fact]
    public async Task ValidatedResponseLanguageControlsTheRefreshPreview()
    {
        var names = new GachaDisplayNames(new EmbeddedGachaLocalizationSource().LoadDisplayAsync);
        await names.PrepareAsync(GachaGame.GenshinImpact);
        var remote = new GachaRemoteRecord("100000001", "1", "特殊显示名", "10000089", null, 5, "301",
            DateTimeOffset.UnixEpoch);
        Assert.Equal("Furina", Preview(remote with { ReportedLanguage = "zh-cn" }));
        Assert.Equal("特殊显示名", Preview(remote with { ReportedLanguage = "en-us" }));
        Assert.Equal("特殊显示名", Preview(remote));

        string Preview(GachaRemoteRecord record)
        {
            var display = new GachaRefreshDisplayState("fixture", names: names);
            display.Apply(new("301", 1, 1, GachaRefreshProgressStage.PageReceived, [record]));
            return Assert.Single(display.Items).Name;
        }
    }

    [Fact]
    public async Task CancellationDoesNotPoisonOtherReadersAndMissingResourcesKeepOriginalName()
    {
        var loading = new TaskCompletionSource<NameCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var names = new GachaDisplayNames((_, _) => loading.Task);
        using var cts = new CancellationTokenSource();
        var first = names.PrepareAsync(GachaGame.GenshinBeyond, cts.Token).AsTask();
        var second = names.PrepareAsync(GachaGame.GenshinBeyond).AsTask();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.False(second.IsCompleted);
        loading.SetException(new InvalidDataException("Unavailable catalog"));
        await second;
        Assert.Equal("原名", names.Resolve(GachaGame.GenshinBeyond, "1", "原名"));
    }
}
