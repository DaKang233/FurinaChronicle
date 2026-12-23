// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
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
                AppLanguage.Text("Third-party import"), AppLanguage.Text("Finish or cancel the current operation first.")));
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
                AppLanguage.Text("Could not open third-party import"), AppLanguage.Text("Close other dialogs and try again.")));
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
                AppLanguage.Text("Records saved"), AppLanguage.Text("Reopen the page to see the latest data.")));
        }
    }
}
