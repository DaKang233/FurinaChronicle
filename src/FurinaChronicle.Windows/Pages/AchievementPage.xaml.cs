// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Diagnostics;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Windows.Composition;
using FurinaChronicle.Windows.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class AchievementPage : UserControl
{
    private readonly AchievementState state;
    private readonly WindowsYaeCollector yae;
    private readonly WindowsGamePaths gamePaths;
    private readonly IFilePickerService files;
    private readonly WindowsVersionInfo version;
    private readonly INotificationCenter notifications;
    private readonly IDiagnosticService diagnostics;
    private CancellationTokenSource? active;
    private bool ready;
    private bool rendering = true;

    public AchievementPage(AchievementState state, WindowsYaeCollector yae, WindowsGamePaths gamePaths,
        IFilePickerService files, WindowsVersionInfo version,
        INotificationCenter notifications, IDiagnosticService diagnostics)
    {
        this.state = state;
        this.yae = yae;
        this.gamePaths = gamePaths;
        this.files = files;
        this.version = version;
        this.notifications = notifications;
        this.diagnostics = diagnostics;
        InitializeComponent();
        StatusPicker.ItemsSource = AchievementOptions.FilterLabels;
        StatusPicker.SelectedIndex = 0;
        rendering = false;
    }

    // Only transfers block navigation and exit. Ordinary reads can be cancelled on leave.
    public bool IsBusy { get; private set; }

    public Task EnterAsync() => ReadAsync(state.EnterAsync);

    public void Leave()
    {
        active?.Cancel();
        ClearRecords();
    }

    private void ClearRecords()
    {
        ready = false;
        DetailPanel.Visibility = EmptyPanel.Visibility = Visibility.Collapsed;
        GroupList.ItemsSource = RecordList.ItemsSource = null;
        Recorded.Text = Completed.Text = RewardTaken.Text = "—";
    }

    private async void OnReload(object sender, RoutedEventArgs e) => await EnterAsync();

    private async void OnArchiveChanged(object sender, SelectionChangedEventArgs e)
    {
        if (rendering || active is not null || ArchivePicker.SelectedItem is not HistoryChoice choice ||
            choice.Id == state.SelectedArchiveId) return;
        await ReadAsync(token => state.SelectArchiveAsync(choice.Id, token));
    }

    private async void OnAccountChanged(object sender, SelectionChangedEventArgs e)
    {
        if (rendering || active is not null || AccountPicker.SelectedItem is not HistoryChoice choice ||
            choice.Id == state.SelectedAccountId) return;
        await ReadAsync(token => state.SelectAccountAsync(choice.Id, token));
    }

    private async Task ReadAsync(Func<CancellationToken, Task> read)
    {
        if (IsBusy) return;
        active?.Cancel();
        using var request = new CancellationTokenSource();
        active = request;
        ClearRecords();
        UpdateActions();
        StatusText.Text = AppLanguage.Text("Loading local achievements…");
        try
        {
            await read(request.Token);
            if (!request.IsCancellationRequested) Render();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
                ReportProblem(AppLanguage.Text("Could not load achievements"), AppLanguage.Text("Could not read local records. Try reloading."));
        }
        finally
        {
            if (ReferenceEquals(active, request))
            {
                active = null;
                UpdateActions();
            }
        }
    }

    private void UpdateActions()
    {
        bool idle = active is null;
        BusyRing.IsActive = !idle;
        BusyRing.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        GroupList.IsEnabled = SearchBox.IsEnabled = StatusPicker.IsEnabled = ReloadButton.IsEnabled = idle;
        ArchivePicker.IsEnabled = idle && state.Archives.Count != 0;
        AccountPicker.IsEnabled = idle && state.Accounts.Count != 0;
        bool available = idle && ready && state.HasAccount;
        CollectButton.IsEnabled = ImportButton.IsEnabled = available;
        ExportButton.IsEnabled = available && state.HasRecords;
    }

    private void Render()
    {
        rendering = true;
        try
        {
            ArchivePicker.ItemsSource = state.Archives;
            ArchivePicker.SelectedItem = state.Archives.FirstOrDefault(c => c.Id == state.SelectedArchiveId);
            AccountPicker.ItemsSource = state.Accounts;
            AccountPicker.SelectedItem = state.Accounts.FirstOrDefault(c => c.Id == state.SelectedAccountId);
            StatusText.Text = state.StatusText;
            if (!state.HasAccount)
            {
                EmptyPanel.Visibility = Visibility.Visible;
                return;
            }

            Recorded.Text = state.RecordedCount.ToString("N0");
            Completed.Text = $"{state.CompletedCount:N0} / {state.Groups[0].Total:N0}";
            RewardTaken.Text = state.RewardTakenCount.ToString("N0");
            GroupList.ItemsSource = state.Groups;
            GroupList.SelectedItem = state.Groups.First(g => g.Id == state.SelectedGroup);
            DetailPanel.Visibility = Visibility.Visible;
            ready = true;
        }
        finally
        {
            rendering = false;
        }
        ApplyFilter();
    }

    private void OnGroupChanged(object sender, SelectionChangedEventArgs e) => ApplyFilter();
    private void OnStatusChanged(object sender, SelectionChangedEventArgs e) => ApplyFilter();
    private void OnSearchChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void ApplyFilter()
    {
        if (rendering || !ready || GroupList.SelectedItem is not AchievementGroup group || StatusPicker.SelectedIndex < 0)
            return;
        state.Filter(group.Id, SearchBox.Text, StatusPicker.SelectedIndex);
        ResultCount.Text = AppLanguage.Format($"{state.Rows.Count:N0} results");
        RecordList.ItemsSource = state.Rows;
        NoMatches.Visibility = state.Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ReportProblem(string title, string message)
    {
        StatusText.Text = message;
        try
        {
            diagnostics.Report(new DiagnosticEvent(NotificationCategory.Collection, "achievements",
                title, message, DiagnosticSeverity.Warning));
        }
        catch (Exception)
        {
            // The page still shows the problem if diagnostics are unavailable.
        }
    }
}
