// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Security;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Presentation.Diagnostics;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Windows.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class SettingsPage : UserControl
{
    private readonly INotificationCenter notifications;
    private readonly IDiagnosticService diagnostics;
    private static readonly string[] ThemeLabels = ["跟随系统", "浅色", "深色"];

    private readonly SettingsState state;
    private readonly IDeveloperModeSettings developerMode;
    private readonly WindowsTraySettings traySettings;
    private readonly WindowsPassportSelection passports;
    private readonly WindowsGamePaths gamePaths;
    private readonly IFilePickerService files;
    private readonly FurinaChronicle.Presentation.Ai.AiSettingsState aiState;
    private readonly Action<SettingsTheme> applyTheme;
    private bool renderGuard;
    private string? lastLoadError;

    public SettingsPage(
        SettingsState state,
        Action<SettingsTheme> applyTheme,
        INotificationCenter notifications,
        IDiagnosticService diagnostics,
        FurinaChronicle.Presentation.Ai.AiSettingsState aiState,
        IDeveloperModeSettings developerMode,
        WindowsTraySettings traySettings,
        WindowsPassportSelection passports,
        WindowsGamePaths gamePaths,
        IFilePickerService files)
    {
        this.state = state;
        this.notifications = notifications;
        this.diagnostics = diagnostics;
        this.applyTheme = applyTheme;
        this.developerMode = developerMode;
        this.traySettings = traySettings;
        this.passports = passports;
        this.gamePaths = gamePaths;
        this.files = files;
        InitializeComponent();
        ThemePicker.ItemsSource = ThemeLabels;
        this.aiState = aiState;
    }

    public async Task EnterAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await state.EnterAsync(cancellationToken);
            applyTheme(state.Snapshot.Theme);
            Render();
            RenderGamePaths();
        }
        catch (Exception exception)
        {
            diagnostics.Report(new DiagnosticEvent(
                NotificationCategory.System,
                "settings-load",
                "设置读取失败",
                "设置暂未载入；可重试。",
                DiagnosticSeverity.Error,
                exception));
        }
    }

    private async void OnOpenAiSettings(object sender, RoutedEventArgs e)
    {
        if (!AiSettingsButton.IsEnabled) return;
        AiSettingsButton.IsEnabled = false;
        try { await AiSettingsDialog.ShowAsync(XamlRoot, aiState); }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            notifications.Publish(new(NotificationSeverity.Warning, NotificationCategory.System,
                "AI 设置", "AI 设置暂未打开，请重试。"));
        }
        finally { AiSettingsButton.IsEnabled = true; }
    }

    private void Render()
    {
        renderGuard = true;
        try
        {
            SettingsSnapshot snapshot = state.Snapshot;
            ReportLoadError(snapshot.Error);
            ThemePicker.SelectedIndex = (int)snapshot.Theme;
            DeveloperModeSwitch.IsOn = developerMode.IsEnabled;
            AskPassportSwitch.IsOn = passports.AlwaysAsk;
            RenderLogonSetting();
            StartToTraySwitch.IsOn = traySettings.StartToTray;
            CloseToTraySwitch.IsOn = traySettings.CloseToTray;
            DataRootText.Text = snapshot.DataRootPath;
            DatabasePathText.Text = snapshot.DatabasePath;
            CachePathText.Text = snapshot.CacheDirectoryPath;
            DatabaseSizeText.Text = $"数据库：{snapshot.DatabaseSizeText}";
            CacheSizeText.Text = $"图标缓存：{snapshot.CacheSizeText}";
            HistoryArchivePicker.ItemsSource = snapshot.Archives;
            HistoryArchivePicker.SelectedItem = snapshot.Archives.FirstOrDefault(
                archive => archive.Id == snapshot.SelectedArchiveId);
            UndoLimitBox.Value = snapshot.UndoLimit;
            VersionText.Text = snapshot.VersionText;
#if DEBUG
            VersionText.Text +=
                $" · Phase {snapshot.PhaseLabel} · Commit {snapshot.Commit}";
#endif
            bool idle = !snapshot.IsBusy;
            ClearIconCacheButton.IsEnabled = idle;
            ApplyUndoLimitButton.IsEnabled = idle && snapshot.SelectedArchiveId is not null;
            LicenseButton.IsEnabled = idle;
            ThirdPartyButton.IsEnabled = idle;
            ExportDiagnosticsButton.IsEnabled = idle;
        }
        finally
        {
            renderGuard = false;
        }
    }

    private void RenderLogonSetting()
    {
        try
        {
            StartAtLogonSwitch.IsOn = traySettings.StartAtLogon;
            StartAtLogonSwitch.IsEnabled = true;
            LogonHint.Text = traySettings.SimulateLogon
                ? "当前使用独立数据目录，仅模拟开机自启动，不会更改 Windows 启动项。"
                : "当前用户登录 Windows 时启动此版本。开启后将替换其他版本的自启动项。";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
        {
            StartAtLogonSwitch.IsEnabled = false;
            LogonHint.Text = "无法读取 Windows 登录启动项，请检查当前用户权限。";
        }
    }

    private void OnWindowSettingToggled(object sender, RoutedEventArgs e)
    {
        if (renderGuard) return;
        try
        {
            if (ReferenceEquals(sender, StartAtLogonSwitch)) traySettings.StartAtLogon = StartAtLogonSwitch.IsOn;
            else if (ReferenceEquals(sender, StartToTraySwitch)) traySettings.StartToTray = StartToTraySwitch.IsOn;
            else if (ReferenceEquals(sender, CloseToTraySwitch)) traySettings.CloseToTray = CloseToTraySwitch.IsOn;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
        {
            if (ReferenceEquals(sender, StartAtLogonSwitch))
                ReportFailure("无法设置开机自启动", "请检查程序路径和当前用户权限，再重试。");
            else
                ReportFailure("无法保存窗口行为", "无法写入本机设置，请重试。");
            Render();
        }
    }

    private void OnAskPassportToggled(object sender, RoutedEventArgs e)
    {
        if (!renderGuard) passports.AlwaysAsk = AskPassportSwitch.IsOn;
    }

    private void OnDeveloperModeToggled(object sender, RoutedEventArgs e)
    {
        if (renderGuard) return;
        try { developerMode.IsEnabled = DeveloperModeSwitch.IsOn; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ReportFailure("无法保存开发者模式", "无法写入本机设置，请重试。");
            Render();
        }
    }

    private async void OnThemeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (renderGuard || ThemePicker.SelectedIndex < 0) return;
        SettingsTheme theme = (SettingsTheme)ThemePicker.SelectedIndex;
        SettingsActionResult result = await state.SetThemeAsync(theme);
        if (result.Succeeded)
        {
            applyTheme(theme);
        }
        else
        {
            ReportFailure("应用主题失败", result.Message);
        }

        Render();
    }

    private async void OnClearIconCache(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "清除图标缓存",
            PrimaryButtonText = "清除缓存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock
            {
                Text = "只清除可重建的图标缓存；抽卡事实、档案、账号和元数据不会被删除。",
                TextWrapping = TextWrapping.Wrap
            }
        };
        AutomationProperties.SetAutomationId(dialog, "Ui4SettingsClearCacheDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        SettingsActionResult result = await state.ClearIconCacheAsync();
        Render();
        ReportActionResult(
            "清除图标缓存",
            NotificationTaskKeys.SettingsClearIconCache,
            result);
    }

    private async void OnHistoryArchiveSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (renderGuard || HistoryArchivePicker.SelectedItem is not PlayerArchive archive) return;
        await state.SelectArchiveAsync(archive.Id);
        Render();
    }

    private async void OnApplyUndoLimit(object sender, RoutedEventArgs e)
    {
        double value = UndoLimitBox.Value;
        if (double.IsNaN(value))
        {
            UndoLimitValidation.Text = "请输入 0～1000 的整数。";
            UndoLimitValidation.Visibility = Visibility.Visible;
            return;
        }

        UndoLimitValidation.Visibility = Visibility.Collapsed;
        SettingsActionResult result = await state.SetUndoLimitAsync((int)value);
        Render();
        ReportActionResult(
            "设置撤销保留次数",
            NotificationTaskKeys.SettingsUndoLimit,
            result);
    }

    private async void OnLicense(object sender, RoutedEventArgs e) =>
        await ShowTextAsync("许可", state.LicenseText, "Ui4SettingsLicenseDialog");

    private async void OnThirdParty(object sender, RoutedEventArgs e) =>
        await ShowTextAsync("第三方声明", state.ThirdPartyNoticesText, "Ui4SettingsThirdPartyDialog");

    private async void OnExportDiagnostics(object sender, RoutedEventArgs e)
    {
        SettingsActionResult result = await state.ExportDiagnosticsAsync();
        Render();
        ReportActionResult(
            "导出诊断报告",
            NotificationTaskKeys.SettingsExportDiagnostics,
            result);
    }

    private void ReportActionResult(
        string operation,
        string taskKey,
        SettingsActionResult result)
    {
        if (!result.Succeeded)
        {
            ReportFailure(operation, result.Message, taskKey);
            return;
        }

        notifications.Publish(new(
            NotificationSeverity.Information,
            NotificationCategory.System,
            operation,
            result.Message)
        {
            TaskKey = taskKey,
        });
    }

    private void ReportFailure(string operation, string message, string? taskKey = null)
    {
        diagnostics.Report(new DiagnosticEvent(
            NotificationCategory.System,
            "settings",
            operation,
            message,
            DiagnosticSeverity.Warning)
        {
            TaskKey = taskKey,
        });
    }

    private void ReportLoadError(string? error)
    {
        if (string.IsNullOrWhiteSpace(error) || error == lastLoadError)
        {
            return;
        }
        lastLoadError = error;
        diagnostics.Report(new DiagnosticEvent(
            NotificationCategory.System,
            "settings-load",
            "设置读取失败",
            error,
            DiagnosticSeverity.Warning));
    }

    private async Task ShowTextAsync(string title, string text, string automationId)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            CloseButtonText = "关闭",
            Content = new ScrollViewer
            {
                MaxHeight = 420,
                Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }
            }
        };
        AutomationProperties.SetAutomationId(dialog, automationId);
        await dialog.ShowAsync();
    }
}
