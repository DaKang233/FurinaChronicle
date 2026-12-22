// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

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
        string client = mainland ? "国服 YuanShen.exe" : "国际服 GenshinImpact.exe";
        var description = new StackPanel { Spacing = 8 };
        var target = new ComboBox
        {
            Header = $"本次目标 · {client}",
            PlaceholderText = "请选择本次要启动的游戏程序",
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
                hint = "已跳过不可用的路径，可在「设置 → 原神程序」中更新。";
        }
        catch (Exception)
        {
            hint = "无法读取已保存的路径，仍可为本次采集选择程序。";
        }
        foreach (var entry in saved.Where(entry => entry.Available))
        {
            var item = new ComboBoxItem { Content = entry.Executable, Tag = entry };
            ToolTipService.SetToolTip(item, entry.Executable);
            target.Items.Add(item);
            if (entry.Selected) target.SelectedItem = item;
        }
        target.Items.Add(new ComboBoxItem { Content = "浏览…（仅本次使用）" });
        if (target.Items.Count == 1) target.SelectedIndex = 0;
        var path = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        description.Children.Add(path);
        if (hint is not null)
            description.Children.Add(new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
        description.Children.Add(new TextBlock
        {
            Text = $"请先关闭游戏，确认客户端版本为 7.3.0。首次使用将从 GitHub 下载并校验第三方独立程序 YaeAchievement {WindowsYaeCollector.Version}。\n\n" +
                "Yae 会联网检查更新，启动游戏并将成就写入本地。请使用当前账号进入世界，如提示使用上次数据，请选「否」。采集结束后 Yae 可能自动关闭游戏。\n\n" +
                "本应用会设置本机 Yae 共用的遥测禁用标记。Yae 可能保留本地缓存。取消等待不会关闭外部程序。\n\n" +
                "结果不含 UID。采集后请在预览中核对目标账号，确认后才会保存。",
            TextWrapping = TextWrapping.Wrap
        });
        description.Children.Add(new HyperlinkButton
        {
            Content = "查看 Yae 发布说明",
            NavigateUri = new Uri(WindowsYaeCollector.Release)
        });
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "通过 Yae 采集成就",
            Content = description,
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        GameInstallation? Selection() => (target.SelectedItem as ComboBoxItem)?.Tag as GameInstallation;
        void ShowSelection()
        {
            var selected = Selection();
            dialog.IsPrimaryButtonEnabled = target.SelectedItem is not null;
            dialog.PrimaryButtonText = selected is null ? "选择游戏并采集" : "确认并采集";
            path.Text = selected?.Executable ?? "可在「设置 → 原神程序」中保存常用路径。";
        }
        target.SelectionChanged += (_, _) => ShowSelection();
        ShowSelection();
        AutomationProperties.SetAutomationId(dialog, "AchievementYaeConsent");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
        token.ThrowIfCancellationRequested();
        string? game = Selection()?.Executable ?? (await files.PickOpenFileAsync(".exe"))?.Path;
        if (game is null) return null;
        StatusText.Text = "正在准备 Yae，请按采集器提示进入游戏。取消只会停止等待。";
        var capture = await yae.CollectAchievementsAsync(game, mainland, token);
        return await state.PreviewCaptureAsync(capture, token);
    }
}
