// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Management;

namespace FurinaChronicle.App.UI.Gacha;

public partial class MobileGachaScope : ContentView
{
    private readonly GachaPageViewModel model;
    private GachaAccountFilterItem[] filters = [];
    private Guid? loadedArchive;
    private int loadRevision;

    public MobileGachaScope(GachaPageViewModel viewModel)
    {
        model = viewModel;
        InitializeComponent();
        Archives.ItemsSource = model.Archives;
        Archives.SelectedItem = model.SelectedArchive;
        Aggregate.IsToggled = model.Analysis.IsArchiveMode;
        ShowAccounts(model.SelectedArchive, model.Accounts, model.SelectedAccount?.Id);
        Archives.SelectedIndexChanged += OnArchiveChanged;
    }

    private async void OnArchiveChanged(object? sender, EventArgs e)
    {
        if (Archives.SelectedItem is not PlayerArchive archive) return;
        int revision = ++loadRevision;
        loadedArchive = null;
        Accounts.IsEnabled = Aggregate.IsEnabled = false;
        Accounts.ItemsSource = null;
        Message.IsVisible = false;
        AccountList.BindingContext = null;
        try
        {
            var (accounts, selectedId) = await model.GetScopeAccountsAsync(archive.Id);
            if (revision == loadRevision && Archives.SelectedItem is PlayerArchive selected && selected.Id == archive.Id)
                ShowAccounts(archive, accounts, selectedId);
        }
        catch (Exception)
        {
            if (revision != loadRevision) return;
            Message.Text = AppLanguage.Text("Could not load accounts. Please try again.");
            Message.IsVisible = true;
        }
    }

    private void ShowAccounts(PlayerArchive? archive, IReadOnlyList<GameAccount> accounts, Guid? selectedId)
    {
        loadedArchive = archive?.Id;
        bool current = loadedArchive == model.SelectedArchive?.Id;
        var selectedIds = model.Analysis.AccountFilters.Where(item => item.IsSelected)
            .Select(item => item.Account.Id).ToHashSet();
        filters = accounts.Select(item => new GachaAccountFilterItem(item)
        {
            IsSelected = !current || !model.Analysis.IsArchiveMode || selectedIds.Contains(item.Id)
        }).ToArray();
        Accounts.ItemsSource = accounts.Select(ManagementTexts.AccountLabel).ToArray();
        Accounts.SelectedIndex = accounts.Count == 0 ? -1 :
            Math.Max(0, Array.FindIndex(filters, item => item.Account.Id == selectedId));
        Accounts.IsEnabled = Aggregate.IsEnabled = accounts.Count > 0;
        if (accounts.Count == 0) Aggregate.IsToggled = false;
        AccountList.BindingContext = filters;
        Message.IsVisible = accounts.Count == 0;
        Message.Text = archive is null
            ? AppLanguage.Text("No archive selected")
            : AppLanguage.Format($"“{archive.Name}” has no accounts yet.");
    }

    internal bool Validate()
    {
        if (Archives.SelectedItem is not PlayerArchive archive || archive.Id != loadedArchive) return false;
        if (Aggregate.IsToggled && !filters.Any(item => item.IsSelected))
        {
            Message.Text = AppLanguage.Text("Select at least one account.");
            Message.IsVisible = true;
            return false;
        }
        return true;
    }

    public async Task ApplyAsync()
    {
        if (Archives.SelectedItem is not PlayerArchive archive || archive.Id != loadedArchive) return;
        var selected = filters.Where(item => item.IsSelected).Select(item => item.Account.Id).ToHashSet();
        Guid? accountId = Accounts.SelectedIndex < 0 ? null : filters[Accounts.SelectedIndex].Account.Id;
        await model.ApplyScopeAsync(archive, accountId, Aggregate.IsToggled ? selected : null);
    }
}
