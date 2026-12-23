// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using System.Text;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.Achievements;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class AchievementPage
{
    private async void OnImportClipboard(object sender, RoutedEventArgs e) =>
        await ImportAsync(PreviewClipboardAsync);

    private async void OnImportFile(object sender, RoutedEventArgs e) =>
        await ImportAsync(PreviewFileAsync);

    private async void OnCollect(object sender, RoutedEventArgs e) =>
        await ImportAsync(CollectWithYaeAsync, collecting: true);

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        CancelButton.IsEnabled = false;
        active?.Cancel();
    }

    private async Task<AchievementPlan?> PreviewClipboardAsync(CancellationToken token)
    {
        DataPackageView clipboard = Clipboard.GetContent();
        if (!clipboard.Contains(StandardDataFormats.Text))
            throw new InvalidDataException(AppLanguage.Text("The clipboard contains no UIAF text."));
        string text = await clipboard.GetTextAsync();
        token.ThrowIfCancellationRequested();
        if (Encoding.UTF8.GetByteCount(text) > UiafCodec.MaxBytes)
            throw new InvalidDataException(AppLanguage.Text("The clipboard text exceeds 4 MiB. Check the source."));
        return await state.PreviewAsync(Encoding.UTF8.GetBytes(text), token);
    }

    private async Task<AchievementPlan?> PreviewFileAsync(CancellationToken token)
    {
        StorageFile? file = await files.PickOpenFileAsync(".json");
        if (file is null) return null;
        await using Stream input = await file.OpenStreamForReadAsync();
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[32 * 1024];
        int count;
        while ((count = await input.ReadAsync(chunk, token)) > 0)
        {
            if (buffer.Length + count > UiafCodec.MaxBytes)
                throw new InvalidDataException(AppLanguage.Text("The selected file exceeds 4 MiB. Check the source."));
            buffer.Write(chunk, 0, count);
        }
        return await state.PreviewAsync(buffer.ToArray(), token);
    }

    private Task ImportAsync(Func<CancellationToken, Task<AchievementPlan?>> prepare, bool collecting = false) =>
        TransferAsync(collecting ? AppLanguage.Text("Collecting achievements with Yae…") : AppLanguage.Text("Checking UIAF records…"),
            collecting ? AppLanguage.Text("Could not collect achievements") : AppLanguage.Text("Could not import achievements"), async token =>
        {
            if (collecting)
            {
                CollectButton.Visibility = Visibility.Collapsed;
                CancelButton.Visibility = Visibility.Visible;
                CancelButton.IsEnabled = true;
            }
            AchievementPlan? plan;
            try { plan = await prepare(token); }
            finally
            {
                CancelButton.Visibility = Visibility.Collapsed;
                CollectButton.Visibility = Visibility.Visible;
            }
            token.ThrowIfCancellationRequested();
            if (plan is null) return null;
            StatusText.Text = AppLanguage.Text("Check the target archive, game account and number of changes.");
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = AppLanguage.Text("Achievement import preview"),
                Content = new TextBlock { Text = plan.Confirmation, TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = plan.CanApply ? AppLanguage.Text("Confirm import") : "",
                SecondaryButtonText = plan.ManualConflicts.Count > 0 ? AppLanguage.Text("Use imported values…") : "",
                CloseButtonText = plan.CanApply ? AppLanguage.Text("Cancel") : AppLanguage.Text("Close"),
                DefaultButton = ContentDialogButton.Close
            };
            AutomationProperties.SetAutomationId(dialog, "AchievementPreview");
            var choice = await dialog.ShowAsync();
            if (choice == ContentDialogResult.Secondary && plan.ManualConflicts.Count != 0)
            {
                var ids = plan.ManualConflicts;
                plan = plan.ReplaceManualConflicts();
                var confirm = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    RequestedTheme = ActualTheme,
                    Title = AppLanguage.Format($"Replace {ids.Count} manual records?"),
                    Content = new ScrollViewer
                    {
                        MaxHeight = 310,
                        Content = new TextBlock
                        {
                            Text = plan.Confirmation + AppLanguage.Text("\n\nAffected manual records\n") + string.Join(AppLanguage.Text(", "), ids),
                            TextWrapping = TextWrapping.Wrap
                        }
                    },
                    PrimaryButtonText = AppLanguage.Text("Replace and import"),
                    CloseButtonText = AppLanguage.Text("Cancel"),
                    DefaultButton = ContentDialogButton.Close
                };
                choice = await confirm.ShowAsync();
            }
            if (choice != ContentDialogResult.Primary || !plan.CanApply) return null;
            token.ThrowIfCancellationRequested();

            // The confirmation is the last cancellation point. Keep the host locked through commit.
            StatusText.Text = AppLanguage.Text("Saving achievements…");
            return await state.ApplyAsync(plan);
        });

    private async void OnExportUiaf(object sender, RoutedEventArgs e) => await ExportAsync(json: true);
    private async void OnExportMarkdown(object sender, RoutedEventArgs e) => await ExportAsync(json: false);

    private Task ExportAsync(bool json) =>
        TransferAsync(AppLanguage.Text("Exporting every achievement record for this account…"), AppLanguage.Text("Could not export achievements"), async token =>
        {
            if (!state.HasRecords) return null;
            byte[] data = json ? state.ExportUiaf(version.DisplayVersion) : Encoding.UTF8.GetBytes(state.ExportMarkdown());
            StorageFile? file = json
                ? await files.PickSaveFileAsync("furina-achievements-uiaf", "UIAF", ".json")
                : await files.PickSaveFileAsync("furina-achievements", "Markdown", ".md");
            if (file is null) return null;
            token.ThrowIfCancellationRequested();
            await FileIO.WriteBytesAsync(file, data);
            return AppLanguage.Format($"Exported {state.RecordedCount:N0} achievement records as {(json ? "UIAF" : "Markdown")}.");
        }, exporting: true);

    private async Task TransferAsync(string pending, string failure, Func<CancellationToken, Task<string?>> operation,
        bool exporting = false, bool editing = false)
    {
        if (active is not null || !ready || !state.HasAccount) return;
        using var request = new CancellationTokenSource();
        active = request;
        IsBusy = true;
        UpdateActions();
        StatusText.Text = pending;
        try
        {
            string? result;
            try { result = await operation(request.Token); }
            catch (OperationCanceledException) { result = null; }
            catch (Exception error)
            {
                ReportProblem(failure, error is InvalidDataException or InvalidOperationException or TimeoutException
                    ? error.Message
                    : exporting ? AppLanguage.Text("Check the save location and available storage, then try again.") : AppLanguage.Text("Check the source and selected account, then try again."));
                return;
            }

            StatusText.Text = state.StatusText;
            if (result is null) return;
            // Notification or XAML failures must not recast a completed save as a failed transfer.
            try
            {
                notifications.Publish(new(NotificationSeverity.Success, NotificationCategory.Archive,
                    exporting ? AppLanguage.Text("Achievements exported") : editing ? AppLanguage.Text("Achievements saved") : AppLanguage.Text("Achievements imported"), result));
            }
            catch (Exception) { StatusText.Text = result; }
            if (exporting) return;
            try { Render(); }
            catch (Exception)
            {
                ClearRecords();
                ReportProblem(AppLanguage.Text("Could not refresh the page"), AppLanguage.Text("Achievements were saved. Reload the page to see them."));
            }
        }
        finally
        {
            active = null;
            IsBusy = false;
            UpdateActions();
        }
    }
}
