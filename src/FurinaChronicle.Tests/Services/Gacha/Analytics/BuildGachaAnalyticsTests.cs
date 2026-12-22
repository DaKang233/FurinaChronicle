// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Gacha.Metadata;
using FurinaChronicle.Infrastructure.Persistence;
using FurinaChronicle.Services.Gacha.Abstractions;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Analytics;

namespace FurinaChronicle.Tests.Services.Gacha.Analytics;

public sealed class BuildGachaAnalyticsTests
{
    [Theory]
    [InlineData("1000", "1000", 4, 5)]
    [InlineData("20011", "20022", 5, 10)]
    public async Task OdeIntervals_CountTheFirstEntryButDoNotAverageIt(string firstType, string nextType, int highRank, int limit)
    {
        Guid account = Guid.NewGuid();
        var time = new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.FromHours(8));
        int[] ranks = [highRank - 2, highRank - 1, highRank, highRank - 2, highRank, highRank - 2, highRank - 1, highRank - 2];
        var records = ranks.Select((rank, index) =>
        {
            string type = index < 3 ? firstType : nextType;
            return new GachaRecord(account, "ugc:" + (index + 8), "服饰", rank, time.AddDays(index / 3))
            {
                ItemId = (1000 + rank).ToString(), GachaType = type, UigfGachaType = GachaSystems.NormalizeType(type),
                ScheduleId = index < 3 ? "1" : "2"
            };
        }).Reverse().ToArray();
        var service = new BuildGachaAnalytics(new InMemoryGachaRecordRepository(records), new StubMetadataProvider());
        var report = await service.ExecuteAsync(new GachaRecordQuery([account], System: GachaSystem.Ode));
        var pool = Assert.Single(report.Pools);
        var ode = Assert.IsType<OdePoolStatistics>(pool.Ode);
        Assert.Equal(highRank, ode.TopRank);
        Assert.Equal(limit, ode.SecondaryLimit);
        Assert.Equal(3, ode.SinceTop);
        Assert.Equal(1, ode.SinceSecondary);
        Assert.Equal(highRank == 4 ? 4 : 0, ode.TwoStarCount);
        Assert.Equal(new int?[] { 2, 3 }, ode.History.Select(row => row.Interval));
        Assert.Equal(new[] { false, true }, ode.History.Select(row => row.FromStart));
        Assert.Equal(2, ode.Average);
        Assert.Equal(2, ode.Maximum);
        Assert.Equal(2, ode.Minimum);
        Assert.Null(pool.AverageUpFiveStarPulls);
        Assert.Equal(2, report.History.Count);
        Assert.Equal(5, Assert.Single(report.History, row => row.ScheduleId == "2").TotalPulls);
    }

    [Fact]
    public async Task FirstObservedPrayerAndLimitedIntervals_UseSeparateInclusiveStarts()
    {
        Guid id = Guid.NewGuid();
        var start = DateTimeOffset.UnixEpoch;
        GachaRecord[] records =
        [
            Record(id, "8", "武器", "123", 3, start, "301"),
            Record(id, "9", "迪卢克", "10000016", 5, start, "301"),
            Record(id, "10", "限定甲", "10000087", 5, start, "400"),
            Record(id, "11", "限定乙", "10000089", 5, start, "400")
        ];
        var service = new BuildGachaAnalytics(new InMemoryGachaRecordRepository(records), new StubMetadataProvider());
        var pool = Assert.Single((await service.ExecuteAsync(new GachaRecordQuery([id]))).Pools);
        Assert.Equal(new int?[] { 1, 1, 2 }, pool.FiveStarHistory.Select(item => item.Pulls));
        Assert.Equal(new int?[] { 1, 3 }, pool.LimitedFiveStarHistory.Select(item => item.PullsSincePreviousLimitedFiveStar));
        Assert.True(pool.FiveStarHistory.Last().FromStart);
        Assert.True(pool.LimitedFiveStarHistory.Last().FromStart);
        Assert.Equal(1, pool.AverageFiveStarPulls);
        Assert.Equal(1, pool.AverageUpFiveStarPulls);
        Assert.Equal(1, pool.MaximumFiveStarPulls);
    }

    [Fact]
    public async Task ExecuteAsync_BuildsPerAccountPityAndAggregateViews()
    {
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        DateTimeOffset day =
            new(2026, 1, 1, 8, 0, 0, TimeSpan.FromHours(8));
        GachaRecord[] records =
        [
            Record(first, "1", "三星武器", "weapon-3", 3, day, "301"),
            Record(first, "2", "四星角色", "avatar-4", 4, day.AddMinutes(1), "301"),
            Record(first, "3", "五星甲", "avatar-5a", 5, day.AddMinutes(2), "301"),
            Record(first, "4", "三星武器", "weapon-3", 3, day.AddDays(1), "400"),
            Record(second, "5", "五星乙", "avatar-5b", 5, day.AddMinutes(3), "400"),
            Record(second, "6", "四星角色", "avatar-4", 4, day.AddDays(1), "301"),
            Record(second, "7", "三星武器", "weapon-3", 3, day.AddDays(1).AddMinutes(1), "301"),
            Record(second, "8", "五星武器", "weapon-5", 5, day.AddDays(1).AddMinutes(2), "302")
        ];
        var service = new BuildGachaAnalytics(
            new InMemoryGachaRecordRepository(records),
            new StubMetadataProvider());
        var query = new GachaRecordQuery([first, second]);

        GachaAnalyticsReport report = await service.ExecuteAsync(query);

        Assert.Equal(8, report.TotalPulls);
        GachaPoolStatistics character = Assert.Single(
            report.Pools,
            pool => pool.PoolGroup == GachaPoolGroup.CharacterEvent);
        Assert.Equal(7, character.TotalPulls);
        Assert.Equal(2, character.FiveStarCount);
        Assert.Null(character.AverageFiveStarPulls);
        Assert.Null(character.AverageUpFiveStarPulls);
        Assert.Null(character.MinimumFiveStarPulls);
        Assert.Null(character.MaximumFiveStarPulls);
        Assert.Null(character.PullsSinceLastFiveStar);
        Assert.Null(character.PullsSinceLastFourStar);
        Assert.Equal(new int?[] { 1, 3 }, character.FiveStarHistory.Select(item => item.Pulls));
        Assert.All(character.FiveStarHistory, item => Assert.True(item.FromStart));
        Assert.Equal(["五星乙", "五星甲"], character.FiveStarHistory.Select(item => item.ItemName));
        Assert.All(character.FiveStarHistory, item => Assert.NotNull(item.IconUrl));
        GachaPoolItemCount threeStarCount = Assert.Single(
            character.ItemCounts,
            item => item.ItemId == "weapon-3");
        Assert.Equal(3, threeStarCount.Count);

        Assert.Equal(3, report.History.Count);
        Assert.Equal(2, report.Calendar.Count);
        Assert.Equal(5, report.Calendar.Max(dayItem => dayItem.IntensityLevel));
        GachaItemStatistics threeStar = Assert.Single(
            report.Items,
            item => item.ItemId == "weapon-3");
        Assert.Equal(3, threeStar.Count);
        Assert.Equal(3, threeStar.AcquisitionTimes.Count);
    }

    [Fact]
    public async Task ExecuteAsync_AggregatedHighRankCountsOnlyObservedItemsAndBreaksExactPity()
    {
        Guid account = Guid.NewGuid();
        DateTimeOffset time = new(2026, 1, 1, 8, 0, 0, TimeSpan.FromHours(8));
        GachaRecord[] records =
        [
            Record(account, "1", "五星甲", "avatar-5a", 5, time, "301"),
            Record(account, "2", "五星乙", "avatar-5b", 5, time.AddMinutes(1), "301") with { Count = 10 },
            Record(account, "3", "四星角色", "avatar-4", 4, time.AddMinutes(2), "301") with { Count = 7 },
            Record(account, "4", "五星甲", "avatar-5a", 5, time.AddMinutes(3), "301"),
            Record(account, "5", "三星武器", "weapon-3", 3, time.AddMinutes(4), "301") with { Count = 3 },
            Record(account, "6", "五星甲", "avatar-5a", 5, time.AddMinutes(5), "301"),
        ];
        var service = new BuildGachaAnalytics(new InMemoryGachaRecordRepository(records), new StubMetadataProvider());

        GachaAnalyticsReport report = await service.ExecuteAsync(new GachaRecordQuery([account]));

        GachaPoolStatistics pool = Assert.Single(report.Pools);
        Assert.Equal(23, pool.TotalPulls);
        Assert.Equal(4, pool.FiveStarCount);
        Assert.Equal(1, pool.FourStarCount);
        Assert.Equal(new int?[] { 4, null, null, 1 }, pool.FiveStarHistory.Select(item => item.Pulls));
        Assert.Equal(4, pool.AverageFiveStarPulls);
        Assert.Equal(0, pool.PullsSinceLastFiveStar);
        Assert.Null(pool.PullsSinceLastFourStar);
        Assert.Equal(1, Assert.Single(report.Items, item => item.RankType == 4).Count);
        Assert.Equal(4, Assert.Single(report.Calendar).FiveStarCount);
    }

    [Fact]
    public async Task ExecuteAsync_FiveStarHistory_MatchesNewestFirstDetailOrder()
    {
        Guid accountId = Guid.NewGuid();
        DateTimeOffset time =
            new(2026, 1, 1, 8, 0, 0, TimeSpan.FromHours(8));
        GachaRecord[] records =
        [
            Record(accountId, "100", "五星甲", "avatar-a", 5, time, "301"),
            Record(accountId, "102", "五星丙", "avatar-c", 5, time, "301"),
            Record(accountId, "101", "五星乙", "avatar-b", 5, time, "301")
        ];
        var service = new BuildGachaAnalytics(
            new InMemoryGachaRecordRepository(records),
            new StubMetadataProvider());

        GachaAnalyticsReport report = await service.ExecuteAsync(
            new GachaRecordQuery([accountId]),
            GachaAnalyticsComponents.Pools);

        GachaPoolStatistics pool = Assert.Single(report.Pools);
        Assert.Equal(
            ["102", "101", "100"],
            pool.FiveStarHistory.Select(item => item.ExternalRecordId));
    }

    [Fact]
    public async Task ExecuteAsync_PoolItemCounts_UsesDefaultAggregateOrder()
    {
        Guid accountId = Guid.NewGuid();
        DateTimeOffset time =
            new(2026, 1, 1, 8, 0, 0, TimeSpan.FromHours(8));
        GachaRecord[] records =
        [
            Record(accountId, "1", "Beta", "avatar-b", 5, time, "301"),
            Record(accountId, "2", "Alpha", "avatar-a", 5, time.AddMinutes(1), "301"),
            Record(accountId, "3", "Beta", "avatar-b", 5, time.AddMinutes(2), "301"),
            Record(accountId, "4", "Alpha", "avatar-a", 5, time.AddMinutes(3), "301"),
            Record(accountId, "5", "Gamma", "avatar-c", 5, time.AddMinutes(4), "301"),
            Record(accountId, "6", "FourStar", "avatar-4", 4, time.AddMinutes(5), "301"),
            Record(accountId, "7", "FourStar", "avatar-4", 4, time.AddMinutes(6), "301"),
            Record(accountId, "8", "FourStar", "avatar-4", 4, time.AddMinutes(7), "301")
        ];
        var service = new BuildGachaAnalytics(
            new InMemoryGachaRecordRepository(records),
            new StubMetadataProvider());

        GachaAnalyticsReport report = await service.ExecuteAsync(
            new GachaRecordQuery([accountId]),
            GachaAnalyticsComponents.Pools);

        GachaPoolStatistics pool = Assert.Single(report.Pools);
        Assert.Equal(
            ["Alpha", "Beta", "Gamma", "FourStar"],
            pool.ItemCounts.Select(item => item.ItemName));
        Assert.Equal(
            [2, 2, 1, 3],
            pool.ItemCounts.Select(item => item.Count));
    }

    [Fact]
    public async Task ExecuteAsync_CalculatesCompletedFiveStarIntervals()
    {
        Guid accountId = Guid.NewGuid();
        DateTimeOffset start =
            new(2026, 1, 1, 8, 0, 0, TimeSpan.FromHours(8));
        GachaRecord[] records =
        [
            Record(accountId, "1", "限定五星甲", "10000089", 5, start, "301"),
            Record(accountId, "2", "三星武器", "weapon-3", 3, start.AddMinutes(1), "301"),
            Record(accountId, "3", "迪卢克", "10000016", 5, start.AddMinutes(2), "301"),
            Record(accountId, "4", "三星武器", "weapon-3", 3, start.AddMinutes(3), "400"),
            Record(accountId, "5", "四星角色", "avatar-4", 4, start.AddMinutes(4), "400"),
            Record(accountId, "6", "限定五星乙", "10000087", 5, start.AddMinutes(5), "400"),
            Record(accountId, "7", "三星武器", "weapon-3", 3, start.AddMinutes(6), "301"),
            Record(accountId, "8", "限定五星丙", "10000078", 5, start.AddMinutes(7), "301")
        ];
        var service = new BuildGachaAnalytics(
            new InMemoryGachaRecordRepository(records),
            new StubMetadataProvider());

        GachaAnalyticsReport report = await service.ExecuteAsync(
            new GachaRecordQuery([accountId]),
            GachaAnalyticsComponents.Pools);

        GachaPoolStatistics character = Assert.Single(report.Pools);
        Assert.NotNull(character.AverageFiveStarPulls);
        Assert.Equal(
            7D / 3D,
            character.AverageFiveStarPulls.Value,
            precision: 6);
        Assert.Equal(3.5D, character.AverageUpFiveStarPulls);
        Assert.Equal(2, character.MinimumFiveStarPulls);
        Assert.Equal(3, character.MaximumFiveStarPulls);
        Assert.Empty(report.History);
        Assert.Empty(report.Calendar);
        Assert.Empty(report.Items);
    }

    [Fact]
    public async Task ExecuteAsync_CharacterTruePullHistory_SkipsStandardFiveStarsAndAllows180Pulls()
    {
        Guid accountId = Guid.NewGuid();
        DateTimeOffset start =
            new(2026, 1, 1, 8, 0, 0, TimeSpan.FromHours(8));
        GachaRecord[] records =
        [
            Record(accountId, "1", "限定五星甲", "10000089", 5, start, "301"),
            Record(accountId, "2", "三星武器", "weapon-3", 3, start.AddMinutes(1), "301")
                with { Count = 89 },
            Record(accountId, "3", "迪卢克", "10000016", 5, start.AddMinutes(2), "301"),
            Record(accountId, "4", "三星武器", "weapon-3", 3, start.AddMinutes(3), "400")
                with { Count = 89 },
            Record(accountId, "5", "限定五星乙", "10000087", 5, start.AddMinutes(4), "400")
        ];
        var service = new BuildGachaAnalytics(
            new InMemoryGachaRecordRepository(records),
            new StubMetadataProvider());

        GachaAnalyticsReport report = await service.ExecuteAsync(
            new GachaRecordQuery([accountId]),
            GachaAnalyticsComponents.Pools);

        GachaPoolStatistics character = Assert.Single(report.Pools);
        Assert.Equal(
            ["限定五星乙", "限定五星甲"],
            character.LimitedFiveStarHistory.Select(item => item.ItemName));
        Assert.Equal(
            [180, 1],
            character.LimitedFiveStarHistory.Select(
                item => item.PullsSincePreviousLimitedFiveStar));
        Assert.DoesNotContain(
            character.LimitedFiveStarHistory,
            item => item.ItemName == "迪卢克");
        Assert.All(
            character.LimitedFiveStarHistory
                .Where(item => item.PullsSincePreviousLimitedFiveStar is not null),
            item => Assert.InRange(
                item.PullsSincePreviousLimitedFiveStar!.Value,
                1,
                180));
        Assert.Equal(180D, character.AverageUpFiveStarPulls);
    }

    [Fact]
    public async Task ExecuteAsync_CharacterTruePullHistory_DoesNotExposeIntervalsOver180()
    {
        Guid accountId = Guid.NewGuid();
        DateTimeOffset start =
            new(2026, 1, 1, 8, 0, 0, TimeSpan.FromHours(8));
        GachaRecord[] records =
        [
            Record(accountId, "1", "限定五星甲", "10000089", 5, start, "301"),
            Record(accountId, "2", "三星武器", "weapon-3", 3, start.AddMinutes(1), "301")
                with { Count = 180 },
            Record(accountId, "3", "限定五星乙", "10000087", 5, start.AddMinutes(2), "301")
        ];
        var service = new BuildGachaAnalytics(
            new InMemoryGachaRecordRepository(records),
            new StubMetadataProvider());

        GachaAnalyticsReport report = await service.ExecuteAsync(
            new GachaRecordQuery([accountId]),
            GachaAnalyticsComponents.Pools);

        GachaPoolStatistics character = Assert.Single(report.Pools);
        LimitedFiveStarGacha newest = character.LimitedFiveStarHistory[0];
        Assert.Equal("限定五星乙", newest.ItemName);
        Assert.Null(newest.PullsSincePreviousLimitedFiveStar);
        Assert.Null(character.AverageUpFiveStarPulls);
    }

    [Fact]
    public async Task ExecuteAsync_CalculatesWeaponLimitedFiveStarIntervals()
    {
        Guid accountId = Guid.NewGuid();
        DateTimeOffset start =
            new(2026, 1, 1, 8, 0, 0, TimeSpan.FromHours(8));
        GachaRecord[] records =
        [
            Record(accountId, "1", "限定五星武器甲", "15514", 5, start, "302"),
            Record(accountId, "2", "三星武器", "weapon-3", 3, start.AddMinutes(1), "302"),
            Record(accountId, "3", "天空之翼", "15501", 5, start.AddMinutes(2), "302"),
            Record(accountId, "4", "三星武器", "weapon-3", 3, start.AddMinutes(3), "302"),
            Record(accountId, "5", "限定五星武器乙", "15512", 5, start.AddMinutes(4), "302")
        ];
        var service = new BuildGachaAnalytics(
            new InMemoryGachaRecordRepository(records),
            new StubMetadataProvider());

        GachaAnalyticsReport report = await service.ExecuteAsync(
            new GachaRecordQuery([accountId]),
            GachaAnalyticsComponents.Pools);

        GachaPoolStatistics weapon = Assert.Single(report.Pools);
        Assert.Equal(2D, weapon.AverageFiveStarPulls);
        Assert.Equal(4D, weapon.AverageUpFiveStarPulls);
    }

    [Fact]
    public async Task ExecuteAsync_RequestedComponentOnlyBuildsThatProjection()
    {
        Guid accountId = Guid.NewGuid();
        DateTimeOffset time =
            new(2026, 1, 1, 8, 0, 0, TimeSpan.FromHours(8));
        var service = new BuildGachaAnalytics(
            new InMemoryGachaRecordRepository(
            [
                Record(accountId, "1", "五星甲", "10000089", 5, time, "301")
            ]),
            new StubMetadataProvider());

        GachaAnalyticsReport report = await service.ExecuteAsync(
            new GachaRecordQuery([accountId]),
            GachaAnalyticsComponents.Calendar);

        Assert.Empty(report.Pools);
        Assert.Empty(report.History);
        Assert.Single(report.Calendar);
        Assert.Empty(report.Items);
        Assert.Equal(1, report.TotalPulls);
    }

    [Fact]
    public async Task ExecuteAsync_MissingAndPresentItemIdForSameNameAreMerged()
    {
        Guid accountId = Guid.NewGuid();
        DateTimeOffset start =
            new(2026, 1, 1, 8, 0, 0, TimeSpan.FromHours(8));
        GachaRecord withId = Record(
            accountId,
            "1",
            "三星武器",
            "weapon-3",
            3,
            start,
            "301");
        GachaRecord withoutId = Record(
            accountId,
            "2",
            "三星武器",
            "temporary",
            3,
            start.AddMinutes(1),
            "301") with
        {
            ItemId = null
        };
        var service = new BuildGachaAnalytics(
            new InMemoryGachaRecordRepository([withId, withoutId]),
            new StubMetadataProvider());

        GachaAnalyticsReport report = await service.ExecuteAsync(
            new GachaRecordQuery([accountId]));

        GachaItemStatistics item = Assert.Single(report.Items);
        Assert.Equal("weapon-3", item.ItemId);
        Assert.Equal(2, item.Count);
        Assert.NotNull(item.IconUrl);
        GachaPoolItemCount poolItem = Assert.Single(
            Assert.Single(report.Pools).ItemCounts);
        Assert.Equal("weapon-3", poolItem.ItemId);
        Assert.Equal(2, poolItem.Count);
    }

    [Fact]
    public async Task ExecuteAsync_HistoryGroupsRecordsByRealEventPeriod()
    {
        Guid accountId = Guid.NewGuid();
        DateTimeOffset startsAt =
            new(2026, 1, 1, 6, 0, 0, TimeSpan.FromHours(8));
        var eventPeriod = new GachaEventPeriod(
            "event-period",
            GachaGame.GenshinImpact,
            "6.0",
            1,
            GachaPoolGroup.CharacterEvent,
            startsAt,
            startsAt.AddDays(20),
            new HashSet<GameServerRegion>
            {
                GameServerRegion.ChinaOfficial,
                GameServerRegion.ChinaBilibili
            },
            [
                new GachaEventBanner(
                    "event-banner-301",
                    "测试祈愿一",
                    301,
                    null,
                    null,
                    ["10000001"],
                    ["10000002"]),
                new GachaEventBanner(
                    "event-banner-400",
                    "测试祈愿二",
                    400,
                    null,
                    null,
                    ["10000003"],
                    ["10000002"])
            ],
            "Test",
            "revision");
        GachaRecord[] records =
        [
            Record(
                accountId,
                "1",
                "三星武器",
                "weapon-3",
                3,
                startsAt.AddDays(1),
                "301"),
            Record(
                accountId,
                "2",
                "五星甲",
                "avatar-5",
                5,
                startsAt.AddDays(10),
                "400")
        ];
        var service = new BuildGachaAnalytics(
            new InMemoryGachaRecordRepository(records),
            new StubMetadataProvider(),
            new StubEventCatalog([eventPeriod]));

        GachaAnalyticsReport report = await service.ExecuteAsync(
            new GachaRecordQuery([accountId]),
            GachaAnalyticsComponents.History,
            new Dictionary<Guid, GameServerRegion>
            {
                [accountId] = GameServerRegion.ChinaOfficial
            });

        GachaHistoryPeriod history = Assert.Single(report.History);
        Assert.Equal(eventPeriod, history.EventPeriod);
        Assert.Equal(GachaEventMatchQuality.Verified, history.MatchQuality);
        Assert.Equal(2, history.TotalPulls);
        Assert.Equal(startsAt, history.StartTime);
        Assert.Equal(startsAt.AddDays(20), history.EndTime);
        GachaHistoryItem fiveStar = Assert.Single(
            history.Items,
            item => item.RankType == 5);
        Assert.Equal("avatar-5", fiveStar.ItemId);
        Assert.NotNull(fiveStar.IconUrl);
    }

    [Fact]
    public async Task ExecuteAsync_HistorySeparatesConcurrentCharacterPoolsUsingEvidence()
    {
        Guid accountId = Guid.NewGuid();
        DateTimeOffset startsAt =
            new(2026, 1, 1, 6, 0, 0, TimeSpan.FromHours(8));
        GachaEventPeriod first = EventPeriod(
            "pool-a",
            "banner-a",
            301,
            "avatar-a");
        GachaEventPeriod second = EventPeriod(
            "pool-b",
            "banner-b",
            400,
            "avatar-b");
        GachaRecord[] records =
        [
            Record(
                accountId,
                "1",
                "五星乙",
                "avatar-b",
                5,
                startsAt.AddDays(1),
                "301"),
            Record(
                accountId,
                "2",
                "三星武器",
                "weapon-3",
                3,
                startsAt.AddDays(2),
                "301"),
            Record(
                accountId,
                "3",
                "五星甲",
                "avatar-a",
                5,
                startsAt.AddDays(3),
                "400")
        ];
        var service = new BuildGachaAnalytics(
            new InMemoryGachaRecordRepository(records),
            new StubMetadataProvider(),
            new StubEventCatalog([first, second]));

        GachaAnalyticsReport report = await service.ExecuteAsync(
            new GachaRecordQuery([accountId]),
            GachaAnalyticsComponents.History,
            new Dictionary<Guid, GameServerRegion>
            {
                [accountId] = GameServerRegion.ChinaOfficial
            });

        Assert.Equal(2, report.History.Count);
        GachaHistoryPeriod firstHistory = Assert.Single(
            report.History,
            history => history.EventPeriod?.Id == "pool-a");
        GachaHistoryPeriod secondHistory = Assert.Single(
            report.History,
            history => history.EventPeriod?.Id == "pool-b");
        Assert.Equal(1, firstHistory.TotalPulls);
        Assert.Equal(2, secondHistory.TotalPulls);

        GachaEventPeriod EventPeriod(
            string id,
            string bannerId,
            int gachaType,
            string featuredItemId) => new(
                id,
                GachaGame.GenshinImpact,
                "6.0",
                1,
                GachaPoolGroup.CharacterEvent,
                startsAt,
                startsAt.AddDays(20),
                new HashSet<GameServerRegion>
                {
                    GameServerRegion.ChinaOfficial
                },
                [new GachaEventBanner(
                    bannerId,
                    bannerId,
                    gachaType,
                    null,
                    null,
                    [featuredItemId],
                    [])],
                "Test",
                "revision");
    }

    [Fact]
    public async Task ExecuteAsync_HistoryDoesNotApplyChinaEventsToGlobalAccount()
    {
        Guid accountId = Guid.NewGuid();
        DateTimeOffset startsAt =
            new(2026, 1, 1, 6, 0, 0, TimeSpan.FromHours(8));
        var eventPeriod = new GachaEventPeriod(
            "event-period",
            GachaGame.GenshinImpact,
            "6.0",
            1,
            GachaPoolGroup.CharacterEvent,
            startsAt,
            startsAt.AddDays(20),
            new HashSet<GameServerRegion>
            {
                GameServerRegion.ChinaOfficial,
                GameServerRegion.ChinaBilibili
            },
            [new GachaEventBanner(
                "event-banner",
                "测试祈愿",
                301,
                null,
                null,
                [],
                [])],
            "Test",
            "revision");
        var service = new BuildGachaAnalytics(
            new InMemoryGachaRecordRepository(
            [
                Record(
                    accountId,
                    "1",
                    "三星武器",
                    "weapon-3",
                    3,
                    startsAt.AddDays(1),
                    "301")
            ]),
            new StubMetadataProvider(),
            new StubEventCatalog([eventPeriod]));

        GachaAnalyticsReport report = await service.ExecuteAsync(
            new GachaRecordQuery([accountId]),
            GachaAnalyticsComponents.History,
            new Dictionary<Guid, GameServerRegion>
            {
                [accountId] = GameServerRegion.Europe
            });

        GachaHistoryPeriod history = Assert.Single(report.History);
        Assert.Null(history.EventPeriod);
        Assert.Equal(GachaEventMatchQuality.Unmatched, history.MatchQuality);
    }

    [Fact]
    public async Task ExecuteAsync_EmptyScopeReturnsEmptyReport()
    {
        Guid accountId = Guid.NewGuid();
        var service = new BuildGachaAnalytics(
            new InMemoryGachaRecordRepository([]),
            new StubMetadataProvider());

        GachaAnalyticsReport report = await service.ExecuteAsync(
            new GachaRecordQuery([accountId]));

        Assert.Equal(0, report.TotalPulls);
        Assert.Empty(report.Pools);
        Assert.Empty(report.History);
        Assert.Empty(report.Calendar);
        Assert.Empty(report.Items);
    }

    private static GachaRecord Record(
        Guid accountId,
        string externalId,
        string name,
        string itemId,
        int rank,
        DateTimeOffset time,
        string type)
    {
        return new GachaRecord(accountId, externalId, name, rank, time)
        {
            ItemId = itemId,
            UigfGachaType = type
        };
    }

    private sealed class StubMetadataProvider : IGachaItemMetadataProvider
    {
        public ValueTask<GachaItemMetadata?> FindByIdAsync(
            GachaGame game,
            string itemId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<GachaItemMetadata?>(
                new(
                    game,
                    itemId,
                    itemId,
                    itemId.StartsWith("avatar", StringComparison.Ordinal)
                        ? "Avatar"
                        : "Weapon",
                    null,
                    $"https://example.test/{itemId}.png"));
        }

        public ValueTask<GachaItemMetadata?> FindByNameAsync(
            GachaGame game,
            string itemName,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GachaItemMetadata? result = itemName == "三星武器"
                ? new(
                    game,
                    "weapon-3",
                    itemName,
                    "Weapon",
                    3,
                    "https://example.test/weapon-3.png")
                : null;
            return ValueTask.FromResult(result);
        }
    }

    private sealed class StubEventCatalog(
        IReadOnlyList<GachaEventPeriod> periods) : IGachaEventCatalog
    {
        public ValueTask<IReadOnlyList<GachaEventPeriod>> GetAllAsync(
            GachaGame game,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(periods);
        }
    }
}
