// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Presentation.Chronicle;

namespace FurinaChronicle.App.UI.Pages;

public partial class ChroniclePage : ContentPage
{
    private readonly ChroniclePageViewModel viewModel;

    public ChroniclePage(ChroniclePageViewModel viewModel)
    {
        InitializeComponent();
        this.viewModel = viewModel ??
            throw new ArgumentNullException(nameof(viewModel));
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await viewModel.InitializeAsync();
    }

    protected override void OnDisappearing()
    {
        viewModel.CancelActiveLoad();
        base.OnDisappearing();
    }

    private void OnToggleFiltersClicked(object? sender, EventArgs e)
    {
        AdvancedFilters.IsVisible = !AdvancedFilters.IsVisible;
        if (sender is Button button)
        {
            button.Text = AdvancedFilters.IsVisible ? AppLanguage.Text("Hide filters") : AppLanguage.Text("Filters");
        }
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (height > 0 && AdvancedFilters is not null)
        {
            AdvancedFilters.MaximumHeightRequest = Math.Min(230, height * 0.45);
        }
    }

    private async void OnEntrySelected(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is CollectionView list && e.CurrentSelection.FirstOrDefault() is ChronicleEntryDisplay entry)
        {
            list.SelectedItem = null;
            await DisplayAlertAsync(entry.Title, entry.DetailsText, AppLanguage.Text("Close"));
        }
    }
}
