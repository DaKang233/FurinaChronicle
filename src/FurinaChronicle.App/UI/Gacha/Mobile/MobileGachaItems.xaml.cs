// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.UI.Gacha;

public partial class MobileGachaItems : ContentView
{
    private GachaAnalysisViewModel? model;
    private MobileGachaPrize[] entries = [];
    private CancellationTokenSource? artwork;
    private int requestedCount;

    public MobileGachaItems()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        if (BindingContext is not GachaAnalysisViewModel analysis) return;
        model = analysis;
        model.PropertyChanged += OnModelChanged;
        if (RankPicker.SelectedIndex < 0) RankPicker.SelectedIndex = 0;
        UpdateLayout();
        ShowItems();
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        if (model is not null) model.PropertyChanged -= OnModelChanged;
        model = null;
        CancelArtwork();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GachaAnalysisViewModel.ItemCards)) ShowItems();
        if (e.PropertyName == nameof(GachaAnalysisViewModel.RankFilters)) RankPicker.SelectedIndex = 0;
    }

    private void ShowItems()
    {
        if (model is null) return;
        entries = model.ItemCards.Select(item => new MobileGachaPrize(item.Icon with { Item = item })).ToArray();
        ApplyFilter();
    }

    private void CancelArtwork()
    {
        artwork?.Cancel();
        artwork?.Dispose();
        artwork = null;
    }

    private void OnRankChanged(object? sender, EventArgs e) => ApplyFilter();

    private void ApplyFilter()
    {
        if (model is null) return;
        CancelArtwork();
        int? rank = (RankPicker.SelectedItem as RankFilterOption)?.Value;
        var filtered = rank is null ? entries : entries.Where(item => item.Row.Rarity == rank).ToArray();
        requestedCount = 0;
        Items.ItemsSource = filtered;
        RequestIcons(0);
    }

    private void OnScrolled(object? sender, ItemsViewScrolledEventArgs e) => RequestIcons(e.LastVisibleItemIndex);

    private void RequestIcons(int lastVisibleIndex)
    {
        if (model is null || Items.ItemsSource is not MobileGachaPrize[] items ||
            requestedCount >= items.Length || requestedCount > lastVisibleIndex + 12) return;
        int next = Math.Min(items.Length, lastVisibleIndex + 36);
        var batch = items[requestedCount..next];
        requestedCount = next;
        artwork ??= new();
        _ = model.LoadIconsAsync(batch, artwork.Token);
    }

    private void OnLayoutClicked(object? sender, EventArgs e)
    {
        if (model is null) return;
        model.IsItemGridMode = !model.IsItemGridMode;
        var source = Items.ItemsSource;
        Items.ItemsSource = null;
        UpdateLayout();
        Items.ItemsSource = source;
    }

    private void OnSizeChanged(object? sender, EventArgs e) => UpdateLayout();

    private void UpdateLayout()
    {
        if (model is null) return;
        bool grid = model.IsItemGridMode;
        LayoutToggle.Text = AppLanguage.Text(grid ? "List" : "Grid");
        ((GridItemsLayout)Items.ItemsLayout).Span = grid ? Math.Max(1, (int)(Items.Width / 76)) : 1;
        Items.ItemTemplate = (DataTemplate)Resources[grid ? "ItemGrid" : "ItemList"];
    }

    private async void OnItemClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: MobileGachaPrize entry } || entry.Row.Item is not { } card) return;
        card.OpenDetails();
        var panel = new VerticalStackLayout { Spacing = 8, BindingContext = card };
        var icon = new GachaItemIconView
        {
            IconSource = entry.Icon, RankType = card.Rank, CountText = entry.Value,
            DetailText = card.Icon.Rank, HorizontalOptions = LayoutOptions.Center
        };
        panel.Add(icon);
        if (!string.IsNullOrWhiteSpace(card.Icon.ItemType))
            panel.Add(new Label { Text = card.Icon.ItemType, FontSize = 13, HorizontalTextAlignment = TextAlignment.Center });
        var count = new Label { FontSize = 13, HorizontalTextAlignment = TextAlignment.Center };
        count.SetBinding(Label.TextProperty, static (GachaItemCard item) => item.TimeCountText);
        panel.Add(count);
        var times = new Label { FontSize = 14, HorizontalTextAlignment = TextAlignment.Center, LineHeight = 1.4 };
        times.SetBinding(Label.TextProperty, static (GachaItemCard item) => item.TimesText);
        panel.Add(times);
        var more = new Button { Text = AppLanguage.Text("Load more"), Command = card.LoadMoreTimesCommand };
        more.SetBinding(IsVisibleProperty, static (GachaItemCard item) => item.CanLoadMoreTimes);
        panel.Add(more);
        await MobileSheet.ShowAsync(this, card.Icon.Name, panel);
    }
}
