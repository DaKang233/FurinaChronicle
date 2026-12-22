// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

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
        ThirdPartyDomain.Gacha => "抽卡记录",
        ThirdPartyDomain.Achievements => "成就记录",
        ThirdPartyDomain.Challenges => "挑战记录",
        ThirdPartyDomain.Diary => "旅行者札记",
        _ => throw new ArgumentOutOfRangeException(nameof(domain))
    };

    private void RenderMappings(bool preserveSelection = false)
    {
        var prior = preserveSelection ? mappingRows.ToDictionary(row => row.Group) : null;
        Rows.Children.Clear();
        mappingRows.Clear();
        Instructions.Text = scan is null
            ? "读取后可按账号选择抽卡记录、成就记录、挑战记录和旅行者札记。"
            : "只匹配目标档案内相同 UID 的账号。无 UID 的成就档案请手动分配，未分配的记录将跳过。";
        if (scan is null) { Preview.IsEnabled = false; return; }
        foreach (var group in scan.Groups)
        {
            var account = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(account, group.Label + " 的目标账号");
            AutomationProperties.SetAutomationId(account, $"ThirdPartyMapping{mappingRows.Count}");
            var candidates = accounts.Where(a => group.Uid == null || a.Uid == group.Uid).ToArray();
            account.Items.Add(new ComboBoxItem
            {
                Content = Target is null ? "请先选择目标档案" :
                    candidates.Length == 0 ? (group.Uid is null ? "请先添加账号" : "请先添加相同 UID 的账号") :
                    group.Uid is null ? "未分配 · 请选择成就所属账号，或跳过" : "跳过此账号"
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
                    ThirdPartyDomain.Challenges => " 期",
                    ThirdPartyDomain.Diary => " 个月",
                    _ => " 条"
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
                    Text = $"旧版胡桃有 {legacyOdes:N0} 条颂愿可能把服区当地时间标为 UTC。默认按服区当地时间解释。若来源时间确为 UTC，请勾选下方选项。",
                    TextWrapping = TextWrapping.Wrap,
                });
                preserveUtc = new CheckBox
                {
                    Content = "保留这批颂愿的原始 UTC 时间",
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
        Status.Text = scan is null ? "请选择数据库并读取记录。" :
            mappingRows.Count == 0 ? "没有可导入的有效记录。请核对来源文件。" :
            Target is null ? "请选择或新建目标档案。" :
            $"已选 {assigned} 组，跳过 {mappingRows.Count - assigned} 组。共 {selected.Count} 个批次，确认后按账号和类别分别写入。";
    }

    private static string Destination(ThirdPartyMapping map) =>
        map.Group.Uid is null ? $"{map.Group.Label} → UID {map.Target.Uid} · {Label(map.Domain)}" :
            $"UID {map.Target.Uid} · {Label(map.Domain)}";

    private async void OnPreview(object sender, RoutedEventArgs e)
    {
        var selected = Selected();
        if (scan is not { } source || Target is not { } archive || selected.Count == 0) return;
        await RunAsync("正在比对本地记录…", async token =>
        {
            var plans = await Task.Run(() => importer.PreviewAsync(source, selected, token), token);
            token.ThrowIfCancellationRequested();
            var changes = plans.Sum(p => p.Changes);
            var totals = $"重复 {plans.Sum(p => p.Duplicates):N0} 条，保留冲突 {plans.Sum(p => p.Conflicts):N0} 条";
            var skipped = mappingRows.Count - selected.Select(m => m.Group).Distinct().Count();
            var details = plans.Select(p => $"{Destination(p.Mapping)}\n待写入 {p.Changes:N0} 条，重复 {p.Duplicates:N0} 条，保留冲突 {p.Conflicts:N0} 条\n{p.Note}");
            var summary = $"{ThirdPartyDatabase.Name(source.File.Source)} · {Path.GetFileName(source.File.Path)}\n" +
                $"目标档案「{archive.Name}」 · 跳过 {skipped} 组\n待写入 {changes:N0} 条，{totals}。\n" +
                "挑战按期、札记按月计数。每批独立提交，未勾选的记录保持原样。请核对归属，建议先备份档案。";
            var content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = summary + "\n\n" + string.Join("\n\n", details) };
            var dialog = Dialog(changes > 0 ? "确认导入记录" : "没有可写入的新记录",
                new ScrollViewer { MaxHeight = 370, Content = content }, changes > 0 ? "确认导入" : "");
            if (changes == 0) dialog.CloseButtonText = "关闭";
            AutomationProperties.SetAutomationId(dialog, "ThirdPartyConfirm");
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || changes == 0)
            {
                Status.Text = changes == 0 ? $"未写入，{totals}。" : "已取消导入，未写入记录。";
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
                Status.Text = $"正在导入 {Destination(plan.Mapping)}…";
                var result = await Task.Run(() => plan.ApplyAsync());
                written += result.Written;
                if (result.Written > 0) Changed = true;
                if (result.Error is not null) errors.Add($"{Destination(plan.Mapping)}\n{result.Error}");
                var block = reports[plan.Mapping.Group];
                block.Text += (block.Text.Length == 0 ? "" : "\n") +
                    $"上次导入 · UID {plan.Mapping.Target.Uid} · {Label(plan.Mapping.Domain)}　" +
                    $"写入 {result.Written:N0}，重复 {plan.Duplicates:N0}，保留冲突 {plan.Conflicts:N0}  {result.Error}";
                block.Visibility = Visibility.Visible;
            }
            Status.Text = $"已写入 {written:N0} 条，{totals}。";
            if (errors.Count == 0) return;
            Status.Text += $" {errors.Count} 个批次失败，请重新预览。";
            var report = Dialog("部分批次未能写入", new ScrollViewer
            {
                MaxHeight = 370, Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = string.Join("\n\n", errors) }
            }, "");
            report.CloseButtonText = "关闭";
            await report.ShowAsync();
        });
    }
}
