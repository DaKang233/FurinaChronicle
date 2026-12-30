// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Services.Gacha.Analytics;

using FurinaChronicle.Presentation.Localization;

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
        Func<string?, string?> cachedIconPath,
        GachaDisplayNames? names = null)
    {
        ToggleTruePullsCommand = new GachaActionCommand(ToggleTruePulls);
        ToggleLayoutCommand = new GachaActionCommand(ToggleLayout);
        LoadMoreCommand = new GachaActionCommand(LoadMore);
        Title = GachaPoolLabels.DisplayName(statistics.PoolGroup);
        IsArchiveMode = archiveMode;
        CanShowTruePulls = !archiveMode && statistics.PoolGroup == GachaPoolGroup.CharacterEvent;
        batchSize = archiveMode ? ArchiveBatchSize : AccountBatchSize;
        visibleCount = batchSize;
        GachaReadOnlyRow Row(
            string name, string? id, string? url, string pulls, string? count,
            int rank = 5, GachaGame game = GachaGame.GenshinImpact) =>
            new("", names?.Resolve(game, id, name) ?? name, AppLanguage.Format($"{rank}-star"), "", "", "",
                new(id, cachedIconPath(id), url) { Game = game })
            { Rarity = rank, Subtitle = pulls, CountText = count };

        if (statistics.Ode is { } ode)
        {
            highLabel = ode.TopRank == 4 ? AppLanguage.Text("4-star") : AppLanguage.Text("5-star");
            Statistics = OdeStatisticsText(statistics, ode, archiveMode);
            normalHistory = archiveMode
                ? statistics.ItemCounts.Where(item => item.RankType == ode.TopRank).Select(item =>
                    Row(item.ItemName, item.ItemId, item.IconUrl, "", item.Count.ToString(), ode.TopRank, GachaGame.GenshinBeyond)).ToArray()
                : ode.History.Select(item => Row(item.ItemName, item.ItemId, item.IconUrl, Pulls(item.Interval), null,
                    ode.TopRank, GachaGame.GenshinBeyond) with
                    { DetailText = Detail(item.Time, item.FromStart), IntervalPulls = item.Interval, IntervalMaximum = OdePoolStatistics.TopLimit, FromStart = item.FromStart }).ToArray();
            limitedHistory = [];
            return;
        }
        Statistics = AppLanguage.Format($"Total pulls: {statistics.TotalPulls}\n") +
            AppLanguage.Format($"Average 5-star interval: {Average(statistics.AverageFiveStarPulls)} · Featured 5-star: {Average(statistics.AverageUpFiveStarPulls)}\n") +
            AppLanguage.Format($"5-star interval range: {statistics.MinimumFiveStarPulls?.ToString() ?? AppLanguage.Text("Unknown")} – {statistics.MaximumFiveStarPulls?.ToString() ?? AppLanguage.Text("Unknown")}\n") +
            AppLanguage.Format($"5-star: {statistics.FiveStarCount} ({statistics.FiveStarPercentage:0.0}%) · ") +
            AppLanguage.Format($"4-star: {statistics.FourStarCount} ({statistics.FourStarPercentage:0.0}%) · ") +
            AppLanguage.Format($"3-star: {statistics.ThreeStarCount} ({statistics.ThreeStarPercentage:0.0}%)\n") +
            (archiveMode ? string.Empty :
                AppLanguage.Format($"Pulls since 5-star: {statistics.PullsSinceLastFiveStar?.ToString() ?? AppLanguage.Text("Unknown")} · Since 4-star: {statistics.PullsSinceLastFourStar?.ToString() ?? AppLanguage.Text("Unknown")}\n")) +
            $"{Date(statistics.StartTime)} ～ {Date(statistics.EndTime)}";
        int ordinaryScale = statistics.PoolGroup == GachaPoolGroup.WeaponEvent ? 80 : 90;
        normalHistory = archiveMode
            ? statistics.ItemCounts.Where(item => item.RankType == 5).Select(item =>
                Row(item.ItemName, item.ItemId, item.IconUrl, "", item.Count.ToString())).ToArray()
            : statistics.FiveStarHistory.Select(item =>
                Row(item.ItemName, item.ItemId, item.IconUrl, Pulls(item.Pulls), null)
                    with { DetailText = Detail(item.Time, item.FromStart), IntervalPulls = item.Pulls, IntervalMaximum = ordinaryScale, FromStart = item.FromStart }).ToArray();
        limitedHistory = !CanShowTruePulls ? [] : statistics.LimitedFiveStarHistory.Select(item =>
            Row(item.ItemName, item.ItemId, item.IconUrl, Pulls(item.PullsSincePreviousLimitedFiveStar), null)
                with { DetailText = Detail(item.Time, item.FromStart), IntervalPulls = item.PullsSincePreviousLimitedFiveStar, IntervalMaximum = 180, FromStart = item.FromStart }).ToArray();
    }

    public string Title { get; }
    public string Statistics { get; }
    public bool IsArchiveMode { get; }
    public bool CanShowTruePulls { get; }
    public bool IsShowingTruePulls => truePulls;
    public bool CanChangeLayout => !IsArchiveMode;
    public bool IsListMode => listMode;
    public bool IsGridMode => !listMode;
    public string LayoutToggleText => listMode ? AppLanguage.Format($"{highLabel} icons") : AppLanguage.Format($"{highLabel} list");
    public string TruePullsToggleText => truePulls ? AppLanguage.Text("Show recorded pulls") : AppLanguage.Text("Show adjusted pulls");
    public IReadOnlyList<GachaReadOnlyRow> VisibleItems => History.Take(visibleCount).ToArray();
    public bool CanLoadMore => visibleCount < History.Count;
    public string LoadMoreText => AppLanguage.Format($"Load more ({Math.Min(visibleCount, History.Count)} / {History.Count})");
    public string HistoryLabel => IsArchiveMode ? AppLanguage.Format($"{highLabel} item counts") : truePulls ? AppLanguage.Text("Featured 5-star history") : AppLanguage.Format($"{highLabel} history");
    private readonly string highLabel = AppLanguage.Text("5-star");
    public string IntervalNote => IsArchiveMode ? "" : AppLanguage.Text("The first interval starts with the first saved record and is excluded from interval statistics.");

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

    private static string Detail(DateTimeOffset time, bool fromStart) =>
        time.ToString("yyyy-MM-dd HH:mm:ss zzz") + (fromStart ? AppLanguage.Text(" · From the first saved record") : "");

    public static string OdeStatisticsText(GachaPoolStatistics pool, OdePoolStatistics ode, bool archiveMode)
    {
        string high = ode.TopRank == 4 ? AppLanguage.Text("4-star") : AppLanguage.Text("5-star");
        string low = ode.TopRank == 4 ? AppLanguage.Text("3-star or higher") : AppLanguage.Text("4-star or higher");
        string Count(string label, int count) => $"{label} {count}（{100D * count / pool.TotalPulls:0.0}%）";
        string Progress(string label, int? since, int limit, int hits) => since is int n
            ? AppLanguage.Format($"{label}: {n} pulls toward pity · At most {limit - n} to go\n")
            : hits == 0 ? AppLanguage.Format($"No {label} item in {pool.TotalPulls} recorded pulls · Pity at {limit}\n")
            : AppLanguage.Format($"{label} pity at {limit} pulls · Progress unknown\n");
        string distribution = string.Join("\n", ode.TopRank == 4
            ? new[] { Count(AppLanguage.Text("4-star"), pool.FourStarCount), Count(AppLanguage.Text("3-star"), pool.ThreeStarCount), Count(AppLanguage.Text("2-star"), ode.TwoStarCount) }
            : new[] { Count(AppLanguage.Text("5-star"), pool.FiveStarCount), Count(AppLanguage.Text("4-star"), pool.FourStarCount), Count(AppLanguage.Text("3-star"), pool.ThreeStarCount) });
        string intervals = ode.Average is double average
            ? AppLanguage.Format($" · {high} average: {Average(average)}\n{high} range: {ode.Minimum} – {ode.Maximum}")
            : AppLanguage.Format($" · No {high} intervals to analyze");
        int secondaryHits = ode.TopRank == 4 ? pool.ThreeStarCount : pool.FourStarCount;
        return AppLanguage.Format($"Total pulls: {pool.TotalPulls}{intervals}\n{distribution}\n") +
            (archiveMode ? "" : Progress(high, ode.SinceTop, OdePoolStatistics.TopLimit, ode.History.Count) +
                Progress(low, ode.SinceSecondary, ode.SecondaryLimit, ode.History.Count + secondaryHits)) +
            $"{Date(pool.StartTime)} ～ {Date(pool.EndTime)}";
    }

    private static string Pulls(int? count) => count is int known ? AppLanguage.Format($"{known} pulls") : AppLanguage.Text("Unknown interval");
    private static string Average(double? value) => value?.ToString("0.0") ?? AppLanguage.Text("Unknown");
    private static string Date(DateTimeOffset? value) => value?.ToString("yyyy-MM-dd") ?? AppLanguage.Text("Unknown");
}
