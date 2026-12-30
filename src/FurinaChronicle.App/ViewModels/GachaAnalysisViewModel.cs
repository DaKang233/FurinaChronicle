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
    GachaDisplayNames displayNames,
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
    private CancellationTokenSource? historyArtwork;

    public ObservableCollection<GachaAccountFilterItem> AccountFilters { get; } = [];
    [ObservableProperty]
    public partial IReadOnlyList<GachaPoolStatisticsDisplayItem> PoolCards { get; set; } = [];
    [ObservableProperty]
    public partial GachaOverviewSummary? Overview { get; private set; }
    internal GachaPoolGroup? PreferredPool { get; set; }
    public ObservableCollection<GachaRecordAnalysisDisplayItem> DetailRecords { get; } = [];
    public ObservableCollection<GachaHistoryDisplayItem> HistoryItems { get; } = [];
    public ObservableCollection<GachaHistoryVersionOption> HistoryVersions { get; } = [];
    [ObservableProperty]
    public partial IReadOnlyList<GachaCalendarDay> CalendarDays { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<GachaItemStatisticsDisplayItem> ItemStatistics { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<GachaItemCard> ItemCards { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<GachaItemGridDisplayRow> ItemGridRows { get; set; } = [];

    public GachaSystem ActiveSystem { get; private set; }
    public int SystemIndex => IsOde ? 1 : 0;
    public bool IsOde => ActiveSystem == GachaSystem.Ode;
    public string HistoryHint => IsOde
        ? AppLanguage.Text("Browse event sets and pull counts. Records without a matching announcement are grouped by their original period.")
        : AppLanguage.Text("Browse banners by version. The list shows featured items and pull counts.");
    public string MobileHistoryHint => IsOde ? HistoryHint : AppLanguage.Text("Select a banner to see details.");
    private GachaGame MetadataGame => ActiveSystem.GetMetadataGame();

    public void SetSystem(GachaSystem system)
    {
        if (ActiveSystem == system) return;
        ActiveSystem = system;
        PreferredPool = null;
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
        HasStartDate = false;
        HasEndDate = false;
        OnPropertyChanged(nameof(DetailFilterSummary));
    }

    public IReadOnlyList<PoolFilterOption> PoolFilters { get; private set; } = CreatePoolFilters(GachaSystem.Prayer);
    public IReadOnlyList<RankFilterOption> RankFilters { get; private set; } = CreateRankFilters(GachaSystem.Prayer);

    private static IReadOnlyList<PoolFilterOption> CreatePoolFilters(GachaSystem system) =>
    [
        new(null, AppLanguage.Text("All banners")),
        .. GachaReadOnlyFilter.GroupsFor(system)
            .Select(group => new PoolFilterOption(
                group,
                GachaPoolLabels.DisplayName(group)))
    ];

    private static IReadOnlyList<RankFilterOption> CreateRankFilters(GachaSystem system) =>
    [
        new(null, AppLanguage.Text("All rarities")),
        new(5, AppLanguage.Text("5 stars")),
        new(4, AppLanguage.Text("4 stars")),
        new(3, AppLanguage.Text("3 stars")),
        .. system == GachaSystem.Ode ? new[] { new RankFilterOption(2, AppLanguage.Text("2 stars")) } : Array.Empty<RankFilterOption>()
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
    public partial string ScopeDescription { get; set; } = AppLanguage.Text("No archive or account selected");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; set; }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    [ObservableProperty]
    public partial GachaRecordAnalysisDisplayItem? SelectedDetailRecord { get; set; }

    [ObservableProperty]
    public partial string Summary { get; set; } = AppLanguage.Text("No gacha records yet.");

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
                ? AppLanguage.Text("No versions")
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
        new(null, AppLanguage.Text("All banners"));

    [ObservableProperty]
    public partial RankFilterOption? SelectedRankFilter { get; set; } =
        new(null, AppLanguage.Text("All rarities"));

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
        AppLanguage.Format($"Page {DetailPage} of {DetailTotalPages} · {DetailTotalCount} records · {DetailPageSize} per page");

    public string DetailFilterSummary
    {
        get
        {
            var labels = new List<string>();
            if (SelectedPoolFilter?.Value is not null) labels.Add(SelectedPoolFilter.Name);
            if (SelectedRankFilter?.Value is not null) labels.Add(SelectedRankFilter.Name);
            if (!IsNewestFirst) labels.Add(AppLanguage.Text("Oldest first"));
            if (labels.Count == 0 && !HasStartDate && !HasEndDate)
                return $"{SelectedPoolFilter?.Name} · {SelectedRankFilter?.Name}";
            string summary = string.Join(" · ", labels);
            if (!HasStartDate && !HasEndDate) return summary;
            string range = $"{(HasStartDate ? StartDate.ToString("yyyy-MM-dd") : "…")} – {(HasEndDate ? EndDate.ToString("yyyy-MM-dd") : "…")}";
            return labels.Count == 0 ? range : $"{summary}\n{range}";
        }
    }

    public bool CanGoToPreviousDetailPage =>
        IsNotBusy && DetailPage > 1;

    public bool CanGoToNextDetailPage =>
        IsNotBusy && DetailPage < DetailTotalPages;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFiveStarListMode))]
    public partial bool IsFiveStarGridMode { get; set; } = !OperatingSystem.IsAndroid();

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
        GameAccount? currentAccount,
        bool? archiveMode = null,
        IReadOnlySet<Guid>? selectedIds = null)
    {
        ArgumentNullException.ThrowIfNull(archiveAccounts);
        bool archiveChanged = archive?.Id != selectedArchive?.Id;
        if (archiveChanged || selectedAccount?.Id != currentAccount?.Id || archiveMode.HasValue)
            ClearResults();
        archive = selectedArchive;
        accounts = archiveAccounts.ToArray();
        selectedAccount = currentAccount;

        if (archiveMode.HasValue || archiveChanged || !AccountFilters.Select(item => item.Account).SequenceEqual(accounts))
        {
            var previous = AccountFilters.ToDictionary(item => item.Account.Id, item => item.IsSelected);
            AccountFilters.Clear();
            foreach (GameAccount account in accounts)
            {
                AccountFilters.Add(new GachaAccountFilterItem(account)
                {
                    IsSelected = archiveMode.HasValue
                        ? selectedIds?.Contains(account.Id) ?? true
                        : archiveChanged || previous.GetValueOrDefault(account.Id, true)
                });
            }
        }
        if (archiveMode.HasValue) IsArchiveMode = archiveMode.Value;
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
                Summary = AppLanguage.Format($"Icon cache cleared and reloaded. {Summary}");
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
            BannerCacheStatus = AppLanguage.Text("Automatic banner image caching did not complete.");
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
        BannerCacheStatus = AppLanguage.Text("Caching banner images. History will show text while they load…");
        try
        {
            GachaBannerImagePreloadResult result =
                await preloadGachaBannerImages.ExecuteAsync(
                    game);
            if (MetadataGame != game) return;
            BannerCacheStatus = result.Failed == 0
                ? AppLanguage.Format($"Cached {result.Succeeded} of {result.Total} banner images.")
                : AppLanguage.Format($"Banner images cached: {result.Succeeded} succeeded, ") +
                    AppLanguage.Format($"{result.Failed} failed. ") +
                    AppLanguage.Text("The other images are available.");
        }
        catch (Exception exception)
        {
            if (MetadataGame != game) return;
            ErrorMessage = exception.Message;
            BannerCacheStatus = AppLanguage.Text("Banner image caching did not complete.");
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
            BannerCacheStatus = AppLanguage.Text("Banner image cache cleared.");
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

            if (CurrentSection != GachaAnalysisSection.Calendar)
                await displayNames.PrepareAsync(MetadataGame);
            var query = new GachaRecordQuery(ids, System: ActiveSystem);
            var component = GetCurrentComponent(CurrentSection);
            var regions = accounts.ToDictionary(account => account.Id, account => account.ServerRegion);
            TimeSpan? offset = CurrentSection == GachaAnalysisSection.Calendar ? TimeSpan.FromHours(8) : null;
            Task<GachaAnalyticsReport> AnalyzeAsync() =>
                buildGachaAnalytics.ExecuteAsync(query, component, regions, calendarOffset: offset);
            var report = await (OperatingSystem.IsAndroid() ? Task.Run(AnalyzeAsync) : AnalyzeAsync());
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
        OnPropertyChanged(nameof(DetailFilterSummary));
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
        await displayNames.PrepareAsync(MetadataGame);
        GachaRecordPage page = await getGachaRecordPage.ExecuteAsync(
            query,
            DetailPage,
            DetailPageSize);
        SelectedDetailRecord = null;
        DetailRecords.Clear();
        // Publish the page counts before asynchronous metadata lookups start adding visible rows.
        DetailPage = page.PageNumber;
        DetailTotalPages = page.TotalPages;
        DetailTotalCount = page.TotalCount;
        Summary = page.TotalCount == 0
            ? AppLanguage.Text("No gacha records match the current filters.")
            : AppLanguage.Format($"{page.TotalCount} gacha records match the filters.");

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
                GachaRecordAnalysisDisplayItem.FromDomain(record, accountMap, item, displayNames));
        }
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
                AppLanguage.Text("Select a gacha record first."));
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
                AppLanguage.Text("Select a gacha record first."));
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
                AppLanguage.Text("Select a gacha record first."));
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
                ErrorMessage = AppLanguage.Format($"Changes saved. Reload to update the details.{Environment.NewLine}{ErrorMessage}");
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
            ? AppLanguage.Text("No archive selected")
            : IsArchiveMode
                ? AppLanguage.Format($"Archive “{archive.Name}” · {ids.Count} of {accounts.Count} accounts selected")
                : selectedAccount is null
                    ? AppLanguage.Format($"Archive “{archive.Name}” · No account selected")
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
            ? AppLanguage.Text("No gacha records in the current selection.")
            : AppLanguage.Format($"{report.TotalPulls} pulls in the current selection.");
    }

    private Task PopulateOverviewAsync(
        IReadOnlyList<GachaPoolStatistics> pools)
    {
        if (!OperatingSystem.IsAndroid()) return PopulateDesktopOverviewAsync(pools);

        Overview = new GachaOverviewSummary(pools, IsArchiveMode, displayNames);
        return Task.CompletedTask;
    }

    private async Task PopulateDesktopOverviewAsync(IReadOnlyList<GachaPoolStatistics> pools)
    {
        PoolCards = await Task.WhenAll(pools.Select(ToDisplayItemAsync));
    }

    private async Task PopulateHistoryAsync(
        IReadOnlyList<GachaHistoryPeriod> history)
    {
        historyPeriodsByEventId = history
            .Where(period =>
                period.EventPeriod is not null &&
                GachaPoolGroupResolver.HasEventPeriods(period.PoolGroup, MetadataGame))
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
                GachaPoolGroupResolver.HasEventPeriods(period.PoolGroup, MetadataGame) &&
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
                "ode-unmatched", AppLanguage.Text("Unmatched period"), unmatched.Max(item => item.StartTime), []) { Unmatched = unmatched }];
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
        CancelHistoryArtwork();
        if (version is null)
        {
            HistoryItems.Clear();
            SelectedHistoryItem = null;
            return;
        }

        string? selectedKey = SelectedHistoryItem?.Key;
        GachaHistoryDisplayItem[] displayItems =
        [
            .. await Task.WhenAll(version.EventPeriods.Select(ToHistoryDisplayItemAsync)),
            .. version.Unmatched.Select(ToUnmatchedHistoryItem)
        ];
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
        historyArtwork = new();
        Task icons = LoadIconsAsync(displayItems.SelectMany(item => item.FeaturedItems.Concat(item.ItemIcons)), historyArtwork.Token);
        if (!OperatingSystem.IsAndroid()) await icons;
        OnPropertyChanged(nameof(HasNewerHistoryVersion));
        OnPropertyChanged(nameof(HasOlderHistoryVersion));
        OnPropertyChanged(nameof(HistoryVersionSummary));
    }

    private void CancelHistoryArtwork()
    {
        historyArtwork?.Cancel();
        historyArtwork?.Dispose();
        historyArtwork = null;
    }

    private GachaHistoryItemDisplayItem[] CreateHistoryItems(IReadOnlyList<GachaHistoryItem> items, GachaGame game) =>
        items.Select(item => new GachaHistoryItemDisplayItem(
            displayNames.Resolve(game, item.ItemId, item.ItemName),
            new GachaImageReference(item.ItemId, null, item.IconUrl) { Game = game },
            $"× {item.Count}", item.RankType)).ToArray();

    private GachaHistoryDisplayItem ToUnmatchedHistoryItem(GachaHistoryPeriod period)
    {
        var itemIcons = CreateHistoryItems(period.Items, MetadataGame);
        return new($"ode-{period.ScheduleId}", AppLanguage.Text("Unmatched period"), AppLanguage.Format($"Event Ode · Period {period.ScheduleId}"),
            AppLanguage.Format($"Recorded from {period.StartTime:yyyy-MM-dd HH:mm} to {period.EndTime:yyyy-MM-dd HH:mm}"),
            GachaPoolLabels.DisplayName(period.PoolGroup), AppLanguage.Format($"{period.TotalPulls} pulls"), FormatAccounts(period.GameAccountIds),
            FormatHistoryItems(period.Items), itemIcons, [], AppLanguage.Text("Grouped by the recorded period number. No single event matched."), []);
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
        GachaHistoryItemDisplayItem[] itemIcons = CreateHistoryItems(items, eventPeriod.Game);
        string metadataNote = history?.MatchQuality switch
        {
            GachaEventMatchQuality.Verified =>
                AppLanguage.Format($"Source: {FormatEventSource(eventPeriod)} · Mainland China server time"),
            GachaEventMatchQuality.RegionUnverified =>
                AppLanguage.Format($"Source: {FormatEventSource(eventPeriod)} · ") +
                    AppLanguage.Text("The account server is unknown. This match is unverified."),
            _ => AppLanguage.Format($"Source: {FormatEventSource(eventPeriod)} · No gacha records in this selection")
        };
        return new GachaHistoryDisplayItem(
            eventPeriod.Id,
            FormatHistoryVersionLabel(eventPeriod.Version),
            eventPeriod.Banners.Single().Name,
            AppLanguage.Format($"Version {eventPeriod.Version} · ") +
                AppLanguage.Format($"{eventPeriod.StartsAt:yyyy-MM-dd HH:mm} to ") +
                $"{eventPeriod.EndsAt:yyyy-MM-dd HH:mm}",
            GachaPoolLabels.DisplayName(eventPeriod.PoolGroup),
            AppLanguage.Format($"{history?.TotalPulls ?? 0} pulls"),
            history is null || history.GameAccountIds.Count == 0
                ? AppLanguage.Text("No gacha records")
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
                : metadata?.Name ?? itemId ?? AppLanguage.Text("Unknown item");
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
                displayNames.Resolve(game, itemId, itemName),
                new GachaImageReference(itemId, null, source.ImageUrl ?? metadata?.IconUrl) { Game = game },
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
            banner.GachaType == 2000 ? AppLanguage.Format($"Event sets: {banner.FeaturedItems.Count}") :
            AppLanguage.Format($"Featured 5-star items {banner.UpFiveStarItemIds.Count} · ") +
                AppLanguage.Format($"Featured 4-star items {banner.UpFourStarItemIds.Count}"));
    }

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
            301 => AppLanguage.Text("Character Event Wish-1"),
            400 => AppLanguage.Text("Character Event Wish-2"),
            302 => GachaPoolLabels.DisplayName(GachaPoolGroup.WeaponEvent),
            500 => GachaPoolLabels.DisplayName(GachaPoolGroup.Chronicled),
            2000 => GachaPoolLabels.DisplayName(GachaPoolGroup.EventOde),
            _ => AppLanguage.Format($"Banner type {gachaType}")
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
        if (OperatingSystem.IsAndroid())
        {
            ItemCards = items.Select(item => new GachaItemCard(
                item, IsArchiveMode, _ => null, MetadataGame, displayNames)).ToArray();
            return;
        }

        GachaItemStatisticsDisplayItem[] displayItems =
            await Task.WhenAll(items.Select(async item =>
                new GachaItemStatisticsDisplayItem(
                    item with { ItemName = displayNames.Resolve(MetadataGame, item.ItemId, item.ItemName) },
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
                group.Key is int rank ? AppLanguage.Format($"{rank} stars") : AppLanguage.Text("Unknown rarity"),
                []));
            rows.Add(new GachaItemGridDisplayRow(null, groupItems));
        }
        ItemGridRows = rows;
    }

    private string FormatHistoryItems(IReadOnlyList<GachaHistoryItem> items)
    {
        List<string> summaries = items
            .Where(item => item.RankType is >= 4)
            .Select(item => $"{displayNames.Resolve(MetadataGame, item.ItemId, item.ItemName)} ×{item.Count}")
            .ToList();
        int threeStarCount = items
            .Where(item => item.RankType == 3)
            .Sum(item => item.Count);
        if (threeStarCount > 0)
        {
            summaries.Add(AppLanguage.Format($"3-star items ×{threeStarCount}"));
        }

        return summaries.Count == 0
            ? AppLanguage.Text("No item details")
            : string.Join(AppLanguage.Text(", "), summaries);
    }

    private static string FormatPullCount(int? count) => count is int pulls ? AppLanguage.Format($"{pulls} pulls") : "—";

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
                    displayNames.Resolve(MetadataGame, item.ItemId, item.ItemName),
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
                    displayNames.Resolve(MetadataGame, item.ItemId, item.ItemName),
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
                    displayNames.Resolve(MetadataGame, item.ItemId, item.ItemName),
                    CreateFileImageSource(
                        await GetCachedIconPathAsync(
                            item.ItemId,
                            item.IconUrl)),
                    item.PullsSincePreviousLimitedFiveStar is int pulls
                        ? AppLanguage.Format($"{pulls} pulls")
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
            GachaPoolLabels.DisplayName(pool.PoolGroup),
            AppLanguage.Format($"Total pulls {pool.TotalPulls}"),
            pool.StartTime is null
                ? AppLanguage.Text("No records yet")
                : AppLanguage.Format($"{pool.StartTime:yyyy-MM-dd} to {pool.EndTime:yyyy-MM-dd}"),
            pool.AverageFiveStarPulls is double average
                ? AppLanguage.Format($"Any 5-star average {average:F2} pulls")
                : AppLanguage.Text("Any 5-star average —"),
            pool.AverageUpFiveStarPulls is double upAverage
                ? AppLanguage.Format($"Featured 5-star average {upAverage:F2} pulls")
                : pool.PoolGroup is GachaPoolGroup.CharacterEvent or
                    GachaPoolGroup.WeaponEvent
                    ? AppLanguage.Text("Featured 5-star average —")
                    : AppLanguage.Text("Featured 5-star average not applicable to this banner"),
            pool.MinimumFiveStarPulls is int minimum
                ? AppLanguage.Format($"5-star minimum and maximum {minimum} / {pool.MaximumFiveStarPulls} pulls")
                : AppLanguage.Text("5-star minimum and maximum —"),
            AppLanguage.Format($"5-star {pool.FiveStarCount} ({pool.FiveStarPercentage:F2}%) · ") +
                AppLanguage.Format($"4-star {pool.FourStarCount} ({pool.FourStarPercentage:F2}%) · ") +
                AppLanguage.Format($"3-star {pool.ThreeStarCount} ({pool.ThreeStarPercentage:F2}%)"),
            IsArchiveMode ? string.Empty :
                AppLanguage.Format($"Since last 5-star: {FormatPullCount(pool.PullsSinceLastFiveStar)} · Since last 4-star: {FormatPullCount(pool.PullsSinceLastFourStar)}"),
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
        time.ToString("yyyy-MM-dd HH:mm") + (fromStart ? AppLanguage.Text(" · From the first recorded pull") : string.Empty);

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
                displayNames.Resolve(MetadataGame, item.ItemId, item.ItemName),
                CreateFileImageSource(
                    await GetCachedIconPathAsync(
                        item.ItemId,
                        item.IconUrl)),
                item.RankType,
                item.RankType is int rank ? AppLanguage.Format($"{rank} stars") : AppLanguage.Text("Unknown"),
                $"× {item.Count}")));
    }

    internal Task LoadIconsAsync(IEnumerable<GachaItemArtwork> items, CancellationToken token) =>
        Task.WhenAll(items.Where(item => item.Icon is null).GroupBy(item => item.Image)
            .Select(group => LoadIconAsync(group, token)));

    private async Task LoadIconAsync(IGrouping<GachaImageReference, GachaItemArtwork> items, CancellationToken token)
    {
        if (items.Key.ResourceKey is not { Length: > 0 } id) return;
        try
        {
            string? path = await iconCache.GetOrRefreshAsync(items.Key.Game, id, items.Key.SourceUrl, token);
            if (path is null || token.IsCancellationRequested) return;
            foreach (var item in items) item.Icon = ImageSource.FromFile(path);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            // Artwork is optional. Local names, counts and intervals remain usable offline.
        }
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
            AppLanguage.Text(", "),
            accountIds.Select(id =>
                map.TryGetValue(id, out GameAccount? account)
                    ? ManagementTexts.AccountLabel(account)
                    : id.ToString("D")));
    }

    private void ClearResults()
    {
        Overview = null;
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
        CancelHistoryArtwork();
        CalendarDays = [];
        ItemCards = [];
        ItemStatistics = [];
        ItemGridRows = [];
        DetailPage = 1;
        DetailTotalPages = 1;
        DetailTotalCount = 0;
        Summary = AppLanguage.Text("No gacha records in the current selection.");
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
