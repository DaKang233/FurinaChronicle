// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Windows.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class AchievementPage
{
    private async Task<AchievementPlan?> CollectWithYaeAsync(CancellationToken token)
    {
        bool mainland = state.GameBiz == GenshinGameRoleIdentity.MainlandGameBiz;
        string client = mainland ? AppLanguage.Text("Mainland YuanShen.exe") : AppLanguage.Text("International GenshinImpact.exe");
        var description = new StackPanel { Spacing = 8 };
        var target = new ComboBox
        {
            Header = AppLanguage.Format($"Client for this collection · {client}"),
            PlaceholderText = AppLanguage.Text("Select a game client to launch"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetAutomationId(target, "AchievementYaeTarget");
        description.Children.Add(target);
        IReadOnlyList<GameInstallation> saved = [];
        string? hint = null;
        try
        {
            saved = gamePaths.Read(mainland);
            if (saved.Any(entry => !entry.Available))
                hint = AppLanguage.Text("Unavailable paths were skipped. Update them under Settings → Genshin Impact clients.");
        }
        catch (Exception)
        {
            hint = AppLanguage.Text("Saved paths could not be read. You can still select a client for this collection.");
        }
        foreach (var entry in saved.Where(entry => entry.Available))
        {
            var item = new ComboBoxItem { Content = entry.Executable, Tag = entry };
            ToolTipService.SetToolTip(item, entry.Executable);
            target.Items.Add(item);
            if (entry.Selected) target.SelectedItem = item;
        }
        target.Items.Add(new ComboBoxItem { Content = AppLanguage.Text("Browse… (this collection only)") });
        if (target.Items.Count == 1) target.SelectedIndex = 0;
        var path = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        description.Children.Add(path);
        if (hint is not null)
            description.Children.Add(new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
        description.Children.Add(new TextBlock
        {
            Text = AppLanguage.Format($"Close the game first and confirm that the client version is 7.3.0. On first use, the app downloads and verifies the standalone YaeAchievement {WindowsYaeCollector.Version} tool from GitHub.\n\n") +
                AppLanguage.Text("Yae checks for updates online, launches the game and writes achievements locally. Enter the world with the current account and choose No if asked to reuse previous data. Yae may close the game after collection.\n\n") +
                AppLanguage.Text("FurinaChronicle sets the shared local Yae telemetry opt-out. Yae may keep a local cache. Canceling stops the wait and leaves Yae running.\n\n") +
                AppLanguage.Text("The results contain no UID. Review the target account in the preview and confirm to save the records."),
            TextWrapping = TextWrapping.Wrap
        });
        description.Children.Add(new HyperlinkButton
        {
            Content = AppLanguage.Text("View Yae release notes"),
            NavigateUri = new Uri(WindowsYaeCollector.Release)
        });
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = AppLanguage.Text("Collect achievements with Yae"),
            Content = description,
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close
        };
        GameInstallation? Selection() => (target.SelectedItem as ComboBoxItem)?.Tag as GameInstallation;
        void ShowSelection()
        {
            var selected = Selection();
            dialog.IsPrimaryButtonEnabled = target.SelectedItem is not null;
            dialog.PrimaryButtonText = selected is null ? AppLanguage.Text("Choose game and collect") : AppLanguage.Text("Confirm and collect");
            path.Text = selected?.Executable ?? AppLanguage.Text("Save commonly used game paths under Settings → Genshin Impact clients.");
        }
        target.SelectionChanged += (_, _) => ShowSelection();
        ShowSelection();
        AutomationProperties.SetAutomationId(dialog, "AchievementYaeConsent");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
        token.ThrowIfCancellationRequested();
        string? game = Selection()?.Executable ?? (await files.PickOpenFileAsync(".exe"))?.Path;
        if (game is null) return null;
        StatusText.Text = AppLanguage.Text("Preparing Yae. Follow its instructions to enter the game. Cancel stops the wait.");
        var capture = await yae.CollectAchievementsAsync(game, mainland, token);
        return await state.PreviewCaptureAsync(capture, token);
    }
}
