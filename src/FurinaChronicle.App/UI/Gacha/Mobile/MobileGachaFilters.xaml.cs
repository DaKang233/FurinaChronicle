// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.ViewModels;

namespace FurinaChronicle.App.UI.Gacha;

public partial class MobileGachaFilters : ContentView
{
    public MobileGachaFilters(GachaAnalysisViewModel model)
    {
        InitializeComponent();
        Pool.ItemsSource = model.PoolFilters.Select(item => item.Name).ToArray();
        Pool.SelectedIndex = Math.Max(0, model.PoolFilters.ToList().IndexOf(model.SelectedPoolFilter!));
        Rank.ItemsSource = model.RankFilters.Select(item => item.Name).ToArray();
        Rank.SelectedIndex = Math.Max(0, model.RankFilters.ToList().IndexOf(model.SelectedRankFilter!));
        UseStart.IsChecked = model.HasStartDate;
        UseEnd.IsChecked = model.HasEndDate;
        Start.Date = model.StartDate;
        End.Date = model.EndDate;
        Newest.IsToggled = model.IsNewestFirst;
        PageSize.ItemsSource = model.DetailPageSizeOptions.ToArray();
        PageSize.SelectedItem = model.DetailPageSize;
    }

    internal bool Validate()
    {
        InvalidDates.IsVisible = UseStart.IsChecked && UseEnd.IsChecked && Start.Date > End.Date;
        return !InvalidDates.IsVisible;
    }

    internal void Apply(GachaAnalysisViewModel model, bool clear)
    {
        model.SelectedPoolFilter = model.PoolFilters[clear ? 0 : Math.Max(0, Pool.SelectedIndex)];
        model.SelectedRankFilter = model.RankFilters[clear ? 0 : Math.Max(0, Rank.SelectedIndex)];
        model.HasStartDate = !clear && UseStart.IsChecked;
        model.HasEndDate = !clear && UseEnd.IsChecked;
        model.StartDate = Start.Date ?? model.StartDate;
        model.EndDate = End.Date ?? model.EndDate;
        model.IsNewestFirst = clear || Newest.IsToggled;
        if (PageSize.SelectedItem is int size) model.DetailPageSize = size;
    }
}
