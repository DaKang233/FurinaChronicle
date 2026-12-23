// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Gacha.Metadata;
using FurinaChronicle.Services.Gacha.Analytics;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Gacha;

public sealed class GachaHistoryCard : INotifyPropertyChanged
{
    private const int BatchSize = 48;
    private readonly IReadOnlyList<GachaReadOnlyRow> items;
    private int visibleCount = BatchSize;

    private readonly GachaGame game;
    private readonly GachaDisplayNames? names;
    public GachaHistoryCard(GachaHistoryPeriod period, Func<string?, string?> cachedIconPath,
        GachaDisplayNames? names = null)
    {
        this.names = names;
        game = GachaGame.GenshinBeyond;
        LoadMoreCommand = new GachaActionCommand(LoadMore);
        Id = $"ugc:{period.PoolGroup}:{period.ScheduleId}";
        Title = GachaPoolLabels.DisplayName(period.PoolGroup);
        Version = AppLanguage.Format($"Schedule {period.ScheduleId}");
        ShortPeriod = AppLanguage.Format($"Records from {period.StartTime:yyyy.MM.dd} to {period.EndTime:yyyy.MM.dd}");
        Period = AppLanguage.Format($"Local records: {period.StartTime:yyyy-MM-dd HH:mm zzz} – {period.EndTime:yyyy-MM-dd HH:mm zzz}");
        Total = AppLanguage.Format($"{period.TotalPulls} pulls");
        Metadata = AppLanguage.Format($"Grouped by the original schedule {period.ScheduleId}");
        Banners = [];
        FeaturedItems = [];
        items = period.Items.Select(item =>
            Item(item.ItemName, item.ItemId, item.IconUrl, item.RankType, item.Count, cachedIconPath)).ToArray();
        ItemsText = string.Join(Environment.NewLine, items.Select(item => $"{item.Name} × {item.CountText}"));
    }

    public GachaHistoryCard(
        GachaEventPeriod period,
        GachaHistoryPeriod? history,
        Func<string?, string?> cachedIconPath,
        GachaDisplayNames? names = null)
    {
        this.names = names;
        LoadMoreCommand = new GachaActionCommand(LoadMore);
        game = period.Game;
        Id = period.Id;
        Version = $"v{period.Version}";
        Title = string.Join(" / ", period.Banners.Select(banner => banner.Name));
        ShortPeriod = $"{period.StartsAt:yyyy.MM.dd} ～ {period.EndsAt:yyyy.MM.dd}";
        Period = $"{period.StartsAt:yyyy-MM-dd HH:mm zzz} ～ {period.EndsAt:yyyy-MM-dd HH:mm zzz}";
        Total = AppLanguage.Format($"{history?.TotalPulls ?? 0} pulls");
        Metadata = AppLanguage.Format($"Metadata: {period.Source} · {period.SourceRevision}") +
            (history?.MatchQuality == GachaEventMatchQuality.RegionUnverified ? AppLanguage.Text(" · Server unverified") : string.Empty);
        Banners = period.Banners.Select(banner =>
            new GachaHistoryBannerVisual(banner.Name, banner.Id, banner.ImageUrl, banner.BackupImageUrl) { Game = game }).ToArray();
        IReadOnlyList<GachaHistoryItem> obtained = history?.Items ?? [];
        items = obtained.Select(item =>
            Item(item.ItemName, item.ItemId, item.IconUrl, item.RankType, item.Count, cachedIconPath)).ToArray();
        FeaturedItems = period.Banners.SelectMany(banner => Featured(banner))
            .DistinctBy(item => item.ItemId ?? item.Name, StringComparer.Ordinal)
            .Select(item =>
            {
                GachaHistoryItem[] matches = obtained.Where(record =>
                    item.ItemId is not null && record.ItemId is not null
                        ? item.ItemId == record.ItemId
                        : !string.IsNullOrWhiteSpace(item.Name) && item.Name == record.ItemName).ToArray();
                string name = string.IsNullOrWhiteSpace(item.Name)
                    ? matches.FirstOrDefault()?.ItemName ?? item.ItemId ?? AppLanguage.Text("Unknown item")
                    : item.Name;
                return Item(name, item.ItemId, item.ImageUrl ?? matches.FirstOrDefault()?.IconUrl,
                    item.RankType, matches.Sum(record => record.Count), cachedIconPath);
            }).ToArray();
        ItemsText = items.Count == 0 ? AppLanguage.Text("No recorded pulls for this banner.") :
            string.Join(Environment.NewLine, items.Select(item => $"{item.Name} × {item.CountText}"));
    }

    public string Id { get; }
    public string Version { get; }
    public string Title { get; }
    public string Period { get; }
    public string ShortPeriod { get; }
    public string Total { get; }
    public string Metadata { get; }
    public string ItemsText { get; }
    public IReadOnlyList<GachaHistoryBannerVisual> Banners { get; }
    public IReadOnlyList<GachaReadOnlyRow> FeaturedItems { get; }
    public IReadOnlyList<GachaReadOnlyRow> VisibleItems => items.Take(visibleCount).ToArray();
    public bool CanLoadMore => visibleCount < items.Count;
    public string LoadMoreText => AppLanguage.Format($"Load more items ({Math.Min(visibleCount, items.Count)} / {items.Count})");

    public System.Windows.Input.ICommand LoadMoreCommand { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void LoadMore()
    {
        visibleCount = Math.Min(items.Count, visibleCount + BatchSize);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    private static IEnumerable<GachaEventFeaturedItem> Featured(GachaEventBanner banner) =>
        banner.FeaturedItems.Count > 0 ? banner.FeaturedItems :
        banner.UpFiveStarItemIds.Select(id => new GachaEventFeaturedItem(id, "", 5, null))
            .Concat(banner.UpFourStarItemIds.Select(id => new GachaEventFeaturedItem(id, "", 4, null)));

    private GachaReadOnlyRow Item(
        string name, string? id, string? url, int? rank, int count, Func<string?, string?> cachedPath) =>
        new("", names?.Resolve(game, id, name) ?? name, rank is int rarity ? AppLanguage.Format($"{rarity}-star") : "",
            "", "", "", new(id, cachedPath(id), url) { Game = game })
        { Rarity = rank, CountText = count.ToString(), Subtitle = string.Empty };
}
