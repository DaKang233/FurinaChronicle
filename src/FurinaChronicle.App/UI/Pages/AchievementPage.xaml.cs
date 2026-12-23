// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using System.Text;
using FurinaChronicle.App.Diagnostics;
using FurinaChronicle.App.Exporting;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Achievements;

namespace FurinaChronicle.App.UI.Pages;

public partial class AchievementPage : ContentPage
{
    private static string TooLarge => AppLanguage.Text("The UIAF file or clipboard text exceeds 4 MiB. Check the data source.");
    private readonly AchievementState state;
    private readonly ApplicationVersionInfo version;
    private bool busy;
    private bool active;

    public AchievementPage(AchievementState state, ApplicationVersionInfo version)
    {
        this.state = state;
        this.version = version;
        InitializeComponent();
        ArchivePicker.ItemDisplayBinding = Binding.Create(static (HistoryChoice choice) => choice.Label);
        AccountPicker.ItemDisplayBinding = Binding.Create(static (HistoryChoice choice) => choice.Label);
        GroupPicker.ItemDisplayBinding = Binding.Create(static (AchievementGroup group) => group.Label);
        StatusPicker.ItemsSource = AchievementOptions.FilterLabels;
        StatusPicker.SelectedIndex = 0;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        active = true;
        if (!busy) await ReadAsync(() => state.EnterAsync());
    }

    protected override void OnDisappearing()
    {
        active = false;
        base.OnDisappearing();
    }

    private async void OnRetryClicked(object? sender, EventArgs e) =>
        await ReadAsync(() => state.EnterAsync());

    private async void OnArchiveChanged(object? sender, EventArgs e)
    {
        if (!active || busy || ArchivePicker.SelectedItem is not HistoryChoice choice ||
            choice.Id == state.SelectedArchiveId) return;
        await ReadAsync(() => state.SelectArchiveAsync(choice.Id));
    }

    private async void OnAccountChanged(object? sender, EventArgs e)
    {
        if (!active || busy || AccountPicker.SelectedItem is not HistoryChoice choice ||
            choice.Id == state.SelectedAccountId) return;
        await ReadAsync(() => state.SelectAccountAsync(choice.Id));
    }

    private Task ReadAsync(Func<Task> read) =>
        RunAsync(AppLanguage.Text("Reading saved achievements…"), AppLanguage.Text("Could not read achievements. Reload the page and try again."), async () =>
        {
            // Do not display another account's records during a switch or after a failed read.
            HideRecords();
            await read();
            return null;
        }, reading: true);

    private void HideRecords()
    {
        Records.ItemsSource = null;
        Filters.IsVisible = Overview.IsVisible = false;
        ImportButton.IsEnabled = ExportButton.IsEnabled = false;
    }

    private void Render(string? message)
    {
        ArchivePicker.ItemsSource = state.Archives.ToList();
        ArchivePicker.SelectedItem = state.Archives.FirstOrDefault(c => c.Id == state.SelectedArchiveId);
        AccountPicker.ItemsSource = state.Accounts.ToList();
        AccountPicker.SelectedItem = state.Accounts.FirstOrDefault(c => c.Id == state.SelectedAccountId);
        GroupPicker.ItemsSource = state.Groups.ToList();
        GroupPicker.SelectedItem = state.Groups.FirstOrDefault(g => g.Id == state.SelectedGroup) ?? state.Groups.FirstOrDefault();
        ImportButton.IsEnabled = state.HasAccount;
        ExportButton.IsEnabled = state.HasRecords;
        Filters.IsVisible = Overview.IsVisible = state.HasAccount;
        StatusLabel.Text = message ?? state.StatusText;
        if (state.HasAccount) ApplyFilter();
    }

    private void OnFilterChanged(object? sender, EventArgs e)
    {
        if (active && !busy && state.HasAccount) ApplyFilter();
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e) => OnFilterChanged(sender, e);

    private void ApplyFilter()
    {
        if (GroupPicker.SelectedItem is not AchievementGroup group || StatusPicker.SelectedIndex < 0) return;
        state.Filter(group.Id, Search.Text ?? string.Empty, StatusPicker.SelectedIndex);
        GroupIcon.Source = string.IsNullOrWhiteSpace(group.Icon) ? "nav_achievement.png" : group.Icon.ToLowerInvariant() + ".png";
        GroupProgress.Progress = group.Progress;
        Summary.Text = group.Id is null ? state.Summary : group.Label;
        ResultCount.Text = AppLanguage.Format($"{state.Rows.Count:N0} items");
        EmptyMessage.IsVisible = state.Rows.Count == 0;
        EmptyMessage.Text = state.HasRecords ? AppLanguage.Text("No achievements match the filters.") : AppLanguage.Text("No achievement records yet. Import UIAF from a file or the clipboard.");
        Records.ItemsSource = state.Rows;
    }

    private async void OnImportClicked(object? sender, EventArgs e)
    {
        if (!state.HasAccount) return;
        await RunAsync(AppLanguage.Text("Preparing UIAF import…"), AppLanguage.Text("Import did not complete. Check the file or clipboard content."), ImportAsync);
    }

    private async Task<string?> ImportAsync()
    {
        string file = AppLanguage.Text("Select a JSON file");
        string clipboard = AppLanguage.Text("Paste from clipboard");
        string? source = await DisplayActionSheetAsync(AppLanguage.Text("Import UIAF"), AppLanguage.Text("Cancel"), null, file, clipboard);
        byte[]? utf8 = source switch
        {
            var selection when selection == file => await ReadFileAsync(),
            var selection when selection == clipboard => await ReadClipboardAsync(),
            _ => null
        };
        if (utf8 is null || !active) return null;
        StatusLabel.Text = AppLanguage.Text("Checking achievement records…");
        AchievementPlan plan;
        try { plan = await state.PreviewAsync(utf8); }
        catch (InvalidOperationException error) { return error.Message; }
        if (!active) return null;
        if (plan.ManualConflicts.Count > 0)
        {
            string keep = AppLanguage.Text("Keep manual records");
            string replace = AppLanguage.Text("Replace manual records with imported values");
            string? choice = await DisplayActionSheetAsync(
                AppLanguage.Format($"{plan.ManualConflicts.Count} records differ from manual entries"), AppLanguage.Text("Cancel"), null, keep, replace);
            if (!active || (choice != keep && choice != replace)) return AppLanguage.Text("Import canceled.");
            if (choice == replace) plan = plan.ReplaceManualConflicts();
        }
        if (!plan.CanApply)
        {
            await DisplayAlertAsync(AppLanguage.Text("UIAF import preview"), plan.Confirmation, AppLanguage.Text("OK"));
            return null;
        }

        if (!await DisplayAlertAsync(AppLanguage.Text("Confirm achievement import"), plan.Confirmation, AppLanguage.Text("Import"), AppLanguage.Text("Cancel")) || !active)
            return AppLanguage.Text("Import canceled.");

        StatusLabel.Text = AppLanguage.Text("Saving achievement records…");
        try { return await state.ApplyAsync(plan); }
        catch (InvalidOperationException error) { return error.Message; }
    }

    private static async Task<byte[]?> ReadFileAsync()
    {
        FileResult? file = await FilePicker.Default.PickAsync(new PickOptions
        {
            PickerTitle = AppLanguage.Text("Select a UIAF JSON file"),
            FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                [DevicePlatform.WinUI] = [".json"],
                [DevicePlatform.Android] = ["application/json", "text/json", "text/plain", "application/octet-stream"]
            })
        });
        if (file is null) return null;

        // Android document providers may return non-seekable streams without a length.
        await using Stream input = await file.OpenReadAsync();
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[32 * 1024];
        int count;
        while ((count = await input.ReadAsync(chunk)) > 0)
        {
            if (buffer.Length + count > UiafCodec.MaxBytes) throw new InvalidDataException(TooLarge);
            buffer.Write(chunk, 0, count);
        }
        return buffer.ToArray();
    }

    private static async Task<byte[]> ReadClipboardAsync()
    {
        string? text = await Clipboard.Default.GetTextAsync();
        if (string.IsNullOrWhiteSpace(text)) throw new InvalidDataException(AppLanguage.Text("The clipboard does not contain UIAF text."));
        if (Encoding.UTF8.GetByteCount(text) > UiafCodec.MaxBytes) throw new InvalidDataException(TooLarge);
        return Encoding.UTF8.GetBytes(text);
    }

    private async void OnExportClicked(object? sender, EventArgs e)
    {
        if (!state.HasRecords) return;
        await RunAsync(AppLanguage.Text("Preparing to export all achievement records…"), AppLanguage.Text("Export did not complete. Check the save location."), async () =>
        {
            string uiaf = AppLanguage.Text("UIAF (JSON)");
            const string markdown = "Markdown";
            string? format = await DisplayActionSheetAsync(AppLanguage.Text("Export all account records, including filtered items"), AppLanguage.Text("Cancel"), null, uiaf, markdown);
            if (!active || (format != uiaf && format != markdown)) return null;
            bool json = format == uiaf;
            byte[] data = json ? state.ExportUiaf(version.DisplayVersion) : Encoding.UTF8.GetBytes(state.ExportMarkdown());
            using var stream = new MemoryStream(data, writable: false);
            ExportSaveResult result = await PlatformExportFileSaver.Default.SaveAsync(
                json ? "furina-achievements-uiaf.json" : "furina-achievements.md", stream);
            return result.IsSuccessful ? AppLanguage.Format($"All achievement records exported as {format}.")
                : result.IsCanceled ? AppLanguage.Text("Export canceled.") : AppLanguage.Text("Could not save the export. Check the save location.");
        });
    }

    private async void OnStandardClicked(object? sender, EventArgs e)
    {
        const string url = "https://uigf.org/en/standards/uiaf.html";
        try
        {
            if (await Launcher.Default.OpenAsync(new Uri(url))) return;
        }
        catch (Exception) { }
        await DisplayAlertAsync(AppLanguage.Text("Open the UIAF specification in a browser"), url, AppLanguage.Text("OK"));
    }

    private async Task RunAsync(string pending, string failure, Func<Task<string?>> action, bool reading = false)
    {
        if (busy) return;
        busy = true;
        SelectorPanel.IsEnabled = false;
        RetryButton.IsVisible = false;
        Busy.IsVisible = Busy.IsRunning = true;
        StatusLabel.Text = pending;
        try
        {
            string? message = await action();
            try { Render(message); }
            catch (Exception)
            {
                // A failed repaint must not invite the user to repeat a successful commit.
                HideRecords();
                StatusLabel.Text = AppLanguage.Format($"{message} Could not refresh the page. Reload to try again.").TrimStart();
                RetryButton.IsVisible = true;
            }
        }
        catch (Exception error)
        {
            StatusLabel.Text = error switch
            {
                OperationCanceledException => AppLanguage.Text("Operation canceled."),
                InvalidDataException when !reading => error.Message,
                _ => failure
            };
            RetryButton.IsVisible = reading;
        }
        finally
        {
            busy = false;
            Busy.IsRunning = Busy.IsVisible = false;
            SelectorPanel.IsEnabled = true;
        }
    }
}
