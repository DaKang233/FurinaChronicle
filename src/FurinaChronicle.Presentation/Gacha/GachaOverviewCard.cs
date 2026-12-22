// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Services.Gacha.Analytics;

namespace FurinaChronicle.Presentation.Gacha;

// Pure presentation state. The analytics service owns ordering, pity intervals and UP classification.
public sealed class GachaOverviewCard : INotifyPropertyChanged
{
    private const int AccountBatchSize = 48;
    private const int ArchiveBatchSize = 12;
    private readonly IReadOnlyList<GachaReadOnlyRow> normalHistory;
    private readonly IReadOnlyList<GachaReadOnlyRow> limitedHistory;
    private readonly int batchSize;
    private int visibleCount;
    private bool truePulls;
    private bool listMode;

    public GachaOverviewCard(
        GachaPoolStatistics statistics,
        bool archiveMode,
        Func<string?, string?> cachedIconPath)
    {
        ToggleTruePullsCommand = new GachaActionCommand(ToggleTruePulls);
        ToggleLayoutCommand = new GachaActionCommand(ToggleLayout);
        LoadMoreCommand = new GachaActionCommand(LoadMore);
        Title = statistics.PoolName;
        IsArchiveMode = archiveMode;
        CanShowTruePulls = !archiveMode && statistics.PoolGroup == GachaPoolGroup.CharacterEvent;
        batchSize = archiveMode ? ArchiveBatchSize : AccountBatchSize;
        visibleCount = batchSize;
        if (statistics.Ode is { } ode)
        {
            highLabel = ode.TopRank == 4 ? "四星" : "五星";
            Statistics = OdeStatisticsText(statistics, ode, archiveMode);
            normalHistory = archiveMode
                ? statistics.ItemCounts.Where(item => item.RankType == ode.TopRank).Select(item =>
                    Row(item.ItemName, item.ItemId, item.IconUrl, "", item.Count.ToString(), cachedIconPath, ode.TopRank, GachaGame.GenshinBeyond)).ToArray()
                : ode.History.Select(item => Row(item.ItemName, item.ItemId, item.IconUrl, Pulls(item.Interval), null,
                    cachedIconPath, ode.TopRank, GachaGame.GenshinBeyond) with
                    { DetailText = Detail(item.Time, item.FromStart), IntervalPulls = item.Interval, IntervalMaximum = OdePoolStatistics.TopLimit }).ToArray();
            limitedHistory = [];
            return;
        }
        Statistics = $"总抽数 {statistics.TotalPulls}\n" +
            $"五星平均 {Average(statistics.AverageFiveStarPulls)} · 限定五星平均 {Average(statistics.AverageUpFiveStarPulls)}\n" +
            $"五星间隔 {statistics.MinimumFiveStarPulls?.ToString() ?? "未知"} ～ {statistics.MaximumFiveStarPulls?.ToString() ?? "未知"}\n" +
            $"五星 {statistics.FiveStarCount}（{statistics.FiveStarPercentage:0.0}%） · " +
            $"四星 {statistics.FourStarCount}（{statistics.FourStarPercentage:0.0}%） · " +
            $"三星 {statistics.ThreeStarCount}（{statistics.ThreeStarPercentage:0.0}%）\n" +
            (archiveMode ? string.Empty :
                $"距上个五星 {statistics.PullsSinceLastFiveStar?.ToString() ?? "未知"} 抽 · " +
                $"四星 {statistics.PullsSinceLastFourStar?.ToString() ?? "未知"} 抽\n") +
            $"{Date(statistics.StartTime)} ～ {Date(statistics.EndTime)}";
        int ordinaryScale = statistics.PoolGroup == GachaPoolGroup.WeaponEvent ? 80 : 90;
        normalHistory = archiveMode
            ? statistics.ItemCounts.Where(item => item.RankType == 5).Select(item =>
                Row(item.ItemName, item.ItemId, item.IconUrl, "", item.Count.ToString(), cachedIconPath)).ToArray()
            : statistics.FiveStarHistory.Select(item =>
                Row(item.ItemName, item.ItemId, item.IconUrl, Pulls(item.Pulls), null, cachedIconPath)
                    with { DetailText = Detail(item.Time, item.FromStart), IntervalPulls = item.Pulls, IntervalMaximum = ordinaryScale }).ToArray();
        limitedHistory = !CanShowTruePulls ? [] : statistics.LimitedFiveStarHistory.Select(item =>
            Row(item.ItemName, item.ItemId, item.IconUrl, Pulls(item.PullsSincePreviousLimitedFiveStar), null, cachedIconPath)
                with { DetailText = Detail(item.Time, item.FromStart), IntervalPulls = item.PullsSincePreviousLimitedFiveStar, IntervalMaximum = 180 }).ToArray();
    }

    public string Title { get; }
    public string Statistics { get; }
    public bool IsArchiveMode { get; }
    public bool CanShowTruePulls { get; }
    public bool CanChangeLayout => !IsArchiveMode;
    public bool IsListMode => listMode;
    public bool IsGridMode => !listMode;
    public string LayoutToggleText => highLabel + (listMode ? "图标" : "列表");
    public string TruePullsToggleText => truePulls ? "显示普通抽数" : "显示真实抽数";
    public IReadOnlyList<GachaReadOnlyRow> VisibleItems => History.Take(visibleCount).ToArray();
    public bool CanLoadMore => visibleCount < History.Count;
    public string LoadMoreText => $"加载更多（{Math.Min(visibleCount, History.Count)} / {History.Count}）";
    public string HistoryLabel => IsArchiveMode ? highLabel + "物品数量" : truePulls ? "限定五星历史" : highLabel + "历史";
    private readonly string highLabel = "五星";
    public string IntervalNote => IsArchiveMode ? "" : "首段从首条记录起算，未计入间隔统计。";

    private IReadOnlyList<GachaReadOnlyRow> History => truePulls ? limitedHistory : normalHistory;

    public System.Windows.Input.ICommand ToggleTruePullsCommand { get; }
    public System.Windows.Input.ICommand ToggleLayoutCommand { get; }
    public System.Windows.Input.ICommand LoadMoreCommand { get; }
    private double viewportHeight = double.NaN;
    public double ViewportHeight => viewportHeight;
    public void SetViewportHeight(double height)
    {
        if (!double.IsFinite(height) || height <= 0 || height == viewportHeight) return;
        viewportHeight = height;
        PropertyChanged?.Invoke(this, new(nameof(ViewportHeight)));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void ToggleTruePulls()
    {
        if (!CanShowTruePulls) return;
        truePulls = !truePulls;
        visibleCount = batchSize;
        Refresh();
    }

    public void ToggleLayout()
    {
        if (!CanChangeLayout) return;
        listMode = !listMode;
        Refresh();
    }

    public void LoadMore()
    {
        visibleCount = Math.Min(History.Count, visibleCount + batchSize);
        Refresh();
    }

    private void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    private static GachaReadOnlyRow Row(
        string name, string? id, string? url, string pulls, string? count, Func<string?, string?> cachedPath,
        int rank = 5, GachaGame game = GachaGame.GenshinImpact) =>
        new("", name, $"{rank} 星", "", "", "", new(id, cachedPath(id), url) { Game = game })
        { Rarity = rank, Subtitle = pulls, CountText = count };

    private static string Detail(DateTimeOffset time, bool fromStart) =>
        time.ToString("yyyy-MM-dd HH:mm:ss zzz") + (fromStart ? " · 从首条记录起算" : "");

    public static string OdeStatisticsText(GachaPoolStatistics pool, OdePoolStatistics ode, bool archiveMode)
    {
        string high = ode.TopRank == 4 ? "四星" : "五星";
        string low = ode.TopRank == 4 ? "三星及以上" : "四星及以上";
        string Count(string label, int count) => $"{label} {count}（{100D * count / pool.TotalPulls:0.0}%）";
        string Progress(string label, int? since, int limit, int hits) => since is int n
            ? $"{label}已垫 {n} 抽 · 至多再 {limit - n} 抽\n"
            : hits == 0 ? $"本地 {pool.TotalPulls} 抽未出{label} · {limit} 抽保底\n"
            : $"{label}每 {limit} 抽保底 · 进度未知\n";
        string distribution = string.Join("\n", ode.TopRank == 4
            ? new[] { Count("四星", pool.FourStarCount), Count("三星", pool.ThreeStarCount), Count("二星", ode.TwoStarCount) }
            : new[] { Count("五星", pool.FiveStarCount), Count("四星", pool.FourStarCount), Count("三星", pool.ThreeStarCount) });
        string intervals = ode.Average is double average
            ? $" · {high}平均 {Average(average)}\n{high}间隔 {ode.Minimum} ～ {ode.Maximum}"
            : $" · 暂无可统计的{high}间隔";
        int secondaryHits = ode.TopRank == 4 ? pool.ThreeStarCount : pool.FourStarCount;
        return $"总抽数 {pool.TotalPulls}{intervals}\n{distribution}\n" +
            (archiveMode ? "" : Progress(high, ode.SinceTop, OdePoolStatistics.TopLimit, ode.History.Count) +
                Progress(low, ode.SinceSecondary, ode.SecondaryLimit, ode.History.Count + secondaryHits)) +
            $"{Date(pool.StartTime)} ～ {Date(pool.EndTime)}";
    }

    private static string Pulls(int? count) => count is int known ? $"{known} 抽" : "间隔未知";
    private static string Average(double? value) => value?.ToString("0.0") ?? "未知";
    private static string Date(DateTimeOffset? value) => value?.ToString("yyyy-MM-dd") ?? "未知";
}
