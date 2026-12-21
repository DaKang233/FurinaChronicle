// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.Achievements;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class AchievementPage
{
    private async void OnImportClipboard(object sender, RoutedEventArgs e) =>
        await ImportAsync(PreviewClipboardAsync);

    private async void OnImportFile(object sender, RoutedEventArgs e) =>
        await ImportAsync(PreviewFileAsync);

    private async void OnCollect(object sender, RoutedEventArgs e) =>
        await ImportAsync(CollectWithYaeAsync, collecting: true);

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        CancelButton.IsEnabled = false;
        active?.Cancel();
    }

    private async Task<AchievementPlan?> PreviewClipboardAsync(CancellationToken token)
    {
        DataPackageView clipboard = Clipboard.GetContent();
        if (!clipboard.Contains(StandardDataFormats.Text))
            throw new InvalidDataException("剪贴板中没有 UIAF 文本。");
        string text = await clipboard.GetTextAsync();
        token.ThrowIfCancellationRequested();
        if (Encoding.UTF8.GetByteCount(text) > UiafCodec.MaxBytes)
            throw new InvalidDataException("剪贴板文本超过 4 MiB，请检查数据来源。");
        return await state.PreviewAsync(Encoding.UTF8.GetBytes(text), token);
    }

    private async Task<AchievementPlan?> PreviewFileAsync(CancellationToken token)
    {
        StorageFile? file = await files.PickOpenFileAsync(".json");
        if (file is null) return null;
        await using Stream input = await file.OpenStreamForReadAsync();
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[32 * 1024];
        int count;
        while ((count = await input.ReadAsync(chunk, token)) > 0)
        {
            if (buffer.Length + count > UiafCodec.MaxBytes)
                throw new InvalidDataException("所选文件超过 4 MiB，请检查数据来源。");
            buffer.Write(chunk, 0, count);
        }
        return await state.PreviewAsync(buffer.ToArray(), token);
    }

    private Task ImportAsync(Func<CancellationToken, Task<AchievementPlan?>> prepare, bool collecting = false) =>
        TransferAsync(collecting ? "正在通过 Yae 采集成就…" : "正在核对 UIAF 记录…",
            collecting ? "成就采集失败" : "成就导入失败", async token =>
        {
            if (collecting)
            {
                CollectButton.Visibility = Visibility.Collapsed;
                CancelButton.Visibility = Visibility.Visible;
                CancelButton.IsEnabled = true;
            }
            AchievementPlan? plan;
            try { plan = await prepare(token); }
            finally
            {
                CancelButton.Visibility = Visibility.Collapsed;
                CollectButton.Visibility = Visibility.Visible;
            }
            token.ThrowIfCancellationRequested();
            if (plan is null) return null;
            StatusText.Text = "请核对目标档案、游戏账号和变更数量。";
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = "成就导入预览",
                Content = new TextBlock { Text = plan.Confirmation, TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = plan.CanApply ? "确认导入" : "",
                SecondaryButtonText = plan.ManualConflicts.Count > 0 ? "改用导入值…" : "",
                CloseButtonText = plan.CanApply ? "取消" : "关闭",
                DefaultButton = ContentDialogButton.Close
            };
            AutomationProperties.SetAutomationId(dialog, "AchievementPreview");
            var choice = await dialog.ShowAsync();
            if (choice == ContentDialogResult.Secondary && plan.ManualConflicts.Count != 0)
            {
                var ids = plan.ManualConflicts;
                plan = plan.ReplaceManualConflicts();
                var confirm = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    RequestedTheme = ActualTheme,
                    Title = $"替换 {ids.Count} 项手动记录？",
                    Content = new ScrollViewer
                    {
                        MaxHeight = 310,
                        Content = new TextBlock
                        {
                            Text = plan.Confirmation + "\n\n涉及的全部手动记录\n" + string.Join("、", ids),
                            TextWrapping = TextWrapping.Wrap
                        }
                    },
                    PrimaryButtonText = "替换并导入",
                    CloseButtonText = "取消",
                    DefaultButton = ContentDialogButton.Close
                };
                choice = await confirm.ShowAsync();
            }
            if (choice != ContentDialogResult.Primary || !plan.CanApply) return null;
            token.ThrowIfCancellationRequested();

            // The confirmation is the last cancellation point. Keep the host locked through commit.
            StatusText.Text = "正在保存成就记录…";
            return await state.ApplyAsync(plan);
        });

    private async void OnExportUiaf(object sender, RoutedEventArgs e) => await ExportAsync(json: true);
    private async void OnExportMarkdown(object sender, RoutedEventArgs e) => await ExportAsync(json: false);

    private Task ExportAsync(bool json) =>
        TransferAsync("正在导出当前账号的全部成就记录…", "成就导出失败", async token =>
        {
            if (!state.HasRecords) return null;
            byte[] data = json ? state.ExportUiaf(version.DisplayVersion) : Encoding.UTF8.GetBytes(state.ExportMarkdown());
            StorageFile? file = json
                ? await files.PickSaveFileAsync("furina-achievements-uiaf", "UIAF", ".json")
                : await files.PickSaveFileAsync("furina-achievements", "Markdown", ".md");
            if (file is null) return null;
            token.ThrowIfCancellationRequested();
            await FileIO.WriteBytesAsync(file, data);
            return $"已将 {state.RecordedCount:N0} 项成就记录导出为 {(json ? "UIAF" : "Markdown")}。";
        }, exporting: true);

    private async Task TransferAsync(string pending, string failure, Func<CancellationToken, Task<string?>> operation,
        bool exporting = false, bool editing = false)
    {
        if (active is not null || !ready || !state.HasAccount) return;
        using var request = new CancellationTokenSource();
        active = request;
        IsBusy = true;
        UpdateActions();
        StatusText.Text = pending;
        try
        {
            string? result;
            try { result = await operation(request.Token); }
            catch (OperationCanceledException) { result = null; }
            catch (Exception error)
            {
                ReportProblem(failure, error is InvalidDataException or InvalidOperationException or TimeoutException
                    ? error.Message
                    : exporting ? "请检查保存位置和可用空间后重试。" : "请检查数据来源和所选账号后重试。");
                return;
            }

            StatusText.Text = state.StatusText;
            if (result is null) return;
            // Notification or XAML failures must not recast a completed save as a failed transfer.
            try
            {
                notifications.Publish(new(NotificationSeverity.Success, NotificationCategory.Archive,
                    exporting ? "成就导出完成" : editing ? "成就记录已保存" : "成就导入完成", result));
            }
            catch (Exception) { StatusText.Text = result; }
            if (exporting) return;
            try { Render(); }
            catch (Exception)
            {
                ClearRecords();
                ReportProblem("页面刷新失败", "成就记录已保存，请重新载入页面。");
            }
        }
        finally
        {
            active = null;
            IsBusy = false;
            UpdateActions();
        }
    }
}
