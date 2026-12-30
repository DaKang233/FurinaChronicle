// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Services.Gacha.Analytics;

namespace FurinaChronicle.Tests.Presentation;

public sealed class GachaOverviewSummaryTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 2, 8, 0, 0, TimeSpan.FromHours(8));
    private static readonly Guid Owner = Guid.Parse("11111111-1111-4111-8111-111111111111");

    [Fact]
    public void TotalAndDateRangeCoverOnlyTheSuppliedPools()
    {
        var summary = new GachaOverviewSummary(
            [Pool(GachaPoolGroup.CharacterEvent), Pool(GachaPoolGroup.WeaponEvent) with
            {
                TotalPulls = 50, FiveStarCount = 1, FourStarCount = 5,
                StartTime = Start.AddDays(-2), EndTime = Start.AddDays(9)
            }], false);

        Assert.Equal(150, summary.TotalPulls);
        Assert.Equal(3, summary.FiveStarCount);
        Assert.Equal(14, summary.FourStarCount);
        Assert.Equal("2025.12.31 – 2026.01.11", summary.Period);
        Assert.Same(summary.Pools[1], summary.SelectPool(GachaPoolGroup.WeaponEvent));
        Assert.Same(summary.Pools[0], summary.SelectPool(GachaPoolGroup.StandardOde));
        Assert.Equal(100, summary.Pools[0].TotalPulls);
        Assert.Equal(0, summary.Pools[0].SinceTop);
        Assert.Equal("—", summary.Pools[0].ExtraValue);
    }

    [Fact]
    public void EmptyScopeDoesNotInventABannerOrDates()
    {
        var summary = new GachaOverviewSummary([], false);
        Assert.Null(summary.SelectPool(null));
        Assert.Empty(summary.Period);
        Assert.Equal(0, summary.TotalPulls);
    }

    [Fact]
    public void StandardOdeUsesFourStarHistoryAndTheOdeCatalog()
    {
        var summary = new GachaOverviewSummary([Pool(GachaPoolGroup.StandardOde) with
        {
            FourStarCount = 2, FiveStarCount = 0,
            Ode = new(4, 5, 81, null, 3,
                [new(Owner, "ugc:41", "B", "2", null, Start.AddHours(1), 40, false),
                 new(Owner, "ugc:1", "A", "1", null, Start, 1, true)])
        }], false);

        var pool = Assert.Single(summary.Pools);
        Assert.Equal("2", pool.ExtraValue);
        Assert.Equal(40d.ToString("0.0"), pool.Average);
        Assert.Null(pool.SinceTop);
        Assert.False(pool.Card.CanShowTruePulls);
        Assert.All(pool.Card.VisibleItems, row =>
        {
            Assert.Equal(4, row.Rarity);
            Assert.Equal(GachaGame.GenshinBeyond, row.Image.Game);
            Assert.Equal(70, row.IntervalMaximum);
        });
        Assert.False(pool.Card.VisibleItems[0].FromStart);
        Assert.True(pool.Card.VisibleItems[1].FromStart);
        Assert.Equal(1, pool.Card.VisibleItems[1].IntervalPulls);
    }

    [Fact]
    public void SwitchingToFeaturedResetsTheBatchAndKeepsUnknownIntervalsUnknown()
    {
        var summary = new GachaOverviewSummary([Pool(GachaPoolGroup.CharacterEvent) with
        {
            FiveStarHistory = Enumerable.Range(1, 52)
                .Select(index => new FiveStarGacha(Owner, index.ToString(), "A", "1", null, Start, 60)).ToArray(),
            LimitedFiveStarHistory =
            [
                new(Owner, "52", "A", "1", null, Start, null),
                new(Owner, "1", "A", "1", null, Start.AddDays(-1), 1) { FromStart = true }
            ]
        }], false);
        var card = Assert.Single(summary.Pools).Card;

        Assert.Equal(48, card.VisibleItems.Count);
        card.LoadMore();
        Assert.Equal(52, card.VisibleItems.Count);
        card.ToggleTruePulls();
        Assert.True(card.IsShowingTruePulls);
        Assert.Equal(2, card.VisibleItems.Count);
        Assert.Null(card.VisibleItems[0].IntervalPulls);
        Assert.Equal(180, card.VisibleItems[1].IntervalMaximum);
        Assert.True(card.VisibleItems[1].FromStart);
        card.ToggleTruePulls();
        Assert.Equal(48, card.VisibleItems.Count);
        Assert.False(card.IsShowingTruePulls);
    }

    [Fact]
    public void ArchiveDisplaysCountsWithoutPersonalPityOrIntervals()
    {
        var summary = new GachaOverviewSummary([Pool(GachaPoolGroup.CharacterEvent) with
        {
            ItemCounts = [new("Item", "1", null, 5, 2), new("Other", "2", null, 4, 9)]
        }], true);
        var pool = Assert.Single(summary.Pools);
        Assert.Null(pool.SinceTop);
        Assert.Null(pool.SinceLabel);
        Assert.False(pool.Card.CanShowTruePulls);
        var row = Assert.Single(pool.Card.VisibleItems);
        Assert.Equal("2", row.CountText);
        Assert.Null(row.IntervalPulls);
    }

    private static GachaPoolStatistics Pool(GachaPoolGroup group) =>
        new(group, "", 100, Start, Start.AddDays(2), 2, 9, 89, 2, 9, 89, 60, null, 60, 60, 0, 3, [], [], []);
}
