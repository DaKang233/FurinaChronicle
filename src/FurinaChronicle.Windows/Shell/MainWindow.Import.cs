// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Windows.Importing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Shell;

public sealed partial class MainWindow
{
    private ThirdPartyImportWindow? importWindow;
    private bool importPending;
    private bool standaloneImporter;
    private bool initialPageReady;

    private void OnNavigationInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer?.Tag as string == "third-party") OpenImporter();
    }

    internal void OpenImporter()
    {
        if (disposed || exiting) return;
        if (importWindow is not null) { importWindow.Activate(); return; }
        if (!shellReady || !initialPageReady) { importPending = true; return; }
        importPending = false;
        if (switching || HasModalWindow() || HasPendingOperation || GachaView.IsRefreshRunning ||
            characterWeaponPage?.IsCollecting == true || challengePage?.IsCollecting == true ||
            diaryPage?.IsCollecting == true)
        {
            RestoreFromTray();
            notificationCenter.Publish(new(NotificationSeverity.Information, NotificationCategory.Archive,
                "第三方导入", "请先完成或取消当前操作。"));
            return;
        }
        try
        {
            importWindow = new ThirdPartyImportWindow(composition.Services, RootGrid.ActualTheme);
            importWindow.Closed += OnImporterClosed;
            Navigation.IsEnabled = false;
            importWindow.Activate();
        }
        catch (Exception)
        {
            importWindow = null;
            Navigation.IsEnabled = true;
            RestoreFromTray();
            notificationCenter.Publish(new(NotificationSeverity.Warning, NotificationCategory.Archive,
                "无法打开第三方导入", "请关闭其他对话框后重试。"));
        }
    }

    private async void OnImporterClosed(object sender, WindowEventArgs args)
    {
        var changed = importWindow?.Changed == true;
        importWindow = null;
        Navigation.IsEnabled = true;
        if (standaloneImporter && !AppWindow.IsVisible) { RequestExit(); return; }
        if (AppWindow.IsVisible) Activate();
        if (!changed || currentPageTag is not { } page) return;
        try
        {
            currentPageTag = null;
            await ShowPageAsync(page);
        }
        catch (Exception)
        {
            notificationCenter.Publish(new(NotificationSeverity.Warning, NotificationCategory.Archive,
                "记录已写入", "请重新进入页面查看最新数据。"));
        }
    }
}
