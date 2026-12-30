// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.UI.Gacha;

public partial class MobileGachaDetails : ContentView
{
    private readonly EventHandler recordClicked;

    public MobileGachaDetails(EventHandler onRecordClicked)
    {
        recordClicked = onRecordClicked;
        InitializeComponent();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        bool wide = width >= 500;
        if (wide == (Grid.GetColumn(Pager) == 1)) return;
        Grid.SetColumnSpan(Filters, wide ? 1 : 2);
        Grid.SetColumnSpan(Pager, wide ? 1 : 2);
        Grid.SetColumn(Pager, wide ? 1 : 0);
        Grid.SetRow(Pager, wide ? 0 : 2);
    }

    private void OnRowClicked(object? sender, EventArgs e) => recordClicked(sender, e);

    private async void OnFiltersClicked(object? sender, EventArgs e)
    {
        if (BindingContext is not GachaAnalysisViewModel model || model.IsBusy) return;
        var filters = new MobileGachaFilters(model);
        string apply = AppLanguage.Text("Apply filters");
        string clear = AppLanguage.Text("Clear filters");
        string? choice = await MobileSheet.ShowAsync(this, AppLanguage.Text("Filters"), filters, [apply, clear], validate: filters.Validate);
        if (choice is null || BindingContext != model || model.IsBusy) return;
        filters.Apply(model, choice == clear);
        await model.ApplyDetailFiltersCommand.ExecuteAsync(null);
        if (model.DetailRecords.Count > 0) Entries.ScrollTo(0, animate: false);
    }
}
