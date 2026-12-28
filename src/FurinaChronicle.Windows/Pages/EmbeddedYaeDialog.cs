// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Windows.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static FurinaChronicle.Presentation.Localization.AppLanguage;

namespace FurinaChronicle.Windows.Pages;

internal static class EmbeddedYaeDialog
{
    internal static async Task<string?> ChooseAsync(FrameworkElement page, WindowsGamePaths paths,
        IFilePickerService files, bool mainland, string destination, bool inventory, CancellationToken token)
    {
        string client = mainland ? Text("Mainland YuanShen.exe") : Text("International GenshinImpact.exe");
        var body = new StackPanel { Spacing = 10 };
        var owner = Line(destination);
        owner.FontSize = 16;
        owner.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        AutomationProperties.SetAutomationId(owner, inventory ? "BagConfirmedAccount" : "AchievementConfirmedAccount");
        body.Children.Add(owner);
        if (inventory) body.Children.Add(Line(Text("Collect all returned inventory items, including weapons, artifacts, quest items, materials, furnishings and currencies.")));
        body.Children.Add(Line(Text("Check that Genshin Impact is signed in to this character. Yae does not report the UID. FurinaChronicle will save the result to the account above.")));
        var target = new ComboBox
        {
            Header = Format($"Client for this collection · {client}"),
            PlaceholderText = Text("Select a game client to launch"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetAutomationId(target, inventory ? "BagGameClient" : "AchievementYaeTarget");
        body.Children.Add(target);
        var browse = new Button { Content = Text("Browse… (this collection only)") };
        AutomationProperties.SetAutomationId(browse, inventory ? "BagBrowseClient" : "AchievementBrowseClient");
        body.Children.Add(browse);
        var path = Line(Text("Save commonly used game paths under Settings → Genshin Impact clients."));
        path.FontSize = 12;
        body.Children.Add(path);
        body.Children.Add(Line(Format($"Embedded Yae {WindowsYaeCollector.LibraryVersion} is included with FurinaChronicle. Close Genshin Impact 7.3.0 first. The collection helper requires administrator permission.")));
        body.Children.Add(Line(Text("The helper checks configuration online, launches the game and may close it after collection. Select Click to Begin on the title screen. Telemetry is disabled.")));
        body.Children.Add(Line(Text("Canceling stops the wait and prevents saving. It does not stop the game or the helper.")));
        if (!inventory)
            body.Children.Add(Line(Text("Review the target account and changes in the preview before saving.")));

        var dialog = new ContentDialog
        {
            XamlRoot = page.XamlRoot,
            RequestedTheme = page.ActualTheme,
            Title = inventory ? Text("Confirm the destination") : Text("Collect achievements with Yae"),
            Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            PrimaryButtonText = Text("Confirm and collect"),
            IsPrimaryButtonEnabled = false,
            CloseButtonText = Text("Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        AutomationProperties.SetAutomationId(dialog, inventory ? "ConfirmBagTarget" : "AchievementYaeConsent");

        string? selected = null;
        target.SelectionChanged += (_, _) =>
        {
            selected = (target.SelectedItem as ComboBoxItem)?.Tag as string;
            dialog.IsPrimaryButtonEnabled = selected is not null;
            path.Text = selected ?? Text("Select a game client to launch");
        };
        void Add(string file, bool select)
        {
            var choice = new ComboBoxItem { Content = file, Tag = file };
            ToolTipService.SetToolTip(choice, file);
            target.Items.Add(choice);
            if (select) target.SelectedItem = choice;
        }
        try
        {
            foreach (var installation in paths.Read(mainland).Where(p => p.Available))
                Add(installation.Executable, installation.Selected);
        }
        catch (Exception)
        {
            path.Text = Text("Saved paths could not be read. You can still select a client for this collection.");
        }
        browse.Click += async (_, _) =>
        {
            target.IsEnabled = browse.IsEnabled = dialog.IsPrimaryButtonEnabled = false;
            try
            {
                var candidate = await files.PickOpenFileAsync(".exe");
                if (candidate is not null) Add(WindowsGamePaths.RequireExecutable(candidate.Path, mainland), true);
            }
            catch (Exception)
            {
                target.SelectedItem = null;
                selected = null;
                path.Text = Format($"Choose the correct game client · {client}");
            }
            finally
            {
                target.IsEnabled = browse.IsEnabled = true;
                dialog.IsPrimaryButtonEnabled = selected is not null;
            }
        };
        token.ThrowIfCancellationRequested();
        using var registration = token.Register(() => page.DispatcherQueue.TryEnqueue(dialog.Hide));
        var result = await dialog.ShowAsync();
        token.ThrowIfCancellationRequested();
        return result == ContentDialogResult.Primary ? selected : null;
    }

    private static TextBlock Line(string value) => new() { Text = value, TextWrapping = TextWrapping.Wrap };
}
