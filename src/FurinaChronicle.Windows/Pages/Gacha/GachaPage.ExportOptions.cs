// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Gacha.Abstractions;
using FurinaChronicle.Services.Gacha.Exporting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Pages.Gacha;

public sealed partial class GachaPage
{
    private IGachaItemMetadataProvider? exportMetadata;
    private sealed record GachaExportSelection(int FormatIndex, Guid[] AccountIds, UigfV42ExportOptions Uigf);

    private async Task<GachaExportSelection?> ChooseExportAsync(GachaReadOnlySnapshot snapshot, Guid archiveId)
    {
        Guid[] current = snapshot.ArchiveAccountIds?.ToArray() ??
            (snapshot.AccountId is Guid id ? [id] : []);
        var accounts = new StackPanel { Spacing = 4 };
        var checks = new Dictionary<Guid, CheckBox>();
        foreach (var account in snapshot.Accounts)
        {
            var check = new CheckBox { Content = account.Label, IsChecked = current.Contains(account.Id) };
            AutomationProperties.SetAutomationId(check, $"GachaExportAccount{account.Id:N}");
            checks.Add(account.Id, check);
            accounts.Children.Add(check);
        }

        var language = new ComboBox
        {
            Header = AppLanguage.Text("Export language"), ItemsSource = new[] { "简体中文", "繁體中文", "English" }, SelectedIndex = 0,
        };
        AutomationProperties.SetAutomationId(language, "GachaExportLanguage");
        var format = new ComboBox
        {
            Header = AppLanguage.Text("File format"), ItemsSource = ExportFormats.Select(item => AppLanguage.Text(item.Name)).ToArray(), SelectedIndex = 0,
        };
        AutomationProperties.SetAutomationId(format, "GachaExportFormat");
        string[] labels = ["info.lang", AppLanguage.Text("Account lang"), "count", "name", "item_type", "rank_type", AppLanguage.Text("Empty hk4e_ugc for compatibility")];
        CheckBox[] flags = labels.Select(label => new CheckBox { Content = label }).ToArray();
        for (int i = 0; i < flags.Length; i++)
            AutomationProperties.SetAutomationId(flags[i], $"GachaExportField{i}");
        void ApplyPreset(UigfV42ExportOptions value)
        {
            bool[] values = [value.IncludeInfoLanguage, value.IncludeAccountLanguage, value.IncludeCount,
                value.IncludeName, value.IncludeItemType, value.IncludeRankType, value.IncludeEmptyHk4eUgc];
            for (int i = 0; i < flags.Length; i++) flags[i].IsChecked = values[i];
        }
        ApplyPreset(UigfV42ExportOptions.Compatible);
        var advanced = new StackPanel { Spacing = 4 };
        advanced.Children.Add(new TextBlock
        {
            Text = AppLanguage.Text("Exports wishes and odes for the selected accounts. Optional fields apply to wishes. Odes always include required fields such as period, banner, item, and rarity."),
            TextWrapping = TextWrapping.Wrap,
        });
        foreach (var flag in flags) advanced.Children.Add(flag);
        var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var compatible = new Button { Content = AppLanguage.Text("Compatibility preset") };
        var minimal = new Button { Content = AppLanguage.Text("Minimal preset") };
        var reset = new Button { Content = AppLanguage.Text("Restore defaults") };
        compatible.Click += (_, _) => ApplyPreset(UigfV42ExportOptions.Compatible);
        minimal.Click += (_, _) => ApplyPreset(UigfV42ExportOptions.Minimal);
        reset.Click += (_, _) => { language.SelectedIndex = 0; ApplyPreset(UigfV42ExportOptions.Compatible); };
        presets.Children.Add(compatible);
        presets.Children.Add(minimal);
        presets.Children.Add(reset);
        var uigf = new StackPanel { Spacing = 8 };
        uigf.Children.Add(presets);
        uigf.Children.Add(new Expander { Header = AppLanguage.Text("Advanced field options"), Content = advanced, HorizontalAlignment = HorizontalAlignment.Stretch });
        var tableHint = new TextBlock
        {
            Text = AppLanguage.Text("Tables use fixed columns for pulls, archive and account identity, source, collection time, and export notes."),
            TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed,
        };
        format.SelectionChanged += (_, _) =>
        {
            bool isUigf = format.SelectedIndex == 0;
            uigf.Visibility = isUigf ? Visibility.Visible : Visibility.Collapsed;
            tableHint.Visibility = isUigf ? Visibility.Collapsed : Visibility.Visible;
        };
        var quick = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        (string Label, Func<Guid, bool> IsChecked)[] shortcuts =
        [
            (AppLanguage.Text("Current selection"), current.Contains),
            (AppLanguage.Text("Select all"), _ => true),
            (AppLanguage.Text("Clear selection"), _ => false),
        ];
        foreach (var (label, isChecked) in shortcuts)
        {
            var button = new Button { Content = label };
            button.Click += (_, _) =>
            {
                foreach (var (id, check) in checks)
                    check.IsChecked = isChecked(id);
            };
            quick.Children.Add(button);
        }
        string? archive = snapshot.Archives.FirstOrDefault(item => item.Id == archiveId)?.Label;
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(new TextBlock
        {
            Text = AppLanguage.Format($"Archive: {archive}\nAll records for the selected accounts will be exported. The export uses available item names and translations on this device."),
            TextWrapping = TextWrapping.Wrap,
        });
        content.Children.Add(quick);
        content.Children.Add(new ScrollViewer { Content = accounts, MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        content.Children.Add(format);
        content.Children.Add(language);
        content.Children.Add(uigf);
        content.Children.Add(tableHint);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = AppLanguage.Text("Export gacha data"), PrimaryButtonText = AppLanguage.Text("Continue to save"), CloseButtonText = AppLanguage.Text("Cancel"),
            IsPrimaryButtonEnabled = checks.Values.Any(check => check.IsChecked == true),
            Content = new ScrollViewer { Content = content, MaxHeight = 450, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
        };
        foreach (var check in checks.Values)
        {
            check.Checked += (_, _) => dialog.IsPrimaryButtonEnabled = true;
            check.Unchecked += (_, _) => dialog.IsPrimaryButtonEnabled = checks.Values.Any(item => item.IsChecked == true);
        }
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
        Guid[] ids = checks.Where(pair => pair.Value.IsChecked == true).Select(pair => pair.Key).ToArray();
        if (ids.Length == 0) return null;
        var options = new UigfV42ExportOptions
        {
            Language = GachaExportLanguages.Supported[language.SelectedIndex],
            IncludeInfoLanguage = flags[0].IsChecked == true,
            IncludeAccountLanguage = flags[1].IsChecked == true,
            IncludeCount = flags[2].IsChecked == true,
            IncludeName = flags[3].IsChecked == true,
            IncludeItemType = flags[4].IsChecked == true,
            IncludeRankType = flags[5].IsChecked == true,
            IncludeEmptyHk4eUgc = flags[6].IsChecked == true,
        };
        options.Validate();
        return new(format.SelectedIndex, ids, options);
    }
}
