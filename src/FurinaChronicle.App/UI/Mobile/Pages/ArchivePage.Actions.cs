// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Management;

namespace FurinaChronicle.App.UI.Pages;

public sealed class AccountIdentityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is GameAccount account
            ? $"UID {account.Uid} · {ManagementTexts.RegionLabel(account.ServerRegion)}"
            : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public partial class ArchivePage
{
    private async void OnArchiveOptions(object? sender, EventArgs e)
    {
        if (ViewModel.IsBusy || ViewModel.SelectedArchive is not { } archive) return;
        string rename = AppLanguage.Text("Rename archive");
        string delete = AppLanguage.Text("Delete archive");
        string? choice = await MobileSheet.ShowAsync(this, archive.Name,
            new Label { Text = AppLanguage.Format($"Accounts in this archive: {ViewModel.Accounts.Count}") },
            [rename, delete], delete);
        if (ViewModel.IsBusy || ViewModel.SelectedArchive?.Id != archive.Id) return;
        if (choice == rename) OnRenameArchiveClicked(sender, e);
        if (choice == delete) OnDeleteArchiveClicked(sender, e);
    }

    private async void OnAccountOptions(object? sender, EventArgs e)
    {
        if (ViewModel.IsBusy || sender is not Button { CommandParameter: GameAccount account }) return;
        string edit = AppLanguage.Text("Edit game account");
        string delete = AppLanguage.Text("Delete game account");
        string? choice = await MobileSheet.ShowAsync(this, account.DisplayName ?? AppLanguage.Text("Game account"),
            new Label { Text = ManagementTexts.AccountLabel(account) }, [edit, delete], delete);
        if (choice is null || ViewModel.IsBusy || ViewModel.SelectedArchive?.Id != account.PlayerArchiveId ||
            !ViewModel.Accounts.Contains(account)) return;
        ViewModel.SelectAccount(account);
        if (choice == edit) OnEditAccountClicked(sender, e);
        if (choice == delete) OnDeleteAccountClicked(sender, e);
    }

    private async void OnAddGameAccount(object? sender, EventArgs e)
    {
        if (ViewModel.IsBusy || ViewModel.SelectedArchive is not { } archive) return;
        var uid = new Entry { Keyboard = Keyboard.Numeric, MaxLength = 10, Placeholder = AppLanguage.Text("Game account UID") };
        var regions = ViewModel.ServerRegions;
        var server = new MobilePicker
        {
            Title = AppLanguage.Text("Server"),
            ItemsSource = regions.Select(ManagementTexts.RegionLabel).ToArray()
        };
        var name = new Entry { Placeholder = AppLanguage.Text("Account note (optional)"), MaxLength = 50 };
        var warning = new Label { IsVisible = false, Text = AppLanguage.Text("The game account UID must contain 9 or 10 digits.") };
        warning.SetDynamicResource(StyleProperty, "MobileError");
        uid.TextChanged += (_, _) => warning.IsVisible = false;
        var form = new VerticalStackLayout { Spacing = 8, Children = { new Label { Text = archive.Name }, uid, warning, server, name } };
        bool Validate()
        {
            warning.IsVisible = !GameUidValidation.IsValidUid(uid.Text?.Trim() ?? string.Empty);
            return !warning.IsVisible;
        }

        string add = AppLanguage.Text("Add account");
        string? result = await MobileSheet.ShowAsync(this, AppLanguage.Text("Add game account"), form, [add], validate: Validate);
        if (result != add || ViewModel.IsBusy || ViewModel.SelectedArchive?.Id != archive.Id) return;
        ViewModel.NewAccountUid = uid.Text.Trim();
        ViewModel.NewAccountDisplayName = name.Text;
        ViewModel.SelectedServerRegion = server.SelectedIndex < 0 ? GameServerRegion.Unknown : regions[server.SelectedIndex];
        await ViewModel.CreateAccountAsync();
    }
}
