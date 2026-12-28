// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Security;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Presentation.Diagnostics;
using FurinaChronicle.Presentation.Localization;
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
    private static readonly string[] ThemeLabels = [AppLanguage.Text("System default"), AppLanguage.Text("Light"), AppLanguage.Text("Dark")];

    private readonly SettingsState state;
    private readonly IDeveloperModeSettings developerMode;
    private readonly WindowsTraySettings traySettings;
    private readonly WindowsPassportSelection passports;
    private readonly WindowsGamePaths gamePaths;
    private readonly IFilePickerService files;
    private readonly FurinaChronicle.Presentation.Ai.AiSettingsState aiState;
    private readonly Action<SettingsTheme> applyTheme;
    private readonly WindowsAppLanguageSettings languageSettings;
    private readonly string[] languageOptions = [AppLanguage.System, .. AppLanguage.SupportedLanguages];
    private readonly string startupLanguagePreference;
    private bool initializingLanguage = true;
    private bool renderGuard;
    private string? lastLoadError;

    internal SettingsPage(
        SettingsState state,
        Action<SettingsTheme> applyTheme,
        INotificationCenter notifications,
        IDiagnosticService diagnostics,
        FurinaChronicle.Presentation.Ai.AiSettingsState aiState,
        IDeveloperModeSettings developerMode,
        WindowsTraySettings traySettings,
        WindowsPassportSelection passports,
        WindowsGamePaths gamePaths,
        IFilePickerService files,
        WindowsAppLanguageSettings languageSettings)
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
        this.languageSettings = languageSettings;
        int languageIndex = LanguageIndex(languageSettings.Read());
        startupLanguagePreference = languageOptions[languageIndex];
        InitializeComponent();
        ThemePicker.ItemsSource = ThemeLabels;
        LanguagePicker.ItemsSource = languageOptions.Select(AppLanguage.DisplayName).ToArray();
        LanguagePicker.SelectedIndex = languageIndex;
        initializingLanguage = false;
        this.aiState = aiState;
    }

    private int LanguageIndex(string? preference)
    {
        string value = preference is null || preference.Equals(AppLanguage.System, StringComparison.OrdinalIgnoreCase)
            ? AppLanguage.System
            : AppLanguage.IsExplicit(preference) ? preference : AppLanguage.English;
        return Array.FindIndex(languageOptions,
            option => option.Equals(value, StringComparison.OrdinalIgnoreCase));
    }

    private void OnLanguageSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        int selected = LanguagePicker.SelectedIndex;
        if (initializingLanguage || selected < 0 || selected >= languageOptions.Length)
            return;

        string preference = languageOptions[selected];
        try
        {
            languageSettings.Save(preference);
            LanguageStatus.Text = preference == startupLanguagePreference
                ? ""
                : AppLanguage.Text("Language preference saved. Restart FurinaChronicle to apply it.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
        {
            initializingLanguage = true;
            LanguagePicker.SelectedIndex = LanguageIndex(languageSettings.Read());
            initializingLanguage = false;
            LanguageStatus.Text = AppLanguage.Text("Could not save the language preference. Check your permissions and try again.");
        }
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
                AppLanguage.Text("Could not load settings"),
                AppLanguage.Text("Settings could not be loaded. Try again."),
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
                AppLanguage.Text("AI settings"), AppLanguage.Text("Could not open AI settings. Try again.")));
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
            AdministratorSwitch.IsOn = traySettings.RunAsAdministrator;
            CloseToTraySwitch.IsOn = traySettings.CloseToTray;
            DataRootText.Text = snapshot.DataRootPath;
            DatabasePathText.Text = snapshot.DatabasePath;
            CachePathText.Text = snapshot.CacheDirectoryPath;
            DatabaseSizeText.Text = AppLanguage.Format($"Database: {snapshot.DatabaseSizeText}");
            CacheSizeText.Text = AppLanguage.Format($"Icon cache: {snapshot.CacheSizeText}");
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
                ? AppLanguage.Text("This test profile simulates start at sign-in without changing Windows startup settings.")
                : AppLanguage.Text("Start this version when the current user signs in to Windows. Enabling this replaces older FurinaChronicle startup entries.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
        {
            StartAtLogonSwitch.IsEnabled = false;
            LogonHint.Text = AppLanguage.Text("Could not read Windows startup settings. Check the current user permissions.");
        }
    }

    private void OnWindowSettingToggled(object sender, RoutedEventArgs e)
    {
        if (renderGuard) return;
        try
        {
            if (ReferenceEquals(sender, StartAtLogonSwitch)) traySettings.StartAtLogon = StartAtLogonSwitch.IsOn;
            else if (ReferenceEquals(sender, StartToTraySwitch)) traySettings.StartToTray = StartToTraySwitch.IsOn;
            else if (ReferenceEquals(sender, AdministratorSwitch)) traySettings.RunAsAdministrator = AdministratorSwitch.IsOn;
            else if (ReferenceEquals(sender, CloseToTraySwitch)) traySettings.CloseToTray = CloseToTraySwitch.IsOn;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
        {
            if (ReferenceEquals(sender, StartAtLogonSwitch))
                ReportFailure(AppLanguage.Text("Could not configure start at sign-in"), AppLanguage.Text("Check the application path and current user permissions, then try again."));
            else
                ReportFailure(AppLanguage.Text("Could not save window behavior"), AppLanguage.Text("Could not write local settings. Try again."));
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
            ReportFailure(AppLanguage.Text("Could not save developer mode"), AppLanguage.Text("Could not write local settings. Try again."));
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
            ReportFailure(AppLanguage.Text("Could not apply theme"), result.Message);
        }

        Render();
    }

    private async void OnClearIconCache(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Clear icon cache"),
            PrimaryButtonText = AppLanguage.Text("Clear cache"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock
            {
                Text = AppLanguage.Text("This clears downloaded icons that the app can download again. Archives, accounts, gacha records and metadata are preserved."),
                TextWrapping = TextWrapping.Wrap
            }
        };
        AutomationProperties.SetAutomationId(dialog, "Ui4SettingsClearCacheDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        SettingsActionResult result = await state.ClearIconCacheAsync();
        Render();
        ReportActionResult(
            AppLanguage.Text("Clear icon cache"),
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
            UndoLimitValidation.Text = AppLanguage.Text("Enter a whole number from 0 to 1000.");
            UndoLimitValidation.Visibility = Visibility.Visible;
            return;
        }

        UndoLimitValidation.Visibility = Visibility.Collapsed;
        SettingsActionResult result = await state.SetUndoLimitAsync((int)value);
        Render();
        ReportActionResult(
            AppLanguage.Text("Set undo history limit"),
            NotificationTaskKeys.SettingsUndoLimit,
            result);
    }

    private async void OnLicense(object sender, RoutedEventArgs e) =>
        await ShowTextAsync(AppLanguage.Text("License"), state.LicenseText, "Ui4SettingsLicenseDialog");

    private async void OnThirdParty(object sender, RoutedEventArgs e) =>
        await ShowTextAsync(AppLanguage.Text("Third-party notices"), state.ThirdPartyNoticesText, "Ui4SettingsThirdPartyDialog");

    private async void OnExportDiagnostics(object sender, RoutedEventArgs e)
    {
        SettingsActionResult result = await state.ExportDiagnosticsAsync();
        Render();
        ReportActionResult(
            AppLanguage.Text("Export diagnostic report"),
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
            AppLanguage.Text("Could not load settings"),
            error,
            DiagnosticSeverity.Warning));
    }

    private async Task ShowTextAsync(string title, string text, string automationId)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            CloseButtonText = AppLanguage.Text("Close"),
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
