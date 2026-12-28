// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text;
using FurinaChronicle.App.Exporting;
using FurinaChronicle.Presentation.History;
using static FurinaChronicle.Presentation.Localization.AppLanguage;

namespace FurinaChronicle.App.UI.Pages;

public partial class BagHistoryPage : ContentPage
{
    private readonly BagHistoryState state;
    private CancellationTokenSource? reading;
    private bool active;
    private bool rendering;
    private bool exporting;
    private bool? wide;
    private bool compact;
    private BagCategory category;

    public BagHistoryPage(BagHistoryState state)
    {
        this.state = state;
        InitializeComponent();
        IntervalPicker.ItemDisplayBinding = Binding.Create(static (BagInterval interval) => interval.Label);
        SortPicker.ItemsSource = Enum.GetValues<BagSort>().Select(BagItemCard.SortLabel).ToArray();
        SortPicker.SelectedIndex = 0;
        foreach (Picker picker in new[] { ArchivePicker, AccountPicker })
        {
            picker.ItemDisplayBinding = Binding.Create(static (HistoryChoice choice) => choice.Label);
#if ANDROID
            picker.HandlerChanged += (sender, _) =>
            {
                if (sender is not Picker { Handler.PlatformView: Android.Widget.TextView input }) return;
                input.SetSingleLine(false);
                input.SetMaxLines(compact ? 1 : 3);
                input.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                input.SetHorizontallyScrolling(false);
            };
#endif
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        active = true;
        if (!exporting) await ReadAsync(state.EnterAsync);
    }

    protected override void OnDisappearing()
    {
        active = false;
        reading?.Cancel();
        CloseDetails();
        base.OnDisappearing();
    }

    private bool CanSelect => active && !rendering && reading is null && !exporting && !Overlay.IsVisible;

    private async void OnReload(object? sender, EventArgs e)
    {
        if (CanSelect) await ReadAsync(state.EnterAsync);
    }

    private async void OnArchiveChanged(object? sender, EventArgs e)
    {
        if (CanSelect && ArchivePicker.SelectedItem is HistoryChoice choice && choice.Id != state.SelectedArchiveId)
            await ReadAsync(token => state.SelectArchiveAsync(choice.Id, token));
    }

    private async void OnAccountChanged(object? sender, EventArgs e)
    {
        if (CanSelect && AccountPicker.SelectedItem is HistoryChoice choice && choice.Id != state.SelectedAccountId)
            await ReadAsync(token => state.SelectAccountAsync(choice.Id, token));
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 0 || height <= 0 || Browser is null) return;
        bool shortScreen = height < 440 && width >= 540;
        bool side = shortScreen || width >= 740;
        if (wide == side && compact == shortScreen) return;
        compact = shortScreen;
        Body.ColumnDefinitions[0].Width = new GridLength(side ? 190 : 0);
        Grid.SetColumnSpan(Selectors, compact ? 1 : 2);
        Grid.SetColumnSpan(StatusPanel, compact ? 1 : 2);
        Grid.SetColumnSpan(SourceLabel, compact ? 1 : 2);
        Grid.SetColumnSpan(ArchivePicker, compact ? 2 : 1);
        Grid.SetColumnSpan(AccountPicker, compact ? 2 : 1);
        Grid.SetColumn(AccountPicker, compact ? 0 : 1);
        Grid.SetRow(AccountPicker, compact ? 1 : 0);
#if ANDROID
        foreach (Picker picker in new[] { ArchivePicker, AccountPicker })
            if (picker.Handler?.PlatformView is Android.Widget.TextView input) input.SetMaxLines(compact ? 1 : 3);
#endif
        Grid.SetColumn(History, side ? 0 : 1);
        Grid.SetRowSpan(History, side ? 2 : 1);
        int firstRow = compact ? 0 : side ? 3 : 4;
        Grid.SetRow(Browser, firstRow);
        Grid.SetRowSpan(Browser, 5 - firstRow);
        SnapshotHeading.IsVisible = side && !compact;
        if (wide != side)
        {
            wide = side;
            Snapshots.HeightRequest = side ? -1 : 68;
            Snapshots.ItemsLayout = new LinearItemsLayout(side ? ItemsLayoutOrientation.Vertical : ItemsLayoutOrientation.Horizontal);
        }
    }

    private void OnCardsSized(object? sender, EventArgs args)
    {
        if (Cards.Width > 0) CardLayout.Span = Math.Clamp((int)((Cards.Width + 6) / 112), 1, 12);
    }

    private async void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!CanSelect) return;
        var selected = e.CurrentSelection.OfType<BagSnapshotChoice>().Select(item => item.Id).ToArray();
        if (selected.ToHashSet().SetEquals(state.Selection.Select(item => item.Id))) return;
        await ReadAsync(token => state.SelectAsync(selected, token), selectionOnly: true);
    }

    private async void OnIntervalChanged(object? sender, EventArgs e)
    {
        int index = IntervalPicker.SelectedIndex;
        if (!CanSelect || index < 0 || index == state.IntervalIndex) return;
        await ReadAsync(token => state.SelectIntervalAsync(index, token), selectionOnly: true);
    }

    private async Task ReadAsync(Func<CancellationToken, Task> action, bool selectionOnly = false)
    {
        reading?.Cancel();
        using var request = new CancellationTokenSource();
        reading = request;
        if (!selectionOnly)
        {
            History.IsVisible = Browser.IsVisible = false;
            Cards.ItemsSource = null;
            Snapshots.ItemsSource = null;
            category = BagCategory.All;
            Search.Text = "";
            SourceLabel.Text = "";
            StatusLabel.Text = Text("Loading bag history…");
        }
        SetBusy(true);
        try
        {
            await action(request.Token);
            if (!active || request.IsCancellationRequested) return;
            if (!selectionOnly)
            {
                SetChoices(ArchivePicker, state.Archives, state.SelectedArchiveId);
                SetChoices(AccountPicker, state.Accounts, state.SelectedAccountId);
                Snapshots.ItemsSource = state.Observations;
                Snapshots.UpdateSelectedItems(state.Selection.Cast<object>().ToList());
                SourceLabel.Text = Text("Transfer inventory snapshots from Windows using a full backup (.fca).");
                SourceLabel.IsVisible = !state.HasRecords;
            }
            RenderDetails();
            History.IsVisible = Browser.IsVisible = state.HasRecords;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (active && !request.IsCancellationRequested)
            {
                History.IsVisible = Browser.IsVisible = false;
                AccountPicker.ItemsSource = null;
                StatusLabel.Text = Text("Could not read local bag history. Reload and check the selected account.");
            }
        }
        finally
        {
            if (reading == request)
            {
                reading = null;
                SetBusy(false);
            }
        }
    }

    private static void SetChoices(Picker picker, IReadOnlyList<HistoryChoice> choices, Guid? id)
    {
        picker.ItemsSource = choices.ToArray();
        picker.SelectedItem = choices.FirstOrDefault(choice => choice.Id == id);
        picker.IsEnabled = choices.Count != 0;
    }

    private void RenderDetails()
    {
        rendering = true;
        try
        {
            StatusLabel.Text = state.Summary;
            ComparisonNote.Text = state.ComparisonNote;
            IntervalPicker.ItemsSource = state.Intervals.ToArray();
            IntervalPicker.SelectedIndex = state.Comparing ? state.IntervalIndex : -1;
            IntervalPicker.IsVisible = state.Intervals.Count > 1;
            ChangeFilter.IsVisible = state.Comparing;
            if (!state.Comparing) ChangedOnly.IsChecked = false;
            if (!state.Tabs.Any(t => t.Category == category)) category = BagCategory.All;
            Tabs.Children.Clear();
            foreach (var tab in state.Tabs)
            {
                var button = new Button
                {
                    Text = tab.Label, FontSize = 13, Padding = new Thickness(10, 3), HeightRequest = 36,
                    MinimumHeightRequest = 36, CornerRadius = 10, CommandParameter = tab.Category,
                    AutomationId = "BagTab" + tab.Category,
                };
                button.Clicked += OnTab;
                if (tab.Category == category) button.Loaded += OnSelectedTabLoaded;
                Tabs.Children.Add(button);
            }
            RenderItems();
        }
        finally { rendering = false; }
    }

    private async void OnSelectedTabLoaded(object? sender, EventArgs args)
    {
        if (sender is not Button button) return;
        button.Loaded -= OnSelectedTabLoaded;
        if (!active || !Tabs.Children.Contains(button) || button.CommandParameter is not BagCategory selected ||
            selected != category) return;
        if (selected == BagCategory.All)
            await CategoryScroller.ScrollToAsync(0, 0, false);
        else
            await CategoryScroller.ScrollToAsync(button, ScrollToPosition.MakeVisible, false);
    }

    private void OnTab(object? sender, EventArgs e)
    {
        if (CanSelect && sender is Button { CommandParameter: BagCategory choice })
        {
            category = choice;
            RenderItems();
        }
    }

    private void RenderItems()
    {
        foreach (var button in Tabs.Children.OfType<Button>())
        {
            bool selected = button.CommandParameter is BagCategory tab && tab == category;
            button.SetAppThemeColor(BackgroundColorProperty,
                Color.FromArgb(selected ? "#235B89" : "#EDF0F5"), Color.FromArgb(selected ? "#225B84" : "#31333B"));
            button.SetAppThemeColor(Button.TextColorProperty,
                selected ? Colors.White : Color.FromArgb("#2E3A46"), Colors.White);
        }
        var visible = state.Items(category, Search.Text, (BagSort)SortPicker.SelectedIndex, ChangedOnly.IsChecked);
        Cards.ItemsSource = visible;
        NoMatches.IsVisible = visible.Count == 0 && state.Rows.Count != 0;
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (CanSelect) RenderItems();
    }

    private void OnSortChanged(object? sender, EventArgs e)
    {
        if (CanSelect) RenderItems();
    }

    private void OnFilterChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (CanSelect) RenderItems();
    }

    private async void OnItemTapped(object? sender, TappedEventArgs args)
    {
        if (!CanSelect || args.Parameter is not BagItemCard item || !state.Rows.Contains(item)) return;
        try
        {
            var details = state.Details(item);
            DetailBackground.Source = item.Background;
            DetailIcon.Source = BagIconConverter.Image(item);
            DetailPlaceholder.Text = item.Placeholder;
            DetailName.Text = item.Name;
            DetailId.Text = $"{item.Stars}  ID {item.ItemId}";
            DetailType.Text = details.Subtitle;
            Details.Children.Clear();
            Details.Children.Add(new Label { Text = details.Period, FontSize = 12, Opacity = .8 });
            if (details.Comparing) AddLine(state.DifferenceHeader + " · " + item.Change, Text("Earlier"), Text("Later"), true);
            foreach (var line in details.Lines) AddLine(line.Label, line.Earlier, line.Value, line.Accent || line.Changed);
            foreach (var paragraph in new[] { details.Effects, details.Description, details.Note, details.Identifiers })
                if (paragraph.Length != 0) Details.Children.Add(new Label { Text = paragraph, FontSize = 13 });
            Body.IsEnabled = false;
            Overlay.IsVisible = true;
            ReloadButton.IsEnabled = ExportButton.IsEnabled = false;
            await DetailScroll.ScrollToAsync(0, 0, false);

            void AddLine(string name, string before, string value, bool strong)
            {
                var line = new Grid { ColumnSpacing = 6 };
                line.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                line.Children.Add(new Label { Text = name, FontSize = 13 });
                if (details.Comparing)
                {
                    line.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(.8, GridUnitType.Star)));
                    line.Add(new Label { Text = before, FontSize = 13, Opacity = .8, HorizontalTextAlignment = TextAlignment.End }, 1);
                }
                line.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(.8, GridUnitType.Star)));
                line.Add(new Label
                {
                    Text = value, FontSize = 13, HorizontalTextAlignment = TextAlignment.End,
                    FontAttributes = strong ? FontAttributes.Bold : FontAttributes.None,
                }, line.ColumnDefinitions.Count - 1);
                Details.Children.Add(line);
            }
        }
        catch (Exception)
        {
            CloseDetails();
            StatusLabel.Text = Text("Could not display item details.");
        }
    }

    private void OnClose(object? sender, EventArgs args) => CloseDetails();

    private void CloseDetails()
    {
        if (!Overlay.IsVisible) return;
        Overlay.IsVisible = false;
        DetailIcon.Source = null;
        Details.Children.Clear();
        Body.IsEnabled = true;
        SetBusy(false);
    }

    protected override bool OnBackButtonPressed()
    {
        if (!Overlay.IsVisible) return base.OnBackButtonPressed();
        CloseDetails();
        return true;
    }

    private void SetBusy(bool value)
    {
        Busy.IsRunning = Busy.IsVisible = value;
        Selectors.IsEnabled = ReloadButton.IsEnabled = History.IsEnabled = Browser.IsEnabled = !value;
        ExportButton.IsEnabled = !value && Browser.IsVisible && state.SelectedObservationId.HasValue;
    }

    private async void OnExport(object? sender, EventArgs e)
    {
        if (!CanSelect || !Browser.IsVisible || !state.SelectedObservationId.HasValue) return;
        exporting = true;
        SetBusy(true);
        try
        {
            var data = await Task.Run(async () => Encoding.UTF8.GetBytes(await state.ExportMarkdownAsync()));
            if (!active) return;
            using var stream = new MemoryStream(data, writable: false);
            var result = await PlatformExportFileSaver.Default.SaveAsync("furina-bag-history.md", stream);
            StatusLabel.Text = result.IsSuccessful ? Text("Bag history exported as Markdown.")
                : result.IsCanceled ? Text("Export canceled.") : Text("Could not save the export. Check the save location.");
        }
        catch (Exception) { StatusLabel.Text = Text("Could not save the export. Check the save location."); }
        finally
        {
            exporting = false;
            SetBusy(false);
        }
    }
}

public sealed class BagIconConverter : IValueConverter
{
    internal static ImageSource? Image(BagItemCard card) => card.Icon.Length == 0 ? null :
        ImageSource.FromStream(() => card.OpenIcon() ?? Stream.Null);

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is BagItemCard card ? Image(card) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
