// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.Collection;
using FurinaChronicle.App.UI.Gacha;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Management;

namespace FurinaChronicle.App.UI.Pages;

// UI-4 settings groups for the MAUI host: appearance, isolated data/storage, undo
// retention and application information. All state comes from the shared SettingsState;
// this page only renders it and forwards user intents.
public partial class SettingsPage : ContentPage
{
    private readonly SettingsState state;
    private readonly GachaAppearanceSettings appearance;
    private readonly IDeveloperModeSettings developerMode;
    private readonly IPreferences preferences;
    private bool rendering;
    private readonly FurinaChronicle.Presentation.Ai.AiSettingsState aiState;

    public SettingsPage(
        SettingsState state,
        GachaAppearanceSettings appearance,
        FurinaChronicle.Presentation.Ai.AiSettingsState aiState,
        IDeveloperModeSettings developerMode,
        IPreferences preferences)
    {
        this.state = state ?? throw new ArgumentNullException(nameof(state));
        this.appearance = appearance ??
            throw new ArgumentNullException(nameof(appearance));
        this.developerMode = developerMode;
        this.preferences = preferences;
        InitializeComponent();
        LanguagePicker.ItemsSource = LanguageChoices.Select(AppLanguage.DisplayName).ToArray();
        ThemePicker.ItemsSource = new[]
        {
            AppLanguage.Text("System default"),
            AppLanguage.Text("Light"),
            AppLanguage.Text("Dark"),
        };
        ItemBackgroundPicker.ItemsSource = new[]
        {
            AppLanguage.Text("New background (integrated badge)"),
            AppLanguage.Text("Classic background (separate badge)"),
        };
        this.aiState = aiState;
    }

    private static readonly string[] LanguageChoices = [AppLanguage.System, .. AppLanguage.SupportedLanguages];

    // UI-0/UI-1 technical previews only in the isolated validation build.
    public bool ShowValidationTools =>
#if PHASE8C_VALIDATION
        true;
#else
        false;
#endif

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        ValidationToolsSection.IsVisible = ShowValidationTools;
        ItemBackgroundPicker.SelectedIndex =
            appearance.UseClassicBackground ? 1 : 0;
        await state.EnterAsync();
        Render();
    }

    private async void OnOpenAiSettingsClicked(object? sender, EventArgs e)
    {
        if (!AiSettingsButton.IsEnabled) return;
        AiSettingsButton.IsEnabled = false;
        try { await Navigation.PushAsync(new FurinaChronicle.App.Ai.AiSettingsPage(aiState)); }
        finally { AiSettingsButton.IsEnabled = true; }
    }

    private void Render()
    {
        rendering = true;
        try
        {
            SettingsSnapshot snapshot = state.Snapshot;
            BusyIndicator.IsRunning = snapshot.IsBusy;
            BusyIndicator.IsVisible = snapshot.IsBusy;
            StatusLabel.Text = snapshot.Status;
            ErrorLabel.Text = snapshot.Error ?? string.Empty;
            ErrorLabel.IsVisible =
                !string.IsNullOrWhiteSpace(snapshot.Error);

            ThemePicker.SelectedIndex = (int)snapshot.Theme;
            string language = preferences.Get(AppLanguage.PreferenceName, AppLanguage.System);
            int languageIndex = Array.FindIndex(LanguageChoices,
                choice => choice.Equals(language, StringComparison.OrdinalIgnoreCase));
            if (languageIndex < 0)
            {
                languageIndex = string.IsNullOrWhiteSpace(language)
                    ? 0
                    : Array.IndexOf(LanguageChoices, AppLanguage.English);
            }
            LanguagePicker.SelectedIndex = languageIndex;
            DeveloperModeSwitch.IsToggled = developerMode.IsEnabled;
            AskPassportSwitch.IsToggled = preferences.Get(PassportCollection.AlwaysAskPreference, false);

            ArchivePicker.ItemsSource = snapshot.Archives.ToList();
            ArchivePicker.SelectedIndex = snapshot.SelectedArchiveId is Guid id
                ? snapshot.Archives
                    .Select((archive, index) => (archive, index))
                    .Where(item => item.archive.Id == id)
                    .Select(item => item.index)
                    .DefaultIfEmpty(-1)
                    .First()
                : -1;
            UndoLimitEntry.Text =
                snapshot.SelectedArchiveId is null
                    ? string.Empty
                    : snapshot.UndoLimit.ToString();

            DataRootLabel.Text = snapshot.DataRootPath;
            DatabaseLabel.Text = snapshot.DatabasePath;
            DatabaseSizeLabel.Text = snapshot.DatabaseSizeText;
            CacheLabel.Text = snapshot.CacheDirectoryPath;
            CacheSizeLabel.Text = snapshot.CacheSizeText;

            VersionLabel.Text = snapshot.VersionText;
            VersionDiagnosticLabel.Text =
                $"Phase {snapshot.PhaseLabel} · {snapshot.Commit}";

            LicenseLabel.Text = state.LicenseText;
            ThirdPartyLabel.Text = state.ThirdPartyNoticesText;
        }
        finally
        {
            rendering = false;
        }
    }

    private void OnAskPassportToggled(object? sender, ToggledEventArgs e)
    {
        if (!rendering) preferences.Set(PassportCollection.AlwaysAskPreference, e.Value);
    }

    private async void OnLanguageChanged(object? sender, EventArgs e)
    {
        int index = LanguagePicker.SelectedIndex;
        if (rendering || index < 0 || index >= LanguageChoices.Length)
            return;

        string choice = LanguageChoices[index];
        string previous = preferences.Get(AppLanguage.PreferenceName, AppLanguage.System);
        if (choice == previous)
            return;

        preferences.Set(AppLanguage.PreferenceName, choice);
        await DisplayAlertAsync(
            AppLanguage.Text("App language"),
            AppLanguage.Text("The selected language will take effect the next time you open the app."),
            AppLanguage.Text("OK"));
    }

    private async void OnThemeChanged(object? sender, EventArgs e)
    {
        if (rendering || ThemePicker.SelectedIndex is not (0 or 1 or 2))
        {
            return;
        }

        await state.SetThemeAsync(
            (SettingsTheme)ThemePicker.SelectedIndex);
        Render();
    }

    private async void OnHistoryArchiveChanged(object? sender, EventArgs e)
    {
        if (rendering || ArchivePicker.SelectedItem is not PlayerArchive archive)
        {
            return;
        }

        await state.SelectArchiveAsync(archive.Id);
        Render();
    }

    private async void OnSaveUndoLimitClicked(object? sender, EventArgs e)
    {
        if (!int.TryParse(UndoLimitEntry.Text, out int limit))
        {
            ErrorLabel.Text = AppLanguage.Text("The undo limit must be a whole number from 0 to 1,000.");
            ErrorLabel.IsVisible = true;
            return;
        }

        SettingsActionResult result = await state.SetUndoLimitAsync(limit);
        Render();
        await DisplayAlertAsync(
            result.Succeeded ? AppLanguage.Text("Undo limit saved") : AppLanguage.Text("Could not save the undo limit"),
            result.Message,
            AppLanguage.Text("OK"));
    }

    private async void OnClearIconCacheClicked(object? sender, EventArgs e)
    {
        SettingsActionResult result = await state.ClearIconCacheAsync();
        Render();
        await DisplayAlertAsync(
            result.Succeeded ? AppLanguage.Text("Icon cache cleared") : AppLanguage.Text("Could not clear the icon cache"),
            result.Message,
            AppLanguage.Text("OK"));
    }

    private async void OnExportDiagnosticsClicked(object? sender, EventArgs e)
    {
        SettingsActionResult result = await state.ExportDiagnosticsAsync();
        Render();
        await DisplayAlertAsync(
            result.Succeeded ? AppLanguage.Text("Diagnostics exported") : AppLanguage.Text("Could not export diagnostics"),
            result.Message,
            AppLanguage.Text("OK"));
    }

    private void OnToggleLicenseClicked(object? sender, EventArgs e)
    {
        LicenseLabel.IsVisible = !LicenseLabel.IsVisible;
        if (LicenseLabel.IsVisible)
        {
            LicenseLabel.Text = state.LicenseText;
        }
    }

    private void OnToggleThirdPartyClicked(object? sender, EventArgs e)
    {
        ThirdPartyLabel.IsVisible = !ThirdPartyLabel.IsVisible;
        if (ThirdPartyLabel.IsVisible)
        {
            ThirdPartyLabel.Text = state.ThirdPartyNoticesText;
        }
    }

    private void OnDeveloperModeToggled(object? sender, ToggledEventArgs e)
    {
        if (!rendering) developerMode.IsEnabled = e.Value;
    }

    private void OnItemBackgroundChanged(object? sender, EventArgs e)
    {
        if (rendering ||
            sender is not Picker { SelectedIndex: 0 or 1 } picker ||
            Application.Current is not Application app)
        {
            return;
        }

        bool useClassic = picker.SelectedIndex == 1;
        if (appearance.UseClassicBackground != useClassic)
        {
            appearance.SetClassicBackground(useClassic, app.Resources);
        }
    }

    private async void OnOpenUi0PreviewClicked(object? sender, EventArgs e)
    {
        if (Shell.Current is Shell shell)
        {
            await shell.GoToAsync("ui0-preview", animate: true);
        }
    }

    private async void OnOpenUi1PreviewClicked(object? sender, EventArgs e)
    {
        if (Shell.Current is Shell shell)
        {
            await shell.GoToAsync("ui1-preview", animate: true);
        }
    }
}
