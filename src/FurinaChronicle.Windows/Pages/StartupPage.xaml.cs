// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Management;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class StartupPage : UserControl
{
    public StartupPage(bool isIsolated)
    {
        InitializeComponent();
#if DEBUG
        StartupIntro.Text = isIsolated
            ? AppLanguage.Text("Opening the isolated test database.")
            : AppLanguage.Text("Checking the Windows archive database and migration state.");
#else
        _ = isIsolated;
        StartupIntro.Text = AppLanguage.Text("Preparing local data.");
        VersionText.Visibility = Visibility.Collapsed;
#endif
    }

    public event EventHandler? RetryRequested;

    public void Render(StartupSnapshot snapshot)
    {
        Progress.IsActive = snapshot.IsBusy;
        StatusText.Text = snapshot.IsReady
            ? snapshot.Status
            : snapshot.HasFailed
                ? $"{snapshot.FailureKindLabel}：{snapshot.Status}"
                : snapshot.Status;
#if DEBUG
        DetailText.Text = snapshot.Detail ?? string.Empty;
        DetailText.Visibility = string.IsNullOrWhiteSpace(snapshot.Detail)
            ? Visibility.Collapsed
            : Visibility.Visible;
#else
        DetailText.Text = string.Empty;
        DetailText.Visibility = Visibility.Collapsed;
#endif
        RetryButton.Visibility = snapshot.CanRetry ? Visibility.Visible : Visibility.Collapsed;
        RetryButton.IsEnabled = !snapshot.IsBusy;
        AutomationProperties.SetName(
            StatusText,
            snapshot.HasFailed
                ? AppLanguage.Format($"Startup failed: {snapshot.FailureKindLabel}")
                : snapshot.IsBusy ? AppLanguage.Text("Initializing") : AppLanguage.Text("Startup status"));
    }

    public void SetVersion(string versionText)
    {
#if DEBUG
        VersionText.Text = versionText;
        VersionText.Visibility = Visibility.Visible;
#else
        _ = versionText;
        VersionText.Visibility = Visibility.Collapsed;
#endif
    }

    private void OnRetry(object sender, RoutedEventArgs e) =>
        RetryRequested?.Invoke(this, EventArgs.Empty);
}
