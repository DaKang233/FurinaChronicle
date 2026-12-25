// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.History;
using FurinaChronicle.Presentation.Diagnostics;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Windows.Composition;
using FurinaChronicle.Windows.Pages;
using FurinaChronicle.Windows.Shell;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.FileFlowValidation;

public sealed partial class App : Application
{
    private Window? window;
    private ValidationArchiveSession? session;
    private ArchiveTransferPage? page;
    private bool busy = true;
    private bool readyToClose;
    private readonly TextBlock startupStatus = new() { Text = "Initializing…", TextWrapping = TextWrapping.Wrap };

    public App()
    {
        AppLanguage.Initialize("en-US", CultureInfo.GetCultureInfo("en-US"));
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        window = new Window { Title = "FurinaChronicle · Phase 8C-6 WinUI validation (synthetic only)" };
        window.AppWindow.Closing += OnClosing;
        window.Content = new Border { Padding = new Thickness(16), Child = startupStatus };
        window.Activate();
        try
        {
            var paths = new ValidationPaths(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
                Environment.GetEnvironmentVariable(ValidationPaths.RunVariable));
            session = await ValidationArchiveSession.OpenAsync(paths);
            var picker = new WindowsFilePickerService(paths.ValidateExchangePath);
            picker.SetOwner(window);
            var notifications = new NotificationCenter(new WinUiDispatcher(window.DispatcherQueue));
            var diagnostics = new DiagnosticService(new FileDiagnosticLog(paths.Logs), notifications);
            page = new ArchiveTransferPage(session.State, picker,
                WindowsVersionInfo.FromAssembly(typeof(App).Assembly), null, null, notifications, diagnostics);
            var grid = CreateLayout(paths, page, session, notifications);
            await page.EnterAsync();
            window.Content = grid;
        }
        catch (Exception exception)
        {
            startupStatus.Text = $"Validation startup stopped: {LogSanitizer.Sanitize(exception.Message)}";
        }
        finally { busy = false; }
    }

    private Grid CreateLayout(ValidationPaths paths, ArchiveTransferPage archivePage,
        ValidationArchiveSession archiveSession, INotificationCenter notifications)
    {
        var panel = new StackPanel { Spacing = 6 };
        var status = new TextBlock { Text = "Ready for a synthetic .fca file.", TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(new TextBlock
        {
            Text = $"Synthetic files only · choose directly in {paths.Exchange}",
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.Wrap,
        });
        status.IsTextSelectionEnabled = true;
        panel.Children.Add(new ScrollViewer { MaxHeight = 88, Content = status });
        notifications.Changed += (_, _) =>
        {
            if (notifications.Latest() is { } latest) status.Text = $"{latest.Title}: {latest.Message}";
        };
        var lastApply = new TextBlock { IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(lastApply);
        archivePage.RestoreApplied += (_, _) =>
        {
            if (archivePage.LastRestoreReceipt is { } receipt) lastApply.Text = DescribeReceipt(receipt);
        };
        var input = new TextBox { Header = "Reopen evidence: original OperationId", MinWidth = 360 };
        var find = new Button { Content = "Find persisted receipt" };
        var lookup = new TextBlock { IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap };
        find.Click += async (_, _) =>
        {
            if (busy || archivePage.IsBusy) return;
            if (!Guid.TryParseExact(input.Text.Trim(), "D", out Guid id) || id == Guid.Empty)
            {
                lookup.Text = "Enter the original operation GUID.";
                return;
            }
            busy = true;
            archivePage.IsEnabled = false;
            find.IsEnabled = false;
            try
            {
                var receipt = await archiveSession.Source.FindReceiptAsync(new OperationId(id));
                lookup.Text = receipt is null ? $"No receipt for operation {id:D}." : DescribeReceipt(receipt);
            }
            catch (Exception exception)
            {
                lookup.Text = $"Receipt lookup failed: {LogSanitizer.Sanitize(exception.Message)}";
            }
            finally
            {
                find.IsEnabled = true;
                archivePage.IsEnabled = true;
                busy = false;
            }
        };
        var lookupPanel = new StackPanel { Spacing = 6 };
        lookupPanel.Children.Add(input);
        lookupPanel.Children.Add(find);
        lookupPanel.Children.Add(lookup);
        panel.Children.Add(new Expander { Header = "Find the same operation after reopening", Content = lookupPanel });

        var grid = new Grid { Padding = new Thickness(16), RowSpacing = 8 };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(panel);
        Grid.SetRow(archivePage, 1);
        grid.Children.Add(archivePage);
        return grid;
    }

    private static string DescribeReceipt(ArchiveRestoreReceipt receipt) =>
        $"{receipt.Status} · OperationId: {receipt.OperationId} · ReceiptId: {receipt.ReceiptId:D}";

    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (readyToClose) return;
        args.Cancel = true;
        if (busy || page is { IsBusy: true }) return;
        busy = true;
        if (page is not null) page.IsEnabled = false;
        // Let the cancelled Closing event return before requesting close again.
        await Task.Yield();
        try { if (session is not null) await session.DisposeAsync(); }
        catch (Exception exception) { System.Diagnostics.Debug.WriteLine(LogSanitizer.Sanitize(exception.Message)); }
        finally
        {
            readyToClose = true;
            window!.Close();
        }
    }
}
