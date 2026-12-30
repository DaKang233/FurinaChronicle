// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.UI.Pages;

public partial class OverviewPage : ContentPage
{
    private readonly OverviewPageViewModel viewModel;
    private readonly ArchivePageViewModel archives;

    public OverviewPage(
        OverviewPageViewModel viewModel,
        UserPageViewModel userPageViewModel,
        ArchivePageViewModel archives)
    {
        InitializeComponent();
        this.viewModel = viewModel ??
            throw new ArgumentNullException(nameof(viewModel));
        this.archives = archives;
        BindingContext = viewModel;
        Avatar.BindingContext = userPageViewModel;
    }

    // UI-0/UI-1 are technical previews; keep them reachable only in the isolated
    // validation build so the product destinations stay focused.
    public bool ShowValidationTools =>
#if PHASE8C_VALIDATION
        true;
#else
        false;
#endif

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        ValidationToolsSection.IsVisible = ShowValidationTools;
        await viewModel.InitializeAsync();
    }

    protected override void OnDisappearing()
    {
        viewModel.CancelActiveLoad();
        base.OnDisappearing();
    }

    private async void OnContinueGachaClicked(object? sender, EventArgs e)
    {
        await NavigateAsync("gacha-page");
    }

    private async void OnOpenChronicleClicked(object? sender, EventArgs e)
    {
        await NavigateAsync("//main/chronicle");
    }

    private async void OnOpenDataHubClicked(object? sender, EventArgs e)
    {
        await NavigateAsync("//main/data");
    }

    private async void OnCreateArchiveClicked(object? sender, EventArgs e)
    {
        if (navigating || archives.IsBusy) return;
        navigating = true;
        try
        {
            if (await ArchivePage.RequestNewArchiveNameAsync(this) is not { } name) return;
            await archives.CreateArchiveAsync(name);
            if (Shell.Current is not { } shell || shell.CurrentPage != this) return;
            if (archives.ErrorMessage is { Length: > 0 } message)
                await DisplayAlertAsync(AppLanguage.Text("Create archive"), message, AppLanguage.Text("OK"));
            else
                await shell.GoToAsync("//main/archive", animate: true);
        }
        finally { navigating = false; }
    }

    private async void OnOpenArchiveClicked(object? sender, EventArgs e)
    {
        await NavigateAsync("//main/archive");
    }

    private async void OnOpenUi0PreviewClicked(object? sender, EventArgs e)
    {
        await NavigateAsync("ui0-preview");
    }

    private async void OnOpenUi1PreviewClicked(object? sender, EventArgs e)
    {
        await NavigateAsync("ui1-preview");
    }

    private async void OnOpenCharactersClicked(object? sender, EventArgs e) => await NavigateAsync("character-history");

    private async void OnOpenChallengesClicked(object? sender, EventArgs e) => await NavigateAsync("challenge-history");

    private async void OnOpenDiaryClicked(object? sender, EventArgs e) => await NavigateAsync("travelers-diary");

    private bool navigating;

    private async Task NavigateAsync(string route)
    {
        if (navigating || Shell.Current is not Shell shell) return;
        navigating = true;
        try { await shell.GoToAsync(route, animate: true); }
        finally { navigating = false; }
    }
}
