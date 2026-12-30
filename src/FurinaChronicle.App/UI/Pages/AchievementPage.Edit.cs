// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Achievements;

namespace FurinaChronicle.App.UI.Pages;

public partial class AchievementPage
{
    private async void OnEditClicked(object? sender, EventArgs e)
    {
        if (busy || !active || sender is not Button { BindingContext: AchievementRow row }) return;
        await RunAsync(AppLanguage.Text("Editing achievement…"), AppLanguage.Text("Save did not complete. Reload to check the record."), async () =>
        {
            var editor = new AchievementEditor(state, row);
            await Navigation.PushModalAsync(editor);
            if (await editor.Result is not { } plan) return null;
            StatusLabel.Text = AppLanguage.Text("Saving manual record…");
            try { return await state.ApplyAsync(plan); }
            catch (InvalidOperationException error) { return error.Message; }
        });
    }

    private sealed class AchievementEditor : ContentPage
    {
        private readonly TaskCompletionSource<AchievementPlan?> result =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private AchievementPlan? confirmed;
        private bool closing;

        public Task<AchievementPlan?> Result => result.Task;

        public AchievementEditor(AchievementState state, AchievementRow row)
        {
            Title = AppLanguage.Text("Edit achievement");
            SafeAreaEdges = Microsoft.Maui.SafeAreaEdges.All;
            var status = new MobilePicker
            {
                AutomationId = "AchievementEditStatus",
                ItemsSource = AchievementOptions.EditLabels,
                SelectedIndex = row.EditIndex
            };
            var current = new Entry
            {
                AutomationId = "AchievementEditCurrent", Text = row.EditCurrent,
                Keyboard = Keyboard.Numeric, Placeholder = AppLanguage.Text("Enter current progress")
            };
            var completedAt = new Entry
            {
                AutomationId = "AchievementEditTime", Text = row.EditTime,
                Placeholder = "yyyy-MM-dd HH:mm:ss", IsTextPredictionEnabled = false
            };
            var timeHint = new Label { FontSize = 12, Opacity = 0.8 };
            void ShowTime()
            {
                completedAt.IsVisible = AchievementOptions.CanEditTime(status.SelectedIndex);
                timeHint.Text = completedAt.IsVisible
                    ? AppLanguage.Text("Completion time (UTC+8). Leave blank if unknown.")
                    : AppLanguage.Text("Saving an unfinished achievement clears its completion time.");
            }
            status.SelectedIndexChanged += (_, _) => ShowTime();
            ShowTime();

            var message = new Label { AutomationId = "AchievementEditMessage", IsVisible = false };
            var save = new Button { AutomationId = "AchievementEditSave", Text = AppLanguage.Text("Save manual record") };
            var cancel = new Button { AutomationId = "AchievementEditCancel", Text = AppLanguage.Text("Cancel") };
            cancel.Clicked += async (_, _) => await FinishAsync(null);
            save.Clicked += async (_, _) =>
            {
                try
                {
                    var plan = state.PreviewEdit(row, AchievementOptions.EditStatusAt(status.SelectedIndex), current.Text ?? "",
                        completedAt.IsVisible ? completedAt.Text ?? "" : "");
                    if (plan.CanApply)
                    {
                        await FinishAsync(plan);
                        return;
                    }
                    message.Text = AppLanguage.Text("The record and its source are unchanged.");
                }
                catch (Exception error) when (error is InvalidDataException or InvalidOperationException)
                {
                    message.Text = error.Message;
                }
                message.IsVisible = true;
            };

            string original = string.Join(" · ", new[] { row.StatusText, row.ProgressText, row.TimeText, row.SourceText }
                .Where(text => !string.IsNullOrWhiteSpace(text)));
            SetDynamicResource(StyleProperty, "MobileModal");
            var body = new VerticalStackLayout { Padding = 16, Spacing = 14, MaximumWidthRequest = 620 };
            body.Add(new Label { Text = Title, FontSize = 22, FontAttributes = FontAttributes.Bold });
            body.Add(new Label { Text = state.EditTarget, AutomationId = "AchievementEditTarget" });
            var summary = new VerticalStackLayout { Spacing = 8 };
            summary.Add(new Label { Text = $"{row.Name} · ID {row.Id}", FontSize = 18, FontAttributes = FontAttributes.Bold });
            summary.Add(new Label { Text = row.Description, FontSize = 14 });
            summary.Add(new Label { Text = AppLanguage.Format($"Previous record\n{original}"), AutomationId = "AchievementEditOriginal" });
            body.Add(EditorCard(summary));
            var form = new VerticalStackLayout { Spacing = 7 };
            form.Add(new Label { Text = AppLanguage.Text("Completion status"), FontAttributes = FontAttributes.Bold });
            form.Add(status);
            form.Add(new Label { Text = AppLanguage.Text("Current progress"), FontAttributes = FontAttributes.Bold });
            form.Add(current);
            form.Add(timeHint);
            form.Add(completedAt);
            body.Add(EditorCard(form));
            message.SetDynamicResource(StyleProperty, "MobileError");
            save.SetDynamicResource(StyleProperty, "MobileButton");
            cancel.SetDynamicResource(StyleProperty, "MobileQuiet");
            body.Add(message);
            body.Add(save);
            body.Add(cancel);
            var scroll = new ScrollView { Content = body };
            scroll.SetDynamicResource(StyleProperty, "MobileModalBody");
            Content = scroll;
        }

        private static Border EditorCard(View content)
        {
            var card = new Border { Content = content };
            card.SetDynamicResource(StyleProperty, "MobileCard");
            return card;
        }

        private async Task FinishAsync(AchievementPlan? plan)
        {
            if (closing) return;
            closing = true;
            confirmed = plan;
            await Navigation.PopModalAsync();
        }

        protected override void OnDisappearing()
        {
            base.OnDisappearing();
            // Android's system back gesture also closes the modal, without confirming a save.
            result.TrySetResult(confirmed);
        }
    }
}
