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
        description.Children.Add(new TextBlock
        {
            Text = $"请先关闭游戏，再选择{client}（7.3.0）。首次使用将从 GitHub 下载并校验第三方独立程序 YaeAchievement {WindowsYaeCollector.Version}。\n\n" +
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
            PrimaryButtonText = "选择游戏并采集",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetAutomationId(dialog, "AchievementYaeConsent");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
        token.ThrowIfCancellationRequested();
        var game = await files.PickOpenFileAsync(".exe");
        if (game is null) return null;
        StatusText.Text = "正在准备 Yae，请按采集器提示进入游戏。取消只会停止等待。";
        var capture = await yae.CollectAchievementsAsync(game.Path, mainland, token);
        return await state.PreviewCaptureAsync(capture, token);
    }
}
