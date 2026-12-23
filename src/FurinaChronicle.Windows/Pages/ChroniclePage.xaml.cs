// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Chronicle;
using FurinaChronicle.Presentation.Diagnostics;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.Abstractions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class ChroniclePage : UserControl
{
    private readonly IDiagnosticService diagnostics;
    private readonly ChronicleWorkspaceState state;
    private readonly ChallengeArtworkSource? artwork;
    private bool rendering;
    private string? lastReportedFailure;

    public ChroniclePage(
        ChronicleWorkspaceState state,
        IDiagnosticService diagnostics,
        IChallengeArtworkCache? artworkCache = null)
    {
        this.state = state ?? throw new ArgumentNullException(nameof(state));
        this.diagnostics = diagnostics ??
            throw new ArgumentNullException(nameof(diagnostics));
        InitializeComponent();
        artwork = artworkCache is null ? null : new ChallengeArtworkSource(artworkCache);
        ((ChronicleCardConverter)Resources["CardParts"]).Artwork = artwork;
        TimelinePicker.ItemsSource = state.TimelineOptions;
        GranularityPicker.ItemsSource = state.GranularityOptions;
        TimeRangePicker.ItemsSource = state.TimeRangeOptions;
        DomainPicker.ItemsSource = state.DomainOptions;
        RankPicker.ItemsSource = state.RankOptions;
        AutomationProperties.SetName(this, AppLanguage.Text("Chronicle"));

        // Subscribe only after XAML has connected all controls and set their initial values.
        ArchivePicker.SelectionChanged += OnArchiveSelectionChanged;
        AccountPicker.SelectionChanged += OnAccountSelectionChanged;
        TimelinePicker.SelectionChanged += OnTimelineSelectionChanged;
        GranularityPicker.SelectionChanged += OnGranularitySelectionChanged;
        TimeRangePicker.SelectionChanged += OnTimeRangeSelectionChanged;
        DomainPicker.SelectionChanged += OnDomainSelectionChanged;
        RankPicker.SelectionChanged += OnRankSelectionChanged;
        StateChangesSwitch.Toggled += OnStateChangesToggled;
        UndatedSwitch.Toggled += OnUndatedToggled;
        EntryList.ContainerContentChanging += OnEntryContainerChanging;
        EntryList.SelectionChanged += OnEntrySelectionChanged;
    }

    public Task EnterAsync(CancellationToken cancellationToken = default)
    {
        artwork?.Reset();
        return RunAsync(() => state.EnterAsync(cancellationToken));
    }

    public void Leave()
    {
        artwork?.Cancel();
        state.Cancel();
    }

    private void Render()
    {
        ChronicleWorkspaceSnapshot snapshot = state.Snapshot;
        rendering = true;
        try
        {
            ArchivePicker.ItemsSource = snapshot.Archives;
            ArchivePicker.SelectedIndex = IndexOf(
                snapshot.Archives,
                snapshot.SelectedArchiveId);
            IReadOnlyList<HistoryChoice> accountChoices =
                snapshot.AccountChoices;
            AccountPicker.ItemsSource = accountChoices;
            AccountPicker.SelectedIndex = snapshot.SelectedAccountId is Guid accountId
                ? IndexOf(accountChoices, accountId)
                : 0;
            TimelinePicker.SelectedIndex = IndexOfOption(
                state.TimelineOptions,
                snapshot.Timeline);
            GranularityPicker.SelectedIndex = IndexOfOption(
                state.GranularityOptions,
                snapshot.Granularity);
            TimeRangePicker.SelectedIndex = IndexOfOption(
                state.TimeRangeOptions,
                snapshot.TimeRange);
            DomainPicker.SelectedIndex = IndexOfOption(
                state.DomainOptions,
                snapshot.Domain);
            RankPicker.SelectedIndex = IndexOfOption(
                state.RankOptions,
                snapshot.Rank);
            StateChangesSwitch.IsOn = snapshot.IncludeStateChanges;
            UndatedSwitch.IsOn = snapshot.IncludeUndated;

            if (!ReferenceEquals(EntryList.ItemsSource, snapshot.Entries))
            {
                ReportBox.Text = string.Empty;
                CopyReportButton.IsEnabled = false;
                EntryList.ItemsSource = snapshot.Entries;
            }
            EntryList.SelectedItem = snapshot.SelectedEntry;
            bool stale = !string.IsNullOrWhiteSpace(snapshot.StaleMessage);
            bool failed = !string.IsNullOrWhiteSpace(snapshot.Error);
            StalePanel.Visibility = stale || failed ? Visibility.Visible : Visibility.Collapsed;
            StaleText.Text = snapshot.StaleMessage ??
                (failed ? AppLanguage.Text("Could not load the timeline. Reload to try again.") : string.Empty);
            EmptyText.Text = snapshot.EmptyMessage ?? string.Empty;
            EmptyText.Visibility = !stale && !failed &&
                !string.IsNullOrWhiteSpace(snapshot.EmptyMessage)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            SetLoading(snapshot.IsBusy);
            PageText.Text = AppLanguage.Format($"{snapshot.Entries.Count} entries loaded");
            ReportFailureState(snapshot);
            RenderDetail();
        }
        finally
        {
            rendering = false;
        }
    }

    private void RenderDetail()
    {
        ChronicleEntryDisplay? entry = state.Snapshot.SelectedEntry;
        if (DetailScroll.VerticalOffset > 0) DetailScroll.ChangeView(null, 0, null, true);
        DetailTitleText.Text = entry?.Title ?? AppLanguage.Text("Select a milestone to view its details");
        DetailBodyText.Text = entry?.DetailsText ?? string.Empty;
        AutomationProperties.SetName(
            DetailBodyText,
            entry is null ? AppLanguage.Text("Milestone details") : AppLanguage.Format($"Milestone details: {entry.Title}"));
    }

    private void ReportFailureState(ChronicleWorkspaceSnapshot snapshot)
    {
        if (snapshot.IsBusy)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(snapshot.StaleMessage))
        {
            ReportOnce(
                $"stale|{snapshot.StaleMessage}",
                AppLanguage.Text("Load Chronicle"),
                AppLanguage.Text("Chronicle needs to reload"),
                snapshot.StaleMessage,
                DiagnosticSeverity.Warning);
            return;
        }

        if (!string.IsNullOrWhiteSpace(snapshot.Error))
        {
            ReportOnce(
                $"error|{snapshot.Error}",
                AppLanguage.Text("Load Chronicle"),
                AppLanguage.Text("Could not load Chronicle"),
                AppLanguage.Text("The list may be incomplete. Try refreshing later."),
                DiagnosticSeverity.Error);
            return;
        }

        lastReportedFailure = null;
    }

    private void ReportOnce(
        string key,
        string operation,
        string title,
        string message,
        DiagnosticSeverity severity)
    {
        if (string.Equals(lastReportedFailure, key, StringComparison.Ordinal))
        {
            return;
        }
        lastReportedFailure = key;
        SafeReport(new DiagnosticEvent(
            NotificationCategory.Chronicle,
            operation,
            title,
            message,
            severity));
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

    private async Task RunAsync(Func<Task> operation)
    {
        SetLoading(true);
        try
        {
            await operation();
        }
        finally
        {
            Render();
        }
    }

    private void SetLoading(bool loading)
    {
        LoadingRing.IsActive = loading;
        LoadingRing.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        ReloadButton.IsEnabled = !loading;
        LoadMoreButton.IsEnabled = !loading && state.Snapshot.HasMore;
        StaleReloadButton.IsEnabled = !loading;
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
        await RunAsync(() => state.SelectArchiveAsync(
            state.Snapshot.Archives[index].Id));
    }

    private async void OnAccountSelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering)
        {
            return;
        }
        if (AccountPicker.SelectedItem is not HistoryChoice choice)
        {
            return;
        }
        Guid? accountId = choice.Id == Guid.Empty ? null : choice.Id;
        await RunAsync(() => state.SelectAccountAsync(accountId));
    }

    private async void OnTimelineSelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering || TimelinePicker.SelectedIndex < 0)
        {
            return;
        }
        await RunAsync(() => state.SetTimelineAsync(
            state.TimelineOptions[TimelinePicker.SelectedIndex].Value));
    }

    private async void OnGranularitySelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering || GranularityPicker.SelectedIndex < 0)
        {
            return;
        }
        await RunAsync(() => state.SetGranularityAsync(
            state.GranularityOptions[GranularityPicker.SelectedIndex].Value));
    }

    private async void OnTimeRangeSelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering || TimeRangePicker.SelectedIndex < 0)
        {
            return;
        }
        await RunAsync(() => state.SetTimeRangeAsync(
            state.TimeRangeOptions[TimeRangePicker.SelectedIndex].Value));
    }

    private async void OnDomainSelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering || DomainPicker.SelectedIndex < 0)
        {
            return;
        }
        await RunAsync(() => state.SetDomainAsync(
            state.DomainOptions[DomainPicker.SelectedIndex].Value));
    }

    private async void OnRankSelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering || RankPicker.SelectedIndex < 0)
        {
            return;
        }
        await RunAsync(() => state.SetRankAsync(
            state.RankOptions[RankPicker.SelectedIndex].Value));
    }

    private async void OnStateChangesToggled(
        object sender,
        RoutedEventArgs e)
    {
        if (rendering)
        {
            return;
        }
        await RunAsync(() => state.SetIncludeStateChangesAsync(
            StateChangesSwitch.IsOn));
    }

    private async void OnUndatedToggled(object sender, RoutedEventArgs e)
    {
        if (rendering)
        {
            return;
        }
        await RunAsync(() => state.SetIncludeUndatedAsync(
            UndatedSwitch.IsOn));
    }

    private static void OnEntryContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        AutomationProperties.SetName(args.ItemContainer, !args.InRecycleQueue && args.Item is ChronicleEntryDisplay entry
            ? $"{entry.Title}，{entry.Card.Subtitle}，{entry.AccountText}"
            : string.Empty);
    }

    private void OnEntrySelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (rendering)
        {
            return;
        }
        state.SelectEntry(
            (EntryList.SelectedItem as ChronicleEntryDisplay)?.EntryId);
        RenderDetail();
    }

    private async void OnReload(object sender, RoutedEventArgs e)
    {
        await RunAsync(() => state.ReloadAsync());
    }

    private async void OnLoadMore(object sender, RoutedEventArgs e)
    {
        await RunAsync(() => state.LoadMoreAsync());
    }

    private void OnGenerateReport(object sender, RoutedEventArgs e)
    {
        ReportBox.Text = state.BuildMarkdownReport();
        CopyReportButton.IsEnabled = ReportBox.Text.Length > 0;
    }

    private void OnCopyReport(object sender, RoutedEventArgs e)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(ReportBox.Text ?? string.Empty);
            Clipboard.SetContent(package);
        }
        catch (Exception exception)
        {
            ReportBox.SelectAll();
            SafeReport(new DiagnosticEvent(
                NotificationCategory.Chronicle,
                AppLanguage.Text("Copy report"),
                AppLanguage.Text("Could not copy"),
                AppLanguage.Text("Could not write to the clipboard. Select the report text to copy it."),
                DiagnosticSeverity.Warning,
                exception));
        }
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

    private static int IndexOfOption<T>(
        IReadOnlyList<HistoryOption<T>> options,
        T value)
    {
        for (int index = 0; index < options.Count; index++)
        {
            if (EqualityComparer<T>.Default.Equals(options[index].Value, value))
            {
                return index;
            }
        }
        return -1;
    }
}
