// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Gacha.Exporting;

namespace FurinaChronicle.App.Exporting;

public sealed class TableExportOptionsPage : ContentPage
{
    private readonly TaskCompletionSource<TableExportDialogResult?> completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool isClosing;
    private readonly Dictionary<Guid, CheckBox> accountChecks = [];
    private readonly Picker languagePicker;
    private readonly Picker formatPicker;

    public TableExportOptionsPage(
        IReadOnlyList<GameAccount> accounts,
        Guid? lockedAccountId)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        Title = AppLanguage.Text("Export spreadsheet");

        var accountLayout = new VerticalStackLayout { Spacing = 4 };
        foreach (GameAccount account in accounts)
        {
            bool isLocked =
                lockedAccountId is Guid locked &&
                account.Id == locked;
            var check = new CheckBox
            {
                IsChecked = lockedAccountId is null || isLocked,
                IsEnabled = lockedAccountId is null
            };
            accountChecks.Add(account.Id, check);
            accountLayout.Children.Add(
                CreateOptionRow(
                    account.DisplayName ?? account.Uid,
                    check));
        }

        languagePicker = new Picker
        {
            Title = AppLanguage.Text("Spreadsheet language"),
            ItemsSource = ExportLanguageOption.All,
            SelectedIndex = 0
        };
        formatPicker = new Picker
        {
            Title = AppLanguage.Text("Spreadsheet format"),
            ItemsSource = TableFormatOption.All,
            SelectedIndex = 0
        };

        var cancelButton = new Button { Text = AppLanguage.Text("Cancel") };
        cancelButton.Clicked += async (_, _) =>
            await CloseAsync(null);
        var exportButton = new Button { Text = AppLanguage.Text("Export") };
        exportButton.Clicked += async (_, _) =>
            await ConfirmAsync();

        var actions = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star)
            }
        };
        actions.Add(cancelButton);
        actions.Add(exportButton, 1);

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 20,
                Spacing = 12,
                Children =
                {
                    new Label
                    {
                        Text = AppLanguage.Text("Export gacha spreadsheet"),
                        FontSize = 24,
                        FontAttributes = FontAttributes.Bold
                    },
                    new Label
                    {
                        Text = AppLanguage.Text("Records are grouped by account.")
                    },
                    new Border
                    {
                        Padding = 12,
                        Content = accountLayout
                    },
                    languagePicker,
                    formatPicker,
                    new Label
                    {
                        FontSize = 12,
                        Text = AppLanguage.Text("The spreadsheet uses fixed columns for gacha records, archive and account IDs, source, collection time, and export notes.")
                    },
                    actions
                }
            }
        };
    }

    public Task<TableExportDialogResult?> WaitForResultAsync() =>
        completion.Task;

    protected override bool OnBackButtonPressed()
    {
        _ = CloseAsync(null);
        return true;
    }

    private async Task ConfirmAsync()
    {
        Guid[] accountIds = accountChecks
            .Where(pair => pair.Value.IsChecked)
            .Select(pair => pair.Key)
            .ToArray();
        if (accountIds.Length == 0)
        {
            await DisplayAlertAsync(
                AppLanguage.Text("Could not export"),
                AppLanguage.Text("Select at least one account."),
                AppLanguage.Text("OK"));
            return;
        }

        var language =
            (ExportLanguageOption)languagePicker.SelectedItem;
        var format =
            (TableFormatOption)formatPicker.SelectedItem;
        await CloseAsync(new TableExportDialogResult(
            accountIds,
            new GachaTableExportOptions(
                format.Format,
                language.Code)));
    }

    private async Task CloseAsync(TableExportDialogResult? result)
    {
        if (isClosing)
        {
            return;
        }
        isClosing = true;
        await Navigation.PopModalAsync();
        completion.TrySetResult(result);
    }

    private static Grid CreateOptionRow(
        string label,
        CheckBox checkBox)
    {
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        grid.Add(
            new Label
            {
                Text = label,
                VerticalTextAlignment = TextAlignment.Center
            });
        grid.Add(checkBox, 1);
        return grid;
    }
}
