// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Gacha.Metadata;
using FurinaChronicle.Core.History;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.Gacha.Analytics;
using System.Collections.ObjectModel;

namespace FurinaChronicle.App.ViewModels;

public sealed class GachaAccountLabelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) =>
        value is GameAccount account ? ManagementTexts.AccountLabel(account) : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed partial class GachaAccountFilterItem(GameAccount account)
    : ObservableObject
{
    public GameAccount Account { get; } = account;

    public string DisplayName => ManagementTexts.AccountLabel(Account);

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = true;
}

public sealed record PoolFilterOption(
    GachaPoolGroup? Value,
    string Name);

public sealed record RankFilterOption(
    int? Value,
    string Name);

public sealed record GachaRecordAnalysisDisplayItem(
    Guid GameAccountId,
    string ExternalRecordId,
    GachaRecord Record,
    string Account,
    string Name,
    string Rank,
    string Time,
    string Pool,
    string ItemType)
{
    public static GachaRecordAnalysisDisplayItem FromDomain(
        GachaRecord record,
        IReadOnlyDictionary<Guid, GameAccount> accounts,
        GachaItemMetadata? metadata = null,
        GachaDisplayNames? names = null)
    {
        GachaRecordDisplayItem item = GachaRecordDisplayItem.FromDomain(record, names, metadata);
        string account = accounts.TryGetValue(record.GameAccountId, out GameAccount? value)
            ? ManagementTexts.AccountLabel(value)
            : record.GameAccountId.ToString("D");
        return new(
            record.GameAccountId,
            record.ExternalRecordId,
            record,
            account,
            item.Name,
            item.Rank,
            item.Time,
            record.ScheduleId is { } schedule ? AppLanguage.Format($"{item.Pool} · Season {schedule}") : item.Pool,
            item.ItemType);
    }
}

public sealed record GachaOperationHistoryDisplayItem(
    OperationHistoryItem Item,
    string Operation,
    string CommittedAt,
    string Summary,
    string Affected,
    string UndoState,
    string ArchiveScope)
{
    public bool IsUndoEligible => Item.IsUndoEligible;

    public static GachaOperationHistoryDisplayItem FromDomain(
        OperationHistoryItem item) =>
        new(
            item,
            item.OperationKind switch
            {
                DataChangeOperationKind.Import => AppLanguage.Text("Import"),
                DataChangeOperationKind.Refresh => AppLanguage.Text("Refresh"),
                DataChangeOperationKind.Correction => AppLanguage.Text("Manual correction"),
                DataChangeOperationKind.Delete => AppLanguage.Text("Delete"),
                DataChangeOperationKind.Undo => AppLanguage.Text("Undo"),
                DataChangeOperationKind.IrreversibleDelete => AppLanguage.Text("Delete permanently"),
                _ => item.OperationKind.ToString()
            },
            item.CommittedAt.ToString("yyyy-MM-dd HH:mm:ss zzz"),
            item.Summary,
            AppLanguage.Format($"{item.AffectedRecordCount} records"),
            item.IsUndoEligible
                ? AppLanguage.Text("Undo available")
                : GetUndoReason(item.IneligibilityReason),
            item.ArchiveIds.Count <= 1
                ? AppLanguage.Text("Current archive")
                : AppLanguage.Format($"Across {item.ArchiveIds.Count} archives"));

    private static string GetUndoReason(UndoIneligibilityReason reason) =>
        reason switch
        {
            UndoIneligibilityReason.Disabled => AppLanguage.Text("Undo disabled"),
            UndoIneligibilityReason.CapacityEvicted => AppLanguage.Text("Undo history cleared"),
            UndoIneligibilityReason.AlreadyUndone => AppLanguage.Text("Undone"),
            UndoIneligibilityReason.Conflict => AppLanguage.Text("Record state changed"),
            UndoIneligibilityReason.IrreversibleDeletion => AppLanguage.Text("Permanent operation"),
            UndoIneligibilityReason.MissingMaterial => AppLanguage.Text("Undo data missing"),
            UndoIneligibilityReason.InverseOperation => AppLanguage.Text("Undo cannot be undone"),
            _ => AppLanguage.Text("Cannot undo")
        };
}

public sealed record GachaRevisionDisplayItem(
    GachaRevisionItem Item,
    string Record,
    string Change,
    string Before,
    string After,
    string CreatedAt)
{
    public static GachaRevisionDisplayItem FromDomain(
        GachaRevisionItem item) =>
        new(
            item,
            item.Reference.ExternalRecordId,
            item.ChangeKind switch
            {
                EntityChangeKind.Insert => AppLanguage.Text("Added"),
                EntityChangeKind.Update => AppLanguage.Text("Updated"),
                EntityChangeKind.Delete => AppLanguage.Text("Delete"),
                _ => item.ChangeKind.ToString()
            },
            Format(item.Before, item.BeforeVersion),
            Format(item.After, item.AfterVersion),
            item.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss zzz"));

    private static string Format(GachaRecord? record, FactVersion? version)
    {
        if (record is null)
        {
            return AppLanguage.Text("None");
        }
        return AppLanguage.Format($"v{version?.Value}: {record.ItemName ?? record.ItemId ?? AppLanguage.Text("Unknown item")}") +
            AppLanguage.Format($" / {record.RankType?.ToString() ?? "?"} stars") +
            $" / {record.Time:yyyy-MM-dd HH:mm:ss zzz}" +
            AppLanguage.Format($" / Source {record.Provenance.Origin}");
    }
}

public sealed record FiveStarGachaDisplayItem(
    string ItemName,
    ImageSource? IconUrl,
    string Pulls,
    string Time,
    string Account,
    int RankType = 5);

public sealed record GachaPoolItemCountDisplayItem(
    string ItemName,
    ImageSource? IconUrl,
    int? RankType,
    string Rank,
    string Count);

public sealed partial class GachaPoolStatisticsDisplayItem(
    string PoolName,
    string Total,
    string Period,
    string AverageFiveStar,
    string AverageUp,
    string Extremes,
    string RankDistribution,
    string CurrentPity,
    IReadOnlyList<FiveStarGachaDisplayItem> FiveStarHistory,
    IReadOnlyList<FiveStarGachaDisplayItem> LimitedFiveStarHistory,
    bool canShowTruePulls,
    IReadOnlyList<GachaPoolItemCountDisplayItem> initialArchiveFiveStarItems,
    int archiveFiveStarItemCount,
    Func<int, int, Task<IReadOnlyList<GachaPoolItemCountDisplayItem>>>?
        loadArchiveFiveStarItems,
    string? odeStatistics = null,
    int topRank = 5)
    : ObservableObject
{
    private const int ArchiveFiveStarPageSize = 12;

    public string PoolName { get; } = PoolName;

    public string? OdeStatistics { get; } = odeStatistics;
    public bool IsOde => OdeStatistics is not null;
    public bool IsPrayer => !IsOde;

    public string Total { get; } = Total;

    public string Period { get; } = Period;

    public string AverageFiveStar { get; } = AverageFiveStar;

    public string AverageUp { get; } = AverageUp;

    public string Extremes { get; } = Extremes;

    public string RankDistribution { get; } = RankDistribution;

    public string CurrentPity { get; } = CurrentPity;

    private IReadOnlyList<FiveStarGachaDisplayItem> NormalFiveStarHistory { get; } =
        FiveStarHistory;

    private IReadOnlyList<FiveStarGachaDisplayItem> LimitedFiveStarHistory { get; } =
        LimitedFiveStarHistory;

    public IReadOnlyList<FiveStarGachaDisplayItem> FiveStarHistory =>
        IsShowingTruePulls
            ? LimitedFiveStarHistory
            : NormalFiveStarHistory;

    public bool CanShowTruePulls { get; } = canShowTruePulls;

    public string TruePullsToggleText =>
        IsShowingTruePulls ? AppLanguage.Text("Show normal pull counts") : AppLanguage.Text("Show actual pull counts");

    public ObservableCollection<GachaPoolItemCountDisplayItem>
        VisibleArchiveFiveStarItems { get; } =
        new(initialArchiveFiveStarItems);

    public bool CanLoadMoreArchiveFiveStars =>
        loadArchiveFiveStarItems is not null &&
        VisibleArchiveFiveStarItems.Count < archiveFiveStarItemCount;

    public bool IsNotLoadingArchiveFiveStars =>
        !IsLoadingArchiveFiveStars;

    public string LoadMoreArchiveFiveStarsText =>
        AppLanguage.Format($"Load more {topRank}-star items (") +
        AppLanguage.Format($"{VisibleArchiveFiveStarItems.Count} / {archiveFiveStarItemCount})");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatisticsToggleText))]
    public partial bool IsStatisticsExpanded { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FiveStarHistory))]
    [NotifyPropertyChangedFor(nameof(TruePullsToggleText))]
    public partial bool IsShowingTruePulls { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotLoadingArchiveFiveStars))]
    public partial bool IsLoadingArchiveFiveStars { get; set; }

    public bool HasArchiveFiveStarLoadError =>
        !string.IsNullOrWhiteSpace(ArchiveFiveStarLoadError);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasArchiveFiveStarLoadError))]
    public partial string? ArchiveFiveStarLoadError { get; set; }

    public string StatisticsToggleText =>
        IsStatisticsExpanded ? AppLanguage.Text("Hide statistics") : AppLanguage.Text("Show statistics");

    [RelayCommand]
    private void ToggleStatistics() =>
        IsStatisticsExpanded = !IsStatisticsExpanded;

    [RelayCommand]
    private void ToggleTruePulls()
    {
        if (CanShowTruePulls)
        {
            IsShowingTruePulls = !IsShowingTruePulls;
        }
    }

    [RelayCommand]
    private async Task LoadMoreArchiveFiveStarsAsync()
    {
        if (IsLoadingArchiveFiveStars ||
            !CanLoadMoreArchiveFiveStars ||
            loadArchiveFiveStarItems is null)
        {
            return;
        }

        IsLoadingArchiveFiveStars = true;
        ArchiveFiveStarLoadError = null;
        try
        {
            IReadOnlyList<GachaPoolItemCountDisplayItem> next =
                await loadArchiveFiveStarItems(
                    VisibleArchiveFiveStarItems.Count,
                    ArchiveFiveStarPageSize);
            foreach (GachaPoolItemCountDisplayItem item in next)
            {
                VisibleArchiveFiveStarItems.Add(item);
            }
            OnPropertyChanged(nameof(CanLoadMoreArchiveFiveStars));
            OnPropertyChanged(nameof(LoadMoreArchiveFiveStarsText));
        }
        catch (Exception exception)
        {
            ArchiveFiveStarLoadError = exception.Message;
        }
        finally
        {
            IsLoadingArchiveFiveStars = false;
        }
    }
}

public sealed record GachaHistoryBannerDisplayItem(
    string Name,
    string Type,
    ImageSource? BannerImage,
    string FeaturedItems)
{
    public bool HasBannerImage => BannerImage is not null;
}

public abstract partial class GachaItemArtwork(GachaImageReference image) : ObservableObject
{
    public GachaImageReference Image { get; } = image;

    [ObservableProperty]
    public partial ImageSource? Icon { get; set; }
}

public sealed class GachaHistoryItemDisplayItem(
    string name, GachaImageReference image, string count, int? rank) : GachaItemArtwork(image)
{
    public string ItemName { get; } = name;
    public string Count { get; } = count;
    public int? RankType { get; } = rank;
}

public sealed record GachaHistoryVersionOption(
    string Key,
    string DisplayName,
    DateTimeOffset StartsAt,
    IReadOnlyList<GachaEventPeriod> EventPeriods)
{
    public IReadOnlyList<GachaHistoryPeriod> Unmatched { get; init; } = [];
}

public sealed record GachaHistoryDisplayItem(
    string Key,
    string Version,
    string Title,
    string Period,
    string Pool,
    string Total,
    string Accounts,
    string ItemsText,
    IReadOnlyList<GachaHistoryItemDisplayItem> ItemIcons,
    IReadOnlyList<GachaHistoryItemDisplayItem> FeaturedItems,
    string MetadataNote,
    IReadOnlyList<GachaHistoryBannerDisplayItem> Banners)
{
    public ImageSource? PreviewBannerImage => Banners
        .FirstOrDefault(banner => banner.HasBannerImage)
        ?.BannerImage;

    public bool HasPreviewBannerImage => PreviewBannerImage is not null;

    public IReadOnlyList<GachaHistoryItemDisplayItem> FiveStarItems =>
        ItemIcons.Where(item => item.RankType == 5).ToArray();

    public IReadOnlyList<GachaHistoryItemDisplayItem> FourStarItems =>
        ItemIcons.Where(item => item.RankType == 4).ToArray();

    public IReadOnlyList<GachaHistoryItemDisplayItem> ThreeStarItems =>
        ItemIcons.Where(item => item.RankType == 3).ToArray();

    public bool HasFiveStarItems => FiveStarItems.Count > 0;

    public bool HasFourStarItems => FourStarItems.Count > 0;

    public bool HasThreeStarItems => ThreeStarItems.Count > 0;

    public bool HasObtainedItems =>
        HasFiveStarItems || HasFourStarItems || HasThreeStarItems;
}

public sealed partial class GachaItemStatisticsDisplayItem(
    GachaItemStatistics source,
    string? cachedIconPath)
    : ObservableObject
{
    public string ItemName => source.ItemName;

    public ImageSource? IconUrl { get; } = string.IsNullOrWhiteSpace(cachedIconPath)
        ? null
        : ImageSource.FromFile(cachedIconPath);

    public int? RankType => source.RankType;

    public string Rank => source.RankType is int rank ? AppLanguage.Format($"{rank} stars") : AppLanguage.Text("Unknown");

    public string Count => $"× {source.Count}";

    public bool CanShowTimes => source.RankType is 4 or 5;

    public bool CanExpandTimes => source.RankType is 4 or 5 && source.Count > 10;

    public bool IsTimesVisible => source.RankType == 5 ||
        source.RankType == 4 && (source.Count > 10 ? IsExpanded : true);

    public string Times => string.Join(
        Environment.NewLine,
        source.AcquisitionTimes.Select(
            time => time.ToString("yyyy-MM-dd HH:mm:ss")));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTimesVisible))]
    public partial bool IsExpanded { get; set; }
}

public sealed record GachaItemGridDisplayRow(
    string? GroupName,
    IReadOnlyList<GachaItemStatisticsDisplayItem> Items)
{
    public bool IsHeader => GroupName is not null;

    public bool IsItemRow => GroupName is null;
}
