// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Presentation.Diagnostics;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Windows.Composition;
using FurinaChronicle.Windows.Pages;
using FurinaChronicle.Windows.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;

namespace FurinaChronicle.Windows;

public partial class App : Application
{
    private MainWindow? window;
    private Window? fatalWindow;
    private SingleInstanceGuard? singleInstance;
    private WindowsComposition? composition;
    private bool fatalShown;

    public App()
    {
        var language = new WindowsAppLanguageSettings(new WindowsPaths());
        AppLanguage.Initialize(language.Read(), CultureInfo.CurrentUICulture);
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Remove legacy unsanitized build diagnostics from earlier UI-4 runs.
        try
        {
            string legacy = Path.Combine(
                Path.GetTempPath(),
                "furina-ui4-buildshell-error.txt");
            if (File.Exists(legacy)) File.Delete(legacy);
        }
        catch (IOException)
        {
        }

        // Redirect a second launch before creating any environment or opening SQLite.
        var paths = new WindowsPaths();
        bool import = string.Equals(Path.GetFileName(Environment.ProcessPath),
            "FurinaChronicle.Importer.exe", StringComparison.OrdinalIgnoreCase);
        if (!import && WindowsElevation.RelaunchOrStop(paths, SingleInstanceGuard.TryRestoreOpenWindow))
        {
            Environment.Exit(0);
            return;
        }
        singleInstance = SingleInstanceGuard.TryAcquire(paths.DataRoot, import);
        if (singleInstance is null)
        {
            Environment.Exit(0);
            return;
        }

        composition = WindowsComposition.Create();
        window = new MainWindow(composition);
        var dispatcher = window.DispatcherQueue;
        singleInstance.Listen(() => dispatcher.TryEnqueue(() =>
        {
            if (!fatalShown) window.RestoreFromTray();
        }), () => dispatcher.TryEnqueue(() =>
        {
            if (!fatalShown) window.OpenImporter();
        }));
        window.Closed += (_, _) => singleInstance.Dispose();
        window.Launch(import);
    }

    private void OnUnhandledException(
        object sender,
        Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        ShowFatal(e.Exception);
    }

    private void ShowFatal(Exception exception)
    {
        if (fatalShown)
        {
            Environment.Exit(1);
            return;
        }
        fatalShown = true;

        DiagnosticReport report;
        IDiagnosticReportExporter? exporter = null;
        try
        {
            IDiagnosticService? diagnostics =
                composition?.Services.GetService<IDiagnosticService>();
            exporter = composition?.Services.GetService<IDiagnosticReportExporter>();
            report = diagnostics?.Report(new DiagnosticEvent(
                Presentation.Notifications.NotificationCategory.System,
                "unhandled-exception",
                AppLanguage.Text("Fatal application error"),
                AppLanguage.Text("FurinaChronicle could not continue. Your local records are unchanged."),
                DiagnosticSeverity.Fatal,
                exception)) ?? FallbackReport(exception);
        }
        catch (Exception)
        {
            report = FallbackReport(exception);
            exporter = null;
        }

        try
        {
            fatalWindow = new Window { Title = AppLanguage.Text("FurinaChronicle · Fatal error") };
            fatalWindow.AppWindow.SetIcon(Path.Combine(
                AppContext.BaseDirectory, "Assets", "AppIcon", "FurinaChronicle.ico"));
            if (composition?.Services.GetService<IFilePickerService>() is { } picker)
            {
                picker.SetOwner(fatalWindow);
            }
            fatalWindow.Content = new FatalErrorPage(report, exporter);
            fatalWindow.Activate();
            window?.CloseForFatalError();
        }
        catch (Exception)
        {
            // Last-resort local hint: keep the sanitized diagnostic text and exit safely.
            try
            {
                File.WriteAllText(
                    Path.Combine(
                        Path.GetTempPath(),
                        $"furina-fatal-{report.DiagnosticId}.txt"),
                    $"{report.DiagnosticId}{Environment.NewLine}" +
                    $"{report.Message}{Environment.NewLine}{report.StackTrace}");
            }
            catch (Exception)
            {
            }
            Environment.Exit(1);
        }
    }

    private static DiagnosticReport FallbackReport(Exception exception)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string id = $"FCD-FATAL-{now:yyyyMMdd-HHmmss}";
        var report = new DiagnosticReport(
            id,
            now,
            DiagnosticSeverity.Fatal,
            Presentation.Notifications.NotificationCategory.System,
            "unhandled-exception",
            AppLanguage.Text("Fatal application error"),
            AppLanguage.Text("FurinaChronicle could not continue. Your local records are unchanged."),
            exception.GetType().FullName,
            LogSanitizer.SanitizeException(exception, "unhandled-exception"),
            LogWriteFailed: true);
        try
        {
            string directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FurinaChronicle",
                "logs");
            new FileDiagnosticLog(directory).Write(report);
        }
        catch (Exception)
        {
        }
        return report;
    }
}
