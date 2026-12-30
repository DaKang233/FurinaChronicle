// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.UI.Pages;

public partial class AchievementPage
{
    private async void OnRecordClicked(object? sender, EventArgs e)
    {
        if (!active || busy || sender is not Button { BindingContext: AchievementRow row }) return;
        var body = new VerticalStackLayout { Spacing = 8 };
        body.Add(new Label { Text = $"{row.SeriesName}  ·  ID {row.Id}", FontSize = 13 });
        body.Add(new Label { Text = row.Description });
        body.Add(new Label { Text = $"{row.StatusText}  ·  {row.ProgressText}", FontAttributes = FontAttributes.Bold });
        if (!string.IsNullOrWhiteSpace(row.TimeText)) body.Add(new Label { Text = row.TimeText });
        body.Add(new Label { Text = row.SourceText, FontSize = 13 });
        string history = AppLanguage.Text("History");
        string edit = AppLanguage.Text("Edit");
        string? action = await MobileSheet.ShowAsync(this, row.Name, body, row.IsRecorded ? [history, edit] : [edit]);
        if (sender is not Button current || !ReferenceEquals(current.BindingContext, row)) return;
        if (action == history) OnHistoryClicked(current, e);
        else if (action == edit) OnEditClicked(current, e);
    }
}
