// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.History;

namespace FurinaChronicle.App.UI.Pages;

public partial class ArchiveHistoryPage : ContentPage
{
    private bool actionRunning;

    private ArchiveHistoryPageViewModel ViewModel =>
        (ArchiveHistoryPageViewModel)BindingContext;

    public ArchiveHistoryPage(
        ArchiveHistoryPageViewModel viewModel,
        UserPageViewModel userPageViewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
#if ANDROID
        Avatar.BindingContext = userPageViewModel;
#else
        if (Shell.GetTitleView(this) is UI.Controls.PassportAvatarButton avatar)
        {
            avatar.BindingContext = userPageViewModel;
        }
#endif
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
#if ANDROID
        ShowOperations();
#endif
        await ViewModel.InitializeAsync();
    }

    private async void OnArchiveSelectionChanged(object? sender, EventArgs e)
    {
        if (sender is Picker picker)
        {
            await ViewModel.SelectArchiveAsync(
                picker.SelectedItem as PlayerArchive);
        }
    }

    private async void OnUndoLatestClicked(object? sender, EventArgs e)
    {
        if (actionRunning)
        {
            return;
        }

        actionRunning = true;
        try
        {
            GachaOperationHistoryDisplayItem? candidate =
                ViewModel.GetLatestUndoCandidate();
            if (candidate is null)
            {
                await DisplayAlertAsync(
                    AppLanguage.Text("No operation to undo"),
                    AppLanguage.Text("This archive has no operations eligible for undo."),
                    AppLanguage.Text("OK"));
                return;
            }

            string scope = candidate.Item.ArchiveIds.Count > 1
                ? AppLanguage.Format($"Undo will apply to all {candidate.Item.ArchiveIds.Count} archives involved in this operation.")
                : AppLanguage.Text("This operation affects the current archive.");
            bool confirmed = await DisplayAlertAsync(
                AppLanguage.Text("Undo the latest eligible operation"),
                AppLanguage.Format($"Undo {candidate.Operation} · {candidate.Summary}\n{scope}\nThe operation fails without writing if any record has changed."),
                AppLanguage.Text("Undo"),
                AppLanguage.Text("Cancel"));
            if (!confirmed)
            {
                return;
            }

            ArchiveOperationResult result = await ViewModel.UndoLatestAsync(
                OperationId.New());
            await ShowResultAsync(result);
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(exception);
        }
        finally
        {
            actionRunning = false;
        }
    }

    private async void OnSetUndoLimitClicked(object? sender, EventArgs e)
    {
        if (actionRunning)
        {
            return;
        }

        actionRunning = true;
        try
        {
            await ViewModel.SetUndoLimitAsync(ViewModel.UndoLimit);
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(exception);
        }
        finally
        {
            actionRunning = false;
        }
    }

    private async void OnLoadRevisionsClicked(object? sender, EventArgs e)
    {
        try
        {
            await ViewModel.LoadSelectedOperationRevisionsAsync();
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(exception);
        }
    }

    private static Task ShowErrorAsync(Exception exception) =>
        Shell.Current.DisplayAlertAsync(AppLanguage.Text("Operation failed"), exception.Message, AppLanguage.Text("OK"));

    private static Task ShowResultAsync(ArchiveOperationResult result)
    {
        string message = result.Status switch
        {
            ChangeExecutionStatus.Applied =>
                AppLanguage.Format($"Operation applied to {result.AffectedRecordCount} records."),
            ChangeExecutionStatus.AlreadyCommitted =>
                AppLanguage.Text("This operation was already committed. No duplicate changes were made."),
            ChangeExecutionStatus.NoOp =>
                AppLanguage.Text("No changes to save."),
            ChangeExecutionStatus.Conflict =>
                result.ConflictReason ?? AppLanguage.Text("The current records have changed. Reload and try again."),
            ChangeExecutionStatus.Suppressed =>
                result.ConflictReason ?? AppLanguage.Text("This record was marked as permanently deleted."),
            _ => result.ConflictReason ?? result.Status.ToString()
        };
        return Shell.Current.DisplayAlertAsync(AppLanguage.Text("Operation results"), message, AppLanguage.Text("OK"));
    }
}
