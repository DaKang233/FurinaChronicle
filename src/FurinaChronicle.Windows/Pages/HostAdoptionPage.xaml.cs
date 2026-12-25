// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Management;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class HostAdoptionPage : UserControl
{
    private readonly HostAdoptionState state;

    public HostAdoptionPage(HostAdoptionState state)
    {
        this.state = state;
        InitializeComponent();
    }

    public event EventHandler? Completed;

    public async Task EnterAsync(CancellationToken cancellationToken = default)
    {
        await state.EnterAsync(cancellationToken);
        Render();
    }

    private void Render()
    {
        HostAdoptionSnapshot snapshot = state.Snapshot;
        StatusText.Text = snapshot.Status;
        ErrorText.Text = snapshot.Error ?? string.Empty;
        ErrorText.Visibility = string.IsNullOrWhiteSpace(snapshot.Error)
            ? Visibility.Collapsed
            : Visibility.Visible;
        Progress.IsActive = snapshot.IsBusy;
        DatabaseText.Text =
            AppLanguage.Format($"Database: {snapshot.Paths.DatabasePath}\n") +
            AppLanguage.Format($"Exists: {AppLanguage.Text(snapshot.Database.Exists ? "Yes" : "No")}. ") +
            AppLanguage.Format($"Size: {(snapshot.Database.Exists ? $"{snapshot.Database.SizeBytes} B" : "—")}. ") +
            AppLanguage.Format($"Last modified: {snapshot.Database.LastWriteUtc?.ToString("yyyy-MM-dd HH:mm:ss zzz") ?? "—"}");
        if (snapshot.RelocationSource is { } source)
            DatabaseText.Text += Environment.NewLine + AppLanguage.Format($"Previous database: {source}");
        BackupText.Text = AppLanguage.Format($"Backup folder for database adoption: {snapshot.Paths.BackupsDirectory}");
        MarkerText.Text = snapshot.Marker is { } marker
            ? AppLanguage.Format($"Adoption: {marker.Status}. Time: {marker.CompletedAtUtc:yyyy-MM-dd HH:mm:ss zzz}. ") +
                AppLanguage.Format($"Backup: {marker.BackupFileName ?? AppLanguage.Text("None (new database)")}. ") +
                AppLanguage.Format($"Database SHA-256: {marker.DatabaseSha256[..Math.Min(16, marker.DatabaseSha256.Length)]}…")
            : AppLanguage.Text("No database adoption marker has been written.");
        LegacyText.Text = snapshot.LegacyHostRunning
            ? AppLanguage.Text("The older MAUI app may still be running. Close it before WinUI opens the same database.")
            : string.Empty;
        LegacyText.Visibility = snapshot.LegacyHostRunning
            ? Visibility.Visible
            : Visibility.Collapsed;
        AdoptButton.Visibility = snapshot.Database.Exists && !snapshot.IsAdopted
            ? Visibility.Visible
            : Visibility.Collapsed;
        AdoptButton.IsEnabled = snapshot.Database.Exists &&
            !snapshot.IsAdopted && !snapshot.LegacyHostRunning && !snapshot.IsBusy;
        AdoptButton.Content = snapshot.RelocationSource is not null
            ? AppLanguage.Text("Copy and use older archives")
            : AppLanguage.Text("Open existing data in place");
        InitializeButton.Visibility = snapshot.CanInitialize
            ? Visibility.Visible
            : Visibility.Collapsed;
        InitializeButton.IsEnabled = snapshot.CanInitialize &&
            !snapshot.LegacyHostRunning && !snapshot.IsBusy;
        RetryButton.IsEnabled = !snapshot.IsBusy;
        RollbackText.Text = state.BuildRollbackText() + Environment.NewLine +
            state.CredentialsText;
    }

    private async void OnAdopt(object sender, RoutedEventArgs e)
    {
        HostAdoptionSnapshot snapshot = state.Snapshot;
        bool relocate = snapshot.RelocationSource is not null;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text(relocate ? "Copy and use older archives" : "Open existing data in place"),
            PrimaryButtonText = AppLanguage.Text(relocate ? "Copy and use older archives" : "Use the existing database"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock
            {
                Text = relocate
                    ? AppLanguage.Format($"Previous database: {snapshot.RelocationSource}") + Environment.NewLine +
                        AppLanguage.Format($"Database: {snapshot.Paths.DatabasePath}") + Environment.NewLine +
                        AppLanguage.Text("FurinaChronicle keeps the previous profile and copies verified archives, recovery points, and backups to Documents.")
                    : AppLanguage.Format($"Database to use in place: {snapshot.Paths.DatabasePath}\n") +
                        AppLanguage.Format($"Backup folder: {snapshot.Paths.BackupsDirectory}\n\n") +
                        AppLanguage.Text("It will verify the database and create a backup before opening it."),
                TextWrapping = TextWrapping.Wrap
            }
        };
        AutomationProperties.SetAutomationId(dialog, "Ui6AdoptionConfirmDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        HostAdoptionResult result = await state.AdoptAsync();
        Render();
        await ShowResultAsync(result);
        if (result.Succeeded) Completed?.Invoke(this, EventArgs.Empty);
    }

    private async void OnInitialize(object sender, RoutedEventArgs e)
    {
        HostAdoptionSnapshot snapshot = state.Snapshot;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Initialize a new database"),
            PrimaryButtonText = AppLanguage.Text("Create and open"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock
            {
                Text = AppLanguage.Format($"Create a database with the existing schema at {snapshot.Paths.DatabasePath}\n") +
                    AppLanguage.Text("The new database starts empty. A sanitized adoption marker is saved after it is created."),
                TextWrapping = TextWrapping.Wrap
            }
        };
        AutomationProperties.SetAutomationId(dialog, "Ui6AdoptionInitializeDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        HostAdoptionResult result = await state.InitializeAsync();
        Render();
        await ShowResultAsync(result);
        if (result.Succeeded) Completed?.Invoke(this, EventArgs.Empty);
    }

    private async void OnRetry(object sender, RoutedEventArgs e)
    {
        await state.EnterAsync();
        Render();
    }

    private async Task ShowResultAsync(HostAdoptionResult result)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = result.Succeeded ? AppLanguage.Text("Database adoption complete") : AppLanguage.Text("Database adoption incomplete"),
            CloseButtonText = AppLanguage.Text("OK"),
            Content = new TextBlock { Text = result.Message, TextWrapping = TextWrapping.Wrap }
        };
        AutomationProperties.SetAutomationId(dialog, "Ui6AdoptionResultDialog");
        await dialog.ShowAsync();
    }
}
