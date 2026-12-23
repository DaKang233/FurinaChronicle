// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using System.Globalization;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Windows.Composition;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.Gacha.Portable;
using FurinaChronicle.Services.History;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace FurinaChronicle.Windows.Pages.Gacha;

public sealed partial class GachaPage
{
    private GachaPortableImportCoordinator? portableImporter;
    private GachaPortableExportPlanner? portableExporter;
    private GachaRecordOperationCoordinator? recordOperations;
    private GachaSTokenRefreshCoordinator? stokenRefresh;
    private GachaManualRefreshCoordinator? manualRefresher;
    private Task? dataOperationTask;
    private GachaReadOnlyRow? selectedRow;

    private void EnsureDataOperationComposition(WindowsHostEnvironment host)
    {
        var planning = new ServiceGachaImportPlanningSource(
            new GetPlayerArchives(host.Archives),
            new GetGameAccounts(host.Archives, host.Accounts));
        portableImporter ??= new GachaPortableImportCoordinator(
            host.PortableInputStager,
            host.PortableIndexFactory,
            new ServiceGachaPortableImportPlanner(host.PortablePlanner),
            host.PortableApplier,
            TimeProvider.System);
        portableExporter ??= new GachaPortableExportPlanner(planning);
        recordOperations ??= new GachaRecordOperationCoordinator(
            host.GachaHistory,
            host.Changes);
        manualRefresher ??= new GachaManualRefreshCoordinator(
            planning,
            new ServiceGachaManualRefreshGateway(host.GachaRefresher));
        EnsureAcquisitionComposition(host);
    }

    private void UpdateDataOperationAvailability()
    {
        bool idle = !IsRefreshInteractionLocked && dataOperationTask is null && importFlowTask is null &&
            exportTask is null && exportCancellation is null;
        bool reading = state?.Snapshot.IsBusy == true;
        bool hasRecord = selectedRow?.Reference is not null;
        DataCommandsButton.IsEnabled = idle && !reading;
        CorrectRecordButton.IsEnabled = idle && !reading && hasRecord;
        DeleteRecordButton.IsEnabled = idle && !reading && hasRecord;
        IrreversibleDeleteButton.IsEnabled = idle && !reading && hasRecord;
        RecordOperationPanel.Visibility = hasRecord ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task RunDataOperationAsync(
        string taskKey,
        string operationTitle,
        Func<Task> operation)
    {
        if (dataOperationTask is not null || importFlowTask is not null ||
            exportTask is not null || exportCancellation is not null) return;
        ClearInlineValidation();
        Task task = operation();
        dataOperationTask = task;
        UpdateCommandAvailability();
        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
            ClearProgress(taskKey);
        }
        catch (Exception exception)
        {
            ReportFailure(
                taskKey,
                taskKey,
                operationTitle + AppLanguage.Text(" failed"),
                AppLanguage.Text("The operation did not complete. Reload to verify what was saved before retrying."),
                exception);
        }
        finally
        {
            dataOperationTask = null;
            UpdateCommandAvailability();
        }
    }

    private async void OnDataMenuCommand(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem item) return;
        switch (item.Tag?.ToString())
        {
            case "portable-import":
                await RunDataOperationAsync(
                    NotificationTaskKeys.GachaImportPortable,
                    AppLanguage.Text("Portable import"),
                    ImportPortableAsync);
                break;
            case "portable-export":
                await RunDataOperationAsync(
                    NotificationTaskKeys.GachaExportPortable,
                    AppLanguage.Text("Portable export"),
                    ExportPortableAsync);
                break;
            case "manual-refresh":
                await RunDataOperationAsync(
                    NotificationTaskKeys.GachaRefreshManual,
                    AppLanguage.Text("Refresh with a link"),
                    ManualRefreshAsync);
                break;
            case "stoken-refresh":
                await RunDataOperationAsync(
                    NotificationTaskKeys.GachaRefreshSToken,
                    AppLanguage.Text("Refresh using an account"),
                    RefreshFromLoginAccountAsync);
                break;
            case "windows-cache-refresh":
                await RunDataOperationAsync(
                    NotificationTaskKeys.GachaRefreshWindowsCache,
                    AppLanguage.Text("Refresh from web cache"),
                    RefreshFromWindowsCacheAsync);
                break;
            case "teyvat-import":
                if (state?.Snapshot.System == GachaSystem.Ode)
                {
                    ShowInlineValidation(AppLanguage.Text("Teyvat Helper supports Wishes. For Odes, use an account, gacha link, web cache or UIGF import."));
                    return;
                }
                await RunDataOperationAsync(
                    NotificationTaskKeys.GachaImportTeyvat,
                    AppLanguage.Text("Teyvat Helper import"),
                    ImportFromTeyvatHelperAsync);
                break;
            case "clear-icon-cache":
                await RunDataOperationAsync(
                    NotificationTaskKeys.GachaIconCache,
                    AppLanguage.Text("Clear icon cache"),
                    ClearIconCacheAsync);
                break;
            case "undo-record":
                await RunDataOperationAsync(
                    NotificationTaskKeys.GachaRecordUndo,
                    AppLanguage.Text("Undo gacha change"),
                    UndoLatestRecordAsync);
                break;
        }
    }

    private async Task ImportPortableAsync()
    {
        if (portableImporter is null || filePicker is null || importMode is null ||
            state?.Snapshot is not { IsBusy: false, ArchiveId: Guid archiveId } snapshot)
        {
            ShowInlineValidation(AppLanguage.Text("Select an archive and wait for the current load to finish."));
            return;
        }

        ClearInlineValidation();
        StorageFile? file = await PickDataFileAsync(".zip");
        if (file is null) return;

        // Target and mode are frozen before the file is read; changing the target later always
        // discards the previous preview and re-plans from the same index.
        GachaImportMode mode = importMode.Snapshot();
        GachaPortableImportTarget? target = await ChoosePortableTargetAsync(snapshot, archiveId);
        if (target is null) return;

        PublishProgress(
            NotificationTaskKeys.GachaImportPortable,
            AppLanguage.Text("Portable import"),
            AppLanguage.Text("Reading and indexing the portable package…"));
        GachaPortableImportPrepareResult prepared = await portableImporter.PrepareAsync(
            CreateImportSource(file),
            target,
            mode);

        if (!prepared.Succeeded || prepared.Session is null)
        {
            ReportFailure(
                NotificationTaskKeys.GachaImportPortable,
                "gacha.import.portable",
                AppLanguage.Text("Could not import portable data"),
                prepared.FailureMessage ?? AppLanguage.Text("The portable file could not be read. No changes were saved."));
            return;
        }

        await using GachaPortableImportSession session = prepared.Session;
        while (true)
        {
            if (session.RequiresArchiveSelection)
            {
                GachaPortableImportTarget? mapping = await ChoosePortableArchiveMappingAsync(
                    session,
                    snapshot,
                    archiveId);
                if (mapping is null)
                {
                    ClearProgress(NotificationTaskKeys.GachaImportPortable);
                    return;
                }

                GachaPortableReplanResult replanned = await portableImporter.ReplanAsync(
                    session,
                    mapping);
                if (!replanned.Succeeded)
                {
                    ReportFailure(
                        NotificationTaskKeys.GachaImportPortable,
                        "gacha.import.portable",
                        AppLanguage.Text("Could not preview portable import"),
                        replanned.FailureMessage ?? AppLanguage.Text("The preview could not be rebuilt. No changes were saved."));
                    return;
                }

                continue;
            }

            if (!session.Plan.CanApply)
            {
                ReportFailure(
                    NotificationTaskKeys.GachaImportPortable,
                    "gacha.import.portable",
                    AppLanguage.Text("Portable import was blocked"),
                    session.BlockingMessage);
                return;
            }

            ContentDialogResult decision = await ShowPortablePreviewAsync(session);
            if (decision == ContentDialogResult.Primary) break;
            if (decision != ContentDialogResult.Secondary)
            {
                ClearProgress(NotificationTaskKeys.GachaImportPortable);
                return;
            }

            GachaPortableImportTarget? changed = await ChoosePortableTargetAsync(snapshot, archiveId);
            if (changed is null)
            {
                ClearProgress(NotificationTaskKeys.GachaImportPortable);
                return;
            }

            GachaPortableReplanResult changedPlan = await portableImporter.ReplanAsync(
                session,
                changed);
            if (!changedPlan.Succeeded)
            {
                ReportFailure(
                    NotificationTaskKeys.GachaImportPortable,
                    "gacha.import.portable",
                    AppLanguage.Text("Could not preview portable import"),
                    changedPlan.FailureMessage ?? AppLanguage.Text("The preview could not be rebuilt. No changes were saved."));
                return;
            }
        }

        string targetName = session.Plan.Archive.ProposedName;
        string modeLabel = session.Mode == GachaImportMode.Full
            ? AppLanguage.Text("Full import: replace matching records")
            : AppLanguage.Text("Add only");
        IReadOnlyList<TombstoneReintroductionConfirmation>? reintroductions = null;
        Guid? cleanupConfirmationId = null;
        GachaPortableApplyOutcome? outcome = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            PublishProgress(
                NotificationTaskKeys.GachaImportPortable,
                AppLanguage.Text("Portable import"),
                AppLanguage.Text("Saving the portable import in a single transaction…"));
            outcome = reintroductions is null && cleanupConfirmationId is null
                ? await portableImporter.ApplyAsync(session)
                : await portableImporter.ApplyAsync(
                    session,
                    reintroductions ?? [],
                    cleanupConfirmationId);

            if (outcome.Kind == GachaPortableApplyOutcomeKind.RequiresReintroduction &&
                reintroductions is null)
            {
                IReadOnlyList<TombstoneReintroductionWarning> warnings =
                    outcome.ReintroductionWarnings ?? [];
                if (!await ConfirmReintroductionAsync(warnings))
                {
                    ClearProgress(NotificationTaskKeys.GachaImportPortable);
                    return;
                }

                reintroductions = warnings.Select(warning =>
                    new TombstoneReintroductionConfirmation(
                        warning.TombstoneKey,
                        warning.TombstoneVersion,
                        warning.Reference)).ToArray();
                continue;
            }

            if (outcome.Kind == GachaPortableApplyOutcomeKind.RequiresCleanup &&
                cleanupConfirmationId is null &&
                outcome.CleanupPlan is not null)
            {
                if (!await ConfirmCleanupAsync(outcome.CleanupPlan, AppLanguage.Text("Clean up and continue")))
                {
                    ClearProgress(NotificationTaskKeys.GachaImportPortable);
                    return;
                }

                cleanupConfirmationId = outcome.CleanupPlan.ConfirmationId;
                continue;
            }

            break;
        }

        if (outcome is null || !outcome.IsSuccess)
        {
            ReportFailure(
                NotificationTaskKeys.GachaImportPortable,
                "gacha.import.portable",
                AppLanguage.Text("Could not import portable data"),
                outcome?.Message ?? AppLanguage.Text("The portable import did not complete. No changes were saved."));
            return;
        }

        string counts = outcome.Result is { } applied
            ? AppLanguage.Format($"Added {applied.InsertedRecordCount}, updated {applied.UpdatedRecordCount}, ") +
                AppLanguage.Format($"skipped {applied.SkippedRecordCount}.")
            : string.Empty;
        await PublishCommittedResultAsync(
            NotificationTaskKeys.GachaImportPortable,
            AppLanguage.Text("Portable import complete"),
            AppLanguage.Format($"Imported portable data ({modeLabel}) into {targetName}. {counts}"));
    }

    private async Task ExportPortableAsync()
    {
        if (portableExporter is null || environment is null || filePicker is null ||
            state?.Snapshot is not
            {
                IsBusy: false,
                ArchiveId: Guid archiveId,
                Accounts.Count: > 0
            } snapshot)
        {
            ShowInlineValidation(AppLanguage.Text("Select an archive and wait for the current load to finish."));
            return;
        }

        ClearInlineValidation();
        Guid[] current = snapshot.ArchiveAccountIds?.ToArray() ??
            (snapshot.AccountId is Guid accountId ? [accountId] : []);
        Guid[] all = snapshot.Accounts.Select(account => account.Id).ToArray();
        var scopes = new List<(string Label, Guid[] Ids)>();
        if (current.Length > 0 && current.Length < all.Length)
        {
            string label = current.Length == 1
                ? snapshot.Accounts.First(account => account.Id == current[0]).Label
                : AppLanguage.Format($"{current.Length} accounts");
            scopes.Add((AppLanguage.Format($"Current selection · {label}"), current));
        }

        scopes.Add((AppLanguage.Format($"All archive accounts ({all.Length})"), all));
        var scope = new ComboBox
        {
            Header = AppLanguage.Text("Export scope"),
            ItemsSource = scopes.Select(item => item.Label).ToArray(),
            SelectedIndex = 0
        };
        var scopeDialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Export Furina gacha dataset"),
            PrimaryButtonText = AppLanguage.Text("Continue"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock
                    {
                        Text = AppLanguage.Text("Furina Gacha Portable contains gacha records. ") +
                            AppLanguage.Text("Credentials, archive settings and other domains are excluded."),
                        TextWrapping = TextWrapping.Wrap
                    },
                    scope
                }
            }
        };
        AutomationProperties.SetAutomationId(scopeDialog, "GachaPortableExportScopeDialog");
        if (await scopeDialog.ShowAsync() != ContentDialogResult.Primary) return;

        GachaPortableExportPlanResult planned = await portableExporter.PlanAsync(
            archiveId,
            scopes[scope.SelectedIndex].Ids);
        if (!planned.Succeeded || planned.Plan is null)
        {
            ReportFailure(
                NotificationTaskKeys.GachaExportPortable,
                "gacha.export.portable",
                AppLanguage.Text("Could not export portable data"),
                planned.FailureMessage ?? AppLanguage.Text("The portable export scope could not be prepared."));
            return;
        }

        GachaPortableExportPlan plan = planned.Plan;
        var confirmDialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Confirm Furina gacha dataset export"),
            PrimaryButtonText = AppLanguage.Text("Create and save"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            Content = new ScrollViewer
            {
                MaxHeight = 420,
                Content = new TextBlock
                {
                    Text = plan.ConfirmationText,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true
                }
            }
        };
        AutomationProperties.SetAutomationId(confirmDialog, "GachaPortableExportConfirmDialog");
        if (await confirmDialog.ShowAsync() != ContentDialogResult.Primary) return;

        string temporaryPath = Path.Combine(
            environment.TemporaryDirectory,
            $"gacha-portable-{Guid.NewGuid():N}.zip");
        try
        {
            PublishProgress(
                NotificationTaskKeys.GachaExportPortable,
                AppLanguage.Text("Portable export"),
                AppLanguage.Text("Creating and validating the portable gacha dataset…"));
            GachaPortableWriteResult result = await environment.PortableExport.ExportAsync(
                temporaryPath,
                archiveId,
                plan.AccountIds);

            StorageFile? destination = await filePicker.PickSaveFileAsync(
                $"FurinaChronicle-Gacha-Portable-{DateTime.Today:yyyyMMdd}",
                AppLanguage.Text("Furina Gacha Portable (gacha dataset)"),
                ".zip");
            if (destination is null)
            {
                ClearProgress(NotificationTaskKeys.GachaExportPortable);
                return;
            }

            await using (var artifact = new FileStream(
                temporaryPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await SaveExportAsync(destination.Path, artifact, CancellationToken.None);
            }

            string location = DescribeSavedLocation(destination.Path, destination.Name);
            Action? openFolder = CreateOpenFolderAction(destination.Path);
            PublishSuccess(
                NotificationTaskKeys.GachaExportPortable,
                AppLanguage.Text("Portable export complete"),
                AppLanguage.Format($"Saved to {location} with {result.AccountCount} accounts and ") +
                AppLanguage.Format($"{result.RecordCount} records. This is a Furina Portable gacha dataset. ") +
                AppLanguage.Text("Use an archive backup for complete app data."),
                openFolder is null ? null : AppLanguage.Text("Open folder"),
                openFolder);
        }
        catch (Exception exception)
        {
            ReportFailure(
                NotificationTaskKeys.GachaExportPortable,
                "gacha.export.portable",
                AppLanguage.Text("Could not export portable data"),
                AppLanguage.Text("The portable export did not complete. No file was written."),
                exception);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private async Task ManualRefreshAsync()
    {
        if (manualRefresher is null || importMode is null ||
            state?.Snapshot is not { IsBusy: false } snapshot)
        {
            ShowInlineValidation(AppLanguage.Text("Wait for the current load to finish."));
            return;
        }

        ClearInlineValidation();
        var urlBox = new PasswordBox
        {
            Header = AppLanguage.Text("Gacha link (contains an authkey used for this request only)"),
            PlaceholderText = "https://...authkey=...",
            PasswordRevealMode = PasswordRevealMode.Hidden
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Refresh with a link"),
            PrimaryButtonText = AppLanguage.Text("Start refresh"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock
                    {
                        Text = AppLanguage.Text("The link is used for this request only. It stays hidden and is excluded from saved data and logs. ") +
                            AppLanguage.Text("Refresh requires a valid authkey."),
                        TextWrapping = TextWrapping.Wrap
                    },
                    urlBox
                }
            }
        };
        AutomationProperties.SetAutomationId(dialog, "GachaManualRefreshDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        string manualUrl = urlBox.Password;
        if (snapshot.ArchiveId is not Guid archiveId || snapshot.AccountId is not Guid accountId)
        {
            await RefreshWithoutAccountAsync(snapshot,
                FurinaChronicle.Services.Gacha.Refreshing.GachaRefreshSource.ManualUrl, manualUrl);
            return;
        }
        GachaManualRefreshPlanResult planned = await manualRefresher.PlanAsync(
            manualUrl,
            archiveId,
            accountId,
            importMode.Snapshot());
        if (!planned.Succeeded || planned.Plan is null)
        {
            ReportFailure(
                NotificationTaskKeys.GachaRefreshManual,
                "gacha.refresh.manual",
                AppLanguage.Text("Could not refresh with a link"),
                planned.FailureMessage ?? AppLanguage.Text("The gacha link is invalid. No changes were saved."));
            return;
        }

        PublishProgress(
            NotificationTaskKeys.GachaRefreshManual,
            AppLanguage.Text("Refresh with a link"),
            AppLanguage.Text("Fetching gacha records and committing them atomically…"));
        GachaManualRefreshOutcome outcome;
        try
        {
            outcome = await WithRefreshProgressAsync(AppLanguage.Text("Refresh with a link"), progress =>
                manualRefresher.ExecuteAsync(planned.Plan, manualUrl, progress: progress, system: snapshot.System),
                result => (result.Succeeded, result.Result));
        }
        catch (Exception exception)
        {
            ReportFailure(
                NotificationTaskKeys.GachaRefreshManual,
                "gacha.refresh.manual",
                AppLanguage.Text("Could not refresh with a link"),
                AppLanguage.Text("Refresh did not complete. No changes were saved."),
                exception);
            return;
        }

        if (!outcome.Succeeded)
        {
            ReportFailure(
                NotificationTaskKeys.GachaRefreshManual,
                "gacha.refresh.manual",
                AppLanguage.Text("Could not refresh with a link"),
                outcome.Message);
            return;
        }

        await PublishCommittedResultAsync(
            NotificationTaskKeys.GachaRefreshManual,
            AppLanguage.Text("Link refresh complete"),
            AppLanguage.Format($"Refresh complete: {DescribeRefresh(outcome.Result)}"));
    }

    private async Task RefreshFromLoginAccountAsync()
    {
        if (stokenRefresh is null || importMode is null ||
            state?.Snapshot is not { IsBusy: false } snapshot)
        {
            ShowInlineValidation(AppLanguage.Text("Wait for the current load to finish."));
            return;
        }
        // The archive selects the destination. The browsing filter never selects a credential or role.
        GachaImportMode mode = importMode.Snapshot();
        var role = await ChooseGachaRoleAsync(await stokenRefresh.GetRoleChoicesAsync(), AppLanguage.Text("Refresh gacha records"));
        if (role is null) return;
        var planned = await stokenRefresh.PlanRoleAsync(role.PassportAccountId, role.Uid, snapshot.ArchiveId, mode);
        if (!entered) return;
        if (!planned.Succeeded || planned.Plan is not { TargetPreparation: { } target } plan)
        {
            ReportFailure(
                NotificationTaskKeys.GachaRefreshSToken,
                "gacha.refresh.stoken",
                AppLanguage.Text("Could not refresh using an account"),
                planned.FailureMessage ?? AppLanguage.Text("Account refresh did not complete. No changes were saved."));
            return;
        }

        if (plan.RequiresConfirmation)
        {
            var confirmDialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = AppLanguage.Text("Refresh using an account"),
                PrimaryButtonText = AppLanguage.Text("Start refresh"),
                CloseButtonText = AppLanguage.Text("Cancel"),
                Content = new ScrollViewer
                {
                    MaxHeight = 420,
                    Content = new TextBlock
                    {
                        Text = plan.ConfirmationText,
                        TextWrapping = TextWrapping.Wrap,
                        IsTextSelectionEnabled = true
                    }
                }
            };
            AutomationProperties.SetAutomationId(confirmDialog, "GachaSTokenRefreshDialog");
            if (await confirmDialog.ShowAsync() != ContentDialogResult.Primary || !entered) return;
        }

        PublishProgress(
            NotificationTaskKeys.GachaRefreshSToken,
            AppLanguage.Text("Refresh using an account"),
            AppLanguage.Text("Using local credentials to fetch gacha records and commit them atomically…"));
        GachaSTokenRefreshOutcome outcome;
        try
        {
            outcome = await WithRefreshProgressAsync(AppLanguage.Text("Refresh using an account"), progress => stokenRefresh.ExecuteAsync(plan, progress, snapshot.System),
                result => (result.Succeeded, result.Result));
        }
        catch (Exception exception)
        {
            ReportFailure(
                NotificationTaskKeys.GachaRefreshSToken,
                "gacha.refresh.stoken",
                AppLanguage.Text("Could not refresh using an account"),
                AppLanguage.Text("Refresh did not complete. No changes were saved."),
                exception);
            return;
        }

        if (!outcome.Succeeded || outcome.Result is null)
        {
            ReportFailure(
                NotificationTaskKeys.GachaRefreshSToken,
                "gacha.refresh.stoken",
                AppLanguage.Text("Could not refresh using an account"),
                outcome.Message);
            return;
        }

        await PublishTargetRefreshResultAsync(NotificationTaskKeys.GachaRefreshSToken,
            AppLanguage.Text("Refresh using an account"), outcome.Result, target, outcome.Message);
    }

    private async Task ClearIconCacheAsync()
    {
        if (environment is null) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Clear icon cache"),
            PrimaryButtonText = AppLanguage.Text("Clear cache"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            Content = new TextBlock
            {
                Text = AppLanguage.Text("This clears the local icon cache. Gacha records, archives, accounts and metadata are preserved."),
                TextWrapping = TextWrapping.Wrap
            }
        };
        AutomationProperties.SetAutomationId(dialog, "GachaClearIconCacheDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        PublishProgress(
            NotificationTaskKeys.GachaIconCache,
            AppLanguage.Text("Clear icon cache"),
            AppLanguage.Text("Clearing the local icon cache…"));
        try
        {
            await environment.GachaIconCache.ClearAsync();
            PublishSuccess(
                NotificationTaskKeys.GachaIconCache,
                AppLanguage.Text("Icon cache cleared"),
                AppLanguage.Text("Cleared cached icons. Records, archives, accounts and metadata were preserved."));
        }
        catch (Exception exception)
        {
            ReportFailure(
                NotificationTaskKeys.GachaIconCache,
                "gacha.cache.icons",
                AppLanguage.Text("Could not clear the icon cache"),
                AppLanguage.Text("The icon cache could not be cleared. Your records are unchanged. Try again."),
                exception);
        }
    }

    private async Task UndoLatestRecordAsync()
    {
        if (environment is null ||
            state?.Snapshot is not { IsBusy: false, ArchiveId: Guid archiveId })
        {
            ShowInlineValidation(AppLanguage.Text("Select an archive and wait for the current load to finish."));
            return;
        }

        ClearInlineValidation();
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Undo most recent gacha change"),
            PrimaryButtonText = AppLanguage.Text("Undo latest change"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock
            {
                Text = AppLanguage.Text("Undo the latest eligible gacha change in this archive. Permanent deletions, superseded changes and changes whose undo data was cleared are ineligible. Record versions are checked before undo."),
                TextWrapping = TextWrapping.Wrap
            }
        };
        AutomationProperties.SetAutomationId(dialog, "GachaRecordUndoDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        PublishProgress(
            NotificationTaskKeys.GachaRecordUndo,
            AppLanguage.Text("Undo gacha change"),
            AppLanguage.Text("Validating and undoing the latest change…"));
        GachaAtomicChangeResult result;
        try
        {
            result = await environment.GachaHistory.UndoLatestAsync(
                OperationId.New(),
                archiveId);
        }
        catch (Exception exception)
        {
            ReportFailure(
                NotificationTaskKeys.GachaRecordUndo,
                "gacha.record.undo",
                AppLanguage.Text("Undo failed"),
                AppLanguage.Text("Undo did not complete. No changes were saved."),
                exception);
            return;
        }

        if (result.Status is not (ChangeExecutionStatus.Applied or
            ChangeExecutionStatus.NoOp or ChangeExecutionStatus.AlreadyCommitted))
        {
            ReportFailure(
                NotificationTaskKeys.GachaRecordUndo,
                "gacha.record.undo",
                AppLanguage.Text("Undo failed"),
                result.ConflictReason ??
                    AppLanguage.Text("No eligible change was found, or the undo data expired. No changes were saved."));
            return;
        }

        selectedRow = null;
        await PublishCommittedResultAsync(
            NotificationTaskKeys.GachaRecordUndo,
            AppLanguage.Text("Undo complete"),
            AppLanguage.Format($"Undid the latest gacha change ({result.AffectedRecordCount} affected records)."));
    }

    private async void OnCorrectRecordCommand(object sender, RoutedEventArgs e)
    {
        if (selectedRow is GachaReadOnlyRow row)
        {
            await RunDataOperationAsync(
                NotificationTaskKeys.GachaRecordCorrect,
                AppLanguage.Text("Correct record"),
                () => CorrectRecordAsync(row));
        }
    }

    private async void OnDeleteRecordCommand(object sender, RoutedEventArgs e)
    {
        if (selectedRow is GachaReadOnlyRow row)
        {
            await RunDataOperationAsync(
                NotificationTaskKeys.GachaRecordDelete,
                AppLanguage.Text("Delete record"),
                () => DeleteRecordAsync(row));
        }
    }

    private async void OnIrreversibleDeleteCommand(object sender, RoutedEventArgs e)
    {
        if (selectedRow is GachaReadOnlyRow row)
        {
            await RunDataOperationAsync(
                NotificationTaskKeys.GachaRecordPurge,
                AppLanguage.Text("Permanently delete record"),
                () => IrreversibleDeleteRecordAsync(row));
        }
    }

    private async Task CorrectRecordAsync(GachaReadOnlyRow row)
    {
        if (recordOperations is null || environment is null ||
            row.Reference is not GachaFactReference reference)
        {
            ReportFailure(
                NotificationTaskKeys.GachaRecordCorrect,
                "gacha.record.correct",
                AppLanguage.Text("Correction failed"),
                AppLanguage.Text("The selected record lacks a stable reference. Reload and try again."));
            return;
        }

        GachaFactState? current = await environment.Changes.GetCurrentAsync(reference);
        if (current is null)
        {
            ReportFailure(
                NotificationTaskKeys.GachaRecordCorrect,
                "gacha.record.correct",
                AppLanguage.Text("Correction failed"),
                AppLanguage.Text("The selected record no longer exists. No changes were saved. Reload the page."));
            return;
        }

        GachaRecord record = current.Record;
        var name = new TextBox { Header = AppLanguage.Text("Item name"), Text = record.ItemName ?? "" };
        bool ode = record.System == GachaSystem.Ode;
        var itemId = new TextBox { Header = ode ? AppLanguage.Text("Item ID") : AppLanguage.Text("Item ID (optional)"), Text = record.ItemId ?? "" };
        int?[] ranks = ode ? record.GachaType == "1000" ? [2, 3, 4] : [3, 4, 5] : [null, 3, 4, 5];
        var rank = new ComboBox
        {
            Header = AppLanguage.Text("Rarity"),
            ItemsSource = ranks.Select(value => value.HasValue ? AppLanguage.Format($"{value} stars") : AppLanguage.Text("Unknown")).ToArray(),
            SelectedIndex = Array.IndexOf(ranks, record.RankType)
        };
        var time = new TextBox
        {
            Header = AppLanguage.Text("Record time (yyyy-MM-dd HH:mm:ss zzz)"),
            Text = record.Time.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Correct gacha record"),
            PrimaryButtonText = AppLanguage.Text("Continue"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = AppLanguage.Text("This updates one record and preserves its ID and account. ") +
                            AppLanguage.Text("The source is marked as user input and the previous record is retained."),
                        TextWrapping = TextWrapping.Wrap
                    },
                    name,
                    itemId,
                    rank,
                    time
                }
            }
        };
        AutomationProperties.SetAutomationId(dialog, "GachaRecordCorrectDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        if (!DateTimeOffset.TryParse(
            time.Text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out DateTimeOffset occurredAt))
        {
            ShowInlineValidation(AppLanguage.Text("The time format is invalid. No changes were saved."));
            return;
        }

        if (rank.SelectedIndex < 0 || ode && !GachaSystems.IsNumber(itemId.Text.Trim()))
        {
            ShowInlineValidation(AppLanguage.Text("Check the rarity and item ID. Ode records require a numeric item ID."));
            return;
        }
        int? rankValue = ranks[rank.SelectedIndex];
        GachaRecordOperationPlanResult planned = await recordOperations.PlanAsync(
            reference,
            GachaRecordOperationKind.Correct,
            new GachaCorrectionInput(name.Text, itemId.Text, rankValue, occurredAt));
        if (!planned.Succeeded || planned.Plan is null)
        {
            ReportFailure(
                NotificationTaskKeys.GachaRecordCorrect,
                "gacha.record.correct",
                AppLanguage.Text("Correction failed"),
                planned.FailureMessage ?? AppLanguage.Text("Could not preview the correction. No changes were saved."));
            return;
        }

        if (!await ConfirmRecordOperationAsync(planned.Plan, AppLanguage.Text("Save correction"), requireExplicit: false))
        {
            return;
        }

        await ExecuteRecordOperationAsync(
            planned.Plan,
            NotificationTaskKeys.GachaRecordCorrect,
            AppLanguage.Text("Correct record"));
    }

    private async Task DeleteRecordAsync(GachaReadOnlyRow row)
    {
        if (recordOperations is null || row.Reference is not GachaFactReference reference)
        {
            ReportFailure(
                NotificationTaskKeys.GachaRecordDelete,
                "gacha.record.delete",
                AppLanguage.Text("Deletion failed"),
                AppLanguage.Text("The selected record lacks a stable reference. Reload and try again."));
            return;
        }

        GachaRecordOperationPlanResult planned = await recordOperations.PlanAsync(
            reference,
            GachaRecordOperationKind.Delete);
        if (!planned.Succeeded || planned.Plan is null)
        {
            ReportFailure(
                NotificationTaskKeys.GachaRecordDelete,
                "gacha.record.delete",
                AppLanguage.Text("Deletion failed"),
                planned.FailureMessage ?? AppLanguage.Text("Could not preview deletion. No changes were saved."));
            return;
        }

        if (!await ConfirmRecordOperationAsync(
            planned.Plan,
            AppLanguage.Text("Delete record (undo available)"),
            requireExplicit: false))
        {
            return;
        }

        await ExecuteRecordOperationAsync(
            planned.Plan,
            NotificationTaskKeys.GachaRecordDelete,
            AppLanguage.Text("Delete record"));
    }

    private async Task IrreversibleDeleteRecordAsync(GachaReadOnlyRow row)
    {
        if (recordOperations is null || row.Reference is not GachaFactReference reference)
        {
            ReportFailure(
                NotificationTaskKeys.GachaRecordPurge,
                "gacha.record.purge",
                AppLanguage.Text("Permanent deletion failed"),
                AppLanguage.Text("The selected record lacks a stable reference. Reload and try again."));
            return;
        }

        GachaRecordOperationPlanResult planned = await recordOperations.PlanAsync(
            reference,
            GachaRecordOperationKind.IrreversibleDelete);
        if (!planned.Succeeded || planned.Plan is null)
        {
            ReportFailure(
                NotificationTaskKeys.GachaRecordPurge,
                "gacha.record.purge",
                AppLanguage.Text("Permanent deletion failed"),
                planned.FailureMessage ?? AppLanguage.Text("Could not preview permanent deletion. No changes were saved."));
            return;
        }

        if (!await ConfirmRecordOperationAsync(
            planned.Plan,
            AppLanguage.Text("Delete permanently"),
            requireExplicit: true))
        {
            return;
        }

        await ExecuteRecordOperationAsync(
            planned.Plan,
            NotificationTaskKeys.GachaRecordPurge,
            AppLanguage.Text("Permanently delete record"));
    }

    private async Task ExecuteRecordOperationAsync(
        GachaRecordOperationPlan plan,
        string taskKey,
        string operationTitle)
    {
        if (recordOperations is null) return;
        PublishProgress(taskKey, operationTitle, AppLanguage.Text("Saving changes in a single transaction…"));
        GachaRecordOperationOutcome outcome;
        try
        {
            outcome = await recordOperations.ExecuteAsync(plan);
        }
        catch (Exception exception)
        {
            ReportFailure(
                taskKey,
                taskKey,
                operationTitle + AppLanguage.Text(" failed"),
                AppLanguage.Text("The operation did not complete. No changes were saved."),
                exception);
            return;
        }

        if (outcome.RequiresUserConfirmation && outcome.CleanupPlan is not null)
        {
            if (!await ConfirmCleanupAsync(outcome.CleanupPlan, AppLanguage.Text("Clean up and continue")))
            {
                ClearProgress(taskKey);
                return;
            }

            outcome = await recordOperations.ExecuteAsync(
                plan,
                outcome.CleanupPlan.ConfirmationId);
        }

        if (!outcome.IsSuccess)
        {
            ReportFailure(
                taskKey,
                taskKey,
                operationTitle + AppLanguage.Text(" failed"),
                outcome.Message);
            return;
        }

        selectedRow = null;
        await PublishCommittedResultAsync(taskKey, operationTitle + AppLanguage.Text(" complete"), outcome.Message);
    }

    private async Task<bool> ConfirmRecordOperationAsync(
        GachaRecordOperationPlan plan,
        string primaryText,
        bool requireExplicit)
    {
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new TextBlock
        {
            Text = plan.Summary,
            TextWrapping = TextWrapping.Wrap,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        });
        content.Children.Add(new TextBlock
        {
            Text = plan.ImpactText,
            TextWrapping = TextWrapping.Wrap
        });
        CheckBox? acknowledgement = null;
        if (requireExplicit)
        {
            acknowledgement = new CheckBox
            {
                Content = AppLanguage.Text("I understand this permanently removes the record, recoverable snapshots and undo data.")
            };
            content.Children.Add(acknowledgement);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = plan.KindLabel,
            PrimaryButtonText = primaryText,
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            IsPrimaryButtonEnabled = !requireExplicit,
            Content = new ScrollViewer { MaxHeight = 420, Content = content }
        };
        if (acknowledgement is not null)
        {
            acknowledgement.Checked += (_, _) => dialog.IsPrimaryButtonEnabled = true;
            acknowledgement.Unchecked += (_, _) => dialog.IsPrimaryButtonEnabled = false;
        }

        AutomationProperties.SetAutomationId(dialog, "GachaRecordOperationDialog");
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async Task<GachaPortableImportTarget?> ChoosePortableTargetAsync(
        GachaReadOnlySnapshot snapshot,
        Guid archiveId)
    {
        string archiveLabel = snapshot.Archives.FirstOrDefault(archive => archive.Id == archiveId)?.Label
            ?? AppLanguage.Text("Current archive");
        var automatic = new RadioButton
        {
            GroupName = "PortableTarget",
            Content = AppLanguage.Text("Match by source name (recommended)"),
            IsChecked = true
        };
        AutomationProperties.SetAutomationId(automatic, "GachaPortableTargetAutomatic");
        var current = new RadioButton
        {
            GroupName = "PortableTarget",
            Content = AppLanguage.Format($"Import into the selected archive: {archiveLabel}")
        };
        AutomationProperties.SetAutomationId(current, "GachaPortableTargetCurrent");
        var create = new RadioButton
        {
            GroupName = "PortableTarget",
            Content = AppLanguage.Text("Create an archive using the source name")
        };
        AutomationProperties.SetAutomationId(create, "GachaPortableTargetNew");

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Select portable import target"),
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
                        Text = AppLanguage.Text("The confirmation shows your selected target. The version, index and package fingerprint stay fixed for this session. ") +
                            AppLanguage.Text("Generate a new preview if the target or local records change."),
                        TextWrapping = TextWrapping.Wrap
                    },
                    automatic,
                    current,
                    create
                }
            }
        };
        AutomationProperties.SetAutomationId(dialog, "GachaPortableTargetDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;

        if (current.IsChecked == true)
        {
            return GachaPortableImportTarget.CurrentArchive(archiveId);
        }

        return create.IsChecked == true
            ? GachaPortableImportTarget.NewArchive
            : GachaPortableImportTarget.Automatic;
    }

    private async Task<GachaPortableImportTarget?> ChoosePortableArchiveMappingAsync(
        GachaPortableImportSession session,
        GachaReadOnlySnapshot snapshot,
        Guid archiveId)
    {
        string archiveLabel = snapshot.Archives.FirstOrDefault(archive => archive.Id == archiveId)?.Label
            ?? AppLanguage.Text("Current archive");
        string candidates = session.Plan.Archive.Candidates.Count == 0
            ? AppLanguage.Text("No archives have an identical or similar name.")
            : string.Join(
                Environment.NewLine,
                session.Plan.Archive.Candidates.Take(8).Select(candidate =>
                    $"· {candidate.Name}" + (candidate.IsExactMatch ? AppLanguage.Text(" (exact match)") : AppLanguage.Text(" (similar name)"))));
        var current = new RadioButton
        {
            GroupName = "PortableMapping",
            Content = AppLanguage.Format($"Import into the selected archive: {archiveLabel}"),
            IsChecked = true
        };
        AutomationProperties.SetAutomationId(current, "GachaPortableTargetCurrent");
        var create = new RadioButton
        {
            GroupName = "PortableMapping",
            Content = AppLanguage.Text("Create an archive using the source name")
        };
        AutomationProperties.SetAutomationId(create, "GachaPortableTargetNew");

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Confirm archive mapping"),
            PrimaryButtonText = AppLanguage.Text("Rebuild the preview with this mapping"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            Content = new ScrollViewer
            {
                MaxHeight = 420,
                Content = new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = AppLanguage.Format($"Source archive: {session.Package.SourceArchive.Name}") +
                                Environment.NewLine + candidates,
                            TextWrapping = TextWrapping.Wrap
                        },
                        current,
                        create
                    }
                }
            }
        };
        AutomationProperties.SetAutomationId(dialog, "GachaPortableMappingDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;

        return create.IsChecked == true
            ? GachaPortableImportTarget.NewArchive
            : GachaPortableImportTarget.CurrentArchive(archiveId);
    }

    private async Task<ContentDialogResult> ShowPortablePreviewAsync(
        GachaPortableImportSession session)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Preview and confirm portable import"),
            PrimaryButtonText = AppLanguage.Text("Apply import"),
            SecondaryButtonText = AppLanguage.Text("Change target"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            Content = new ScrollViewer
            {
                MaxHeight = 500,
                Content = new TextBlock
                {
                    Text = session.ConfirmationText,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true
                }
            }
        };
        AutomationProperties.SetAutomationId(dialog, "GachaPortablePreviewDialog");
        return await dialog.ShowAsync();
    }

    private async Task<bool> ConfirmReintroductionAsync(
        IReadOnlyList<TombstoneReintroductionWarning> warnings)
    {
        string records = string.Join(
            Environment.NewLine,
            warnings.Take(10).Select(warning => AppLanguage.Format($"· Record {warning.Reference.ExternalRecordId}")));
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Restore permanently deleted records"),
            PrimaryButtonText = AppLanguage.Text("Restore deleted records"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock
            {
                Text = AppLanguage.Format($"This package contains {warnings.Count} records marked as permanently deleted in this archive. ") +
                    AppLanguage.Text("Confirm to restore them for this import. Cancel leaves the database unchanged.") +
                    Environment.NewLine + records,
                TextWrapping = TextWrapping.Wrap
            }
        };
        AutomationProperties.SetAutomationId(dialog, "GachaPortableReintroductionDialog");
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async Task<bool> ConfirmCleanupAsync(HistoryCleanupPlan plan, string primaryText)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Older undo data needs cleanup"),
            PrimaryButtonText = primaryText,
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock
            {
                Text = AppLanguage.Format($"Continuing requires clearing {plan.Candidates.Count} older undo entries ") +
                    AppLanguage.Format($"(about {plan.ReclaimableBytes} bytes). Revisions and current records are preserved."),
                TextWrapping = TextWrapping.Wrap
            }
        };
        AutomationProperties.SetAutomationId(dialog, "GachaCleanupDialog");
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async Task<StorageFile?> PickDataFileAsync(string extension)
    {
        if (filePicker is null) return null;
        return await filePicker.PickOpenFileAsync(extension);
    }

    private StackPanel CreateRecordOperationButtons(
        GachaReadOnlyRow row,
        ContentDialog detailDialog)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        panel.Children.Add(OperationButton(
            AppLanguage.Text("Correct"),
            "GachaRecordCorrect",
            NotificationTaskKeys.GachaRecordCorrect,
            AppLanguage.Text("Correct record"),
            () => CorrectRecordAsync(row)));
        panel.Children.Add(OperationButton(
            AppLanguage.Text("Delete"),
            "GachaRecordDelete",
            NotificationTaskKeys.GachaRecordDelete,
            AppLanguage.Text("Delete record"),
            () => DeleteRecordAsync(row)));
        panel.Children.Add(OperationButton(
            AppLanguage.Text("Delete permanently"),
            "GachaRecordIrreversibleDelete",
            NotificationTaskKeys.GachaRecordPurge,
            AppLanguage.Text("Permanently delete record"),
            () => IrreversibleDeleteRecordAsync(row)));
        return panel;

        Button OperationButton(
            string text,
            string automationId,
            string taskKey,
            string operationTitle,
            Func<Task> operation)
        {
            var button = new Button { Content = text };
            AutomationProperties.SetAutomationId(button, automationId);
            button.Click += async (_, _) =>
            {
                detailDialog.Hide();
                await Task.Yield();
                await RunDataOperationAsync(taskKey, operationTitle, operation);
            };
            return button;
        }
    }
}
