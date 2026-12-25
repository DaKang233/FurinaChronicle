// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Localization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class AchievementPage
{
    private async void OnHistory(object sender, RoutedEventArgs e)
    {
        if (active is not null || !ready || !state.HasAccount) return;
        if (sender is not Button { DataContext: AchievementRow row } || !row.IsRecorded) return;

        using var request = new CancellationTokenSource();
        active = request;
        UpdateActions();
        StatusText.Text = AppLanguage.Text("Reading local correction history…");
        string failure = AppLanguage.Text("Could not load correction history");
        string fallback = AppLanguage.Text("Could not read local correction history. Try again.");
        try
        {
            IReadOnlyList<AchievementHistoryEntry> entries;
            try
            {
                entries = await state.ReadHistoryAsync(row, request.Token);
                request.Token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
                // Leaving the page cancels the read. A newer read may already own the page state.
                return;
            }
            catch (InvalidDataException error)
            {
                ReportProblem(failure, error.Message);
                return;
            }
            catch (InvalidOperationException error)
            {
                ReportProblem(failure, error.Message);
                return;
            }
            catch (Exception)
            {
                ReportProblem(failure, fallback);
                return;
            }

            StatusText.Text = state.StatusText;
            try
            {
                // History is read-only: show the snapshot without writing or re-rendering the page.
                await CreateHistoryDialog(row, entries).ShowAsync();
            }
            catch (Exception)
            {
                ReportProblem(failure, fallback);
            }
        }
        finally
        {
            // A read started after Leave (for example re-entering quickly) owns active now.
            if (ReferenceEquals(active, request))
            {
                active = null;
                UpdateActions();
            }
        }
    }

    private ContentDialog CreateHistoryDialog(AchievementRow row, IReadOnlyList<AchievementHistoryEntry> entries)
    {
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(new TextBlock
        {
            Text = state.EditTarget,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        });
        content.Children.Add(new TextBlock
        {
            Text = AppLanguage.Text("Local correction history"),
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(new TextBlock
        {
            Text = AppLanguage.Text("Local correction history is stored only on this device and is cleared when the current achievement record is replaced or deleted. Times are shown in UTC+8."),
            FontSize = 12,
            Opacity = 0.8,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        });
        if (entries.Count == 0)
        {
            content.Children.Add(new TextBlock
            {
                Text = AppLanguage.Text("No local corrections for this achievement."),
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true
            });
        }
        else
        {
            for (int index = 0; index < entries.Count; index++)
                content.Children.Add(HistoryCard(entries[index], index));
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = AppLanguage.Format($"Correction history · {row.Name}"),
            Content = new ScrollViewer
            {
                MaxHeight = 460,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = content
            },
            CloseButtonText = AppLanguage.Text("Close"),
            DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetAutomationId(dialog, "AchievementHistoryDialog");
        return dialog;
    }

    private static HistoryEntryCard HistoryCard(AchievementHistoryEntry entry, int index)
    {
        var body = new StackPanel { Spacing = 8 };
        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock
        {
            Text = entry.ActionText,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        });
        var time = new TextBlock
        {
            Text = entry.TimeText,
            FontSize = 12,
            Opacity = 0.8,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        };
        Grid.SetColumn(time, 1);
        header.Children.Add(time);
        body.Children.Add(header);

        var sides = new Grid { ColumnSpacing = 16 };
        sides.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        sides.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        sides.Children.Add(HistorySide(AppLanguage.Text("Before"), entry.BeforeStatusText,
            entry.BeforeProgressText, entry.BeforeTimeText, entry.BeforeSourceText));
        var after = HistorySide(AppLanguage.Text("After"), entry.AfterStatusText,
            entry.AfterProgressText, entry.AfterTimeText, entry.AfterSourceText);
        Grid.SetColumn(after, 1);
        sides.Children.Add(after);
        body.Children.Add(sides);

        // Border is sealed and has no UI Automation peer, so the card uses a ContentPresenter
        // with the same card surface and an explicit peer. This keeps the required card
        // AutomationId discoverable and exposes its Before/After text to automation.
        var card = new HistoryEntryCard
        {
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new(1),
            CornerRadius = new(8),
            Padding = new(12),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Content = body
        };
        AutomationProperties.SetAutomationId(card, $"AchievementHistoryEntry{index}");
        return card;
    }

    private static StackPanel HistorySide(string heading, string status, string progress, string time, string source)
    {
        var side = new StackPanel { Spacing = 4 };
        side.Children.Add(new TextBlock
        {
            Text = heading,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Opacity = 0.8,
            TextWrapping = TextWrapping.Wrap
        });
        var state = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        state.Children.Add(new TextBlock
        {
            Text = status,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        });
        state.Children.Add(new TextBlock
        {
            Text = progress,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        });
        side.Children.Add(state);
        if (!string.IsNullOrWhiteSpace(time)) side.Children.Add(HistoryDetail(time));
        if (!string.IsNullOrWhiteSpace(source)) side.Children.Add(HistoryDetail(source));
        return side;
    }

    private static TextBlock HistoryDetail(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Opacity = 0.8,
        TextWrapping = TextWrapping.Wrap,
        IsTextSelectionEnabled = true
    };

    /// <summary>Read-only card surface that takes part in the UI Automation tree as a group.</summary>
    private sealed class HistoryEntryCard : ContentPresenter
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new HistoryEntryCardPeer(this);

        private sealed class HistoryEntryCardPeer(FrameworkElement owner) : FrameworkElementAutomationPeer(owner)
        {
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
            protected override string GetClassNameCore() => nameof(HistoryEntryCard);
        }
    }
}
