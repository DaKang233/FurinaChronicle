// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Services.Gacha.Analytics;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Gacha;

// Presentation of acquisition history only. Counts and item identity remain analytics results.
public sealed class GachaItemCard : INotifyPropertyChanged
{
    private const int TimeBatchSize = 50;
    private readonly IReadOnlyList<DateTimeOffset> acquisitionTimes;
    private bool timesExpanded;
    private int visibleTimes = TimeBatchSize;

    public GachaItemCard(GachaItemStatistics item, bool archiveMode, Func<string?, string?> cachedIconPath,
        GachaGame game = GachaGame.GenshinImpact, GachaDisplayNames? names = null)
    {
        LoadMoreTimesCommand = new GachaActionCommand(LoadMoreTimes);
        IsArchiveMode = archiveMode;
        Rank = item.RankType;
        acquisitionTimes = item.AcquisitionTimes.OrderByDescending(time => time).ToArray();
        timesExpanded = !archiveMode && Rank == 5;
        Icon = new("", names?.Resolve(game, item.ItemId, item.ItemName) ?? item.ItemName,
            item.RankType is int rank ? AppLanguage.Format($"{rank}-star") : AppLanguage.Text("Unknown rarity"),
            "", "", "", new(item.ItemId, cachedIconPath(item.ItemId), item.IconUrl) { Game = game })
        {
            Rarity = item.RankType,
            CountText = item.Count.ToString(),
            Subtitle = "",
            ItemType = GachaDisplayNames.ItemType(item.ItemType),
        };
    }

    public bool IsArchiveMode { get; }
    public int? Rank { get; }
    public GachaReadOnlyRow Icon { get; }
    public bool CanExpandTimes => !IsArchiveMode && Rank == 4 && acquisitionTimes.Count > 0;
    public bool IsTimesVisible => timesExpanded && acquisitionTimes.Count > 0;
    public bool CanLoadMoreTimes => IsTimesVisible && visibleTimes < acquisitionTimes.Count;
    public string ToggleTimesText => timesExpanded ? AppLanguage.Text("Hide 4-star acquisition times") : AppLanguage.Text("Show 4-star acquisition times");
    public string TimesText => !IsTimesVisible ? "" :
        string.Join("\n", acquisitionTimes.Take(visibleTimes).Select(time => time.ToString("yyyy-MM-dd HH:mm:ss zzz")));
    public string TimeCountText => IsTimesVisible
        ? AppLanguage.Format($"Recorded gacha pulls · Showing {Math.Min(visibleTimes, acquisitionTimes.Count)} / {acquisitionTimes.Count} acquisitions") : "";

    public System.Windows.Input.ICommand LoadMoreTimesCommand { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void ToggleTimes()
    {
        if (!CanExpandTimes) return;
        timesExpanded = !timesExpanded;
        visibleTimes = TimeBatchSize;
        Refresh();
    }

    public void OpenDetails()
    {
        timesExpanded = true;
        visibleTimes = TimeBatchSize;
        Refresh();
    }

    public void LoadMoreTimes()
    {
        if (!CanLoadMoreTimes) return;
        visibleTimes = Math.Min(acquisitionTimes.Count, visibleTimes + TimeBatchSize);
        Refresh();
    }

    private void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

public sealed record GachaItemGroup(string Title, IReadOnlyList<GachaReadOnlyRow> Items)
{
    public static IReadOnlyList<GachaItemGroup> Build(IReadOnlyList<GachaReadOnlyRow> rows) =>
        rows.GroupBy(row => row.Rarity).OrderByDescending(group => group.Key ?? -1)
            .Select(group => new GachaItemGroup(group.Key switch
            {
                5 => AppLanguage.Text("5-star"), 4 => AppLanguage.Text("4-star"), 3 => AppLanguage.Text("3-star"), 2 => AppLanguage.Text("2-star"), null => AppLanguage.Text("Unknown rarity"), _ => AppLanguage.Format($"{group.Key}-star"),
            }, group.ToArray())).ToArray();
}
