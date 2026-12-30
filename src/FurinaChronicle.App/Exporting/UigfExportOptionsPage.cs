// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Gacha.Exporting;

namespace FurinaChronicle.App.Exporting;

public sealed class UigfExportOptionsPage : ContentPage
{
    private readonly TaskCompletionSource<UigfExportDialogResult?> completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool isClosing;
    private readonly Dictionary<Guid, CheckBox> accountChecks = [];
    private readonly Picker languagePicker;
    private readonly VerticalStackLayout advancedOptions;
    private readonly CheckBox infoLanguageCheck = new();
    private readonly CheckBox accountLanguageCheck = new();
    private readonly CheckBox countCheck = new();
    private readonly CheckBox nameCheck = new();
    private readonly CheckBox itemTypeCheck = new();
    private readonly CheckBox rankTypeCheck = new();
    private readonly CheckBox ugcCheck = new();

    public UigfExportOptionsPage(
        IReadOnlyList<GameAccount> accounts,
        Guid? lockedAccountId)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        Title = AppLanguage.Text("Export UIGF 4.2");

        languagePicker = new Picker
        {
            Title = AppLanguage.Text("Export language"),
            ItemsSource = ExportLanguageOption.All,
            SelectedIndex = 0
        };

        advancedOptions = new VerticalStackLayout
        {
            Spacing = 8,
            IsVisible = false,
            Children =
            {
                new Label
                {
                    Text = AppLanguage.Text("Required fields are always exported: uid, timezone, list, gacha_type, item_id, time, id, uigf_gacha_type."),
                    FontSize = 12
                },
                GachaExportLayout.Option("info.lang", infoLanguageCheck),
                GachaExportLayout.Option(AppLanguage.Text("Account lang"), accountLanguageCheck),
                GachaExportLayout.Option("count", countCheck),
                GachaExportLayout.Option("name", nameCheck),
                GachaExportLayout.Option("item_type", itemTypeCheck),
                GachaExportLayout.Option("rank_type", rankTypeCheck),
                GachaExportLayout.Option(AppLanguage.Text("Empty hk4e_ugc compatibility section"), ugcCheck)
            }
        };

        var accountLayout = GachaExportLayout.Accounts(accounts, lockedAccountId, accountChecks);

        var advancedButton = new Button
        {
            Text = AppLanguage.Text("Show advanced fields")
        };
        advancedButton.Clicked += (_, _) =>
        {
            advancedOptions.IsVisible = !advancedOptions.IsVisible;
            advancedButton.Text = advancedOptions.IsVisible
                ? AppLanguage.Text("Hide advanced fields")
                : AppLanguage.Text("Show advanced fields");
        };

        var compatibleButton = new Button
        {
            Text = AppLanguage.Text("Compatible")
        };
        compatibleButton.Clicked += (_, _) =>
            ApplyPreset(UigfV42ExportOptions.Compatible);

        var minimalButton = new Button
        {
            Text = AppLanguage.Text("Minimal")
        };
        minimalButton.Clicked += (_, _) =>
            ApplyPreset(UigfV42ExportOptions.Minimal);

        var resetButton = new Button
        {
            Text = AppLanguage.Text("Reset defaults")
        };
        resetButton.Clicked += (_, _) =>
        {
            languagePicker.SelectedIndex = 0;
            ApplyPreset(UigfV42ExportOptions.Compatible);
        };

        var cancelButton = new Button { Text = AppLanguage.Text("Cancel") };
        cancelButton.Clicked += async (_, _) =>
            await CloseAsync(null);

        var exportButton = new Button { Text = AppLanguage.Text("Export") };
        exportButton.Clicked += async (_, _) =>
            await ConfirmAsync();

        Content = GachaExportLayout.Page(new VerticalStackLayout
        {
            Padding = 20,
            Spacing = 12,
            Children =
            {
                new Label
                {
                    Text = AppLanguage.Text("Export UIGF 4.2"),
                    IsVisible = !OperatingSystem.IsAndroid(),
                    FontSize = 24,
                    FontAttributes = FontAttributes.Bold
                },
                new Label
                {
                    Text = AppLanguage.Text("Select one or more accounts when exporting an archive. An account export uses the current account.")
                },
                new Border
                {
                    Padding = 12,
                    Content = accountLayout
                },
                languagePicker,
                advancedButton,
                advancedOptions,
                GachaExportLayout.Presets(compatibleButton, minimalButton, resetButton)
            }
        }, cancelButton, exportButton);
        ApplyPreset(UigfV42ExportOptions.Compatible);
    }

    public Task<UigfExportDialogResult?> WaitForResultAsync() =>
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
        var options = new UigfV42ExportOptions
        {
            Language = language.Code,
            IncludeInfoLanguage = infoLanguageCheck.IsChecked,
            IncludeAccountLanguage = accountLanguageCheck.IsChecked,
            IncludeCount = countCheck.IsChecked,
            IncludeName = nameCheck.IsChecked,
            IncludeItemType = itemTypeCheck.IsChecked,
            IncludeRankType = rankTypeCheck.IsChecked,
            IncludeEmptyHk4eUgc = ugcCheck.IsChecked
        };
        await CloseAsync(new UigfExportDialogResult(accountIds, options));
    }

    private void ApplyPreset(UigfV42ExportOptions preset)
    {
        infoLanguageCheck.IsChecked = preset.IncludeInfoLanguage;
        accountLanguageCheck.IsChecked = preset.IncludeAccountLanguage;
        countCheck.IsChecked = preset.IncludeCount;
        nameCheck.IsChecked = preset.IncludeName;
        itemTypeCheck.IsChecked = preset.IncludeItemType;
        rankTypeCheck.IsChecked = preset.IncludeRankType;
        ugcCheck.IsChecked = preset.IncludeEmptyHk4eUgc;
    }

    private async Task CloseAsync(UigfExportDialogResult? result)
    {
        if (isClosing)
        {
            return;
        }
        isClosing = true;
        await Navigation.PopModalAsync();
        completion.TrySetResult(result);
    }
}
