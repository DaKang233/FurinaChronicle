// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.UI.Pages;

public partial class AchievementPage
{
    private async void OnHistoryClicked(object? sender, EventArgs e)
    {
        if (busy || !active || sender is not Button { BindingContext: AchievementRow row } || !row.IsRecorded) return;
        busy = true;
        bool retry = RetryButton.IsVisible;
        string previousStatus = StatusLabel.Text ?? string.Empty;
        string? message = null;
        SelectorPanel.IsEnabled = false;
        RetryButton.IsVisible = false;
        Busy.IsVisible = Busy.IsRunning = true;
        StatusLabel.Text = AppLanguage.Text("Reading local correction history…");
        try
        {
            IReadOnlyList<AchievementHistoryEntry> entries;
            try
            {
                entries = await state.ReadHistoryAsync(row);
            }
            catch (InvalidDataException error)
            {
                message = error.Message;
                return;
            }
            catch (InvalidOperationException error)
            {
                message = error.Message;
                return;
            }
            catch (Exception)
            {
                message = AppLanguage.Text("Could not read local correction history. Try again.");
                return;
            }
            // Do not open a page for an account that is no longer the active target.
            if (!active) return;
            await Navigation.PushModalAsync(new AchievementHistoryPage(state.EditTarget, row, entries));
        }
        catch (Exception)
        {
            // A failed presentation must not leave the list busy or crash the page.
            message = AppLanguage.Text("Could not read local correction history. Try again.");
        }
        finally
        {
            busy = false;
            Busy.IsRunning = Busy.IsVisible = false;
            SelectorPanel.IsEnabled = true;
            RetryButton.IsVisible = retry;
            StatusLabel.Text = message ?? previousStatus;
        }
    }

    private sealed class AchievementHistoryPage : ContentPage
    {
        private bool closing;

        public AchievementHistoryPage(string target, AchievementRow row, IReadOnlyList<AchievementHistoryEntry> entries)
        {
            Title = AppLanguage.Text("Local correction history");
            SafeAreaEdges = Microsoft.Maui.SafeAreaEdges.All;
            SetDynamicResource(StyleProperty, "MobileModal");
            var content = new VerticalStackLayout { Padding = 16, Spacing = 14, MaximumWidthRequest = 640 };
            content.Add(new Label
            {
                Text = AppLanguage.Format($"Correction history · {row.Name}"),
                FontSize = 24,
                FontAttributes = FontAttributes.Bold,
                AutomationId = "AchievementHistoryTitle"
            });
            content.Add(new Label { Text = target, AutomationId = "AchievementHistoryTarget" });
            content.Add(new Label
            {
                Text = AppLanguage.Text("Local correction history is stored only on this device and is cleared when the current achievement record is replaced or deleted. Times are shown in UTC+8."),
                FontSize = 12,
                Opacity = 0.8,
                AutomationId = "AchievementHistoryNotice"
            });
            if (entries.Count == 0)
            {
                content.Add(new Label
                {
                    Text = AppLanguage.Text("No local corrections for this achievement."),
                    AutomationId = "AchievementHistoryEmpty"
                });
            }
            else
            {
                for (int index = 0; index < entries.Count; index++)
                    content.Add(EntryCard(entries[index], index));
            }
            var close = new Button { Text = AppLanguage.Text("Close"), AutomationId = "AchievementHistoryClose" };
            close.Clicked += async (_, _) =>
            {
                if (closing) return;
                closing = true;
                await Navigation.PopModalAsync();
            };
            close.SetDynamicResource(StyleProperty, "MobileTonal");
            content.Add(close);
            var scroll = new ScrollView { Content = content };
            scroll.SetDynamicResource(StyleProperty, "MobileModalBody");
            Content = scroll;
        }

        private static Border EntryCard(AchievementHistoryEntry entry, int index)
        {
            string id = $"AchievementHistoryEntry{index}";
            var header = new Grid
            {
                ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
                ColumnSpacing = 8
            };
            header.Add(new Label
            {
                Text = entry.ActionText,
                FontSize = 15,
                FontAttributes = FontAttributes.Bold,
                VerticalTextAlignment = TextAlignment.Center,
                AutomationId = id + "Action"
            });
            var time = Caption(entry.TimeText, id + "Time");
            time.HorizontalTextAlignment = TextAlignment.End;
            time.VerticalTextAlignment = TextAlignment.Center;
            header.Add(time, 1, 0);

            var stack = new VerticalStackLayout { Spacing = 4 };
            stack.Add(header);
            stack.Add(StateSection(AppLanguage.Text("Before"), entry.BeforeStatusText, entry.BeforeProgressText,
                entry.BeforeTimeText, entry.BeforeSourceText, id + "Before"));
            stack.Add(Divider());
            stack.Add(StateSection(AppLanguage.Text("After"), entry.AfterStatusText, entry.AfterProgressText,
                entry.AfterTimeText, entry.AfterSourceText, id + "After"));
            var card = new Border { AutomationId = id, Content = stack };
            card.SetDynamicResource(StyleProperty, "MobileCard");
            return card;
        }

        private static VerticalStackLayout StateSection(string heading, string status, string progress,
            string time, string source, string id)
        {
            var section = new VerticalStackLayout { Spacing = 2 };
            section.Add(new Label
            {
                Text = heading,
                FontSize = 13,
                FontAttributes = FontAttributes.Bold,
                AutomationId = id + "Heading"
            });
            var row = new Grid
            {
                ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
                ColumnSpacing = 8
            };
            row.Add(new Label { Text = status, AutomationId = id + "Status" });
            row.Add(new Label
            {
                Text = progress,
                HorizontalTextAlignment = TextAlignment.End,
                VerticalTextAlignment = TextAlignment.Center,
                AutomationId = id + "Progress"
            }, 1, 0);
            section.Add(row);
            if (!string.IsNullOrWhiteSpace(time)) section.Add(Caption(time, id + "Time"));
            if (!string.IsNullOrWhiteSpace(source)) section.Add(Caption(source, id + "Source"));
            return section;
        }

        private static Label Caption(string text, string automationId) => new()
        {
            Text = text,
            FontSize = 12,
            Opacity = 0.8,
            AutomationId = automationId
        };

        private static BoxView Divider() => new() { HeightRequest = 1, Opacity = 0.18, Margin = new Thickness(0, 2) };
    }
}
