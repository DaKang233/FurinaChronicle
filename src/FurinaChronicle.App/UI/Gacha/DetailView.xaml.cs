// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Presentation;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.History;

namespace FurinaChronicle.App.UI.Gacha;

public partial class DetailView : ContentView
{
    private bool actionRunning;

    private GachaAnalysisViewModel ViewModel =>
        (GachaAnalysisViewModel)BindingContext;

    public DetailView()
    {
        if (OperatingSystem.IsAndroid())
            Content = new MobileGachaDetails(OnRecordClicked);
        else
            InitializeComponent();
    }

    private async void OnRecordClicked(object? sender, EventArgs e)
    {
        if (actionRunning || ViewModel.IsBusy ||
            sender is not Button { CommandParameter: GachaRecordAnalysisDisplayItem selected }) return;

        string correct = AppLanguage.Text("Correct");
        string delete = AppLanguage.Text("Delete (undo available)");
        string purge = AppLanguage.Text("Delete permanently");
        GachaRecord record = selected.Record;
        var info = new VerticalStackLayout { Spacing = 6 };
        info.Add(new Label { Text = $"{selected.Rank} · {selected.Pool}" });
        info.Add(new Label { Text = $"{selected.Account}\n{selected.Time}" });
        info.Add(new Label
        {
            FontSize = 13,
            Text = DataOriginLabels.Format(record.Provenance.Origin, forGacha: true) + "\n" +
                AppLanguage.Format($"Record ID: {record.SourceRecordId}\nItem ID: {record.ItemId ?? AppLanguage.Text("Unknown")}\nItem type: {selected.ItemType}")
        });
        string? action = await MobileSheet.ShowAsync(this, selected.Name, info, [correct, delete, purge], purge);
        if (action is null || BindingContext is not GachaAnalysisViewModel model ||
            model.IsBusy || !model.DetailRecords.Any(row => ReferenceEquals(row, selected))) return;
        model.SelectedDetailRecord = selected;
        if (action == correct) OnCorrectRecordClicked(sender, e);
        else if (action == delete) OnDeleteRecordClicked(sender, e);
        else if (action == purge) OnPurgeRecordClicked(sender, e);
    }

    private async void OnCorrectRecordClicked(object? sender, EventArgs e)
    {
        if (!TryBeginAction(out GachaRecordAnalysisDisplayItem selected))
        {
            return;
        }
        try
        {
            string? name = await Shell.Current.DisplayPromptAsync(
                AppLanguage.Text("Correct gacha record"),
                AppLanguage.Text("Item name, or leave blank if unknown"),
                AppLanguage.Text("Next"),
                AppLanguage.Text("Cancel"),
                initialValue: selected.Record.ItemName ?? string.Empty);
            if (name is null)
            {
                return;
            }
            bool ode = selected.Record.System == GachaSystem.Ode;
            string? itemId = await Shell.Current.DisplayPromptAsync(
                AppLanguage.Text("Correct gacha record"),
                ode ? AppLanguage.Text("Ode item ID (required)") : AppLanguage.Text("Item ID, or leave blank if unknown"),
                AppLanguage.Text("Next"),
                AppLanguage.Text("Cancel"),
                initialValue: selected.Record.ItemId ?? string.Empty);
            if (itemId is null)
            {
                return;
            }
            if (ode && !GachaSystems.IsNumber(itemId.Trim()))
                throw new InvalidOperationException(AppLanguage.Text("The Ode item ID must be numeric."));
            string rankHint = !ode ? AppLanguage.Text("Enter a rarity of 3 to 5, or leave blank if unknown.") :
                selected.Record.GachaType == "1000" ? AppLanguage.Text("Enter a Standard Ode rarity of 2 to 4.") : AppLanguage.Text("Enter an Event Ode rarity of 3 to 5.");
            string? rankText = await Shell.Current.DisplayPromptAsync(
                AppLanguage.Text("Correct gacha record"),
                rankHint,
                AppLanguage.Text("Next"),
                AppLanguage.Text("Cancel"),
                keyboard: Keyboard.Numeric,
                initialValue: selected.Record.RankType?.ToString() ?? string.Empty);
            if (rankText is null)
            {
                return;
            }
            int? rank = string.IsNullOrWhiteSpace(rankText)
                ? null
                : int.TryParse(rankText, out int parsedRank) ? parsedRank : throw new InvalidOperationException(rankHint);
            if (!GachaSystems.ValidRank(selected.Record.GachaType, rank))
                throw new InvalidOperationException(rankHint);
            string? timeText = await Shell.Current.DisplayPromptAsync(
                AppLanguage.Text("Correct gacha record"),
                AppLanguage.Text("Event time with an offset, for example 2026-10-08T12:00:00+08:00"),
                AppLanguage.Text("Save"),
                AppLanguage.Text("Cancel"),
                initialValue: selected.Record.Time.ToString("O"));
            if (timeText is null)
            {
                return;
            }
            if (!GachaCorrectionTime.TryParse(timeText, out DateTimeOffset occurredAt))
            {
                throw new InvalidOperationException(
                    AppLanguage.Text("Enter a valid event time with its offset."));
            }
            bool confirmed = await Shell.Current.DisplayAlertAsync(
                AppLanguage.Text("Confirm manual correction"),
                AppLanguage.Text("The corrected record will be marked as a manual entry. The original record and source remain in revision history."),
                AppLanguage.Text("Save"),
                AppLanguage.Text("Cancel"));
            if (!confirmed)
            {
                return;
            }

            var operationId = FurinaChronicle.Core.History.OperationId.New();
            await ExecuteWithCapacityConfirmationAsync(
                confirmation => ViewModel.CorrectSelectedRecordAsync(
                    operationId,
                    name,
                    itemId,
                    rank,
                    occurredAt,
                    confirmation));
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

    private async void OnDeleteRecordClicked(object? sender, EventArgs e)
    {
        if (!TryBeginAction(out GachaRecordAnalysisDisplayItem selected))
        {
            return;
        }
        try
        {
            bool confirmed = await Shell.Current.DisplayAlertAsync(
                AppLanguage.Text("Delete gacha record"),
                AppLanguage.Format($"Delete {selected.Name} (record {selected.Record.SourceRecordId})? You can undo while undo data is available and the record stays unchanged. A future refresh may collect it again."),
                AppLanguage.Text("Delete"),
                AppLanguage.Text("Cancel"));
            if (!confirmed)
            {
                return;
            }
            var operationId = FurinaChronicle.Core.History.OperationId.New();
            await ExecuteWithCapacityConfirmationAsync(
                confirmation => ViewModel.DeleteSelectedRecordAsync(
                    operationId,
                    confirmation));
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

    private async void OnPurgeRecordClicked(object? sender, EventArgs e)
    {
        if (!TryBeginAction(out GachaRecordAnalysisDisplayItem selected))
        {
            return;
        }
        try
        {
            bool confirmed = await Shell.Current.DisplayAlertAsync(
                AppLanguage.Text("Permanently delete gacha record"),
                AppLanguage.Format($"Permanently delete {selected.Name} (record {selected.Record.SourceRecordId}) and its local revision history? This cannot be undone. Automatic refresh will skip the deleted record. Exports, other archives and devices, and cloud backups are kept."),
                AppLanguage.Text("Delete permanently"),
                AppLanguage.Text("Cancel"));
            if (!confirmed)
            {
                return;
            }
            GachaAtomicChangeResult result =
                await ViewModel.IrreversiblyDeleteSelectedRecordAsync(
                    FurinaChronicle.Core.History.OperationId.New());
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

    private bool TryBeginAction(
        out GachaRecordAnalysisDisplayItem selected)
    {
        selected = ViewModel.SelectedDetailRecord!;
        if (actionRunning)
        {
            return false;
        }
        if (ViewModel.SelectedDetailRecord is null)
        {
            _ = Shell.Current.DisplayAlertAsync(
                AppLanguage.Text("Select a record first"),
                AppLanguage.Text("Select a gacha record in Details."),
                AppLanguage.Text("OK"));
            return false;
        }
        actionRunning = true;
        return true;
    }

    private async Task ExecuteWithCapacityConfirmationAsync(
        Func<Guid?, Task<GachaAtomicChangeResult>> execute)
    {
        GachaAtomicChangeResult result = await execute(null);
        if (result.Status ==
                FurinaChronicle.Core.History.ChangeExecutionStatus.NeedsConfirmation &&
            result.CleanupPlan is not null)
        {
            HistoryCleanupPlan plan = result.CleanupPlan;
            bool confirmed = await Shell.Current.DisplayAlertAsync(
                AppLanguage.Text("Remove older undo entries"),
                AppLanguage.Format($"Not enough space to save. Continuing removes {plan.Candidates.Count} older undo entries (about {plan.ReclaimableBytes} bytes). Revision history is kept."),
                AppLanguage.Text("Clean up and continue"),
                AppLanguage.Text("Cancel"));
            if (!confirmed)
            {
                return;
            }
            result = await execute(plan.ConfirmationId);
        }
        await ShowResultAsync(result);
    }

    private static Task ShowErrorAsync(Exception exception) =>
        Shell.Current.DisplayAlertAsync(AppLanguage.Text("Operation failed"), exception.Message, AppLanguage.Text("OK"));

    private Task ShowResultAsync(GachaAtomicChangeResult result)
    {
        string message = result.Status switch
        {
            FurinaChronicle.Core.History.ChangeExecutionStatus.Applied =>
                AppLanguage.Format($"Operation applied to {result.AffectedRecordCount} records."),
            FurinaChronicle.Core.History.ChangeExecutionStatus.AlreadyCommitted =>
                AppLanguage.Text("This operation has already been applied."),
            FurinaChronicle.Core.History.ChangeExecutionStatus.NoOp =>
                AppLanguage.Text("No changes to save."),
            FurinaChronicle.Core.History.ChangeExecutionStatus.Conflict =>
                result.ConflictReason ?? AppLanguage.Text("The current records have changed. Reload and try again."),
            FurinaChronicle.Core.History.ChangeExecutionStatus.Suppressed =>
                result.ConflictReason ?? AppLanguage.Text("This record was marked as permanently deleted."),
            _ => result.ConflictReason ?? result.Status.ToString()
        };
        if (result.Status is FurinaChronicle.Core.History.ChangeExecutionStatus.Applied or
                FurinaChronicle.Core.History.ChangeExecutionStatus.AlreadyCommitted &&
            ViewModel.ErrorMessage is string refreshWarning)
        {
            message += Environment.NewLine + refreshWarning;
        }
        return Shell.Current.DisplayAlertAsync(AppLanguage.Text("Operation results"), message, AppLanguage.Text("OK"));
    }
}
