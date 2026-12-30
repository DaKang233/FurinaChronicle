// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.UI.Pages;

public partial class ArchiveHistoryPage
{
    private async void OnRefreshHistory(object? sender, EventArgs e)
    {
        ShowOperations();
        await ViewModel.ReloadAsync();
    }

    private async void OnManageUndoLimit(object? sender, EventArgs e)
    {
        if (actionRunning || ViewModel.IsBusy || ViewModel.SelectedArchive is not { } archive) return;
        var limit = new Entry { Text = ViewModel.UndoLimit.ToString(), Keyboard = Keyboard.Numeric, MaxLength = 4 };
        var error = new Label { Text = AppLanguage.Text("The undo limit must be a whole number from 0 to 1,000."), IsVisible = false };
        error.SetDynamicResource(StyleProperty, "MobileError");
        var panel = new VerticalStackLayout { Spacing = 8 };
        panel.Add(new Label { Text = archive.Name, FontAttributes = FontAttributes.Bold });
        panel.Add(new Label { Text = AppLanguage.Text("Set an undo limit from 0 to 1,000. Zero disables undo for future operations. Revision history is kept.") });
        panel.Add(limit);
        panel.Add(error);
        int value = 0;
        bool Validate()
        {
            error.IsVisible = !int.TryParse(limit.Text, out value) || value is < 0 or > 1000;
            return !error.IsVisible;
        }
        string save = AppLanguage.Text("Save undo limit");
        if (await MobileSheet.ShowAsync(this, AppLanguage.Text("Undo history"), panel, [save], validate: Validate) != save ||
            ViewModel.IsBusy || ViewModel.SelectedArchive?.Id != archive.Id) return;
        actionRunning = true;
        try { await ViewModel.SetUndoLimitAsync(value); }
        catch (Exception exception) { await ShowErrorAsync(exception); }
        finally { actionRunning = false; }
    }

    private async void OnOpenRevisions(object? sender, EventArgs e)
    {
        if (ViewModel.IsBusy || sender is not Button { CommandParameter: GachaOperationHistoryDisplayItem item }) return;
        ViewModel.SelectedOperation = item;
        Operations.IsVisible = false;
        RevisionPanel.IsVisible = true;
        await ViewModel.LoadSelectedOperationRevisionsAsync();
    }

    private void OnReturnToList(object? sender, EventArgs e) => ShowOperations();

    private void ShowOperations()
    {
        RevisionPanel.IsVisible = false;
        Operations.IsVisible = true;
    }

    protected override bool OnBackButtonPressed()
    {
        if (!RevisionPanel.IsVisible) return base.OnBackButtonPressed();
        ShowOperations();
        return true;
    }
}
