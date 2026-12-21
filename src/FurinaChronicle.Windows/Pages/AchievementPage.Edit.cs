// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Achievements;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class AchievementPage
{
    private async void OnEdit(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: AchievementRow row }) return;
        await TransferAsync("正在编辑成就…", "无法保存成就记录", token => EditAsync(row, token), editing: true);
    }

    private async Task<string?> EditAsync(AchievementRow row, CancellationToken token)
    {
        var status = new ComboBox
        {
            Header = "完成状态",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = new[] { "未完成", "已完成", "已领取" },
            SelectedIndex = row.EditStatus - 1
        };
        var current = new TextBox
        {
            Header = row.Definition.Target is int goal ? $"当前进度（目标 {goal}）" : "当前进度",
            Text = row.EditCurrent,
            MaxLength = 10
        };
        var time = new TextBox
        {
            Header = "完成时间（UTC+8，可留空）",
            PlaceholderText = "yyyy-MM-dd HH:mm:ss",
            Text = row.EditTime,
            MaxLength = 19,
            IsEnabled = status.SelectedIndex != 0
        };
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.8 };
        void UpdateHint()
        {
            time.IsEnabled = status.SelectedIndex != 0;
            hint.Text = time.IsEnabled ? "留空表示完成时间未知。保存为手动记录，后续导入将默认保留。"
                : "保存为未完成将清除完成时间。后续导入默认保留手动记录。";
        }
        status.SelectionChanged += (_, _) => UpdateHint();
        UpdateHint();
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        var fields = new StackPanel { Spacing = 10 };
        fields.Children.Add(new TextBlock { Text = state.EditTarget, TextWrapping = TextWrapping.Wrap });
        fields.Children.Add(new TextBlock
        {
            Text = $"{row.Name}  ·  ID {row.Id}\n原记录  {row.StatusText}   {row.ProgressText}   {row.TimeText}   {row.SourceText}".TrimEnd(),
            TextWrapping = TextWrapping.Wrap
        });
        fields.Children.Add(status);
        fields.Children.Add(current);
        fields.Children.Add(time);
        fields.Children.Add(hint);
        fields.Children.Add(error);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "编辑成就记录",
            Content = fields,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.None
        };
        AutomationProperties.SetAutomationId(dialog, "AchievementEditor");
        AutomationProperties.SetAutomationId(status, "AchievementEditStatus");
        AutomationProperties.SetAutomationId(current, "AchievementEditCurrent");
        AutomationProperties.SetAutomationId(time, "AchievementEditTime");
        AchievementPlan? plan = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            try { plan = state.PreviewEdit(row, status.SelectedIndex + 1, current.Text, time.Text); }
            catch (InvalidDataException ex)
            {
                args.Cancel = true;
                error.Message = ex.Message;
                error.IsOpen = true;
            }
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || plan is null || !plan.CanApply) return null;
        token.ThrowIfCancellationRequested();
        StatusText.Text = "正在保存成就记录…";
        return await state.ApplyAsync(plan);
    }
}
