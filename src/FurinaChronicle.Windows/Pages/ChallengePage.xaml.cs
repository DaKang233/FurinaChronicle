// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Presentation.Diagnostics;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Windows.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class ChallengePage : UserControl
{
    private static readonly ChallengeMode[] Modes =
    [
        ChallengeMode.SpiralAbyss,
        ChallengeMode.ImaginariumTheater,
        ChallengeMode.StygianOnslaught,
    ];

    private readonly IDiagnosticService diagnostics;
    private readonly ChallengeHistoryState state;
    private readonly WindowsHistoryCollection collection;
    private readonly ChallengeArtworkSource artwork;
    private bool rendering;
    private string? lastReportedFailure;
    private CancellationTokenSource? activeCollection;

    internal bool IsCollecting => activeCollection is not null;

    public ChallengePage(
        ChallengeHistoryState state,
        WindowsHistoryCollection collection,
        IDiagnosticService diagnostics,
        IChallengeArtworkCache artworkCache)
    {
        this.state = state ?? throw new ArgumentNullException(nameof(state));
        this.collection = collection;
        artwork = new ChallengeArtworkSource(artworkCache);
        this.diagnostics = diagnostics ??
            throw new ArgumentNullException(nameof(diagnostics));
        InitializeComponent();
        ModePicker.ItemsSource = Modes
            .Select(HistoryLabels.Mode)
            .ToArray();
        AutomationProperties.SetName(this, "周期挑战");
    }

    public async Task EnterAsync(CancellationToken cancellationToken = default)
    {
        SetLoading(true);
        try
        {
            await state.EnterAsync(cancellationToken);
            await SelectDefaultAsync(cancellationToken);
        }
        finally
        {
            SetLoading(false);
            Render();
        }
    }

    public void Leave()
    {
        activeCollection?.Cancel();
        state.Cancel();
        artwork.Cancel();
        DetailContent.Children.Clear();
    }

    private async void OnCollect(object sender, RoutedEventArgs e)
    {
        if (activeCollection is not null || state.Snapshot.IsBusy ||
            ArchivePicker.SelectedItem is not HistoryChoice { Id: var archive } ||
            state.Snapshot.SelectedArchiveId != archive)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        activeCollection = cancellation;
        CollectButton.IsEnabled = false;
        SetLoading(true);
        try
        {
            Guid? target = await collection.RunAsync(
                XamlRoot,
                archive,
                state.Snapshot.Mode,
                cancellation.Token);
            if (target is Guid selected)
            {
                if (selected != state.Snapshot.SelectedAccountId)
                    await state.SelectAccountAsync(selected, cancellation.Token);
                else await state.ReloadAsync(cancellation.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // User cancelled the confirmation or the page went away.
        }
        catch (Exception exception)
        {
            SafeReport(new DiagnosticEvent(
                NotificationCategory.Collection,
                "采集最新记录",
                "挑战采集失败",
                "采集未完成，请检查登录和网络后重试。",
                DiagnosticSeverity.Error,
                exception));
        }
        finally
        {
            activeCollection = null;
            SetLoading(false);
            Render();
        }
    }

    private async Task SelectDefaultAsync(CancellationToken token = default)
    {
        if (!state.Snapshot.IsBusy && state.Snapshot.SelectedArchiveId is Guid archive &&
            await collection.DefaultTargetAsync(archive, token) is Guid target &&
            !state.Snapshot.IsBusy && state.Snapshot.SelectedArchiveId == archive &&
            target != state.Snapshot.SelectedAccountId)
            await state.SelectAccountAsync(target, token);
    }

    private void Render()
    {
        ChallengeHistorySnapshot snapshot = state.Snapshot;
        rendering = true;
        try
        {
            if (ArchivePicker.ItemsSource is not IReadOnlyList<HistoryChoice> oldArchives || !oldArchives.SequenceEqual(snapshot.Archives))
                ArchivePicker.ItemsSource = snapshot.Archives;
            ArchivePicker.SelectedIndex = IndexOf(
                snapshot.Archives,
                snapshot.SelectedArchiveId);
            if (AccountPicker.ItemsSource is not IReadOnlyList<HistoryChoice> oldAccounts || !oldAccounts.SequenceEqual(snapshot.Accounts))
                AccountPicker.ItemsSource = snapshot.Accounts;
            AccountPicker.SelectedIndex = IndexOf(
                snapshot.Accounts,
                snapshot.SelectedAccountId);
            ModePicker.SelectedIndex = Array.IndexOf(Modes, snapshot.Mode);
            SeasonList.ItemsSource = snapshot.SeasonChoices;
            SeasonList.SelectedItem = snapshot.SeasonChoices.FirstOrDefault(item => item.Id == snapshot.SelectedSeasonId);
            ObservationList.ItemsSource = snapshot.Observations;
            ObservationList.SelectedItem = snapshot.SelectedObservation;
            EmptyText.Text = snapshot.SelectedArchiveId is not null && snapshot.SelectedAccountId is null
                ? "当前档案还没有游戏账号。采集成功后会自动添加所选角色的游戏账号。"
                : snapshot.EmptyMessage;
            EmptyText.Visibility = string.IsNullOrWhiteSpace(snapshot.Error) &&
                !string.IsNullOrWhiteSpace(snapshot.EmptyMessage)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            PreviousButton.IsEnabled = snapshot.HasPrevious && !snapshot.IsBusy;
            NextButton.IsEnabled = snapshot.HasNext && !snapshot.IsBusy;
            ReloadButton.IsEnabled = !snapshot.IsBusy;
            CollectButton.IsEnabled = !snapshot.IsBusy &&
                activeCollection is null &&
                snapshot.SelectedArchiveId is not null;
            PageText.Text = snapshot.PageText;
            ReportFailureState(snapshot);
            RenderDetail();
        }
        finally
        {
            rendering = false;
        }
    }

    private void ReportFailureState(ChallengeHistorySnapshot snapshot)
    {
        if (snapshot.IsBusy)
        {
            return;
        }
        if (!string.IsNullOrWhiteSpace(snapshot.Error))
        {
            if (!string.Equals(lastReportedFailure, snapshot.Error, StringComparison.Ordinal))
            {
                lastReportedFailure = snapshot.Error;
                SafeReport(new DiagnosticEvent(
                    NotificationCategory.Collection,
                    "读取挑战观察",
                    "挑战观察读取失败",
                    "观察记录可能未完整显示，请稍后刷新。",
                    DiagnosticSeverity.Error));
            }
            return;
        }
        lastReportedFailure = null;
    }

    private void SafeReport(DiagnosticEvent diagnostic)
    {
        try
        {
            diagnostics.Report(diagnostic);
        }
        catch (Exception)
        {
            // A failing notification/log path must never break the page.
        }
    }

    private void RenderDetail()
    {
        ChallengeObservationView? view = state.Snapshot.SelectedObservation;
        bool changed = !ReferenceEquals(displayedObservation, view);
        if (changed) { artwork.Reset(); displayedObservation = view; selectedFloor = null; }
        DetailTitleText.Text = view?.Title ?? "选择一次采集快照查看详情";
        DetailBodyText.Text = view?.SummaryText ?? string.Empty;
        PeriodText.Text = view?.PeriodText ?? string.Empty;
        bool abyss = state.Snapshot.Mode == ChallengeMode.SpiralAbyss;
        StatisticsButton.Visibility = abyss && view is not null ? Visibility.Visible : Visibility.Collapsed;
        FloorTabs.Visibility = abyss && view?.DetailSections.Any(section => section.Kind == ChallengeSectionKind.AbyssFloor) == true
            ? Visibility.Visible : Visibility.Collapsed;
        RunPicker.Visibility = state.Snapshot.Mode == ChallengeMode.StygianOnslaught && view is not null ? Visibility.Visible : Visibility.Collapsed;
        bool wasRendering = rendering; rendering = true;
        try
        {
            var floors = view?.DetailSections.Where(item => item.Kind == ChallengeSectionKind.AbyssFloor)
                .OrderByDescending(item => item.Number).ToArray() ?? [];
            FloorTabs.ItemsSource = floors;
            FloorTabs.SelectedItem = floors.FirstOrDefault(item => item.Number == selectedFloor) ?? floors.FirstOrDefault();
            selectedFloor = (FloorTabs.SelectedItem as ChallengeDetailSection)?.Number;
            if (changed || RunPicker.SelectedIndex < 0)
                RunPicker.SelectedIndex = view?.DetailSections.FirstOrDefault(section =>
                    section.Kind == ChallengeSectionKind.StygianStage)?.StygianRun == StygianRunKind.CoOp ? 1 : 0;
        }
        finally { rendering = wasRendering; }
        RenderSelectedDetails();
        if (changed) DetailScroll.ChangeView(null, 0, null, true);
    }

    private async Task RunAsync(Func<Task> operation)
    {
        SetLoading(true);
        try
        {
            await operation();
        }
        finally
        {
            SetLoading(false);
            Render();
        }
    }

    private void SetLoading(bool loading)
    {
        // Local reads are cancellable. Do not disable or recreate an open native selector
        // from inside SelectionChanged; only an actual collection operation locks the scope.
        bool canSelect = activeCollection is null;
        ArchivePicker.IsEnabled = AccountPicker.IsEnabled = ModePicker.IsEnabled = SeasonList.IsEnabled = ObservationList.IsEnabled = canSelect;
        FloorTabs.IsEnabled = RunPicker.IsEnabled = canSelect;
        LoadingRing.IsActive = loading;
        LoadingRing.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        ReloadButton.IsEnabled = !loading;
        PreviousButton.IsEnabled = !loading && state.Snapshot.HasPrevious;
        NextButton.IsEnabled = !loading && state.Snapshot.HasNext;
        CollectButton.IsEnabled = !loading &&
            activeCollection is null &&
            state.Snapshot.SelectedArchiveId is not null;
    }

    private async void OnArchiveSelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering)
        {
            return;
        }
        int index = ArchivePicker.SelectedIndex;
        if (index < 0 || index >= state.Snapshot.Archives.Count)
        {
            return;
        }
        await RunAsync(async () =>
        {
            await state.SelectArchiveAsync(state.Snapshot.Archives[index].Id);
            await SelectDefaultAsync();
        });
    }

    private async void OnAccountSelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering)
        {
            return;
        }
        int index = AccountPicker.SelectedIndex;
        if (index < 0 || index >= state.Snapshot.Accounts.Count)
        {
            return;
        }
        await RunAsync(() => state.SelectAccountAsync(
            state.Snapshot.Accounts[index].Id));
    }

    private async void OnModeSelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering)
        {
            return;
        }
        int index = ModePicker.SelectedIndex;
        if (index < 0 || index >= Modes.Length)
        {
            return;
        }
        await RunAsync(() => state.SetModeAsync(Modes[index]));
    }

    private async void OnSeasonSelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering)
        {
            return;
        }
        if (SeasonList.SelectedItem is not ChallengeSeasonChoice season)
        {
            return;
        }
        await RunAsync(() => state.SetSeasonAsync(season.Id));
    }

    private void OnObservationSelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering)
        {
            return;
        }
        state.SelectObservation(
            (ObservationList.SelectedItem as ChallengeObservationView)?
                .ObservationId);
        RenderDetail();
    }

    private async void OnReload(object sender, RoutedEventArgs e)
    {
        await RunAsync(() => state.ReloadAsync());
    }

    private async void OnPrevious(object sender, RoutedEventArgs e)
    {
        await RunAsync(() => state.PreviousPageAsync());
    }

    private async void OnNext(object sender, RoutedEventArgs e)
    {
        await RunAsync(() => state.NextPageAsync());
    }

    private static int IndexOf(
        IReadOnlyList<HistoryChoice> choices,
        Guid? id)
    {
        if (id is not Guid wanted)
        {
            return -1;
        }
        for (int index = 0; index < choices.Count; index++)
        {
            if (choices[index].Id == wanted)
            {
                return index;
            }
        }
        return -1;
    }

    private static int IndexOfSeason(
        IReadOnlyList<string> seasons,
        string season)
    {
        for (int index = 0; index < seasons.Count; index++)
        {
            if (string.Equals(seasons[index], season, StringComparison.Ordinal))
            {
                return index;
            }
        }
        return -1;
    }
}
