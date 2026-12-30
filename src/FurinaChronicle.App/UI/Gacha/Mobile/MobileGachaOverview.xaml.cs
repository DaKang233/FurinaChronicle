// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using System.ComponentModel;
using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.UI.Gacha;

public partial class MobileGachaOverview : ContentView
{
    private readonly ObservableCollection<MobileGachaPrize> prizes = [];
    private GachaAnalysisViewModel? model;
    private GachaPoolSummary? pool;
    private CancellationTokenSource? artwork;
    private bool rendering;

    public MobileGachaOverview(EventHandler onDataActions)
    {
        InitializeComponent();
        EmptyActions.Clicked += onDataActions;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object? sender, EventArgs e) => Attach();

    private void OnUnloaded(object? sender, EventArgs e)
    {
        if (model is not null) model.PropertyChanged -= OnModelChanged;
        model = null;
        CancelArtwork();
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (IsLoaded) Attach();
    }

    private void Attach()
    {
        if (model is not null) model.PropertyChanged -= OnModelChanged;
        model = BindingContext as GachaAnalysisViewModel;
        if (model is not null) model.PropertyChanged += OnModelChanged;
        ShowSummary();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GachaAnalysisViewModel.Overview)) ShowSummary();
        if (e.PropertyName is nameof(GachaAnalysisViewModel.IsBusy) or nameof(GachaAnalysisViewModel.HasError))
            UpdateEmptyState();
    }

    private void UpdateEmptyState()
    {
        Records.IsVisible = pool is not null;
        Empty.IsVisible = pool is null && model is { IsBusy: false, HasError: false };
    }

    private void ShowSummary()
    {
        CancelArtwork();
        var summary = model?.Overview;
        pool = summary?.SelectPool(model?.PreferredPool);
        UpdateEmptyState();
        PoolStrip.Clear();
        OverviewHeader.BindingContext = summary;
        if (summary is null || pool is null)
        {
            Records.ItemsSource = null;
            PoolMetrics.BindingContext = null;
            prizes.Clear();
            return;
        }

        foreach (GachaPoolSummary item in summary.Pools)
        {
            var button = new Button
            {
                Text = summary.Pools.Count <= 2 ? item.Card.Title : item.ShortTitle,
                CommandParameter = item, FontSize = 14, CornerRadius = 18,
                MinimumWidthRequest = 52, MinimumHeightRequest = 44, Padding = new Thickness(12, 2)
            };
            SemanticProperties.SetDescription(button, item.Card.Title);
            button.Clicked += OnPoolClicked;
            button.Loaded += OnPoolButtonLoaded;
            PoolStrip.Add(button);
        }
        SizePoolButtons();
        ShowPool();
    }

    private void OnPoolButtonLoaded(object? sender, EventArgs e)
    {
        if (sender is Button button && button.CommandParameter == pool && PoolStrip.Children.Contains(button))
            _ = PoolScroller.ScrollToAsync(button, ScrollToPosition.MakeVisible, false);
    }

    private void SizePoolButtons()
    {
        int count = PoolStrip.Children.Count;
        if (count < 2 || Records.Width <= 0) return;
        double width = Math.Floor((Records.Width - PoolStrip.Spacing * (count - 1)) / count);
        foreach (Button button in PoolStrip.Children.Cast<Button>())
            button.MinimumWidthRequest = Math.Max(52, width);
    }

    private void OnPoolClicked(object? sender, EventArgs e)
    {
        if (model is null || sender is not Button { CommandParameter: GachaPoolSummary selected } button || selected == pool) return;
        pool = selected;
        model.PreferredPool = selected.Group;
        _ = PoolScroller.ScrollToAsync(button, ScrollToPosition.MakeVisible, true);
        ShowPool();
    }

    private void ShowPool()
    {
        if (pool is null || model is null) return;
        rendering = true;
        try
        {
            foreach (Button button in PoolStrip.Children.Cast<Button>())
            {
                bool active = button.CommandParameter == pool;
                button.FontAttributes = active ? FontAttributes.Bold : FontAttributes.None;
                button.SetAppThemeColor(BackgroundColorProperty,
                    active ? Color.FromArgb("#E7E0FF") : Colors.Transparent,
                    active ? Color.FromArgb("#44356D") : Colors.Transparent);
                button.SetAppThemeColor(Button.TextColorProperty,
                    Color.FromArgb(active ? "#452599" : "#635F74"),
                    Color.FromArgb(active ? "#F6F0FF" : "#C7C1D6"));
            }

            var card = pool.Card;
            PoolMetrics.BindingContext = pool;
            Since.Text = pool.SinceLabel is null ? card.Title :
                $"{pool.SinceLabel}  {(pool.SinceTop is int count ? AppLanguage.Format($"{count} pulls") : "—")}";
            Adjusted.IsVisible = card.CanShowTruePulls;
            TruePulls.IsToggled = card.IsShowingTruePulls;
            Note.Text = card.IntervalNote;
            Note.IsVisible = !card.IsArchiveMode;
            LayoutToggle.IsVisible = card.CanChangeLayout;
            HistoryTitle.Text = card.IsShowingTruePulls ? AppLanguage.Text("Featured history") : card.HistoryLabel;
            CancelArtwork();
            Records.ItemsSource = null;
            prizes.Clear();
            UpdateLayout();
            AppendPrizes();
            Records.ItemsSource = prizes;
        }
        finally
        {
            rendering = false;
        }
    }

    private void OnLayoutClicked(object? sender, EventArgs e)
    {
        if (pool is null || model is null) return;
        model.IsFiveStarGridMode = !model.IsFiveStarGridMode;
        Records.ItemsSource = null;
        UpdateLayout();
        Records.ItemsSource = prizes;
    }

    private void OnViewportChanged(object? sender, EventArgs e)
    {
        SizePoolButtons();
        if (pool is not null && model is not null) UpdateLayout();
    }

    private void UpdateLayout()
    {
        bool grid = model!.IsFiveStarGridMode || pool!.Card.IsArchiveMode;
        LayoutToggle.Text = AppLanguage.Text(grid ? "List" : "Grid");
        int span = grid ? Math.Max(1, (int)(Records.Width / 62)) : 1;
        var layout = (GridItemsLayout)Records.ItemsLayout;
        if (layout.Span != span) layout.Span = span;
        Records.ItemTemplate = (DataTemplate)Resources[grid ? "GridTemplate" : "ListTemplate"];
    }

    private void OnTruePullsToggled(object? sender, ToggledEventArgs e)
    {
        if (rendering || pool is null || e.Value == pool.Card.IsShowingTruePulls) return;
        pool.Card.ToggleTruePulls();
        ShowPool();
    }

    private async void OnStatsClicked(object? sender, EventArgs e)
    {
        if (pool is null) return;
        var panel = new VerticalStackLayout { Spacing = 12 };
        panel.Add(new Label { Text = pool.Card.Statistics, LineHeight = 1.4 });
        if (pool.Card.CanShowTruePulls)
            panel.Add(new Label { Text = AppLanguage.Text("Actual pulls shows featured 5-stars only. The count includes every pull since the previous featured 5-star."), FontSize = 13 });
        if (!pool.Card.IsArchiveMode)
            panel.Add(new Label { Text = pool.Card.IntervalNote, FontSize = 13 });
        await MobileSheet.ShowAsync(this, pool.Card.Title, panel);
    }

    private async void OnGridPrizeTapped(object? sender, TappedEventArgs e)
    {
        if (pool is null || e.Parameter is not MobileGachaPrize prize) return;
        var panel = new VerticalStackLayout { Spacing = 8 };
        panel.Add(new Label { Text = $"{pool.Card.Title} · {prize.Row.Rank} · {prize.Value}" });
        if (!string.IsNullOrWhiteSpace(prize.Row.DetailText))
            panel.Add(new Label { Text = prize.Row.DetailText, FontSize = 13 });
        if (prize.Row.FromStart)
            panel.Add(new Label { Text = pool.Card.IntervalNote, FontSize = 13 });
        await MobileSheet.ShowAsync(this, prize.Row.Name, panel);
    }

    private void OnLoadMore(object? sender, EventArgs e)
    {
        if (pool is null) return;
        pool.Card.LoadMore();
        AppendPrizes();
    }

    private void AppendPrizes()
    {
        var card = pool!.Card;
        var added = card.VisibleItems.Skip(prizes.Count).Select(row => new MobileGachaPrize(row)).ToArray();
        foreach (var prize in added) prizes.Add(prize);
        NoPrizes.IsVisible = prizes.Count == 0;
        More.IsVisible = card.CanLoadMore;
        More.Text = card.LoadMoreText;
        artwork ??= new();
        _ = model!.LoadIconsAsync(added, artwork.Token);
    }

    private void CancelArtwork()
    {
        artwork?.Cancel();
        artwork?.Dispose();
        artwork = null;
    }
}
