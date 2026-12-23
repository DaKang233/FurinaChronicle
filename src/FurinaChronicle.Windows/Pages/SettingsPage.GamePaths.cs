// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Windows.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class SettingsPage
{
    private bool renderingGamePaths;

    private GameInstallation? GameTarget => (GameTargetPicker.SelectedItem as ComboBoxItem)?.Tag as GameInstallation;

    private void RenderGamePaths(string? notice = null)
    {
        renderingGamePaths = true;
        try
        {
            GameTargetPicker.Items.Clear();
            var entries = gamePaths.Read();
            foreach (var entry in entries)
            {
                var item = new ComboBoxItem { Content = entry.Label, Tag = entry };
                ToolTipService.SetToolTip(item, entry.Executable);
                GameTargetPicker.Items.Add(item);
                if (entry.Selected) GameTargetPicker.SelectedItem = item;
            }
            GameTargetPicker.PlaceholderText = entries.Count == 0 ? AppLanguage.Text("No game client added") : AppLanguage.Text("Select a game client");
            GameTargetPicker.IsEnabled = entries.Count > 0;
            AddGameButton.IsEnabled = true;
            RemoveGameButton.IsEnabled = GameTarget is not null;
            GamePathHint.Text = notice ?? GameTarget switch
            {
                { Available: false } entry => AppLanguage.Format($"The path is unavailable. Check the installation or remove this entry. {entry.Executable}"),
                { } entry => AppLanguage.Format($"Current target · {entry.Executable}"),
                _ => AppLanguage.Text("Game paths are stored on this device. Removing a path keeps its game files.")
            };
        }
        catch (Exception)
        {
            GameTargetPicker.IsEnabled = AddGameButton.IsEnabled = RemoveGameButton.IsEnabled = false;
            GamePathHint.Text = AppLanguage.Text("Could not read Genshin Impact paths. Check game-paths.json and reopen Settings.");
        }
        finally { renderingGamePaths = false; }
    }

    private async void OnAddGame(object sender, RoutedEventArgs e)
    {
        AddGameButton.IsEnabled = false;
        string? notice = null;
        try
        {
            var file = await files.PickOpenFileAsync(".exe");
            if (file is not null && !gamePaths.Add(file.Path))
                notice = AppLanguage.Text("Switched to the client already saved at this path.");
        }
        catch (InvalidDataException error) { notice = error.Message; }
        catch (Exception) { notice = AppLanguage.Text("Could not add the client. Check its location and permissions for the settings folder."); }
        RenderGamePaths(notice);
    }

    private void OnGameTargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (renderingGamePaths || GameTarget is not { } entry) return;
        RemoveGameButton.IsEnabled = true;
        if (!File.Exists(entry.Executable))
        {
            GamePathHint.Text = AppLanguage.Format($"The path is unavailable. The default has not changed. You can remove this entry. {entry.Executable}");
            return;
        }
        try
        {
            gamePaths.Select(entry.Executable);
            GamePathHint.Text = AppLanguage.Format($"Current target · {entry.Executable}");
        }
        catch (Exception) { RenderGamePaths(AppLanguage.Text("Could not switch clients. Check the file and settings folder permissions.")); }
    }

    private void OnRemoveGame(object sender, RoutedEventArgs e)
    {
        if (GameTarget is not { } entry) return;
        try { gamePaths.Remove(entry.Executable); }
        catch (Exception) { RenderGamePaths(AppLanguage.Text("Could not remove the path. Check settings folder permissions.")); return; }
        RenderGamePaths(AppLanguage.Text("The path was removed. Game files were preserved."));
    }
}
