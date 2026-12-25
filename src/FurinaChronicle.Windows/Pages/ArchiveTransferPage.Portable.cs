// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.HistoryDomains.Portable;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class ArchiveTransferPage
{
    private bool portableBusy;
    private async void OnExportPortable(object sender, RoutedEventArgs e) =>
        await ExportDomainAsync(markdown: false);

    private async void OnExportDomainMarkdown(object sender, RoutedEventArgs e) =>
        await ExportDomainAsync(markdown: true);

    private void ShowPortableValidation(string message)
    {
        PortableValidationText.Text = message;
        PortableValidationText.Visibility = Visibility.Visible;
        AutomationProperties.SetName(PortableValidationText, AppLanguage.Format($"Category data: {message}"));
    }

    private void ClearPortableValidation()
    {
        PortableValidationText.Text = string.Empty;
        PortableValidationText.Visibility = Visibility.Collapsed;
    }

    private async Task ExportDomainAsync(bool markdown)
    {
        if (this.portable is not { } portable) return;
        if (PortableArchivePicker.SelectedItem is not PlayerArchive archive)
        {
            ShowPortableValidation(AppLanguage.Text("Select an archive to export."));
            return;
        }

        ClearPortableValidation();
        var kind = PortableKindPicker.SelectedIndex == 1
            ? ArchiveDomainDatasetKind.ChallengeHistory
            : ArchiveDomainDatasetKind.CharacterWeaponHistory;
        string slug = kind == ArchiveDomainDatasetKind.ChallengeHistory
            ? "challenges"
            : "characters-weapons";
        string taskKey = markdown
            ? NotificationTaskKeys.DomainMarkdownExport
            : NotificationTaskKeys.DomainPortableExport;
        string title = markdown ? AppLanguage.Text("Export category as Markdown") : AppLanguage.Text("Export portable dataset");
        await RunPortableAsync(taskKey, title, async () =>
        {
            PublishProgress(taskKey, title, AppLanguage.Text("Creating the category data file…"));
            // Generate the whole file before prompting for a destination.
            string temporary = Path.GetTempFileName();
            try
            {
                await using (var output = File.OpenWrite(temporary))
                {
                    if (markdown)
                    {
                        await using var writer = new StreamWriter(output);
                        await portable.ExportMarkdownAsync(archive.Id, kind, writer);
                    }
                    else
                    {
                        await portable.ExportAsync(
                            archive.Id,
                            kind,
                            output,
                            DateTimeOffset.UtcNow);
                    }
                }

                StorageFile? destination = await filePicker.PickSaveFileAsync(
                    $"furina-{slug}-{DateTime.Now:yyyyMMdd-HHmmss}",
                    markdown ? "Markdown" : AppLanguage.Text("Furina portable dataset"),
                    markdown ? ".md" : ".json");
                if (destination is null)
                {
                    ClearProgress(taskKey);
                    return;
                }

                StorageFile staged = await StorageFile.GetFileFromPathAsync(temporary);
                await staged.CopyAndReplaceAsync(destination);
                Action? openFolder = CreateOpenFolderAction(destination.Path);
                PublishSuccess(
                    taskKey,
                    title + AppLanguage.Text(" complete"),
                    AppLanguage.Format($"Saved to {DescribeSavedLocation(destination.Path, destination.Name)}."),
                    openFolder is null ? null : AppLanguage.Text("Open folder"),
                    openFolder);
            }
            finally
            {
                File.Delete(temporary);
            }
        });
    }

    private async void OnImportPortable(object sender, RoutedEventArgs e)
    {
        if (portableBusy || this.portable is not { } portable ||
            this.portableApplier is not { } portableApplier) return;
        await RunPortableAsync(
            NotificationTaskKeys.DomainPortableImport,
            AppLanguage.Text("Import portable dataset"),
            async () =>
            {
                StorageFile? file = await filePicker.PickOpenFileAsync(".json");
                if (file is null) return;
                PublishProgress(
                    NotificationTaskKeys.DomainPortableImport,
                    AppLanguage.Text("Import portable dataset"),
                    AppLanguage.Text("Reading and validating the portable dataset…"));
                await using Stream source = await file.OpenStreamForReadAsync();
                ArchiveDomainPortablePackage package = await portable.ReadAsync(source);
                var targetPicker = new ComboBox
                {
                    Header = AppLanguage.Text("Import target"),
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                targetPicker.Items.Add(AppLanguage.Text("Match or create by source archive name"));
                IReadOnlyList<PlayerArchive> targets = state.Snapshot.Archives;
                foreach (PlayerArchive archive in targets)
                {
                    targetPicker.Items.Add(archive.Name);
                }

                targetPicker.SelectedIndex = 0;
                if (!await ConfirmPortableAsync(AppLanguage.Text("Select import target"), AppLanguage.Text("Continue to preview"), targetPicker))
                {
                    ClearProgress(NotificationTaskKeys.DomainPortableImport);
                    return;
                }

                int targetIndex = targetPicker.SelectedIndex - 1;
                PlayerArchive? target = targetIndex >= 0 ? targets[targetIndex] : null;
                ArchiveDomainPortablePlan plan = await portable.PlanAsync(package, target?.Id);
                string summary = AppLanguage.Format($"Source archive: {package.SourceArchiveName}\n") +
                    AppLanguage.Format($"Target: {target?.Name ?? package.SourceArchiveName}") +
                    AppLanguage.Format($" ({AppLanguage.Text(plan.CreateArchive ? "New" : "Existing")})\n") +
                    AppLanguage.Format($"Account mappings: {plan.Accounts.Count}. New: {plan.AddCount}. ") +
                    AppLanguage.Format($"Skipped: {plan.SkipCount}. Conflicts: {plan.ConflictCount}.");
                if (plan.ConflictCount > 0)
                {
                    await ShowPortableConflictPreviewAsync(
                        AppLanguage.Text("Import has conflicts"),
                        summary + Environment.NewLine +
                        string.Join(Environment.NewLine, plan.Conflicts.Take(5)));
                    ReportWarning(
                        NotificationTaskKeys.DomainPortableImport,
                        AppLanguage.Text("Portable import was not committed"),
                        AppLanguage.Format($"The import has {plan.ConflictCount} conflicts and was not committed."));
                    return;
                }

                if (!await ConfirmPortableAsync(
                    AppLanguage.Text("Confirm Portable import"),
                    AppLanguage.Text("Import"),
                    new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap }))
                {
                    ClearProgress(NotificationTaskKeys.DomainPortableImport);
                    return;
                }

                PublishProgress(
                    NotificationTaskKeys.DomainPortableImport,
                    AppLanguage.Text("Import portable dataset"),
                    AppLanguage.Text("Committing the portable import in a single transaction…"));
                var request = new ArchiveDomainPortableApplyRequest(
                    OperationId.New(),
                    package,
                    plan,
                    DateTimeOffset.UtcNow,
                    AppLanguage.Text("Portable import"));
                ArchiveOperationResult result =
                    await portableApplier.ApplyArchiveDomainPortableAsync(request);
                if (result.Status == ChangeExecutionStatus.NeedsConfirmation &&
                    result.CleanupPlan is { } cleanup)
                {
                    var details = new TextBlock
                    {
                        Text = AppLanguage.Format($"Clear older undo data to continue. This can reclaim {cleanup.ReclaimableBytes} bytes."),
                        TextWrapping = TextWrapping.Wrap
                    };
                    if (!await ConfirmPortableAsync(AppLanguage.Text("Not enough space for undo history"), AppLanguage.Text("Clear and retry"), details))
                    {
                        ClearProgress(NotificationTaskKeys.DomainPortableImport);
                        return;
                    }

                    result = await portableApplier.ApplyArchiveDomainPortableAsync(
                        request with { CleanupConfirmationId = cleanup.ConfirmationId });
                }

                if (result.Status == ChangeExecutionStatus.Applied)
                {
                    RestoreApplied?.Invoke(this, EventArgs.Empty);
                    bool refreshed = await RefreshPortableImportAsync();
                    if (refreshed)
                    {
                        PublishSuccess(
                            NotificationTaskKeys.DomainPortableImport,
                            AppLanguage.Text("Portable import complete"),
                            AppLanguage.Format($"Imported {result.AffectedRecordCount} items into {target?.Name ?? package.SourceArchiveName}."));
                    }
                    else
                    {
                        PublishWarning(
                            NotificationTaskKeys.DomainPortableImport,
                            AppLanguage.Text("Portable dataset imported"),
                            AppLanguage.Format($"Saved {result.AffectedRecordCount} items. Reload the page to update the list."),
                            AppLanguage.Text("Reload"),
                            CreateReloadAction());
                    }
                }
                else if (result.Status == ChangeExecutionStatus.NoOp)
                {
                    PublishSuccess(
                        NotificationTaskKeys.DomainPortableImport,
                        AppLanguage.Text("Portable import complete"),
                        AppLanguage.Text("No new records were found. Existing records were kept."));
                }
                else
                {
                    ReportFailure(
                        NotificationTaskKeys.DomainPortableImport,
                        "archive.domain.portable.import",
                        AppLanguage.Text("Portable import was not committed"),
                        result.Status == ChangeExecutionStatus.Conflict
                            ? AppLanguage.Text("The target or preview changed. Restart the import. No changes were saved.")
                            : AppLanguage.Text("The import was not committed. Rebuild the preview and try again."));
                }
            });
    }

    private async Task<bool> RefreshPortableImportAsync()
    {
        try
        {
            await state.EnterAsync();
            Render();
            return string.IsNullOrWhiteSpace(state.Snapshot.Error);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task ShowPortableConflictPreviewAsync(string title, string details)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            CloseButtonText = AppLanguage.Text("Close"),
            XamlRoot = XamlRoot,
            Content = new ScrollViewer
            {
                MaxHeight = 360,
                Content = new TextBlock
                {
                    Text = details,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true
                }
            }
        };
        AutomationProperties.SetAutomationId(dialog, "DomainPortableConflictDialog");
        await dialog.ShowAsync();
    }

    private async Task RunPortableAsync(
        string taskKey,
        string operationTitle,
        Func<Task> operation)
    {
        if (portableBusy || state.Snapshot.IsBusy) return;
        portableBusy = true;
        SetPortableButtons();
        ClearPortableValidation();
        try
        {
            await operation();
        }
        catch (Exception exception)
        {
            ReportFailure(
                taskKey,
                taskKey,
                operationTitle + AppLanguage.Text(" failed"),
                AppLanguage.Text("The operation did not complete. Reload the records to verify what was saved."),
                exception);
        }
        finally
        {
            portableBusy = false;
            SetPortableButtons();
        }
    }

    private void SetPortableButtons()
    {
        bool enabled = !portableBusy && !state.Snapshot.IsBusy;
        ExportPortableButton.IsEnabled = enabled && state.Snapshot.Archives.Count > 0;
        ExportDomainMarkdownButton.IsEnabled = ExportPortableButton.IsEnabled;
        ImportPortableButton.IsEnabled = enabled;
    }

    private async Task<bool> ConfirmPortableAsync(string title, string confirm, FrameworkElement content)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            PrimaryButtonText = confirm,
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
            Content = content
        };
        AutomationProperties.SetAutomationId(dialog, "DomainPortableConfirm");
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
}
