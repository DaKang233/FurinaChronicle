// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Core.Archives;

namespace FurinaChronicle.App.UI.Pages;

public partial class ArchivePage : ContentPage
{
    private ArchivePageViewModel ViewModel =>
        (ArchivePageViewModel)BindingContext;

    public ArchivePage(
        ArchivePageViewModel viewModel,
        UserPageViewModel userPageViewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
#if ANDROID
        Avatar.BindingContext = userPageViewModel;
        Avatar.SetBinding(IsEnabledProperty, static (ArchivePageViewModel model) => model.IsNotBusy, source: viewModel);
#else
        if (Shell.GetTitleView(this) is UI.Controls.PassportAvatarButton avatar)
        {
            avatar.BindingContext = userPageViewModel;
            avatar.SetBinding(
                IsEnabledProperty,
                static (ArchivePageViewModel model) => model.IsNotBusy,
                source: viewModel);
        }
#endif
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await ViewModel.InitializeAsync();
    }

    private async void OnArchiveSelectionChanged(object? sender, EventArgs e)
    {
        if (sender is Picker picker)
        {
            await ViewModel.SelectArchiveAsync(
                picker.SelectedItem as PlayerArchive);
        }
    }

    private async void OnOpenBackupRestoreClicked(
        object? sender,
        EventArgs e)
    {
        if (Shell.Current is AppShell shell)
        {
            await shell.ShowBackupRestorePageAsync();
        }
    }

    private async void OnOpenArchiveHistoryClicked(
        object? sender,
        EventArgs e)
    {
        if (Shell.Current is AppShell shell)
        {
            await shell.ShowArchiveHistoryPageAsync();
        }
    }

    private async void OnOpenUserPageClicked(
        object? sender,
        EventArgs e)
    {
        if (Shell.Current is AppShell shell)
        {
            await shell.ShowUserPageAsync();
        }
    }

    private async void OnOpenSettingsClicked(
        object? sender,
        EventArgs e)
    {
        if (Shell.Current is AppShell shell)
        {
            await shell.ShowSettingsPageAsync();
        }
    }

    private void OnAccountSelectionChanged(object? sender, EventArgs e)
    {
        if (sender is Picker picker)
        {
            ViewModel.SelectAccount(picker.SelectedItem as GameAccount);
        }
    }

    private static async Task<string?> PromptForArchiveAsync(
        ContentPage owner, string title, string hint, string action, int maxLength, Keyboard keyboard,
        string? placeholder = null, string initialValue = "")
    {
#if ANDROID
        var entry = new Entry
        {
            Text = initialValue, Placeholder = placeholder, MaxLength = maxLength,
            Keyboard = keyboard, ClearButtonVisibility = ClearButtonVisibility.WhileEditing
        };
        var body = new VerticalStackLayout { Spacing = 8, Children = { new Label { Text = hint }, entry } };
        var choice = await UI.Controls.MobileSheet.ShowAsync(owner, title, body, [action]);
        return choice == action ? entry.Text ?? string.Empty : null;
#else
        return await owner.DisplayPromptAsync(title, hint, action, AppLanguage.Text("Cancel"),
            placeholder, maxLength, keyboard, initialValue);
#endif
    }

    internal static Task<string?> RequestNewArchiveNameAsync(ContentPage owner) =>
        PromptForArchiveAsync(owner,
            AppLanguage.Text("Create archive"),
            AppLanguage.Text("Enter an archive name."),
            AppLanguage.Text("Create"),
            placeholder: AppLanguage.Text("For example, My Genshin archive"),
            maxLength: 50,
            keyboard: Keyboard.Text);

    private async void OnCreateArchiveClicked(object? sender, EventArgs e)
    {
        if (await RequestNewArchiveNameAsync(this) is { } name)
            await ViewModel.CreateArchiveAsync(name);
    }

    private async void OnRenameArchiveClicked(object? sender, EventArgs e)
    {
        if (ViewModel.SelectedArchive is null)
        {
            await DisplayAlertAsync(AppLanguage.Text("Could not rename"), AppLanguage.Text("Select an archive first."), AppLanguage.Text("OK"));
            return;
        }

        string? name = await PromptForArchiveAsync(this,
            AppLanguage.Text("Rename archive"),
            AppLanguage.Text("Enter a new archive name."),
            AppLanguage.Text("Rename"),
            initialValue: ViewModel.SelectedArchive.Name,
            maxLength: 50,
            keyboard: Keyboard.Text);
        if (name is not null)
        {
            await ViewModel.RenameSelectedArchiveAsync(name);
        }
    }

    private async void OnDeleteArchiveClicked(object? sender, EventArgs e)
    {
        PlayerArchive? archive = ViewModel.SelectedArchive;
        if (archive is null)
        {
            await DisplayAlertAsync(AppLanguage.Text("Could not delete"), AppLanguage.Text("Select an archive first."), AppLanguage.Text("OK"));
            return;
        }

        bool confirmed = await DisplayAlertAsync(
            AppLanguage.Text("Delete archive"),
            AppLanguage.Text("Permanently delete the selected archive? This removes its local accounts and data and cannot be undone. Exports, other devices, and cloud backups are kept."),
            AppLanguage.Text("Delete"),
            AppLanguage.Text("Cancel"));
        if (confirmed && ViewModel.SelectedArchive?.Id == archive.Id)
        {
            await ViewModel.DeleteSelectedArchiveAsync();
        }
    }

    private async void OnCreateAccountClicked(object? sender, EventArgs e)
    {
        await ViewModel.CreateAccountAsync();
    }

    private async void OnEditAccountClicked(object? sender, EventArgs e)
    {
        GameAccount? selected = ViewModel.SelectedAccount;
        if (selected is null)
        {
            await DisplayAlertAsync(AppLanguage.Text("Could not edit"), AppLanguage.Text("Select a game account first."), AppLanguage.Text("OK"));
            return;
        }

        string? displayName = await PromptForArchiveAsync(this,
            AppLanguage.Text("Edit game account"),
            AppLanguage.Text("Enter an account note. Leave blank to display the UID alone."),
            selected.RoleIdentity is null ? AppLanguage.Text("Next") : AppLanguage.Text("Save"),
#if ANDROID
            initialValue: selected.DisplayName ?? string.Empty,
#endif
            maxLength: 50,
            keyboard: Keyboard.Text);
        if (displayName is null || ViewModel.SelectedAccount?.Id != selected.Id)
        {
            return;
        }

        if (selected.RoleIdentity is not null)
        {
            await ViewModel.EditSelectedAccountAsync(displayName, string.Empty);
            return;
        }

        string? uid = await PromptForArchiveAsync(this,
            AppLanguage.Text("Edit game account"),
            AppLanguage.Text("Enter a UID or leave it blank to keep the current one."),
            AppLanguage.Text("Save"),
            placeholder: selected.Uid,
            maxLength: 10,
            keyboard: Keyboard.Numeric);
        if (uid is null || ViewModel.SelectedAccount?.Id != selected.Id)
        {
            return;
        }

        if (uid.Length > 0 && !GameUidValidation.IsValidUid(uid))
        {
            await DisplayAlertAsync(
                AppLanguage.Text("Invalid UID"),
                AppLanguage.Text("The game account UID must contain 9 or 10 digits."),
                AppLanguage.Text("OK"));
            return;
        }

        await ViewModel.EditSelectedAccountAsync(displayName, uid);
    }

    private async void OnDeleteAccountClicked(object? sender, EventArgs e)
    {
        GameAccount? account = ViewModel.SelectedAccount;
        if (account is null)
        {
            await DisplayAlertAsync(AppLanguage.Text("Could not delete"), AppLanguage.Text("Select a game account first."), AppLanguage.Text("OK"));
            return;
        }

        bool confirmed = await DisplayAlertAsync(
            AppLanguage.Text("Delete game account"),
            AppLanguage.Text("Permanently delete this game account? This removes the account data from this archive and cannot be undone. Exports, other archives and devices, and cloud backups are kept."),
            AppLanguage.Text("Delete"),
            AppLanguage.Text("Cancel"));
        if (confirmed && ViewModel.SelectedAccount?.Id == account.Id)
        {
            await ViewModel.DeleteSelectedAccountAsync();
        }
    }
}
