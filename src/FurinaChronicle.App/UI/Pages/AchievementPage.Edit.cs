// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Achievements;

namespace FurinaChronicle.App.UI.Pages;

public partial class AchievementPage
{
    private async void OnEditClicked(object? sender, EventArgs e)
    {
        if (busy || !active || sender is not Button { BindingContext: AchievementRow row }) return;
        await RunAsync("正在编辑成就…", "保存未完成，请重新载入后核对。", async () =>
        {
            var editor = new AchievementEditor(state, row);
            await Navigation.PushModalAsync(editor);
            if (await editor.Result is not { } plan) return null;
            StatusLabel.Text = "正在保存手动记录…";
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
            Title = "编辑成就";
            SafeAreaEdges = Microsoft.Maui.SafeAreaEdges.All;
            var status = new Picker
            {
                AutomationId = "AchievementEditStatus",
                ItemsSource = AchievementOptions.EditLabels,
                SelectedIndex = row.EditIndex
            };
            var current = new Entry
            {
                AutomationId = "AchievementEditCurrent", Text = row.EditCurrent,
                Keyboard = Keyboard.Numeric, Placeholder = "输入当前进度"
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
                    ? "完成时间（UTC+8），留空表示未知。"
                    : "保存为未完成时会清除完成时间。";
            }
            status.SelectedIndexChanged += (_, _) => ShowTime();
            ShowTime();

            var message = new Label { AutomationId = "AchievementEditMessage", IsVisible = false };
            var save = new Button { AutomationId = "AchievementEditSave", Text = "保存手动记录" };
            var cancel = new Button { AutomationId = "AchievementEditCancel", Text = "取消" };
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
                    message.Text = "记录未变化，原有来源保持不变。";
                }
                catch (Exception error) when (error is InvalidDataException or InvalidOperationException)
                {
                    message.Text = error.Message;
                }
                message.IsVisible = true;
            };

            string original = string.Join(" · ", new[] { row.StatusText, row.ProgressText, row.TimeText, row.SourceText }
                .Where(text => !string.IsNullOrWhiteSpace(text)));
            Content = new ScrollView
            {
                Content = new VerticalStackLayout
                {
                    Padding = 20, Spacing = 10,
                    Children =
                    {
                        new Label { Text = Title, FontSize = 24, FontAttributes = FontAttributes.Bold },
                        new Label { Text = state.EditTarget, AutomationId = "AchievementEditTarget" },
                        new Label { Text = $"{row.Name} · ID {row.Id}", FontSize = 18, FontAttributes = FontAttributes.Bold },
                        new Label { Text = row.Description, FontSize = 13, Opacity = 0.8 },
                        new Border
                        {
                            Padding = 12,
                            Content = new Label { Text = $"原记录\n{original}", AutomationId = "AchievementEditOriginal" }
                        },
                        new Label { Text = "完成状态" }, status,
                        new Label { Text = "当前进度" }, current,
                        timeHint, completedAt, message, save, cancel
                    }
                }
            };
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
