// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.ViewModels;

namespace FurinaChronicle.App.UI.Gacha;

public partial class HistoryView : ContentView
{
    public HistoryView()
    {
        InitializeComponent();
        bool isAndroid = OperatingSystem.IsAndroid();
        DesktopLayout.IsVisible = !isAndroid;
        MobileLayout.IsVisible = isAndroid;
        ShowMobileList();
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        ShowMobileList();
    }

    private void OnMobileHistoryItemClicked(object? sender, EventArgs e)
    {
        if (sender is not Button button ||
            button.CommandParameter is not GachaHistoryDisplayItem item ||
            BindingContext is not GachaAnalysisViewModel viewModel)
        {
            return;
        }

        viewModel.SelectedHistoryItem = item;
        MobileListLayout.IsVisible = false;
        MobileDetailLayout.IsVisible = true;
    }

    private async void OnVersionChanged(object? sender, EventArgs e)
    {
        if (BindingContext is not GachaAnalysisViewModel model || model.IsBusy ||
            sender is not Picker { SelectedItem: GachaHistoryVersionOption version } ||
            model.SelectedHistoryVersion == version || !model.HistoryVersions.Contains(version)) return;

        await model.SelectHistoryVersionCommand.ExecuteAsync(version);
    }

    private void OnMobileBackClicked(object? sender, EventArgs e) =>
        ShowMobileList();

    internal bool TryGoBack()
    {
        if (!MobileDetailLayout.IsVisible) return false;
        ShowMobileList();
        return true;
    }

    private void ShowMobileList()
    {
        if (!OperatingSystem.IsAndroid())
        {
            return;
        }

        MobileListLayout.IsVisible = true;
        MobileDetailLayout.IsVisible = false;
    }
}
