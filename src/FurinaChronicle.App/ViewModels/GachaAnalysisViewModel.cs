// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Gacha.Metadata;
using FurinaChronicle.Core.History;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Gacha.Abstractions;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Analytics;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.Gacha.Metadata;
using System.Collections.ObjectModel;

namespace FurinaChronicle.App.ViewModels;

public enum GachaAnalysisSection
{
    Overview,
    Details,
    History,
    Calendar,
    Items
}

public partial class GachaAnalysisViewModel(
    BuildGachaAnalytics buildGachaAnalytics,
    GetGachaRecordPage getGachaRecordPage,
    IGachaItemIconCache iconCache,
    IGachaItemMetadataProvider itemMetadataProvider,
    IGachaEventCatalog eventCatalog,
    IGachaBannerImageCache bannerImageCache,
    PreloadGachaBannerImages preloadGachaBannerImages,
    ManageGachaHistory manageGachaHistory)
    : ObservableObject
{
    private const int ArchiveOverviewInitialFiveStarItemCount = 12;

    private PlayerArchive? archive;
    private GameAccount? selectedAccount;
    private IReadOnlyList<GameAccount> accounts = [];
    private IReadOnlyDictionary<string, GachaHistoryPeriod>
        historyPeriodsByEventId =
        new Dictionary<string, GachaHistoryPeriod>(StringComparer.Ordinal);
    private readonly HashSet<GachaGame> automaticBannerCacheStarted = [];
    private int historySelectionRevision;

    public ObservableCollection<GachaAccountFilterItem> AccountFilters { get; } = [];
    [ObservableProperty]
    public partial IReadOnlyList<GachaPoolStatisticsDisplayItem> PoolCards { get; set; } = [];
    public ObservableCollection<GachaRecordAnalysisDisplayItem> DetailRecords { get; } = [];
    public ObservableCollection<GachaHistoryDisplayItem> HistoryItems { get; } = [];
    public ObservableCollection<GachaHistoryVersionOption> HistoryVersions { get; } = [];
    [ObservableProperty]
    public partial IReadOnlyList<GachaCalendarDay> CalendarDays { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<GachaItemStatisticsDisplayItem> ItemStatistics { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<GachaItemGridDisplayRow> ItemGridRows { get; set; } = [];

    public GachaSystem ActiveSystem { get; private set; }
    public int SystemIndex => IsOde ? 1 : 0;
    public bool IsOde => ActiveSystem == GachaSystem.Ode;
    public string HistoryHint => IsOde
        ? "按活动查看套装与获取数量。未匹配公告的记录按原始期次列出。"
        : "按版本浏览独立卡池，侧栏显示 UP 物品及已抽取数量。";
    public string MobileHistoryHint => IsOde ? HistoryHint : "点击卡池条目进入详情。";
    private GachaGame MetadataGame => IsOde ? GachaGame.GenshinBeyond : GachaGame.GenshinImpact;

    public void SetSystem(GachaSystem system)
    {
        if (ActiveSystem == system) return;
        ActiveSystem = system;
        ClearResults();
        BannerCacheStatus = null;
        PoolFilters = CreatePoolFilters(system);
        RankFilters = CreateRankFilters(system);
        OnPropertyChanged(nameof(SystemIndex));
        OnPropertyChanged(nameof(IsOde));
        OnPropertyChanged(nameof(HistoryHint));
        OnPropertyChanged(nameof(MobileHistoryHint));
        OnPropertyChanged(nameof(PoolFilters));
        OnPropertyChanged(nameof(RankFilters));
        SelectedPoolFilter = PoolFilters[0];
        SelectedRankFilter = RankFilters[0];
    }

    public IReadOnlyList<PoolFilterOption> PoolFilters { get; private set; } = CreatePoolFilters(GachaSystem.Prayer);
    public IReadOnlyList<RankFilterOption> RankFilters { get; private set; } = CreateRankFilters(GachaSystem.Prayer);

    private static IReadOnlyList<PoolFilterOption> CreatePoolFilters(GachaSystem system) =>
    [
        new(null, "全部卡池"),
        .. Enum.GetValues<GachaPoolGroup>()
            .Where(group => (group is GachaPoolGroup.StandardOde or GachaPoolGroup.EventOde)
                == (system == GachaSystem.Ode))
            .Select(group => new PoolFilterOption(
                group,
                GachaPoolGroupResolver.GetDisplayName(group)))
    ];

    private static IReadOnlyList<RankFilterOption> CreateRankFilters(GachaSystem system) =>
    [
        new(null, "全部星级"),
        new(5, "五星"),
        new(4, "四星"),
        new(3, "三星"),
        .. system == GachaSystem.Ode ? new[] { new RankFilterOption(2, "二星") } : Array.Empty<RankFilterOption>()
    ];

    public IReadOnlyList<int> DetailPageSizeOptions { get; } =
        [25, 50, 100, 200];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    [NotifyPropertyChangedFor(nameof(CanManageBannerCache))]
    public partial bool IsBusy { get; set; }

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOverviewVisible))]
    [NotifyPropertyChangedFor(nameof(IsDetailsVisible))]
    [NotifyPropertyChangedFor(nameof(IsHistoryVisible))]
    [NotifyPropertyChangedFor(nameof(IsCalendarVisible))]
    [NotifyPropertyChangedFor(nameof(IsItemsVisible))]
    public partial GachaAnalysisSection CurrentSection { get; set; } =
        GachaAnalysisSection.Overview;

    public bool IsOverviewVisible => CurrentSection == GachaAnalysisSection.Overview;
    public bool IsDetailsVisible => CurrentSection == GachaAnalysisSection.Details;
    public bool IsHistoryVisible => CurrentSection == GachaAnalysisSection.History;
    public bool IsCalendarVisible => CurrentSection == GachaAnalysisSection.Calendar;
    public bool IsItemsVisible => CurrentSection == GachaAnalysisSection.Items;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAccountMode))]
    public partial bool IsArchiveMode { get; set; }

    public bool IsAccountMode => !IsArchiveMode;

    [ObservableProperty]
    public partial string ScopeDescription { get; set; } = "尚未选择档案或账号";

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial GachaRecordAnalysisDisplayItem? SelectedDetailRecord { get; set; }

    [ObservableProperty]
    public partial string Summary { get; set; } = "暂无抽卡记录。";

    [ObservableProperty]
    public partial string? BannerCacheStatus { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanManageBannerCache))]
    public partial bool IsBannerCacheBusy { get; set; }

    public bool CanManageBannerCache => !IsBusy && !IsBannerCacheBusy;

    [ObservableProperty]
    public partial GachaHistoryVersionOption? SelectedHistoryVersion { get; set; }

    [ObservableProperty]
    public partial GachaHistoryDisplayItem? SelectedHistoryItem { get; set; }

    public bool HasNewerHistoryVersion =>
        GetSelectedHistoryVersionIndex() > 0;

    public bool HasOlderHistoryVersion
    {
        get
        {
            int index = GetSelectedHistoryVersionIndex();
            return index >= 0 && index < HistoryVersions.Count - 1;
        }
    }

    public string HistoryVersionSummary
    {
        get
        {
            int index = GetSelectedHistoryVersionIndex();
            return index < 0 || SelectedHistoryVersion is null
                ? "尚无版本"
                : $"{SelectedHistoryVersion.DisplayName} · " +
                    $"{index + 1} / {HistoryVersions.Count}";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHistoryTextMode))]
    public partial bool IsHistoryIconMode { get; set; } = true;

    public bool IsHistoryTextMode => !IsHistoryIconMode;

    [ObservableProperty]
    public partial PoolFilterOption? SelectedPoolFilter { get; set; } =
        new(null, "全部卡池");

    [ObservableProperty]
    public partial RankFilterOption? SelectedRankFilter { get; set; } =
        new(null, "全部星级");

    [ObservableProperty]
    public partial bool HasStartDate { get; set; }

    [ObservableProperty]
    public partial bool HasEndDate { get; set; }

    [ObservableProperty]
    public partial DateTime StartDate { get; set; } = DateTime.Today.AddMonths(-6);

    [ObservableProperty]
    public partial DateTime EndDate { get; set; } = DateTime.Today;

    [ObservableProperty]
    public partial bool IsNewestFirst { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailPageSummary))]
    public partial int DetailPageSize { get; set; } = 50;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoToPreviousDetailPage))]
    [NotifyPropertyChangedFor(nameof(CanGoToNextDetailPage))]
    [NotifyPropertyChangedFor(nameof(DetailPageSummary))]
    public partial int DetailPage { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoToPreviousDetailPage))]
    [NotifyPropertyChangedFor(nameof(CanGoToNextDetailPage))]
    [NotifyPropertyChangedFor(nameof(DetailPageSummary))]
    public partial int DetailTotalPages { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailPageSummary))]
    public partial int DetailTotalCount { get; set; }

    public string DetailPageSummary =>
        $"第 {DetailPage} / {DetailTotalPages} 页，共 {DetailTotalCount} 条，每页 {DetailPageSize} 条";

    public bool CanGoToPreviousDetailPage =>
        IsNotBusy && DetailPage > 1;

    public bool CanGoToNextDetailPage =>
        IsNotBusy && DetailPage < DetailTotalPages;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFiveStarListMode))]
    public partial bool IsFiveStarGridMode { get; set; } = true;

    public bool IsFiveStarListMode => !IsFiveStarGridMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsItemListMode))]
    public partial bool IsItemGridMode { get; set; } = true;

    public bool IsItemListMode => !IsItemGridMode;

    [RelayCommand]
    private void UseFiveStarGrid() => IsFiveStarGridMode = true;

    [RelayCommand]
    private void UseFiveStarList() => IsFiveStarGridMode = false;

    public async Task SetContextAsync(
        PlayerArchive? selectedArchive,
        IEnumerable<GameAccount> archiveAccounts,
        GameAccount? currentAccount)
    {
        ArgumentNullException.ThrowIfNull(archiveAccounts);
        Guid? previousArchiveId = archive?.Id;
        archive = selectedArchive;
        accounts = archiveAccounts.ToArray();
        selectedAccount = currentAccount;
        bool archiveChanged = previousArchiveId != archive?.Id;

        if (archiveChanged ||
            AccountFilters.Select(item => item.Account.Id)
                .Order()
                .SequenceEqual(accounts.Select(item => item.Id).Order()) is false)
        {
            AccountFilters.Clear();
            foreach (GameAccount account in accounts)
            {
                AccountFilters.Add(new GachaAccountFilterItem(account));
            }
        }

        await RefreshAsync();
    }

    public async Task SetArchiveModeAsync(bool archiveMode)
    {
        if (IsBusy || IsArchiveMode == archiveMode)
        {
            return;
        }

        ErrorMessage = null;
        try
        {
            ClearResults();
            IsArchiveMode = archiveMode;
            if (archiveMode)
            {
                foreach (GachaAccountFilterItem item in AccountFilters)
                {
                    item.IsSelected = true;
                }
                IsItemGridMode = true;
            }
            DetailPage = 1;
            await RefreshAsync();
        }
        catch (Exception exception)
        {
            // This method is called by an async void UI event. Do not let a
            // binding/handler exception escape into WinUI's dispatcher.
            ErrorMessage = exception.Message;
        }
    }

    [RelayCommand]
    private Task ShowAccountScopeAsync() => SetArchiveModeAsync(false);

    [RelayCommand]
    private Task ShowArchiveScopeAsync() => SetArchiveModeAsync(true);

    public void PrepareForSection(GachaAnalysisSection section)
    {
        if (section != GachaAnalysisSection.Details)
        {
            return;
        }

        SelectedPoolFilter ??= PoolFilters[0];
        SelectedRankFilter ??= RankFilters[0];
        if (!DetailPageSizeOptions.Contains(DetailPageSize))
        {
            DetailPageSize = 50;
        }
    }

    [RelayCommand]
    private Task ShowOverviewAsync() =>
        ShowSectionAsync(GachaAnalysisSection.Overview);

    [RelayCommand]
    private Task ShowDetailsAsync() =>
        ShowSectionAsync(GachaAnalysisSection.Details);

    [RelayCommand]
    private Task ShowHistoryAsync() =>
        ShowSectionAsync(GachaAnalysisSection.History);

    [RelayCommand]
    private Task ShowCalendarAsync() =>
        ShowSectionAsync(GachaAnalysisSection.Calendar);

    [RelayCommand]
    private Task ShowItemsAsync() =>
        ShowSectionAsync(GachaAnalysisSection.Items);

    [RelayCommand]
    private async Task ApplyScopeAsync()
    {
        DetailPage = 1;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ApplyDetailFiltersAsync()
    {
        DetailPage = 1;
        await LoadDetailAsync();
    }

    [RelayCommand]
    private async Task PreviousDetailPageAsync()
    {
        if (CanGoToPreviousDetailPage)
        {
            DetailPage--;
            await LoadDetailAsync();
        }
    }

    [RelayCommand]
    private async Task NextDetailPageAsync()
    {
        if (CanGoToNextDetailPage)
        {
            DetailPage++;
            await LoadDetailAsync();
        }
    }

    [RelayCommand]
    private void UseItemGrid() => IsItemGridMode = true;

    [RelayCommand]
    private void UseItemList() => IsItemGridMode = false;

    [RelayCommand]
    private async Task ClearIconCacheAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        bool cleared = false;
        try
        {
            await iconCache.ClearAsync();
            cleared = true;
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }

        if (cleared)
        {
            ClearResults();
            await RefreshAsync();
            if (ErrorMessage is null)
            {
                Summary = $"图标缓存已清除并重新加载。{Summary}";
            }
        }
    }

    [RelayCommand]
    private async Task PreloadGachaBannerImagesAsync()
    {
        if (IsBusy || IsBannerCacheBusy)
        {
            return;
        }

        await CacheAllGachaBannerImagesAsync();
        if (CurrentSection == GachaAnalysisSection.History)
        {
            await ReloadSelectedHistoryVersionAsync();
        }
    }

    private void StartAutomaticBannerCache()
    {
        if (IsBannerCacheBusy || !automaticBannerCacheStarted.Add(MetadataGame))
        {
            return;
        }

        _ = RunAutomaticBannerCacheAsync(MetadataGame);
    }

    private async Task RunAutomaticBannerCacheAsync(GachaGame game)
    {
        try
        {
            await CacheAllGachaBannerImagesAsync();
            if (MetadataGame != game)
            {
                if (CurrentSection == GachaAnalysisSection.History) StartAutomaticBannerCache();
                return;
            }
            if (CurrentSection == GachaAnalysisSection.History)
            {
                await ReloadSelectedHistoryVersionAsync();
            }
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
            BannerCacheStatus = "卡池图片自动缓存未完成。";
        }
    }

    private async Task CacheAllGachaBannerImagesAsync()
    {
        if (IsBannerCacheBusy)
        {
            return;
        }

        GachaGame game = MetadataGame;
        IsBannerCacheBusy = true;
        ErrorMessage = null;
        BannerCacheStatus = "正在缓存活动图片，完成前历史页仅显示文字……";
        try
        {
            GachaBannerImagePreloadResult result =
                await preloadGachaBannerImages.ExecuteAsync(
                    game);
            if (MetadataGame != game) return;
            BannerCacheStatus = result.Failed == 0
                ? $"卡池图片缓存完成：{result.Succeeded} / {result.Total}。"
                : $"卡池图片缓存完成：成功 {result.Succeeded}，" +
                    $"失败 {result.Failed}；" +
                    "失败图片不影响其他横幅。";
        }
        catch (Exception exception)
        {
            if (MetadataGame != game) return;
            ErrorMessage = exception.Message;
            BannerCacheStatus = "卡池图片缓存未完成。";
        }
        finally
        {
            IsBannerCacheBusy = false;
        }
    }

    [RelayCommand]
    private async Task ClearGachaBannerImagesAsync()
    {
        if (IsBusy || IsBannerCacheBusy)
        {
            return;
        }

        IsBannerCacheBusy = true;
        ErrorMessage = null;
        try
        {
            await bannerImageCache.ClearAsync();
            BannerCacheStatus = "卡池图片缓存已清除。";
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
        }
        finally
        {
            IsBannerCacheBusy = false;
        }

        if (ErrorMessage is null &&
            CurrentSection == GachaAnalysisSection.History)
        {
            await ReloadSelectedHistoryVersionAsync();
        }
    }

    private async Task ShowSectionAsync(GachaAnalysisSection section)
    {
        if (CurrentSection == section)
        {
            return;
        }

        PrepareForSection(section);
        CurrentSection = section;
        DetailPage = 1;
        ClearResults();
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (IsBusy)
        {
            return;
        }
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            IReadOnlyList<Guid> ids = GetScopeAccountIds();
            UpdateScopeDescription(ids);
            if (ids.Count == 0)
            {
                ClearResults();
                return;
            }

            if (CurrentSection == GachaAnalysisSection.Details)
            {
                await LoadDetailCoreAsync(ids);
                return;
            }

            GachaAnalyticsReport report = await buildGachaAnalytics.ExecuteAsync(
                new GachaRecordQuery(ids, System: ActiveSystem),
                GetCurrentComponent(),
                accounts.ToDictionary(
                    account => account.Id,
                    account => account.ServerRegion),
                CancellationToken.None,
                calendarOffset: CurrentSection == GachaAnalysisSection.Calendar ? TimeSpan.FromHours(8) : null);
            await PopulateCurrentSectionAsync(report);
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(CanGoToPreviousDetailPage));
            OnPropertyChanged(nameof(CanGoToNextDetailPage));
        }
    }

    private async Task LoadDetailAsync()
    {
        if (IsBusy)
        {
            return;
        }
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            IReadOnlyList<Guid> ids = GetScopeAccountIds();
            if (ids.Count == 0)
            {
                DetailRecords.Clear();
                DetailTotalCount = 0;
                DetailTotalPages = 1;
                DetailPage = 1;
                return;
            }
            await LoadDetailCoreAsync(ids);
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(CanGoToPreviousDetailPage));
            OnPropertyChanged(nameof(CanGoToNextDetailPage));
        }
    }

    private async Task LoadDetailCoreAsync(IReadOnlyList<Guid> ids)
    {
        GachaRecordQuery query = BuildDetailQuery(ids);
        GachaRecordPage page = await getGachaRecordPage.ExecuteAsync(
            query,
            DetailPage,
            DetailPageSize);
        DetailRecords.Clear();
        Dictionary<Guid, GameAccount> accountMap =
            accounts.ToDictionary(account => account.Id);
        var metadata = new Dictionary<string, GachaItemMetadata?>(StringComparer.Ordinal);
        foreach (GachaRecord record in page.Records)
        {
            GachaItemMetadata? item = null;
            if (record.System == GachaSystem.Ode && record.ItemId is { } id && !metadata.TryGetValue(id, out item))
            {
                try
                {
                    item = await itemMetadataProvider.FindByIdAsync(record.MetadataGame, id);
                }
                catch (GachaMetadataUnavailableException)
                {
                    // The stored record remains usable when the optional catalog is unavailable.
                }
                metadata[id] = item;
            }
            DetailRecords.Add(
                GachaRecordAnalysisDisplayItem.FromDomain(record, accountMap, item));
        }
        DetailPage = page.PageNumber;
        DetailTotalPages = page.TotalPages;
        DetailTotalCount = page.TotalCount;
        Summary = page.TotalCount == 0
            ? "当前筛选没有匹配的抽卡记录。"
            : $"当前筛选共 {page.TotalCount} 条抽卡记录。";
    }

    public async Task<GachaAtomicChangeResult> CorrectSelectedRecordAsync(
        OperationId operationId,
        string? itemName,
        string? itemId,
        int? rankType,
        DateTimeOffset occurredAt,
        Guid? cleanupConfirmationId = null)
    {
        GachaRecordAnalysisDisplayItem selected =
            SelectedDetailRecord ?? throw new InvalidOperationException(
                "请先选择一条抽卡记录。");
        GachaFactReference reference = new(
            selected.GameAccountId,
            selected.ExternalRecordId);
        GachaAtomicChangeResult result =
            await manageGachaHistory.CorrectAsync(
            operationId,
            reference,
            new GachaCorrectionInput(
                itemName,
                itemId,
                rankType,
                occurredAt),
            cleanupConfirmationId);
        await RefreshAfterAppliedAsync(result);
        return result;
    }

    public async Task<GachaAtomicChangeResult> DeleteSelectedRecordAsync(
        OperationId operationId,
        Guid? cleanupConfirmationId = null)
    {
        GachaRecordAnalysisDisplayItem selected =
            SelectedDetailRecord ?? throw new InvalidOperationException(
                "请先选择一条抽卡记录。");
        GachaFactReference reference = new(
            selected.GameAccountId,
            selected.ExternalRecordId);
        GachaAtomicChangeResult result =
            await manageGachaHistory.DeleteAsync(
                operationId,
                reference,
                cleanupConfirmationId);
        await RefreshAfterAppliedAsync(result);
        return result;
    }

    public async Task<GachaAtomicChangeResult>
        IrreversiblyDeleteSelectedRecordAsync(OperationId operationId)
    {
        GachaRecordAnalysisDisplayItem selected =
            SelectedDetailRecord ?? throw new InvalidOperationException(
                "请先选择一条抽卡记录。");
        GachaFactReference reference = new(
            selected.GameAccountId,
            selected.ExternalRecordId);
        GachaAtomicChangeResult result =
            await manageGachaHistory.IrreversiblyDeleteAsync(
                operationId,
                reference);
        await RefreshAfterAppliedAsync(result);
        return result;
    }

    private async Task RefreshAfterAppliedAsync(
        GachaAtomicChangeResult result)
    {
        if (result.Status is ChangeExecutionStatus.Applied or
            ChangeExecutionStatus.AlreadyCommitted)
        {
            SelectedDetailRecord = null;
            await RefreshAsync();
            if (ErrorMessage is not null)
            {
                ErrorMessage = $"操作已提交，但明细刷新失败。请重新加载。{Environment.NewLine}{ErrorMessage}";
            }
        }
    }

    private GachaRecordQuery BuildDetailQuery(IReadOnlyList<Guid> ids)
    {
        PrepareForSection(GachaAnalysisSection.Details);
        IReadOnlySet<int>? ranks = SelectedRankFilter?.Value is int rank
            ? new HashSet<int> { rank }
            : null;
        IReadOnlySet<GachaPoolGroup>? pools =
            SelectedPoolFilter?.Value is GachaPoolGroup pool
                ? new HashSet<GachaPoolGroup> { pool }
                : null;
        return new GachaRecordQuery(
            ids,
            ranks,
            pools,
            HasStartDate ? ToStartOfDay(StartDate) : null,
            HasEndDate ? ToEndOfDay(EndDate) : null,
            SortOrder: IsNewestFirst
                ? GachaRecordSortOrder.NewestFirst
                : GachaRecordSortOrder.OldestFirst,
            System: ActiveSystem);
    }

    private IReadOnlyList<Guid> GetScopeAccountIds()
    {
        if (archive is null)
        {
            return [];
        }
        if (IsArchiveMode)
        {
            return AccountFilters
                .Where(item => item.IsSelected)
                .Select(item => item.Account.Id)
                .ToArray();
        }
        return selectedAccount is null ? [] : [selectedAccount.Id];
    }

    private void UpdateScopeDescription(IReadOnlyList<Guid> ids)
    {
        ScopeDescription = archive is null
            ? "尚未选择档案"
            : IsArchiveMode
                ? $"档案“{archive.Name}”：已选择 {ids.Count} / {accounts.Count} 个账号"
                : selectedAccount is null
                    ? $"档案“{archive.Name}”：尚未选择账号"
                    : ManagementTexts.AccountLabel(selectedAccount);
    }

    private static GachaAnalyticsComponents GetCurrentComponent(
        GachaAnalysisSection section)
    {
        return section switch
        {
            GachaAnalysisSection.Overview => GachaAnalyticsComponents.Pools,
            GachaAnalysisSection.History => GachaAnalyticsComponents.History,
            GachaAnalysisSection.Calendar => GachaAnalyticsComponents.Calendar,
            GachaAnalysisSection.Items => GachaAnalyticsComponents.Items,
            _ => GachaAnalyticsComponents.None
        };
    }

    private GachaAnalyticsComponents GetCurrentComponent() =>
        GetCurrentComponent(CurrentSection);

    private async Task PopulateCurrentSectionAsync(GachaAnalyticsReport report)
    {
        switch (CurrentSection)
        {
            case GachaAnalysisSection.Overview:
                await PopulateOverviewAsync(report.Pools);
                break;
            case GachaAnalysisSection.History:
                await PopulateHistoryAsync(report.History);
                break;
            case GachaAnalysisSection.Calendar:
                PopulateCalendar(report.Calendar);
                break;
            case GachaAnalysisSection.Items:
                await PopulateItemsAsync(report.Items);
                break;
        }

        Summary = report.TotalPulls == 0
            ? "当前范围暂无抽卡记录。"
            : $"当前范围共 {report.TotalPulls} 抽。";
    }

    private async Task PopulateOverviewAsync(
        IReadOnlyList<GachaPoolStatistics> pools)
    {
        PoolCards = await Task.WhenAll(pools.Select(ToDisplayItemAsync));
    }

    private async Task PopulateHistoryAsync(
        IReadOnlyList<GachaHistoryPeriod> history)
    {
        historyPeriodsByEventId = history
            .Where(period =>
                period.EventPeriod is not null &&
                IsLimitedHistoryPool(period.PoolGroup))
            .ToDictionary(
                period => period.EventPeriod!.Id,
                StringComparer.Ordinal);

        IReadOnlySet<GameServerRegion> scopeRegions = GetScopeAccountIds()
            .Select(id => accounts.FirstOrDefault(account => account.Id == id))
            .Where(account => account is not null)
            .Select(account => account!.ServerRegion)
            .ToHashSet();
        DateTimeOffset now = DateTimeOffset.Now;
        IReadOnlyList<GachaEventPeriod> allPeriods =
            await eventCatalog.GetAllAsync(MetadataGame);
        GachaHistoryVersionOption[] versions = allPeriods
            .Where(period =>
                IsLimitedHistoryPool(period.PoolGroup) &&
                period.StartsAt <= now &&
                SupportsAnyHistoryRegion(period, scopeRegions))
            .GroupBy(period => period.Version, StringComparer.Ordinal)
            .Select(group => new GachaHistoryVersionOption(
                group.Key,
                FormatHistoryVersionLabel(group.Key),
                group.Max(period => period.StartsAt),
                group
                    .OrderByDescending(period => period.StartsAt)
                    .ThenBy(period => GetHistoryPoolOrder(period.PoolGroup))
                    .ThenBy(period => period.Banners[0].GachaType)
                    .ToArray()))
            .OrderByDescending(option => option.StartsAt)
            .ToArray();

        var unmatched = history.Where(period => period.EventPeriod is null &&
            period.PoolGroup == GachaPoolGroup.EventOde).ToArray();
        if (unmatched.Length > 0)
        {
            versions = [.. versions, new GachaHistoryVersionOption(
                "ode-unmatched", "未匹配期次", unmatched.Max(item => item.StartTime), []) { Unmatched = unmatched }];
        }

        HistoryVersions.Clear();
        foreach (GachaHistoryVersionOption version in versions)
        {
            HistoryVersions.Add(version);
        }

        GachaHistoryVersionOption? selected = versions.FirstOrDefault(
                option => option.EventPeriods.Any(period => period.Contains(now)))
            ?? versions.FirstOrDefault();
        SelectedHistoryVersion = selected;
        await PopulateSelectedHistoryVersionAsync(selected);
        StartAutomaticBannerCache();
    }

    [RelayCommand]
    private async Task SelectHistoryVersionAsync(
        GachaHistoryVersionOption? version)
    {
        if (version is null)
        {
            return;
        }

        SelectedHistoryVersion = version;
        await PopulateSelectedHistoryVersionAsync(version);
    }

    [RelayCommand]
    private Task ShowNewerHistoryVersionAsync() =>
        MoveHistoryVersionAsync(-1);

    [RelayCommand]
    private Task ShowOlderHistoryVersionAsync() =>
        MoveHistoryVersionAsync(1);

    private async Task MoveHistoryVersionAsync(int offset)
    {
        int index = GetSelectedHistoryVersionIndex();
        int target = index + offset;
        if (index < 0 || target < 0 || target >= HistoryVersions.Count)
        {
            return;
        }

        await SelectHistoryVersionAsync(HistoryVersions[target]);
    }

    private int GetSelectedHistoryVersionIndex() =>
        SelectedHistoryVersion is null
            ? -1
            : HistoryVersions.IndexOf(SelectedHistoryVersion);

    partial void OnSelectedHistoryVersionChanged(
        GachaHistoryVersionOption? value)
    {
        OnPropertyChanged(nameof(HasNewerHistoryVersion));
        OnPropertyChanged(nameof(HasOlderHistoryVersion));
        OnPropertyChanged(nameof(HistoryVersionSummary));
    }

    private Task ReloadSelectedHistoryVersionAsync() =>
        PopulateSelectedHistoryVersionAsync(SelectedHistoryVersion);

    private async Task PopulateSelectedHistoryVersionAsync(
        GachaHistoryVersionOption? version)
    {
        int revision = Interlocked.Increment(ref historySelectionRevision);
        if (version is null)
        {
            HistoryItems.Clear();
            SelectedHistoryItem = null;
            return;
        }

        string? selectedKey = SelectedHistoryItem?.Key;
        GachaHistoryDisplayItem[] displayItems = await Task.WhenAll(
            version.EventPeriods.Select(ToHistoryDisplayItemAsync)
                .Concat(version.Unmatched.Select(ToUnmatchedHistoryItemAsync)));
        if (revision != historySelectionRevision ||
            SelectedHistoryVersion?.Key != version.Key)
        {
            return;
        }

        HistoryItems.Clear();
        foreach (GachaHistoryDisplayItem item in displayItems)
        {
            HistoryItems.Add(item);
        }
        SelectedHistoryItem = displayItems.FirstOrDefault(
                item => item.Key == selectedKey)
            ?? displayItems.FirstOrDefault();
        OnPropertyChanged(nameof(HasNewerHistoryVersion));
        OnPropertyChanged(nameof(HasOlderHistoryVersion));
        OnPropertyChanged(nameof(HistoryVersionSummary));
    }

    private async Task<GachaHistoryDisplayItem> ToUnmatchedHistoryItemAsync(GachaHistoryPeriod period)
    {
        var itemIcons = await Task.WhenAll(period.Items.Select(async item => new GachaHistoryItemDisplayItem(
            item.ItemName,
            CreateFileImageSource(await GetCachedIconPathAsync(item.ItemId, item.IconUrl)),
            $"× {item.Count}", item.RankType)));
        return new($"ode-{period.ScheduleId}", "未匹配期次", $"活动颂愿 · 期次 {period.ScheduleId}",
            $"记录时间 {period.StartTime:yyyy-MM-dd HH:mm} 至 {period.EndTime:yyyy-MM-dd HH:mm}",
            period.PoolName, $"{period.TotalPulls} 抽", FormatAccounts(period.GameAccountIds),
            FormatHistoryItems(period.Items), itemIcons, [], "按照记录中的期次编号分组，未匹配到唯一活动。", []);
    }

    private async Task<GachaHistoryDisplayItem> ToHistoryDisplayItemAsync(
        GachaEventPeriod eventPeriod)
    {
        historyPeriodsByEventId.TryGetValue(
            eventPeriod.Id,
            out GachaHistoryPeriod? history);
        GachaHistoryBannerDisplayItem[] banners = await Task.WhenAll(
            eventPeriod.Banners.Select(ToHistoryBannerDisplayItemAsync));
        IReadOnlyList<GachaHistoryItem> items = history?.Items ?? [];
        GachaHistoryItemDisplayItem[] featuredItems = await BuildFeaturedItemsAsync(
            eventPeriod.Banners.Single(),
            items);
        GachaHistoryItemDisplayItem[] itemIcons = await Task.WhenAll(
            items.Select(async item => new GachaHistoryItemDisplayItem(
                item.ItemName,
                CreateFileImageSource(
                    await GetCachedIconPathAsync(item.ItemId, item.IconUrl)),
                $"× {item.Count}",
                item.RankType)));
        string metadataNote = history?.MatchQuality switch
        {
            GachaEventMatchQuality.Verified =>
                $"来源：{FormatEventSource(eventPeriod)} · 国服时间",
            GachaEventMatchQuality.RegionUnverified =>
                $"来源：{FormatEventSource(eventPeriod)} · " +
                    "账号区服未知，匹配未经验证",
            _ => $"来源：{FormatEventSource(eventPeriod)} · 当前范围无抽卡记录"
        };
        return new GachaHistoryDisplayItem(
            eventPeriod.Id,
            FormatHistoryVersionLabel(eventPeriod.Version),
            eventPeriod.Banners.Single().Name,
            $"版本 {eventPeriod.Version} · " +
                $"{eventPeriod.StartsAt:yyyy-MM-dd HH:mm} 至 " +
                $"{eventPeriod.EndsAt:yyyy-MM-dd HH:mm}",
            GachaPoolGroupResolver.GetDisplayName(eventPeriod.PoolGroup),
            $"{history?.TotalPulls ?? 0} 抽",
            history is null || history.GameAccountIds.Count == 0
                ? "无抽卡记录"
                : FormatAccounts(history.GameAccountIds),
            FormatHistoryItems(items),
            itemIcons,
            featuredItems,
            metadataNote,
            banners);
    }

    private async Task<GachaHistoryItemDisplayItem[]> BuildFeaturedItemsAsync(
        GachaEventBanner banner,
        IReadOnlyList<GachaHistoryItem> obtainedItems)
    {
        GachaGame game = MetadataGame;
        IReadOnlyList<GachaEventFeaturedItem> sourceItems =
            banner.FeaturedItems.Count > 0
                ? banner.FeaturedItems
                : banner.UpFiveStarItemIds
                    .Select(id => new GachaEventFeaturedItem(
                        id,
                        string.Empty,
                        5,
                        null))
                    .Concat(banner.UpFourStarItemIds.Select(id =>
                        new GachaEventFeaturedItem(
                            id,
                            string.Empty,
                            4,
                            null)))
                    .ToArray();
        return await Task.WhenAll(sourceItems.Select(async source =>
        {
            GachaItemMetadata? metadata = null;
            if (!string.IsNullOrWhiteSpace(source.ItemId))
            {
                metadata = await itemMetadataProvider.FindByIdAsync(
                    game,
                    source.ItemId);
            }
            else if (!string.IsNullOrWhiteSpace(source.Name))
            {
                metadata = await itemMetadataProvider.FindByNameAsync(
                    game,
                    source.Name);
            }

            string? itemId = source.ItemId ?? metadata?.ItemId;
            string itemName = !string.IsNullOrWhiteSpace(source.Name)
                ? source.Name
                : metadata?.Name ?? itemId ?? "未知物品";
            int count = obtainedItems
                .Where(item =>
                    (!string.IsNullOrWhiteSpace(itemId) &&
                        string.Equals(
                            item.ItemId,
                            itemId,
                            StringComparison.Ordinal)) ||
                    (string.IsNullOrWhiteSpace(itemId) && string.Equals(
                        item.ItemName,
                        itemName,
                        StringComparison.Ordinal)))
                .Sum(item => item.Count);
            return new GachaHistoryItemDisplayItem(
                itemName,
                CreateFileImageSource(await GetCachedIconPathAsync(
                    itemId,
                    source.ImageUrl ?? metadata?.IconUrl,
                    game)),
                $"× {count}",
                source.RankType);
        }));
    }

    private async Task<GachaHistoryBannerDisplayItem>
        ToHistoryBannerDisplayItemAsync(GachaEventBanner banner)
    {
        string? path = await bannerImageCache.GetCachedPathAsync(
            MetadataGame,
            banner.Id);
        return new GachaHistoryBannerDisplayItem(
            banner.Name,
            GetBannerTypeName(banner.GachaType),
            CreateFileImageSource(path),
            banner.GachaType == 2000 ? $"活动套装 {banner.FeaturedItems.Count} 款" :
            $"五星 UP {banner.UpFiveStarItemIds.Count} · " +
                $"四星 UP {banner.UpFourStarItemIds.Count}");
    }

    private static bool IsLimitedHistoryPool(GachaPoolGroup pool) =>
        pool is GachaPoolGroup.CharacterEvent or
            GachaPoolGroup.WeaponEvent or
            GachaPoolGroup.Chronicled or
            GachaPoolGroup.EventOde;

    private static bool SupportsAnyHistoryRegion(
        GachaEventPeriod period,
        IReadOnlySet<GameServerRegion> regions) =>
        regions.Count == 0 ||
        regions.Contains(GameServerRegion.Unknown) ||
        regions.Any(period.ServerRegions.Contains);

    private static string FormatHistoryVersionLabel(string version) =>
        $"v{version}";

    private static int GetHistoryPoolOrder(GachaPoolGroup pool) => pool switch
    {
        GachaPoolGroup.CharacterEvent => 0,
        GachaPoolGroup.WeaponEvent => 1,
        GachaPoolGroup.Chronicled => 2,
        _ => 3
    };

    private static string GetBannerTypeName(int gachaType)
    {
        return gachaType switch
        {
            301 => "角色活动祈愿-1",
            400 => "角色活动祈愿-2",
            302 => "武器活动祈愿",
            500 => "集录祈愿",
            2000 => "活动颂愿",
            _ => $"卡池类型 {gachaType}"
        };
    }

    private static string FormatEventSource(GachaEventPeriod period)
    {
        string revision = period.SourceRevision.Length > 8
            ? period.SourceRevision[..8]
            : period.SourceRevision;
        return $"{period.Source}@{revision}";
    }

    private void PopulateCalendar(
        IReadOnlyList<GachaCalendarDay> calendar)
    {
        CalendarDays = calendar.ToArray();
    }

    private async Task PopulateItemsAsync(
        IReadOnlyList<GachaItemStatistics> items)
    {
        GachaItemStatisticsDisplayItem[] displayItems =
            await Task.WhenAll(items.Select(async item =>
                new GachaItemStatisticsDisplayItem(
                    item,
                    await GetCachedIconPathAsync(
                        item.ItemId,
                        item.IconUrl))));
        ItemStatistics = displayItems;
        var rows = new List<GachaItemGridDisplayRow>();
        foreach (IGrouping<int?, GachaItemStatisticsDisplayItem> group in
            ItemStatistics.GroupBy(item => item.RankType))
        {
            GachaItemStatisticsDisplayItem[] groupItems = group.ToArray();
            rows.Add(new GachaItemGridDisplayRow(
                group.Key is int rank ? $"{GetChineseNumber(rank)}星" : "未知星级",
                []));
            rows.Add(new GachaItemGridDisplayRow(null, groupItems));
        }
        ItemGridRows = rows;
    }

    private static string GetChineseNumber(int number)
    {
        switch (number)
        {
            case 5:
                return "五";
            case 4:
                return "四";
            case 3:
                return "三";
            case 2:
                return "二";
            default:
                return "";
        }
    }

    private static string FormatHistoryItems(IReadOnlyList<GachaHistoryItem> items)
    {
        List<string> summaries = items
            .Where(item => item.RankType is >= 4)
            .Select(item => $"{item.ItemName} ×{item.Count}")
            .ToList();
        int threeStarCount = items
            .Where(item => item.RankType == 3)
            .Sum(item => item.Count);
        if (threeStarCount > 0)
        {
            summaries.Add($"三星物品 ×{threeStarCount}");
        }

        return summaries.Count == 0
            ? "无物品明细"
            : string.Join("、", summaries);
    }

    private static string FormatPullCount(int? count) => count is int pulls ? $"{pulls} 抽" : "—";

    private async Task<GachaPoolStatisticsDisplayItem> ToDisplayItemAsync(
        GachaPoolStatistics pool)
    {
        Dictionary<Guid, GameAccount> accountMap =
            accounts.ToDictionary(account => account.Id);
        var fiveStars = new List<FiveStarGachaDisplayItem>();
        var limitedFiveStars = new List<FiveStarGachaDisplayItem>();
        if (!IsArchiveMode && pool.Ode is { } ode)
        {
            fiveStars.AddRange(await Task.WhenAll(ode.History.Select(async item =>
                new FiveStarGachaDisplayItem(
                    item.ItemName,
                    CreateFileImageSource(await GetCachedIconPathAsync(item.ItemId, item.IconUrl)),
                    FormatPullCount(item.Interval),
                    FormatIntervalDate(item.Time, item.FromStart),
                    accountMap.TryGetValue(item.GameAccountId, out var owner)
                        ? ManagementTexts.AccountLabel(owner) : string.Empty,
                    ode.TopRank))));
        }
        else if (!IsArchiveMode)
        {
            fiveStars.AddRange(await Task.WhenAll(
                pool.FiveStarHistory.Select(async item =>
                    new FiveStarGachaDisplayItem(
                    item.ItemName,
                    CreateFileImageSource(
                        await GetCachedIconPathAsync(
                            item.ItemId,
                            item.IconUrl)),
                    FormatPullCount(item.Pulls),
                    FormatIntervalDate(item.Time, item.FromStart),
                    accountMap.TryGetValue(
                        item.GameAccountId,
                        out GameAccount? account)
                        ? ManagementTexts.AccountLabel(account)
                        : string.Empty))));
            limitedFiveStars.AddRange(await Task.WhenAll(
                pool.LimitedFiveStarHistory.Select(async item =>
                    new FiveStarGachaDisplayItem(
                    item.ItemName,
                    CreateFileImageSource(
                        await GetCachedIconPathAsync(
                            item.ItemId,
                            item.IconUrl)),
                    item.PullsSincePreviousLimitedFiveStar is int pulls
                        ? $"{pulls} 抽"
                        : "—",
                    FormatIntervalDate(item.Time, item.FromStart),
                    accountMap.TryGetValue(
                        item.GameAccountId,
                        out GameAccount? account)
                        ? ManagementTexts.AccountLabel(account)
                        : string.Empty))));
        }

        GachaPoolItemCount[] archiveFiveStarItems = [];
        IReadOnlyList<GachaPoolItemCountDisplayItem> initialArchiveItems = [];
        Func<int, int, Task<IReadOnlyList<GachaPoolItemCountDisplayItem>>>?
            loadArchiveItems = null;
        if (IsArchiveMode)
        {
            // Archive item counts are aggregate results rather than chronological
            // events. Preserve the analytics service order when paging them.
            archiveFiveStarItems = pool.ItemCounts
                .Where(item => item.RankType == (pool.Ode?.TopRank ?? 5))
                .ToArray();
            loadArchiveItems = (skip, take) =>
                LoadArchiveItemCountDisplayItemsAsync(
                    archiveFiveStarItems,
                    skip,
                    take);
            initialArchiveItems = await loadArchiveItems(
                0,
                ArchiveOverviewInitialFiveStarItemCount);
        }

        return new GachaPoolStatisticsDisplayItem(
            pool.PoolName,
            $"总抽数 {pool.TotalPulls}",
            pool.StartTime is null
                ? "暂无记录"
                : $"{pool.StartTime:yyyy-MM-dd} 至 {pool.EndTime:yyyy-MM-dd}",
            pool.AverageFiveStarPulls is double average
                ? $"任意五星均值 {average:F2} 抽"
                : "任意五星均值 —",
            pool.AverageUpFiveStarPulls is double upAverage
                ? $"限定五星均值 {upAverage:F2} 抽"
                : pool.PoolGroup is GachaPoolGroup.CharacterEvent or
                    GachaPoolGroup.WeaponEvent
                    ? "限定五星均值 —"
                    : "限定五星均值：不适用于该卡池",
            pool.MinimumFiveStarPulls is int minimum
                ? $"五星极值 {minimum} / {pool.MaximumFiveStarPulls} 抽"
                : "五星极值 —",
            $"五星 {pool.FiveStarCount}（{pool.FiveStarPercentage:F2}%） · " +
                $"四星 {pool.FourStarCount}（{pool.FourStarPercentage:F2}%） · " +
                $"三星 {pool.ThreeStarCount}（{pool.ThreeStarPercentage:F2}%）",
            IsArchiveMode ? string.Empty :
                $"距上个五星 {FormatPullCount(pool.PullsSinceLastFiveStar)} · 距上个四星 {FormatPullCount(pool.PullsSinceLastFourStar)}",
            fiveStars,
            limitedFiveStars,
            !IsArchiveMode &&
                pool.PoolGroup == GachaPoolGroup.CharacterEvent,
            initialArchiveItems,
            archiveFiveStarItems.Length,
            loadArchiveItems,
            pool.Ode is null ? null : GachaOverviewCard.OdeStatisticsText(pool, pool.Ode, IsArchiveMode),
            pool.Ode?.TopRank ?? 5);
    }

    private static string FormatIntervalDate(DateTimeOffset time, bool fromStart) =>
        time.ToString("yyyy-MM-dd HH:mm") + (fromStart ? " · 从首条记录起算" : string.Empty);

    private async Task<IReadOnlyList<GachaPoolItemCountDisplayItem>>
        LoadArchiveItemCountDisplayItemsAsync(
            IReadOnlyList<GachaPoolItemCount> items,
            int skip,
            int take)
    {
        GachaPoolItemCount[] page = items
            .Skip(skip)
            .Take(take)
            .ToArray();
        return await Task.WhenAll(page.Select(async item =>
            new GachaPoolItemCountDisplayItem(
                item.ItemName,
                CreateFileImageSource(
                    await GetCachedIconPathAsync(
                        item.ItemId,
                        item.IconUrl)),
                item.RankType,
                item.RankType is int rank ? $"{rank} 星" : "未知",
                $"× {item.Count}")));
    }

    private Task<string?> GetCachedIconPathAsync(
        string? itemId,
        string? sourceUrl,
        GachaGame? game = null)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return Task.FromResult<string?>(null);
        }

        return iconCache.GetOrRefreshAsync(
            game ?? MetadataGame,
            itemId,
            sourceUrl);
    }

    private static ImageSource? CreateFileImageSource(string? path)
    {
        return string.IsNullOrWhiteSpace(path)
            ? null
            : ImageSource.FromFile(path);
    }

    private string FormatAccounts(IReadOnlyList<Guid> accountIds)
    {
        Dictionary<Guid, GameAccount> map =
            accounts.ToDictionary(account => account.Id);
        return string.Join(
            "、",
            accountIds.Select(id =>
                map.TryGetValue(id, out GameAccount? account)
                    ? ManagementTexts.AccountLabel(account)
                    : id.ToString("D")));
    }

    private void ClearResults()
    {
        PoolCards = [];
        DetailRecords.Clear();
        SelectedDetailRecord = null;
        HistoryItems.Clear();
        HistoryVersions.Clear();
        SelectedHistoryVersion = null;
        SelectedHistoryItem = null;
        historyPeriodsByEventId =
            new Dictionary<string, GachaHistoryPeriod>(StringComparer.Ordinal);
        Interlocked.Increment(ref historySelectionRevision);
        CalendarDays = [];
        ItemStatistics = [];
        ItemGridRows = [];
        DetailPage = 1;
        DetailTotalPages = 1;
        DetailTotalCount = 0;
        Summary = "当前范围暂无抽卡记录。";
    }

    private static DateTimeOffset ToStartOfDay(DateTime value)
    {
        DateTime local = value.Date;
        return new DateTimeOffset(
            local,
            TimeZoneInfo.Local.GetUtcOffset(local));
    }

    private static DateTimeOffset ToEndOfDay(DateTime value)
    {
        DateTime local = value.Date.AddDays(1).AddTicks(-1);
        return new DateTimeOffset(
            local,
            TimeZoneInfo.Local.GetUtcOffset(local));
    }

}
