// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace FurinaChronicle.Windows.Pages;

/// <summary>
/// Independent fatal error surface. It does not use the business database, the
/// navigation shell or page services; it only renders the sanitized diagnostic
/// report and offers copy/export/exit actions.
/// </summary>
public sealed partial class FatalErrorPage : UserControl
{
    private readonly DiagnosticReport report;
    private readonly IDiagnosticReportExporter? exporter;

    public FatalErrorPage(DiagnosticReport report, IDiagnosticReportExporter? exporter)
    {
        this.report = report;
        this.exporter = exporter;
        InitializeComponent();
        ExportButton.Visibility = exporter is null ? Visibility.Collapsed : Visibility.Visible;
    }

    public string MessageText =>
        AppLanguage.Format($"{report.Title}. The app could not continue. Your local records are unchanged.");

    public string DiagnosticIdText => AppLanguage.Format($"Diagnostic ID: {report.DiagnosticId}");

    public string DetailsText
    {
        get
        {
            string details = AppLanguage.Format($"Time: {report.OccurredAt:O}{Environment.NewLine}") +
                AppLanguage.Format($"Operation: {report.Operation}{Environment.NewLine}") +
                AppLanguage.Format($"Severity: {report.Severity}{Environment.NewLine}") +
                AppLanguage.Format($"Exception type: {report.ExceptionType ?? "(none)"}{Environment.NewLine}") +
                $"{report.StackTrace ?? string.Empty}";
            return details;
        }
    }

    private void OnCopyClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var package = new DataPackage();
            package.SetText($"{DiagnosticIdText}{Environment.NewLine}{DetailsText}");
            Clipboard.SetContent(package);
            StatusText.Text = AppLanguage.Text("Details copied.");
        }
        catch (Exception)
        {
            StatusText.Text = AppLanguage.Text("Could not copy details.");
        }
    }

    private async void OnExportClicked(object sender, RoutedEventArgs e)
    {
        if (exporter is null)
        {
            return;
        }
        ExportButton.IsEnabled = false;
        try
        {
            string? path = await exporter.ExportAsync();
            StatusText.Text = path is null ? string.Empty : AppLanguage.Format($"Diagnostic report saved to {path}");
        }
        catch (Exception)
        {
            StatusText.Text = AppLanguage.Text("Could not save the diagnostic report. Try again.");
        }
        finally
        {
            ExportButton.IsEnabled = true;
        }
    }

    private void OnExitClicked(object sender, RoutedEventArgs e) =>
        Application.Current.Exit();
}
