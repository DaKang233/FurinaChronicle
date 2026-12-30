// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Core.History;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Services.History;

namespace FurinaChronicle.App.UI.Pages;

public partial class ArchiveTransferPage
{
    private async void OnRetryPreviewClicked(object? sender, EventArgs e)
    {
        if (!ViewModel.TryBeginOperation(AppLanguage.Text("Checking the destination and regenerating the preview…")))
        {
            return;
        }
        try
        {
            await ViewModel.SetApplyPortableSettingsAsync(
                ViewModel.ApplyPortableSettings);
            if (!await ResolveMappingsAsync())
            {
                ViewModel.CompleteOperation(
                    "已取消映射选择；数据库未改变。");
                return;
            }
            ViewModel.CompleteOperation(
                ViewModel.CurrentPlan?.CanApply == true
                    ? AppLanguage.Text("The updated preview is ready for confirmation.")
                    : AppLanguage.Text("The updated preview still contains issues to resolve."));
        }
        catch (Exception exception)
        {
            ViewModel.CompleteOperation(
                AppLanguage.Text("Could not regenerate the preview."),
                exception.Message);
        }
    }

    private async void OnApplyPortableSettingsToggled(
        object? sender,
        ToggledEventArgs e)
    {
        if (changingSettings || !ViewModel.HasPlan || ViewModel.IsBusy)
        {
            return;
        }
        changingSettings = true;
        ViewModel.TryBeginOperation(AppLanguage.Text("Updating the preview for the selected settings…"));
        try
        {
            await ViewModel.SetApplyPortableSettingsAsync(e.Value);
            ViewModel.CompleteOperation(
                AppLanguage.Text("Settings preview updated."));
        }
        catch (Exception exception)
        {
            ViewModel.CompleteOperation(
                AppLanguage.Text("Could not update the settings preview."),
                exception.Message);
        }
        finally
        {
            changingSettings = false;
        }
    }

    private async void OnApplyRestoreClicked(object? sender, EventArgs e)
    {
        ArchiveRestorePlan? plan = ViewModel.CurrentPlan;
        if (plan is null || ViewModel.IsBusy)
        {
            return;
        }

        ArchiveRestoreConfirmationRequirement[] pending =
            plan.Confirmations.Where(item => !item.Satisfied).ToArray();
        if (pending.Length > 0)
        {
            string warnings = string.Join(
                Environment.NewLine,
                pending.Select(item => $"• {AppLanguage.Text(item.Message)}"));
            string removals = ArchiveDomainPresentation.DescribeRemovals(plan);
            if (removals.Length > 0) warnings += Environment.NewLine + removals;
            bool confirmed = await DisplayAlertAsync(
                plan.Mode == ArchiveRestoreMode.Replace
                    ? AppLanguage.Text("Confirm data replacement")
                    : AppLanguage.Text("Confirm archive merge"),
                warnings + Environment.NewLine +
                AppLanguage.Text("This confirmation applies to the current preview and versions. Preview again if the destination changes."),
                AppLanguage.Text("Accept and continue"),
                AppLanguage.Text("Cancel"));
            if (!confirmed)
            {
                ViewModel.CompleteOperation(
                    AppLanguage.Text("Restore canceled during confirmation."));
                return;
            }
            await ViewModel.AcceptPendingConfirmationsAsync();
            plan = ViewModel.CurrentPlan;
        }

        if (plan?.CanApply != true)
        {
            await DisplayAlertAsync(
                AppLanguage.Text("Could not restore"),
                AppLanguage.Text("Resolve the pending mappings, conflicts, and confirmations in the preview."),
                AppLanguage.Text("OK"));
            return;
        }

        if (!ViewModel.TryBeginOperation(
            AppLanguage.Text("Restoring all selected data in a single transaction…")))
        {
            return;
        }

        try
        {
            ArchiveRestoreApplyResult result =
                await ViewModel.ApplyRestoreAsync();
            if (result.Status == ChangeExecutionStatus.NeedsConfirmation &&
                result.CleanupPlan is HistoryCleanupPlan cleanup)
            {
                bool allowCleanup = await DisplayAlertAsync(
                    AppLanguage.Text("Not enough space for undo history"),
                    AppLanguage.Format($"This operation needs {cleanup.RequiredBytes} bytes. ") +
                    AppLanguage.Format($"Available {cleanup.AvailableBytes} bytes. ") +
                    AppLanguage.Format($"Cleanup can recover {cleanup.ReclaimableBytes} bytes.") +
                    Environment.NewLine +
                    AppLanguage.Text("Only the listed older undo entries will be removed. Current records are kept."),
                    AppLanguage.Text("Allow cleanup and retry"),
                    AppLanguage.Text("Cancel"));
                if (!allowCleanup)
                {
                    ViewModel.CompleteOperation(
                        AppLanguage.Text("Cleanup declined. The restore was canceled."));
                    return;
                }
                result = await ViewModel.ApplyRestoreAsync(
                    cleanup.ConfirmationId);
            }

            string resultText =
                ArchiveTransferPageViewModel.FormatApplyResult(result);
            if (result.Status is ChangeExecutionStatus.Applied or
                ChangeExecutionStatus.NoOp or
                ChangeExecutionStatus.AlreadyCommitted)
            {
                try
                {
                    await ViewModel.RefreshAfterRestoreAsync();
                    ViewModel.CompleteOperation(resultText);
                }
                catch (Exception refreshException)
                {
                    ViewModel.CompleteOperation(
                        resultText +
                        AppLanguage.Text(" Data saved. Reopen the affected pages to refresh them."),
                        refreshException.Message);
                }
                await ViewModel.ReleaseRestoreSessionAsync();
                await DisplayAlertAsync(AppLanguage.Text("Restore result"), resultText, AppLanguage.Text("OK"));
                return;
            }

            ViewModel.CompleteOperation(
                AppLanguage.Text("Restore did not complete."),
                resultText);
            await DisplayAlertAsync(AppLanguage.Text("Restore did not complete"), resultText, AppLanguage.Text("OK"));
        }
        catch (Exception exception)
        {
            ViewModel.CompleteOperation(
                AppLanguage.Text("No receipt was found. Retry with the same preview or reopen the affected pages to check the records."),
                exception.Message);
            await DisplayAlertAsync(
                AppLanguage.Text("Unknown restore result"),
                AppLanguage.Text("The restore did not respond and no receipt could be found.") +
                Environment.NewLine + exception.Message,
                AppLanguage.Text("OK"));
        }
    }

    private async void OnCancelRestoreClicked(object? sender, EventArgs e)
    {
        if (ViewModel.IsBusy)
        {
            return;
        }
        await ViewModel.ReleaseRestoreSessionAsync();
        ViewModel.CompleteOperation(
            AppLanguage.Text("The preview session was closed."));
    }

    private async void OnOpenGachaExportsClicked(object? sender, EventArgs e)
    {
        if (Shell.Current is AppShell shell)
        {
            await shell.ShowGachaPageAsync();
        }
    }
}
