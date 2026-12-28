// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using FurinaChronicle.Presentation.Diagnostics;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.Inventory;
using FurinaChronicle.Windows.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using FurinaChronicle.Windows.Converters;
using Windows.Storage;
using static FurinaChronicle.Presentation.Localization.AppLanguage;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class BagHistoryPage : UserControl
{
    private readonly BagHistoryState state;
    private readonly CollectBag collect;
    private readonly IFilePickerService files;
    private readonly IDiagnosticService diagnostics;
    private CancellationTokenSource? active;
    private readonly WindowsYaeCollector yae;
    private readonly WindowsGamePaths gamePaths;
    private bool ready;
    private bool rendering = true;

    public BagHistoryPage(BagHistoryState state, CollectBag collect, IFilePickerService files,
        WindowsYaeCollector yae, WindowsGamePaths gamePaths, IDiagnosticService diagnostics)
    {
        this.state = state;
        this.collect = collect;
        this.files = files;
        this.diagnostics = diagnostics;
        this.yae = yae;
        this.gamePaths = gamePaths;
        InitializeComponent();
        SortPicker.ItemsSource = Enum.GetValues<BagSort>().Select(BagItemCard.SortLabel).ToArray();
        SortPicker.SelectedIndex = 0;
        rendering = false;
    }

    public bool IsBusy { get; private set; }

    public Task EnterAsync() => ReadAsync(state.EnterAsync);

    public void Leave()
    {
        active?.Cancel();
        Clear();
    }

    private void Clear()
    {
        ready = false;
        ContentPanel.Visibility = Visibility.Collapsed;
        Snapshots.ItemsSource = null;
        ChangedOnly.IsChecked = false;
        Cards.ItemsSource = null;
        Search.Text = "";
        SourceLabel.Text = "";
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

    private async void OnSnapshotsChanged(object sender, SelectionChangedEventArgs args)
    {
        if (rendering || !ready || active is not null) return;
        var ids = Snapshots.SelectedItems.OfType<BagSnapshotChoice>().Select(item => item.Id).ToArray();
        if (ids.ToHashSet().SetEquals(state.Selection.Select(item => item.Id))) return;
        await SelectItemsAsync(token => state.SelectAsync(ids, token));
    }

    private async void OnLatest(object sender, RoutedEventArgs args)
    {
        if (active is not null || state.Observations.Count == 0) return;
        var latest = state.Observations[0];
        await SelectItemsAsync(token => state.SelectAsync([latest.Id], token));
        if (ready) Snapshots.ScrollIntoView(latest);
    }

    private async void OnIntervalChanged(object sender, SelectionChangedEventArgs args)
    {
        int interval = IntervalPicker.SelectedIndex;
        if (rendering || active is not null || interval < 0 || state.IntervalIndex == interval) return;
        await SelectItemsAsync(token => state.SelectIntervalAsync(interval, token));
    }

    private async Task SelectItemsAsync(Func<CancellationToken, Task> action)
    {
        using var request = new CancellationTokenSource();
        active = request;
        UpdateActions();
        try
        {
            await action(request.Token);
            if (!request.IsCancellationRequested) RenderDetails();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
            {
                Clear();
                Problem(Text("Could not read local bag history. Reload and check the selected account."));
            }
        }
        finally
        {
            if (active == request)
            {
                active = null;
                UpdateActions();
            }
        }
    }

    private async Task ReadAsync(Func<CancellationToken, Task> read)
    {
        if (IsBusy) return;
        active?.Cancel();
        using var request = new CancellationTokenSource();
        active = request;
        Clear();
        UpdateActions();
        StatusLabel.Text = Text("Loading bag history…");
        try
        {
            await read(request.Token);
            if (!request.IsCancellationRequested) Render();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
                Problem(Text("Could not read local bag history. Reload and check the selected account."));
        }
        finally
        {
            if (active == request)
            {
                active = null;
                UpdateActions();
            }
        }
    }

    private void Render()
    {
        rendering = true;
        try
        {
            SetChoices(ArchivePicker, state.Archives, state.SelectedArchiveId);
            SetChoices(AccountPicker, state.Accounts, state.SelectedAccountId);
            Snapshots.ItemsSource = state.Observations;
            SourceLabel.Text = state.HasRecords ? BagHistoryState.SourceDescription
                : Text("Select a game account and confirm the destination before collecting with Embedded Yae.");
            ContentPanel.Visibility = state.HasRecords ? Visibility.Visible : Visibility.Collapsed;
            category = BagCategory.All;
            RenderDetails();
            ready = true;
        }
        finally { rendering = false; }
    }

    private static void SetChoices(ComboBox picker, IReadOnlyList<HistoryChoice> choices, Guid? selected)
    {
        picker.ItemsSource = choices;
        picker.SelectedItem = choices.FirstOrDefault(choice => choice.Id == selected);
    }

    private BagCategory category;

    private void RenderDetails()
    {
        bool wasRendering = rendering;
        rendering = true;
        try
        {
            var ids = state.Selection.Select(item => item.Id).ToHashSet();
            if (!ids.SetEquals(Snapshots.SelectedItems.OfType<BagSnapshotChoice>().Select(item => item.Id)))
            {
                Snapshots.SelectedItems.Clear();
                foreach (var item in state.Selection) Snapshots.SelectedItems.Add(item);
            }
            IntervalPicker.ItemsSource = state.Intervals;
            IntervalPicker.SelectedIndex = state.Intervals.Count > 0 ? state.IntervalIndex : -1;
            IntervalPicker.Visibility = state.Comparing ? Visibility.Visible : Visibility.Collapsed;
            ChangedOnly.Visibility = state.Comparing ? Visibility.Visible : Visibility.Collapsed;
            if (!state.Comparing) ChangedOnly.IsChecked = false;
            StatusLabel.Text = state.Summary;
            ComparisonNote.Text = state.ComparisonNote;
            if (!state.Tabs.Any(tab => tab.Category == category)) category = BagCategory.All;
            ViewTabs.SelectedItem = null;
            ViewTabs.Items.Clear();
            foreach (var tab in state.Tabs)
            {
                var button = new SelectorBarItem { Text = tab.Label, Tag = tab };
                AutomationProperties.SetAutomationId(button, "BagTab" + tab.Category);
                ViewTabs.Items.Add(button);
                if (tab.Category == category) ViewTabs.SelectedItem = button;
            }
            if (ViewTabs.SelectedItem is { } selected)
                _ = DispatcherQueue.TryEnqueue(() =>
                {
                    if (!ReferenceEquals(selected, ViewTabs.SelectedItem)) return;
                    if (category == BagCategory.All)
                        TabViewport.ChangeView(0, null, null, disableAnimation: true);
                    else
                        selected.StartBringIntoView();
                });
            RenderItems();
        }
        finally { rendering = wasRendering; }
    }

    private void OnTabSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (NextTabs is null || TabStrip.ActualWidth <= 0) return;
        PreviousTabs.Visibility = NextTabs.Visibility = ViewTabs.ActualWidth > TabStrip.ActualWidth + 1
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateTabButtons();
    }

    private void OnTabsScrolled(object sender, ScrollViewerViewChangedEventArgs args) => UpdateTabButtons();

    private void UpdateTabButtons()
    {
        if (NextTabs is null) return;
        PreviousTabs.IsEnabled = TabViewport.HorizontalOffset > 1;
        NextTabs.IsEnabled = TabViewport.HorizontalOffset + TabViewport.ViewportWidth + 1 < ViewTabs.ActualWidth;
    }

    private void OnScrollTabs(object sender, RoutedEventArgs args)
    {
        double step = Math.Max(80, TabViewport.ViewportWidth - 100);
        double target = TabViewport.HorizontalOffset + (ReferenceEquals(sender, NextTabs) ? step : -step);
        TabViewport.ChangeView(Math.Clamp(target, 0, TabViewport.ScrollableWidth), null, null);
    }

    private void OnViewChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (rendering || !ready || sender.SelectedItem?.Tag is not BagTab tab) return;
        sender.SelectedItem.StartBringIntoView();
        category = tab.Category;
        RenderItems();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs args)
    {
        if (!rendering && ready) RenderItems();
    }

    private void OnSortChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!rendering && ready) RenderItems();
    }

    private void OnChangeFilter(object sender, RoutedEventArgs args) => RenderItems();

    private void RenderItems()
    {
        var items = state.Items(category, Search.Text, (BagSort)SortPicker.SelectedIndex, ChangedOnly.IsChecked == true);
        Cards.ItemsSource = items;
        NoMatches.Visibility = items.Count == 0 && state.Rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (items.Count > 0) Cards.ScrollIntoView(items[0], ScrollIntoViewAlignment.Leading);
    }

    private async void OnItemClick(object sender, ItemClickEventArgs args)
    {
        if (!ready || active is not null || args.ClickedItem is not BagItemCard card ||
            !state.Rows.Contains(card) || IsBusy) return;
        IsBusy = true;
        try
        {
            var details = state.Details(card);
            var body = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 18, 0) };
            var top = new Grid { ColumnSpacing = 14 };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition());
            var art = new Grid { Width = 80, Height = 80, CornerRadius = new CornerRadius(8) };
            if (card.Rarity > 0)
                art.Children.Add(new Image
                {
                    Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(
                        new Uri($"ms-appx:///Assets/ItemRarity/{card.Background}")), Stretch = Stretch.UniformToFill,
                });
            if (((BagIconConverter)Resources["BagIcon"]).Load(card) is { } icon)
                art.Children.Add(new Image { Source = icon });
            else
                art.Children.Add(new TextBlock { Text = card.Placeholder, FontSize = 28,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            top.Children.Add(art);
            var title = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(title, 1);
            title.Children.Add(Line(card.Name, 19, true));
            title.Children.Add(Line(details.Subtitle, 13));
            title.Children.Add(Line($"{card.Stars}  ID {card.ItemId}", 12));
            top.Children.Add(title);
            body.Children.Add(top);
            body.Children.Add(Line(details.Period, 12));
            if (details.Comparing)
                body.Children.Add(Fields(state.DifferenceHeader + " · " + card.Change, Text("Earlier"), Text("Later"), true));
            foreach (var line in details.Lines)
                body.Children.Add(Fields(line.Label, line.Earlier, line.Value, line.Accent || line.Changed));
            foreach (var text in new[] { details.Effects, details.Description, details.Note })
                if (text.Length != 0) body.Children.Add(Line(text, 13));
            if (details.Identifiers.Length > 0)
                body.Children.Add(new Expander
                {
                    Header = Text("Source details"), HorizontalAlignment = HorizontalAlignment.Stretch,
                    Content = Line(details.Identifiers, 12),
                });
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, Title = Text("Item details"), CloseButtonText = Text("Close"),
                Content = new ScrollViewer { Content = body, MaxHeight = Math.Min(560, XamlRoot.Size.Height * 0.65) },
            };
            AutomationProperties.SetAutomationId(dialog, "BagItemDetails");
            await dialog.ShowAsync();

            Grid Fields(string label, string previous, string value, bool strong)
            {
                var grid = new Grid { ColumnSpacing = 8 };
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                if (details.Comparing) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.82, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.82, GridUnitType.Star) });
                grid.Children.Add(Line(label, 13));
                if (details.Comparing)
                {
                    var prior = Line(previous, 13);
                    prior.TextAlignment = TextAlignment.Right;
                    prior.Opacity = .72;
                    Grid.SetColumn(prior, 1);
                    grid.Children.Add(prior);
                }
                var next = Line(value, 13, strong);
                next.TextAlignment = TextAlignment.Right;
                Grid.SetColumn(next, details.Comparing ? 2 : 1);
                grid.Children.Add(next);
                return grid;
            }
        }
        catch (Exception) { Problem(Text("Could not display item details.")); }
        finally { IsBusy = false; }
    }

    private static TextBlock Line(string text, double size, bool emphasized = false) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
        FontSize = size, FontWeight = emphasized ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
    };

    private void UpdateActions()
    {
        bool idle = active is null;
        Busy.IsActive = !idle;
        ViewTabs.IsEnabled = Search.IsEnabled = SortPicker.IsEnabled = ChangedOnly.IsEnabled = idle;
        Cards.IsHitTestVisible = idle;
        ReloadButton.IsEnabled = idle;
        ArchivePicker.IsEnabled = idle && state.Archives.Count != 0;
        AccountPicker.IsEnabled = idle && ready && state.Accounts.Count != 0;
        PrepareButton.IsEnabled = idle && ready && state.Target is not null;
        ExportButton.IsEnabled = idle && ready && state.SelectedObservationId.HasValue;
        Snapshots.IsEnabled = LatestButton.IsEnabled = idle;
        IntervalPicker.IsEnabled = idle && state.Intervals.Count > 1;
    }

    private async void OnPrepare(object sender, RoutedEventArgs e)
    {
        if (!ready || active is not null || state.Target is not { } target) return;
        using var request = new CancellationTokenSource();
        active = request;
        IsBusy = true;
        UpdateActions();
        bool saved = false;
        try
        {
            var observation = await collect.ExecuteAsync(target, ConfirmCaptureAsync, request.Token);
            if (observation is null)
            {
                StatusLabel.Text = state.Summary;
                return;
            }
            saved = true;
            CancelButton.IsEnabled = false;
            await state.EnterAsync();
            if (state.SelectedObservationId != observation.SnapshotId) await state.SelectAsync([observation.SnapshotId]);
            Render();
            StatusLabel.Text = Text("Bag snapshot saved.") + " " + state.Summary;
        }
        catch (Exception) when (saved)
        {
            Clear();
            Problem(Text("The snapshot was saved. Reload to see it."));
        }
        catch (OperationCanceledException)
        {
            StatusLabel.Text = Text("Collection canceled. No snapshot was saved.");
        }
        catch (Exception error) when (error is InvalidDataException or TimeoutException)
        {
            Problem(error.Message);
        }
        catch (Exception) { Problem(Text("Could not save a bag snapshot. Check the source and the selected game account.")); }
        finally
        {
            PrepareButton.Visibility = Visibility.Visible;
            CancelButton.Visibility = Visibility.Collapsed;
            active = null;
            IsBusy = false;
            UpdateActions();
        }
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        if (!ready || active is not null || !state.HasRecords) return;
        using var request = new CancellationTokenSource();
        active = request;
        IsBusy = true;
        UpdateActions();
        try
        {
            var file = await files.PickSaveFileAsync("furina-bag-history", "Markdown", ".md");
            if (file is null) return;
            var data = await Task.Run(async () => Encoding.UTF8.GetBytes(await state.ExportMarkdownAsync(request.Token)), request.Token);
            await FileIO.WriteBytesAsync(file, data);
            StatusLabel.Text = Text("Bag history exported as Markdown.");
        }
        catch (Exception) { Problem(Text("Could not save the export. Check the save location.")); }
        finally
        {
            active = null;
            IsBusy = false;
            UpdateActions();
        }
    }

    private void Problem(string message)
    {
        StatusLabel.Text = message;
        try
        {
            diagnostics.Report(new DiagnosticEvent(NotificationCategory.Collection, "bag",
                Text("Bag history"), message, DiagnosticSeverity.Warning));
        }
        catch (Exception) { }
    }
}
