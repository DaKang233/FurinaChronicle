// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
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
        await TransferAsync(AppLanguage.Text("Editing achievement…"), AppLanguage.Text("Could not save achievement record"), token => EditAsync(row, token), editing: true);
    }

    private async Task<string?> EditAsync(AchievementRow row, CancellationToken token)
    {
        var status = new ComboBox
        {
            Header = AppLanguage.Text("Completion status"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = AchievementOptions.EditLabels,
            SelectedIndex = row.EditIndex
        };
        var current = new TextBox
        {
            Header = row.Definition.Target is int goal ? AppLanguage.Format($"Current progress (target {goal})") : AppLanguage.Text("Current progress"),
            Text = row.EditCurrent,
            MaxLength = 10
        };
        var time = new TextBox
        {
            Header = AppLanguage.Text("Completion time (UTC+8, optional)"),
            PlaceholderText = "yyyy-MM-dd HH:mm:ss",
            Text = row.EditTime,
            MaxLength = 19
        };
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.8 };
        void UpdateHint()
        {
            time.IsEnabled = AchievementOptions.CanEditTime(status.SelectedIndex);
            hint.Text = time.IsEnabled ? AppLanguage.Text("Leave blank if the completion time is unknown. Later imports keep manual edits by default.")
                : AppLanguage.Text("Marking this achievement as unfinished clears its completion time. Later imports keep manual edits by default.");
        }
        status.SelectionChanged += (_, _) => UpdateHint();
        UpdateHint();
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        var fields = new StackPanel { Spacing = 10 };
        fields.Children.Add(new TextBlock { Text = state.EditTarget, TextWrapping = TextWrapping.Wrap });
        fields.Children.Add(new TextBlock
        {
            Text = AppLanguage.Format($"{row.Name} · ID {row.Id}\nPrevious record: {row.StatusText} · {row.ProgressText} {row.TimeText} {row.SourceText}").TrimEnd(),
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
            Title = AppLanguage.Text("Edit achievement record"),
            Content = fields,
            PrimaryButtonText = AppLanguage.Text("Save"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.None
        };
        AutomationProperties.SetAutomationId(dialog, "AchievementEditor");
        AutomationProperties.SetAutomationId(status, "AchievementEditStatus");
        AutomationProperties.SetAutomationId(current, "AchievementEditCurrent");
        AutomationProperties.SetAutomationId(time, "AchievementEditTime");
        AchievementPlan? plan = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            try { plan = state.PreviewEdit(row, AchievementOptions.EditStatusAt(status.SelectedIndex), current.Text, time.Text); }
            catch (InvalidDataException ex)
            {
                args.Cancel = true;
                error.Message = ex.Message;
                error.IsOpen = true;
            }
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || plan is null || !plan.CanApply) return null;
        token.ThrowIfCancellationRequested();
        StatusText.Text = AppLanguage.Text("Saving achievements…");
        return await state.ApplyAsync(plan);
    }
}
