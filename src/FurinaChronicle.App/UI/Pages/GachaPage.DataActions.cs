// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.App.UI.Gacha;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.UI.Pages;

public partial class GachaPage
{
    private bool dataActionsOpen;

    private async void OnDataActionsClicked(object? sender, EventArgs e)
    {
        if (dataActionsOpen || ViewModel.IsBusy || ViewModel.Analysis.IsBusy) return;
        dataActionsOpen = true;
        try
        {
            string refreshLabel = AppLanguage.Text("Refresh records");
            string importLabel = AppLanguage.Text("Import");
            string exportLabel = AppLanguage.Text("Export");
            string moreLabel = AppLanguage.Text("More actions");
            string title = AppLanguage.Text("Gacha data actions");
            string? group = OperatingSystem.IsAndroid()
                ? await ShowMobileActionsAsync(title, refreshLabel, importLabel, exportLabel, moreLabel)
                : await DisplayActionSheetAsync(title, AppLanguage.Text("Cancel"), null,
                    refreshLabel, importLabel, exportLabel, moreLabel);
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
                    var other = new List<(string, Func<Task>)>
                    {
                        (AppLanguage.Text("Clear icon cache"), ClearGachaIconCacheAsync)
                    };
                    if (OperatingSystem.IsAndroid())
                    {
                        other.Insert(0, (AppLanguage.Text("Reload"), () => ViewModel.ReloadArchivesCommand.ExecuteAsync(null)));
                        other.Insert(1, (AppLanguage.Text("Last results"), ShowLastResultsAsync));
                        other.Add((AppLanguage.Text("Download all banner images"),
                            () => ViewModel.Analysis.PreloadGachaBannerImagesCommand.ExecuteAsync(null)));
                        other.Add((AppLanguage.Text("Clear banner image cache"),
                            () => ViewModel.Analysis.ClearGachaBannerImagesCommand.ExecuteAsync(null)));
                    }
                    await RunDataActionAsync(moreLabel, other);
                    break;
            }
        }
        finally
        {
            dataActionsOpen = false;
        }
    }

    private async Task<string?> ShowMobileActionsAsync(string title, params string[] actions)
    {
        var overwrite = new Switch { IsToggled = ViewModel.IsFullImportMode };
        string label = AppLanguage.Text("Overwrite matching records");
        SemanticProperties.SetDescription(overwrite, label);
        var mode = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        mode.Add(new Label { Text = label, VerticalOptions = LayoutOptions.Center });
        mode.Add(overwrite, 1);
        var panel = new VerticalStackLayout { Spacing = 6 };
        panel.Add(new Label { Text = ViewModel.Analysis.ScopeDescription, FontSize = 13 });
        if (ViewModel.Analysis.IsArchiveMode && ViewModel.SelectedAccount is { } account)
            panel.Add(new Label { Text = AppLanguage.Format($"Selected account: {account.Uid}"), FontSize = 13 });
        panel.Add(mode);
        string? choice = await MobileSheet.ShowAsync(this, title, panel, actions);
        if (choice is not null) ViewModel.IsFullImportMode = overwrite.IsToggled;
        return choice;
    }

    private async Task ShowActionResultAsync(string title, string? summary)
    {
        if (!OperatingSystem.IsAndroid() || !IsLoaded || ViewModel.HasError || string.IsNullOrWhiteSpace(summary)) return;
        await MobileSheet.ShowAsync(this, title, new Label { Text = summary, LineHeight = 1.3 });
    }

    private async Task ShowLastResultsAsync()
    {
        var results = new VerticalStackLayout { Spacing = 12 };
        foreach (string? text in new[]
        {
            ViewModel.StatusMessage, ViewModel.Analysis.Summary, ViewModel.RefreshSummary,
            ViewModel.ImportSummary, ViewModel.ExportSummary, ViewModel.PortableSummary,
            ViewModel.Analysis.BannerCacheStatus, ViewModel.ErrorMessage, ViewModel.Analysis.ErrorMessage
        })
        {
            if (!string.IsNullOrWhiteSpace(text))
                results.Add(new Label { Text = text, FontSize = 14 });
        }
        await MobileSheet.ShowAsync(this, AppLanguage.Text("Last results"), results);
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
