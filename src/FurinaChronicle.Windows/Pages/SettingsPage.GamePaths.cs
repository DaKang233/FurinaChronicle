// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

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
            GameTargetPicker.PlaceholderText = entries.Count == 0 ? "尚未添加游戏程序" : "选择目标程序";
            GameTargetPicker.IsEnabled = entries.Count > 0;
            AddGameButton.IsEnabled = true;
            RemoveGameButton.IsEnabled = GameTarget is not null;
            GamePathHint.Text = notice ?? GameTarget switch
            {
                { Available: false } entry => $"路径不可用，请检查安装位置或移除此项。{entry.Executable}",
                { } entry => $"当前目标 · {entry.Executable}",
                _ => "路径仅保存在本机，不随档案备份。移除路径不会删除游戏文件。"
            };
        }
        catch (Exception)
        {
            GameTargetPicker.IsEnabled = AddGameButton.IsEnabled = RemoveGameButton.IsEnabled = false;
            GamePathHint.Text = "无法读取原神路径设置。请检查本机设置文件 game-paths.json 后重新进入设置。";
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
                notice = "已切换到此前保存的程序，未重复添加。";
        }
        catch (InvalidDataException error) { notice = error.Message; }
        catch (Exception) { notice = "无法添加游戏程序，请检查文件位置和本机设置目录权限。"; }
        RenderGamePaths(notice);
    }

    private void OnGameTargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (renderingGamePaths || GameTarget is not { } entry) return;
        RemoveGameButton.IsEnabled = true;
        if (!File.Exists(entry.Executable))
        {
            GamePathHint.Text = $"路径不可用，未更改默认目标。可移除此项。{entry.Executable}";
            return;
        }
        try
        {
            gamePaths.Select(entry.Executable);
            GamePathHint.Text = $"当前目标 · {entry.Executable}";
        }
        catch (Exception) { RenderGamePaths("未能切换程序，请检查文件和本机设置目录权限。"); }
    }

    private void OnRemoveGame(object sender, RoutedEventArgs e)
    {
        if (GameTarget is not { } entry) return;
        try { gamePaths.Remove(entry.Executable); }
        catch (Exception) { RenderGamePaths("未能移除路径，请检查本机设置目录权限。"); return; }
        RenderGamePaths("已移除路径，游戏文件保持不变。");
    }
}
