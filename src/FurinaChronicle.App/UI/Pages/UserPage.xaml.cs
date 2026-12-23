// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.App.UI.Pages;

public partial class UserPage : ContentPage
{
    private UserPageViewModel ViewModel =>
        (UserPageViewModel)BindingContext;

    private readonly IServiceProvider serviceProvider;

    public UserPage(
        UserPageViewModel viewModel,
        IServiceProvider serviceProvider)
    {
        InitializeComponent();
        BindingContext = viewModel;
        this.serviceProvider = serviceProvider;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await ViewModel.InitializeAsync();
    }

    private async void OnSettingsClicked(object? sender, EventArgs e) =>
        await Navigation.PushAsync(serviceProvider.GetRequiredService<SettingsPage>());

    private async void OnMainlandLoginClicked(object? sender, EventArgs e)
    {
        await OpenLoginRootAsync(
            serviceProvider.GetRequiredService<MainlandLoginMethodPage>());
    }

    private async void OnHoYoLabLoginClicked(object? sender, EventArgs e)
    {
        await OpenLoginRootAsync(
            serviceProvider.GetRequiredService<HoYoLabPasswordLoginPage>());
    }

    private async Task OpenLoginRootAsync(ContentPage page)
    {
        if (OperatingSystem.IsWindows())
        {
            await Navigation.PushModalAsync(
                new NavigationPage(page));
        }
        else
        {
            await Navigation.PushAsync(page);
        }
    }

    private async void OnDeleteClicked(object? sender, EventArgs e)
    {
        if (ViewModel.SelectedAccount is null)
        {
            return;
        }

        bool confirmed = await DisplayAlertAsync(
            AppLanguage.Text("Delete HoYoverse account"),
            AppLanguage.Format($"Delete {ViewModel.SelectedAccount.DisplayName}? This keeps your local gacha archives."),
            AppLanguage.Text("Delete"),
            AppLanguage.Text("Cancel"));
        if (confirmed)
        {
            await ViewModel.DeleteSelectedAsync();
        }
    }

    private async void OnReloadClicked(object? sender, EventArgs e)
    {
        await ViewModel.ReloadAsync();
    }

    private async void OnAccountSelectionChanged(object? sender, EventArgs e)
    {
        if (sender is Picker picker)
        {
            await ViewModel.SelectAccountAsync(
                picker.SelectedItem as PassportAccountListItem);
        }
    }

    private async void OnRoleSelectionChanged(object? sender, EventArgs e)
    {
        if (sender is Picker picker)
        {
            await ViewModel.SelectRoleAsync(
                picker.SelectedItem as PassportGameRole);
        }
    }
}
