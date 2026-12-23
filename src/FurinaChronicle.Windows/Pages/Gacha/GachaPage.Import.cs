// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Windows.Composition;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Gacha;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;

namespace FurinaChronicle.Windows.Pages.Gacha;

public sealed partial class GachaPage
{
    private GachaImportCoordinator? importCoordinator;
    private GachaImportModeState? importMode;
    private CancellationTokenSource? importCancellation;
    private Task? importFlowTask;
    private bool importBusy;
    private bool entered;

    private void EnsureImportComposition(WindowsHostEnvironment host)
    {
        importMode ??= new GachaImportModeState();
        importCoordinator ??= new GachaImportCoordinator(
            host.GachaImportReader,
            new ServiceGachaUigfImporter(host.GachaImporter),
            new ServiceGachaImportPlanningSource(
                new GetPlayerArchives(host.Archives),
                new GetGameAccounts(host.Archives, host.Accounts)));
    }

    private void RenderImportState()
    {
        if (importMode is null) return;
        ImportModeButton.Content = importMode.Label;
        AutomationProperties.SetName(
            ImportModeButton,
            AppLanguage.Format($"Import mode: {importMode.Label}. Select to change it."));
        AutomationProperties.SetHelpText(ImportModeButton, importMode.Description);
        ImportModeDescription.Text = importMode.IsFull
            ? AppLanguage.Format($"Import mode: {importMode.Label} · {importMode.Description}")
            : AppLanguage.Format($"Import mode: {importMode.Label} · {importMode.Description} ") +
                AppLanguage.Text("Full import updates matching records present in the source and retains revisions. ") +
                AppLanguage.Text("Both modes keep local records absent from the source.");
    }

    private void UpdateCommandAvailability()
    {
        GachaReadOnlySnapshot? snapshot = state?.Snapshot;
        bool reading = snapshot?.IsBusy == true;
        bool ready = snapshot is not null && !reading;
        bool idle = !IsRefreshInteractionLocked && importFlowTask is null && exportTask is null &&
            exportCancellation is null && dataOperationTask is null;
        // Local reads can be superseded safely by the state generation/cancellation guard.
        // Disabling an expanded picker would dismiss it midway through keyboard navigation.
        ArchivePicker.IsEnabled = idle && snapshot is { Archives.Count: > 0 };
        AccountPicker.IsEnabled = idle && snapshot is { Accounts.Count: > 0 };
        RangeButton.IsEnabled = idle && ready && snapshot is { Accounts.Count: > 0 };
        FilterButton.IsEnabled = idle && ready;
        AnalysisTabs.IsEnabled = SystemPicker.IsEnabled = idle && snapshot is not null;
        ReloadButton.IsEnabled = idle && snapshot is not null;
        CancelButton.IsEnabled = reading && !importBusy && importFlowTask is null;
        bool calendar = snapshot?.View == GachaReadOnlyView.Calendar;
        PreviousButton.IsEnabled = idle && snapshot is not null &&
            (calendar ? !reading && snapshot.VisibleMonth.HasValue : snapshot.CanPrevious);
        NextButton.IsEnabled = idle && snapshot is not null &&
            (calendar ? !reading && snapshot.VisibleMonth.HasValue : snapshot.CanNext);
        ImportButton.IsEnabled = idle && !reading && snapshot is { ArchiveId: not null };
        ImportModeButton.IsEnabled = idle && !reading;
        UpdateExportAvailability();
        UpdateDataOperationAvailability();
    }

    private void OnToggleImportMode(object sender, RoutedEventArgs e)
    {
        if (importBusy || importFlowTask is not null || importMode is null ||
            dataOperationTask is not null || state?.Snapshot.IsBusy == true) return;
        importMode.Toggle();
        RenderImportState();
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        if (importFlowTask is not null || dataOperationTask is not null) return;
        Task flow = RunImportAsync();
        importFlowTask = flow;
        UpdateCommandAvailability();
        try { await flow; }
        finally
        {
            importFlowTask = null;
            importBusy = false;
            UpdateCommandAvailability();
        }
    }

    private async Task RunImportAsync()
    {
        if (importCoordinator is null || importMode is null || state is null ||
            filePicker is null || state.Snapshot is not
            {
                IsBusy: false,
                ArchiveId: Guid archiveId
            } snapshot)
        {
            ShowInlineValidation(AppLanguage.Text("Select an archive and wait for the current load to finish before importing."));
            return;
        }

        ClearInlineValidation();
        // Mode and target IDs are fixed before the file picker; the confirmation page only
        // re-displays this snapshot. A changed target always discards the previous preview.
        GachaImportMode mode = importMode.Snapshot();
        using var cancellation = new CancellationTokenSource();
        importCancellation = cancellation;
        try
        {
            StorageFile? file = await PickImportFileAsync();
            if (file is null) return;

            await ImportPreparedSourceAsync(
                CreateImportSource(file),
                snapshot,
                archiveId,
                mode,
                cancellation.Token,
                NotificationTaskKeys.GachaImportUigf,
                AppLanguage.Text("Import gacha file"));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // Leaving the page may cancel the read/preview phase; nothing was written.
            ClearProgress(NotificationTaskKeys.GachaImportUigf);
        }
        catch (Exception exception)
        {
            ReportFailure(
                NotificationTaskKeys.GachaImportUigf,
                "gacha.import.uigf",
                AppLanguage.Text("Import failed"),
                AppLanguage.Text("The import did not complete. Reload to verify what was saved before retrying."),
                exception);
        }
        finally
        {
            importCancellation = null;
        }
    }

    // Shared by the file picker flow and both Teyvat Helper flows: an already materialized
    // import source goes through read -> target -> preview -> atomic commit, with the display
    // surface supplied by the caller.
    private async Task ImportPreparedSourceAsync(
        GachaImportSource source,
        GachaReadOnlySnapshot snapshot,
        Guid archiveId,
        GachaImportMode mode,
        CancellationToken cancellationToken,
        string taskKey,
        string operationTitle,
        GachaImportTargetRequest? preselectedTarget = null,
        string? expectedSourceUid = null,
        bool automatic = false)
    {
        if (importCoordinator is null) return;
        importBusy = true;
        UpdateCommandAvailability();
        try
        {
            PublishProgress(taskKey, operationTitle, AppLanguage.Text("Reading and validating the import file…"));
            GachaImportSourceReadResult read = await importCoordinator.ReadSourceAsync(
                source, cancellationToken);
            if (!entered)
            {
                ClearProgress(taskKey);
                return;
            }
            if (!read.Succeeded || read.Summary is null)
            {
                ReportFailure(
                    taskKey,
                    taskKey,
                    AppLanguage.Text("Import failed"),
                    read.FailureMessage ?? AppLanguage.Text("The selected file could not be read. No changes were saved."));
                return;
            }

            if (expectedSourceUid is not null &&
                !GachaTeyvatHelperImportCoordinator.MatchesDownloadedRole(read.Summary, expectedSourceUid))
            {
                ReportFailure(taskKey, taskKey, AppLanguage.Text("Source role mismatch"),
                    AppLanguage.Text("The UIGF account in the returned file differs from the requested role. No changes were saved."));
                return;
            }
            GachaImportPlan? plan = null;
            GachaImportTargetRequest? target = preselectedTarget;
            while (true)
            {
                if (!entered)
                {
                    ClearProgress(taskKey);
                    return;
                }
                target ??= await ChooseImportTargetAsync(snapshot, archiveId);
                if (target is null)
                {
                    ClearProgress(taskKey);
                    return;
                }

                PublishProgress(taskKey, operationTitle, AppLanguage.Text("Building an import preview…"));
                GachaImportPlanResult planned = await importCoordinator.PlanAsync(
                    read.Summary, target, mode, cancellationToken);
                if (!planned.Succeeded || planned.Plan is null)
                {
                    ReportFailure(
                        taskKey,
                        taskKey,
                        AppLanguage.Text("Could not preview import"),
                        planned.FailureMessage ?? AppLanguage.Text("The import preview could not be created. No changes were saved."));
                    return;
                }

                plan = planned.Plan;
                if (!plan.CanExecute)
                {
                    ReportFailure(
                        taskKey,
                        taskKey,
                        AppLanguage.Text("Import was blocked"),
                        plan.BlockMessage ?? AppLanguage.Text("The target does not match the file. No changes were saved."));
                    return;
                }

                ContentDialogResult decision = await ShowImportPreviewAsync(plan, allowTargetChange: !automatic);
                if (decision == ContentDialogResult.Primary) break;
                if (automatic || decision != ContentDialogResult.Secondary)
                {
                    ClearProgress(taskKey);
                    return;
                }

                // Changing the target invalidates the preview, so the loop re-plans from the same file
                // summary before any confirmation can be shown again.
                target = null;
            }

            PublishProgress(taskKey, operationTitle, AppLanguage.Text("Saving imported records…"));
            // The atomic commit is not cancelled by page navigation. Closing the window waits
            // for this task instead of interrupting an in-flight transaction.
            GachaImportExecution execution = await importCoordinator.ExecuteAsync(
                plan, CancellationToken.None);
            if (!execution.IsSuccess)
            {
                ReportFailure(
                    taskKey,
                    taskKey,
                    AppLanguage.Text("Import failed"),
                    execution.Message);
                return;
            }

            string message = execution.Result is { } result
                ? AppLanguage.Format($"Imported {result.ImportedCount} records. Added {result.ImportedCount}, ") +
                    AppLanguage.Format($"updated {result.UpdatedCount}, ") +
                    AppLanguage.Format($"skipped {result.DuplicateCount + result.IgnoredCount}, ") +
                    AppLanguage.Format($"conflicting or invalid: {result.InvalidCount}.")
                : execution.Message;
            await PublishCommittedResultAsync(taskKey, AppLanguage.Text("Import complete"), message,
                automatic ? archiveId : null, automatic ? plan.Target.GameAccountId : null,
                automatic ? expectedSourceUid : null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            ClearProgress(taskKey);
        }
        catch (Exception exception)
        {
            ReportFailure(
                taskKey,
                taskKey,
                AppLanguage.Text("Import failed"),
                AppLanguage.Text("The import did not complete. Reload to verify what was saved before retrying."),
                exception);
        }
        finally
        {
            importBusy = false;
            UpdateCommandAvailability();
        }
    }

    private async Task<StorageFile?> PickImportFileAsync()
    {
        if (filePicker is null) return null;
        return await filePicker.PickOpenFileAsync(".json");
    }

    private static GachaImportSource CreateImportSource(StorageFile file)
    {
        if (!string.IsNullOrWhiteSpace(file.Path) && Path.IsPathFullyQualified(file.Path))
        {
            return GachaImportSource.FromFile(file.Path);
        }

        return new GachaImportSource(file.Name, async _ => await file.OpenStreamForReadAsync());
    }

    private async Task<GachaImportTargetRequest?> ChooseImportTargetAsync(
        GachaReadOnlySnapshot snapshot,
        Guid archiveId)
    {
        string archiveLabel = snapshot.Archives.FirstOrDefault(archive => archive.Id == archiveId)?.Label
            ?? AppLanguage.Text("Current archive");
        GachaScopeOption? account = snapshot.AccountId is Guid accountId
            ? snapshot.Accounts.FirstOrDefault(item => item.Id == accountId)
            : null;
        var current = new RadioButton
        {
            GroupName = "GachaImportTarget",
            IsEnabled = account is not null,
            IsChecked = account is not null,
            Content = account is null
                ? AppLanguage.Text("Selected account (none selected)")
                : AppLanguage.Format($"Selected account: {account.Label}")
        };
        AutomationProperties.SetAutomationId(current, "GachaImportTargetCurrent");
        var all = new RadioButton
        {
            GroupName = "GachaImportTarget",
            IsChecked = account is null,
            Content = AppLanguage.Format($"All accounts in {archiveLabel} ({snapshot.Accounts.Count})")
        };
        AutomationProperties.SetAutomationId(all, "GachaImportTargetArchive");

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Select import target"),
            PrimaryButtonText = AppLanguage.Text("Use this target and create preview"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock
                    {
                        Text = AppLanguage.Text("The confirmation shows your selected target. Stable identifiers for the archive and account copies ") +
                            AppLanguage.Text("are committed with this import."),
                        TextWrapping = TextWrapping.Wrap
                    },
                    new TextBlock
                    {
                        Text = AppLanguage.Text("Selected account: Import records matching its UID and server. Other UIDs in the file are ignored."),
                        TextWrapping = TextWrapping.Wrap
                    },
                    current,
                    new TextBlock
                    {
                        Text = AppLanguage.Text("All archive accounts: Match copies by UID within this archive and create missing copies. Other archives are unaffected."),
                        TextWrapping = TextWrapping.Wrap
                    },
                    all
                }
            }
        };
        AutomationProperties.SetAutomationId(dialog, "GachaImportTargetDialog");

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;

        return current.IsChecked == true && account is not null
            ? new GachaImportTargetRequest(GachaImportTargetScope.CurrentAccount, archiveId)
            {
                GameAccountId = account.Id
            }
            : new GachaImportTargetRequest(GachaImportTargetScope.ArchiveAccounts, archiveId);
    }

    private async Task<ContentDialogResult> ShowImportPreviewAsync(GachaImportPlan plan, bool allowTargetChange)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Preview and confirm import"),
            PrimaryButtonText = AppLanguage.Text("Start import"),
            SecondaryButtonText = allowTargetChange ? AppLanguage.Text("Change target") : "",
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            Content = new ScrollViewer
            {
                MaxHeight = 460,
                Content = new TextBlock
                {
                    Text = plan.ConfirmationText,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true
                }
            }
        };
        AutomationProperties.SetAutomationId(dialog, "GachaImportPreviewDialog");
        return await dialog.ShowAsync();
    }
}
