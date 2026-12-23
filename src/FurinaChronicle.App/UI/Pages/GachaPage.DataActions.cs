// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.UI.Pages;

public partial class GachaPage
{
    private bool dataActionsOpen;

    private async void OnDataActionsClicked(object? sender, EventArgs e)
    {
        if (dataActionsOpen || ViewModel.IsBusy) return;
        dataActionsOpen = true;
        try
        {
            string refreshLabel = AppLanguage.Text("Refresh records");
            string importLabel = AppLanguage.Text("Import");
            string exportLabel = AppLanguage.Text("Export");
            string moreLabel = AppLanguage.Text("More actions");
            string? group = await DisplayActionSheetAsync(AppLanguage.Text("Gacha data actions"),
                AppLanguage.Text("Cancel"), null, refreshLabel, importLabel, exportLabel, moreLabel);
            switch (group)
            {
                case var choice when choice == refreshLabel:
                    var refresh = new List<(string, Func<Task>)>
                    {
                        (AppLanguage.Text("Refresh with a signed-in account"), RefreshFromPassportAsync),
                        (AppLanguage.Text("Refresh from a history URL"), RefreshFromLinkAsync)
                    };
                    if (OperatingSystem.IsWindows()) refresh.Insert(1, (AppLanguage.Text("Refresh from web cache"), RefreshFromWebCacheAsync));
                    await RunDataActionAsync(refreshLabel, refresh);
                    break;
                case var choice when choice == importLabel:
                    await RunDataActionAsync(importLabel,
                    [
                        (AppLanguage.Text("Import UIGF into an archive"), ImportIntoArchiveAsync),
                        (AppLanguage.Text("Import UIGF into the selected account"), ImportIntoSelectedAccountAsync),
                        (AppLanguage.Text("Import from Teyvat Helper"), ImportFromTeyvatHelperAsync),
                        (AppLanguage.Text("Import a Furina gacha dataset"), ImportPortableAsync)
                    ]);
                    break;
                case var choice when choice == exportLabel:
                    await RunDataActionAsync(exportLabel,
                    [
                        (AppLanguage.Text("Export archive as UIGF"), ExportArchiveUigfAsync),
                        (AppLanguage.Text("Export selected account as UIGF"), ExportAccountUigfAsync),
                        (AppLanguage.Text("Export archive as a spreadsheet"), ExportArchiveTableAsync),
                        (AppLanguage.Text("Export selected account as a spreadsheet"), ExportAccountTableAsync),
                        (AppLanguage.Text("Export archive as a Furina gacha dataset"), ExportPortableAsync)
                    ]);
                    break;
                case var choice when choice == moreLabel:
                    await RunDataActionAsync(moreLabel, [(AppLanguage.Text("Clear icon cache"), ClearGachaIconCacheAsync)]);
                    break;
            }
        }
        finally
        {
            dataActionsOpen = false;
        }
    }

    private async Task RunDataActionAsync(string title, IReadOnlyList<(string Label, Func<Task> Execute)> actions)
    {
        string? selected = await DisplayActionSheetAsync(title, AppLanguage.Text("Cancel"), null, actions.Select(action => action.Label).ToArray());
        if (ViewModel.IsBusy) return;
        foreach ((string label, Func<Task> execute) in actions)
        {
            if (label != selected) continue;
            await execute();
            return;
        }
    }

    private async Task ClearGachaIconCacheAsync()
    {
        var command = ViewModel.Analysis.ClearIconCacheCommand;
        if (command.CanExecute(null)) await command.ExecuteAsync(null);
    }
}
