// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using FurinaChronicle.App.Diagnostics;
using FurinaChronicle.App.Exporting;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Achievements;

namespace FurinaChronicle.App.UI.Pages;

public partial class AchievementPage : ContentPage
{
    private const string TooLarge = "UIAF 文件或剪贴板文本超过 4 MiB，请检查数据来源。";
    private readonly AchievementState state;
    private readonly ApplicationVersionInfo version;
    private bool busy;
    private bool active;

    public AchievementPage(AchievementState state, ApplicationVersionInfo version)
    {
        this.state = state;
        this.version = version;
        InitializeComponent();
        ArchivePicker.ItemDisplayBinding = Binding.Create(static (HistoryChoice choice) => choice.Label);
        AccountPicker.ItemDisplayBinding = Binding.Create(static (HistoryChoice choice) => choice.Label);
        GroupPicker.ItemDisplayBinding = Binding.Create(static (AchievementGroup group) => group.Label);
        StatusPicker.ItemsSource = AchievementOptions.FilterLabels;
        StatusPicker.SelectedIndex = 0;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        active = true;
        if (!busy) await ReadAsync(() => state.EnterAsync());
    }

    protected override void OnDisappearing()
    {
        active = false;
        base.OnDisappearing();
    }

    private async void OnRetryClicked(object? sender, EventArgs e) =>
        await ReadAsync(() => state.EnterAsync());

    private async void OnArchiveChanged(object? sender, EventArgs e)
    {
        if (!active || busy || ArchivePicker.SelectedItem is not HistoryChoice choice ||
            choice.Id == state.SelectedArchiveId) return;
        await ReadAsync(() => state.SelectArchiveAsync(choice.Id));
    }

    private async void OnAccountChanged(object? sender, EventArgs e)
    {
        if (!active || busy || AccountPicker.SelectedItem is not HistoryChoice choice ||
            choice.Id == state.SelectedAccountId) return;
        await ReadAsync(() => state.SelectAccountAsync(choice.Id));
    }

    private Task ReadAsync(Func<Task> read) =>
        RunAsync("正在读取本地成就…", "无法读取成就记录，请重新加载。", async () =>
        {
            // Do not display another account's records during a switch or after a failed read.
            HideRecords();
            await read();
            return null;
        }, reading: true);

    private void HideRecords()
    {
        Records.ItemsSource = null;
        Filters.IsVisible = Overview.IsVisible = false;
        ImportButton.IsEnabled = ExportButton.IsEnabled = false;
    }

    private void Render(string? message)
    {
        ArchivePicker.ItemsSource = state.Archives.ToList();
        ArchivePicker.SelectedItem = state.Archives.FirstOrDefault(c => c.Id == state.SelectedArchiveId);
        AccountPicker.ItemsSource = state.Accounts.ToList();
        AccountPicker.SelectedItem = state.Accounts.FirstOrDefault(c => c.Id == state.SelectedAccountId);
        GroupPicker.ItemsSource = state.Groups.ToList();
        GroupPicker.SelectedItem = state.Groups.FirstOrDefault(g => g.Id == state.SelectedGroup) ?? state.Groups.FirstOrDefault();
        ImportButton.IsEnabled = state.HasAccount;
        ExportButton.IsEnabled = state.HasRecords;
        Filters.IsVisible = Overview.IsVisible = state.HasAccount;
        StatusLabel.Text = message ?? state.StatusText;
        if (state.HasAccount) ApplyFilter();
    }

    private void OnFilterChanged(object? sender, EventArgs e)
    {
        if (active && !busy && state.HasAccount) ApplyFilter();
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e) => OnFilterChanged(sender, e);

    private void ApplyFilter()
    {
        if (GroupPicker.SelectedItem is not AchievementGroup group || StatusPicker.SelectedIndex < 0) return;
        state.Filter(group.Id, Search.Text ?? string.Empty, StatusPicker.SelectedIndex);
        GroupIcon.Source = string.IsNullOrWhiteSpace(group.Icon) ? "nav_achievement.png" : group.Icon.ToLowerInvariant() + ".png";
        GroupProgress.Progress = group.Progress;
        Summary.Text = group.Id is null ? state.Summary : group.Label;
        ResultCount.Text = $"{state.Rows.Count:N0} 项";
        EmptyMessage.IsVisible = state.Rows.Count == 0;
        EmptyMessage.Text = state.HasRecords ? "没有符合筛选条件的成就。" : "尚无成就记录，可从文件或剪贴板导入 UIAF。";
        Records.ItemsSource = state.Rows;
    }

    private async void OnImportClicked(object? sender, EventArgs e)
    {
        if (!state.HasAccount) return;
        await RunAsync("准备导入 UIAF…", "导入未完成，请检查文件或剪贴板内容。", ImportAsync);
    }

    private async Task<string?> ImportAsync()
    {
        const string file = "选择 JSON 文件";
        const string clipboard = "从剪贴板读取";
        string? source = await DisplayActionSheetAsync("导入 UIAF", "取消", null, file, clipboard);
        byte[]? utf8 = source switch
        {
            file => await ReadFileAsync(),
            clipboard => await ReadClipboardAsync(),
            _ => null
        };
        if (utf8 is null || !active) return null;
        StatusLabel.Text = "正在核对成就记录…";
        AchievementPlan plan;
        try { plan = await state.PreviewAsync(utf8); }
        catch (InvalidOperationException error) { return error.Message; }
        if (!active) return null;
        if (plan.ManualConflicts.Count > 0)
        {
            const string keep = "保留手动记录";
            const string replace = "采用导入值替换手动记录";
            string? choice = await DisplayActionSheetAsync(
                $"有 {plan.ManualConflicts.Count} 项与手动记录不同", "取消", null, keep, replace);
            if (!active || choice is not (keep or replace)) return "已取消导入。";
            if (choice == replace) plan = plan.ReplaceManualConflicts();
        }
        if (!plan.CanApply)
        {
            await DisplayAlertAsync("UIAF 导入预览", plan.Confirmation, "确定");
            return null;
        }

        if (!await DisplayAlertAsync("确认导入成就", plan.Confirmation, "导入", "取消") || !active)
            return "已取消导入。";

        StatusLabel.Text = "正在保存成就记录…";
        try { return await state.ApplyAsync(plan); }
        catch (InvalidOperationException error) { return error.Message; }
    }

    private static async Task<byte[]?> ReadFileAsync()
    {
        FileResult? file = await FilePicker.Default.PickAsync(new PickOptions
        {
            PickerTitle = "选择 UIAF JSON 文件",
            FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                [DevicePlatform.WinUI] = [".json"],
                [DevicePlatform.Android] = ["application/json", "text/json", "text/plain", "application/octet-stream"]
            })
        });
        if (file is null) return null;

        // Android document providers may return non-seekable streams without a length.
        await using Stream input = await file.OpenReadAsync();
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[32 * 1024];
        int count;
        while ((count = await input.ReadAsync(chunk)) > 0)
        {
            if (buffer.Length + count > UiafCodec.MaxBytes) throw new InvalidDataException(TooLarge);
            buffer.Write(chunk, 0, count);
        }
        return buffer.ToArray();
    }

    private static async Task<byte[]> ReadClipboardAsync()
    {
        string? text = await Clipboard.Default.GetTextAsync();
        if (string.IsNullOrWhiteSpace(text)) throw new InvalidDataException("剪贴板中没有 UIAF 文本。");
        if (Encoding.UTF8.GetByteCount(text) > UiafCodec.MaxBytes) throw new InvalidDataException(TooLarge);
        return Encoding.UTF8.GetBytes(text);
    }

    private async void OnExportClicked(object? sender, EventArgs e)
    {
        if (!state.HasRecords) return;
        await RunAsync("准备导出全部成就记录…", "导出未完成，请检查保存位置。", async () =>
        {
            const string uiaf = "UIAF（JSON）";
            const string markdown = "Markdown";
            string? format = await DisplayActionSheetAsync("导出当前账号全部记录（忽略筛选）", "取消", null, uiaf, markdown);
            if (format is not (uiaf or markdown) || !active) return null;
            bool json = format == uiaf;
            byte[] data = json ? state.ExportUiaf(version.DisplayVersion) : Encoding.UTF8.GetBytes(state.ExportMarkdown());
            using var stream = new MemoryStream(data, writable: false);
            ExportSaveResult result = await PlatformExportFileSaver.Default.SaveAsync(
                json ? "furina-achievements-uiaf.json" : "furina-achievements.md", stream);
            return result.IsSuccessful ? $"已将全部成就记录导出为 {format}。"
                : result.IsCanceled ? "已取消导出。" : "保存失败，请检查保存位置。";
        });
    }

    private async void OnStandardClicked(object? sender, EventArgs e)
    {
        const string url = "https://uigf.org/zh/standards/uiaf.html";
        try
        {
            if (await Launcher.Default.OpenAsync(new Uri(url))) return;
        }
        catch (Exception) { }
        await DisplayAlertAsync("请在浏览器中打开 UIAF 标准", url, "确定");
    }

    private async Task RunAsync(string pending, string failure, Func<Task<string?>> action, bool reading = false)
    {
        if (busy) return;
        busy = true;
        SelectorPanel.IsEnabled = false;
        RetryButton.IsVisible = false;
        Busy.IsVisible = Busy.IsRunning = true;
        StatusLabel.Text = pending;
        try
        {
            string? message = await action();
            try { Render(message); }
            catch (Exception)
            {
                // A failed repaint must not invite the user to repeat a successful commit.
                HideRecords();
                StatusLabel.Text = $"{message} 页面刷新失败，请重新加载。".TrimStart();
                RetryButton.IsVisible = true;
            }
        }
        catch (Exception error)
        {
            StatusLabel.Text = error switch
            {
                OperationCanceledException => "已取消操作。",
                InvalidDataException when !reading => error.Message,
                _ => failure
            };
            RetryButton.IsVisible = reading;
        }
        finally
        {
            busy = false;
            Busy.IsRunning = Busy.IsVisible = false;
            SelectorPanel.IsEnabled = true;
        }
    }
}
