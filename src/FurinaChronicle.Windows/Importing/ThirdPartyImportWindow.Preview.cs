// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Infrastructure.ThirdParty;
using FurinaChronicle.Presentation.History;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Importing;

public sealed partial class ThirdPartyImportWindow
{
    private sealed record MappingRow(ThirdPartyGroup Group, ComboBox Account,
        Dictionary<ThirdPartyDomain, CheckBox> Choices, CheckBox? PreserveHutaoOdeUtc, TextBlock Result);
    private readonly List<MappingRow> mappingRows = [];

    private static string Label(ThirdPartyDomain domain) => domain switch
    {
        ThirdPartyDomain.Gacha => AppLanguage.Text("Gacha records"),
        ThirdPartyDomain.Achievements => AppLanguage.Text("Achievements"),
        ThirdPartyDomain.Challenges => AppLanguage.Text("Challenge records"),
        ThirdPartyDomain.Diary => AppLanguage.Text("Travelers Diary"),
        _ => throw new ArgumentOutOfRangeException(nameof(domain))
    };

    private void RenderMappings(bool preserveSelection = false)
    {
        var prior = preserveSelection ? mappingRows.ToDictionary(row => row.Group) : null;
        Rows.Children.Clear();
        mappingRows.Clear();
        Instructions.Text = scan is null
            ? AppLanguage.Text("After reading the source, choose gacha records, achievements, challenges and diary data by account.")
            : AppLanguage.Text("Accounts are matched by UID within the target archive. Assign achievement profiles without a UID manually. Unassigned records are skipped.");
        if (scan is null) { Preview.IsEnabled = false; return; }
        foreach (var group in scan.Groups)
        {
            var account = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(account, group.Label + AppLanguage.Text(" target account"));
            AutomationProperties.SetAutomationId(account, $"ThirdPartyMapping{mappingRows.Count}");
            var candidates = accounts.Where(a => group.Uid == null || a.Uid == group.Uid).ToArray();
            account.Items.Add(new ComboBoxItem
            {
                Content = Target is null ? AppLanguage.Text("Select a target archive first") :
                    candidates.Length == 0 ? (group.Uid is null ? AppLanguage.Text("Add an account first") : AppLanguage.Text("Add an account with the same UID first")) :
                    group.Uid is null ? AppLanguage.Text("Unassigned · Choose an account for achievements or skip") : AppLanguage.Text("Skip this account")
            });
            foreach (var copy in candidates)
                account.Items.Add(new ComboBoxItem { Content = HistoryLabels.AccountLabel(copy), Tag = copy });
            var previous = prior?.GetValueOrDefault(group);
            if (previous is not null && previous.Account.Items.Count > 1)
            {
                var target = (previous.Account.SelectedItem as ComboBoxItem)?.Tag as GameAccount;
                account.SelectedIndex = 1 + Array.FindIndex(candidates, copy => copy.Id == target?.Id);
            }
            else account.SelectedIndex = group.Uid is not null && candidates.Length == 1 ? 1 : 0;
            account.IsEnabled = candidates.Length > 0;
            var grid = new Grid { ColumnSpacing = 16, RowSpacing = 5 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new(3, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new(4, GridUnitType.Star) });
            grid.Children.Add(new TextBlock
            {
                Text = group.Label, VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
            });
            Grid.SetColumn(account, 1);
            grid.Children.Add(account);
            var choices = new Dictionary<ThirdPartyDomain, CheckBox>();
            var options = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
            foreach (var domain in Enum.GetValues<ThirdPartyDomain>())
            {
                int count = group.Count(domain);
                if (count == 0) continue;
                string unit = domain switch
                {
                    ThirdPartyDomain.Challenges => AppLanguage.Text(" seasons"),
                    ThirdPartyDomain.Diary => AppLanguage.Text(" months"),
                    _ => AppLanguage.Text(" records")
                };
                var option = new CheckBox
                {
                    Content = $"{Label(domain)}  {count:N0}{unit}",
                    IsChecked = previous?.Choices[domain].IsChecked ?? true
                };
                option.Checked += OnChoiceChanged;
                option.Unchecked += OnChoiceChanged;
                options.Children.Add(option);
                choices.Add(domain, option);
            }
            var report = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
            var card = new StackPanel { Spacing = 6, Children = { grid, options } };
            CheckBox? preserveUtc = null;
            int legacyOdes = group.LegacyHutaoOdeCount;
            if (legacyOdes > 0)
            {
                card.Children.Add(new TextBlock
                {
                    Text = AppLanguage.Format($"An older version of Snap Hutao may have marked server-local times as UTC for {legacyOdes:N0} Ode records. Import treats them as server-local times by default. Select the option below if the source timestamps are in UTC."),
                    TextWrapping = TextWrapping.Wrap,
                });
                preserveUtc = new CheckBox
                {
                    Content = AppLanguage.Text("Keep the original UTC timestamps for these Ode records"),
                    IsChecked = previous?.PreserveHutaoOdeUtc?.IsChecked ?? false,
                };
                AutomationProperties.SetAutomationId(preserveUtc, $"ThirdPartyPreserveOdeUtc{mappingRows.Count}");
                card.Children.Add(preserveUtc);
                choices[ThirdPartyDomain.Gacha].Checked += (_, _) => ToggleOptions();
                choices[ThirdPartyDomain.Gacha].Unchecked += (_, _) => ToggleOptions();
            }
            card.Children.Add(report);
            mappingRows.Add(new(group, account, choices, preserveUtc, report));
            void ToggleOptions()
            {
                bool enabled = (account.SelectedItem as ComboBoxItem)?.Tag is GameAccount;
                foreach (var box in choices.Values)
                    box.IsEnabled = enabled;
                if (preserveUtc is not null)
                    preserveUtc.IsEnabled = enabled && choices[ThirdPartyDomain.Gacha].IsChecked == true;
            }
            ToggleOptions();
            account.SelectionChanged += (_, _) => { ToggleOptions(); UpdateStatus(); };
            Rows.Children.Add(new Border
            {
                CornerRadius = new(8), Padding = new(14, 12, 14, 8), BorderThickness = new(1),
                Style = (Style)Root.Resources["MappingCard"],
                Child = card
            });
        }
        UpdateStatus();
    }

    private void OnChoiceChanged(object sender, RoutedEventArgs e) => UpdateStatus();

    private List<ThirdPartyMapping> Selected()
    {
        var selected = new List<ThirdPartyMapping>();
        foreach (var row in mappingRows)
        {
            if ((row.Account.SelectedItem as ComboBoxItem)?.Tag is not GameAccount target) continue;
            foreach (var (domain, choice) in row.Choices)
                if (choice.IsChecked == true)
                    selected.Add(new(row.Group, target, domain)
                    {
                        PreserveHutaoOdeUtc = domain == ThirdPartyDomain.Gacha && row.PreserveHutaoOdeUtc?.IsChecked == true,
                    });
        }
        return selected;
    }

    private void UpdateStatus()
    {
        var selected = Selected();
        Preview.IsEnabled = active is null && selected.Count > 0;
        var assigned = selected.Select(m => m.Group).Distinct().Count();
        Status.Text = scan is null ? AppLanguage.Text("Select a database, then choose Read records.") :
            mappingRows.Count == 0 ? AppLanguage.Text("No valid records to import. Check the source file.") :
            Target is null ? AppLanguage.Text("Select or create a target archive.") :
            AppLanguage.Format($"Selected {assigned} groups and skipped {mappingRows.Count - assigned}. Confirm to import {selected.Count} batches by account and category.");
    }

    private static string Destination(ThirdPartyMapping map) =>
        map.Group.Uid is null ? $"{map.Group.Label} → UID {map.Target.Uid} · {Label(map.Domain)}" :
            $"UID {map.Target.Uid} · {Label(map.Domain)}";

    private async void OnPreview(object sender, RoutedEventArgs e)
    {
        var selected = Selected();
        if (scan is not { } source || Target is not { } archive || selected.Count == 0) return;
        await RunAsync(AppLanguage.Text("Comparing local records…"), async token =>
        {
            var plans = await Task.Run(() => importer.PreviewAsync(source, selected, token), token);
            token.ThrowIfCancellationRequested();
            var changes = plans.Sum(p => p.Changes);
            var totals = AppLanguage.Format($"{plans.Sum(p => p.Duplicates):N0} duplicates and {plans.Sum(p => p.Conflicts):N0} conflicts retained");
            var skipped = mappingRows.Count - selected.Select(m => m.Group).Distinct().Count();
            var details = plans.Select(p => AppLanguage.Format($"{Destination(p.Mapping)}\nNew: {p.Changes:N0}. Duplicates: {p.Duplicates:N0}. Conflicts retained: {p.Conflicts:N0}.\n{p.Note}"));
            var summary = $"{ThirdPartyDatabase.Name(source.File.Source)} · {Path.GetFileName(source.File.Path)}\n" +
                AppLanguage.Format($"Target archive: {archive.Name}. Skipped {skipped} groups.\nNew records: {changes:N0}, with {totals}.\n") +
                AppLanguage.Text("Challenges are counted by season and diary records by month. Each batch is saved separately. Review the target accounts and consider backing up the archive first.");
            var content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = summary + "\n\n" + string.Join("\n\n", details) };
            var dialog = Dialog(changes > 0 ? AppLanguage.Text("Confirm import") : AppLanguage.Text("No new records to save"),
                new ScrollViewer { MaxHeight = 370, Content = content }, changes > 0 ? AppLanguage.Text("Confirm import") : "");
            if (changes == 0) dialog.CloseButtonText = AppLanguage.Text("Close");
            AutomationProperties.SetAutomationId(dialog, "ThirdPartyConfirm");
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || changes == 0)
            {
                Status.Text = changes == 0 ? AppLanguage.Format($"No records saved. Found {totals}.") : AppLanguage.Text("Import canceled. No records were saved.");
                return;
            }

            token.ThrowIfCancellationRequested();
            committing = true;
            CloseButton.IsEnabled = false;
            var errors = new List<string>();
            var reports = mappingRows.ToDictionary(row => row.Group, row => row.Result);
            foreach (var reportBlock in reports.Values)
            {
                reportBlock.Text = "";
                reportBlock.Visibility = Visibility.Collapsed;
            }
            int written = 0;
            foreach (var plan in plans)
            {
                Status.Text = AppLanguage.Format($"Importing {Destination(plan.Mapping)}…");
                var result = await Task.Run(() => plan.ApplyAsync());
                written += result.Written;
                if (result.Written > 0) Changed = true;
                if (result.Error is not null) errors.Add($"{Destination(plan.Mapping)}\n{result.Error}");
                var block = reports[plan.Mapping.Group];
                block.Text += (block.Text.Length == 0 ? "" : "\n") +
                    AppLanguage.Format($"Last import · UID {plan.Mapping.Target.Uid} · {Label(plan.Mapping.Domain)}   ") +
                    AppLanguage.Format($"Saved: {result.Written:N0}. Duplicates: {plan.Duplicates:N0}. Conflicts retained: {plan.Conflicts:N0}. {result.Error}");
                block.Visibility = Visibility.Visible;
            }
            Status.Text = AppLanguage.Format($"Saved {written:N0} records with {totals}.");
            if (errors.Count == 0) return;
            Status.Text += AppLanguage.Format($" {errors.Count} batches failed. Rebuild the preview and try again.");
            var report = Dialog(AppLanguage.Text("Some batches could not be saved"), new ScrollViewer
            {
                MaxHeight = 370, Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = string.Join("\n\n", errors) }
            }, "");
            report.CloseButtonText = AppLanguage.Text("Close");
            await report.ShowAsync();
        });
    }
}
