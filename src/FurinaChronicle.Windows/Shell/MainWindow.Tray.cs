// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Windows.Composition;
using FurinaChronicle.Windows.Interop;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinRT.Interop;

namespace FurinaChronicle.Windows.Shell;

public sealed partial class MainWindow
{
    private static readonly string IconPath = Path.Combine(
        AppContext.BaseDirectory, "Assets", "AppIcon", "FurinaChronicle.ico");

    private TrayIcon? tray;
    private bool exiting;

    internal async void Launch(bool import)
    {
        importPending = import;
        standaloneImporter = import;
        // Never show then hide: a login launch must not briefly take focus. A second launch
        // may restore the window while startup is running, so do not hide it on completion.
        if (composition.Paths.ConfigurationError is not null ||
            (!import && !composition.Services.GetRequiredService<WindowsTraySettings>().StartToTray) ||
            !EnsureTray())
        {
            Activate();
            return;
        }

        // A hidden window cannot depend on the first XAML Loaded event for its startup gate.
        await StartOnceAsync();
        if (!shellReady) RestoreFromTray();
    }

    private bool EnsureTray()
    {
        tray ??= new TrayIcon(WindowNative.GetWindowHandle(this), IconPath, DispatcherQueue,
            () => AppWindow.IsVisible && !IsMinimized, OnTrayCommand);
        return tray.EnsureVisible();
    }

    private bool IsMinimized => AppWindow.Presenter is OverlappedPresenter
        { State: OverlappedPresenterState.Minimized };

    internal void RestoreFromTray()
    {
        if (exiting || disposed) return;
        if (importWindow is not null) { importWindow.Activate(); return; }
        if (!AppWindow.IsVisible) AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        Activate();
        TrayNative.SetForegroundWindow(WindowNative.GetWindowHandle(this));
    }

    private bool TryHideToTray()
    {
        // An import may be about to show its confirmation dialog on this window.
        if (HasPendingOperation || GachaView.IsRefreshRunning) return false;
        if (tray?.EnsureVisible() != true) return false;
        AppWindow.Hide();
        return true;
    }

    private bool HasModalWindow() =>
        !TrayNative.IsWindowEnabled(WindowNative.GetWindowHandle(this)) ||
        (RootGrid.XamlRoot is { } root && VisualTreeHelper.GetOpenPopupsForXamlRoot(root)
            .Any(popup => popup.IsOpen && ContainsDialog(popup.Child)));

    // Text editing and tooltips can leave a nonmodal popup open after a dialog closes.
    // Only the native owner lock or a live ContentDialog should block closing the window.
    private static bool ContainsDialog(DependencyObject? element)
    {
        if (element is null) return false;
        if (element is ContentDialog) return true;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            if (ContainsDialog(VisualTreeHelper.GetChild(element, i))) return true;
        return false;
    }

    private void OnTrayCommand(TrayCommand command)
    {
        if (exiting || disposed) return;
        if (importWindow is not null) { importWindow.Activate(); return; }
        if (command == TrayCommand.Show || !shellReady || HasModalWindow())
        {
            RestoreFromTray();
            return;
        }

        if (command == TrayCommand.Exit)
        {
            RequestExit();
            return;
        }
        if (command == TrayCommand.Hide)
        {
            TryHideToTray();
            return;
        }

        RestoreFromTray();
        if (switching || GachaView.IsRefreshInteractionLocked || HasPendingOperation) return;
        Navigation.SelectedItem = command switch
        {
            TrayCommand.Gacha => GachaDestination,
            TrayCommand.Challenges => ChallengesDestination,
            TrayCommand.Achievements => AchievementsDestination,
            TrayCommand.Bag => BagDestination,
            TrayCommand.Diary => DiaryDestination,
            TrayCommand.Settings => SettingsDestination,
            _ => Navigation.SelectedItem,
        };
    }

    private void OnWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!shellReady) return;
        args.Cancel = true;
        if (importWindow is not null) { importWindow.Activate(); return; }
        if (exiting || GachaView.IsRefreshRunning || HasModalWindow()) return;
        if (composition.Services.GetRequiredService<WindowsTraySettings>().CloseToTray && TryHideToTray())
            return;
        RequestExit();
    }

    private bool HasPendingOperation =>
        GachaView.HasPendingOperation || archivePage?.IsBusy == true || archiveTransferPage?.IsBusy == true ||
        switching && currentPageTag == "transfer" || achievementPage?.IsBusy == true || bagPage?.IsBusy == true;

    private void RequestExit()
    {
        if (exiting || disposed) return;
        if (GachaView.IsRefreshRunning || HasPendingOperation)
        {
            RestoreFromTray();
            notificationCenter.Publish(new(NotificationSeverity.Information, NotificationCategory.System,
                AppLanguage.Text("Cannot exit right now"), AppLanguage.Text("Finish or cancel the current operation before exiting.")));
            return;
        }

        // Keep the dispatcher and session lock alive until pending commits and saves finish.
        // Leave the native closing callback before calling Window.Close().
        exiting = true;
        Navigation.IsEnabled = false;
        if (!DispatcherQueue.TryEnqueue(ExitAfterCleanup))
        {
            exiting = false;
            Navigation.IsEnabled = true;
            RestoreFromTray();
        }
    }

    private async void ExitAfterCleanup()
    {
        await ReleaseWindowAsync();
        AppWindow.Closing -= OnWindowClosing;
        Close();
    }

    internal void CloseForFatalError()
    {
        shellReady = false;
        exiting = true;
        tray?.Dispose();
        Close();
    }
}
