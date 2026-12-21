// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.History;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class TravelersDiaryPage
{
    private DiaryCalendarYear? displayedCalendar;
    private IReadOnlyList<int> displayedYears = [];

    private void UpdateYearPicker(TravelersDiarySnapshot snapshot)
    {
        if (!displayedYears.SequenceEqual(snapshot.CalendarYears))
        {
            displayedYears = snapshot.CalendarYears;
            YearPicker.ItemsSource = displayedYears.Select(year => $"{year} 年").ToArray();
        }
        YearPicker.SelectedIndex = snapshot.Calendar is { } calendar
            ? displayedYears.ToList().IndexOf(calendar.Year) : -1;
    }

    private void OnYearChanged(object sender, SelectionChangedEventArgs e)
    {
        int index = YearPicker.SelectedIndex;
        if (rendering || index < 0 || index >= displayedYears.Count) return;
        state.SelectCalendarYear(displayedYears[index]);
        Render();
    }

    private void OnClearDay(object sender, RoutedEventArgs e)
    {
        state.ClearCalendarDay();
        RenderView();
    }

    private void ClearCalendar()
    {
        displayedCalendar = null;
        PrimogemsCalendar.Child = MoraCalendar.Child = null;
        YearPicker.Visibility = Visibility.Collapsed;
        MonthPicker.Visibility = Visibility.Visible;
        ExportButton.Content = "导出 Markdown";
    }

    private void RefreshCalendarTheme()
    {
        displayedCalendar = null;
        if (DiaryPanel.Visibility == Visibility.Visible && ViewPicker.SelectedItem == CalendarTab)
            RenderCalendar(state.Snapshot.Calendar);
    }

    private void RenderCalendar(DiaryCalendarYear? calendar)
    {
        if (calendar is null || ReferenceEquals(displayedCalendar, calendar)) return;
        PrimogemsCalendar.Child = CreateHeatmap(calendar.Primogems, calendar.Weeks);
        MoraCalendar.Child = CreateHeatmap(calendar.Mora, calendar.Weeks);
        displayedCalendar = calendar;
    }

    private StackPanel CreateHeatmap(DiaryCalendarHeatmap map, int weeks)
    {
        // Share the seven brushes across both the cells and the legend for this currency.
        var brushes = new Dictionary<int, SolidColorBrush>();
        for (int level = -1; level <= 5; level++)
        {
            string hex = map.ColorHex(level, ActualTheme != ElementTheme.Light);
            uint rgb = Convert.ToUInt32(hex[1..], 16);
            brushes[level] = new SolidColorBrush(ColorHelper.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        }

        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        for (int i = 0; i < weeks; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 14, Width = new GridLength(1, GridUnitType.Star) });
        for (int weekday = 0; weekday < 7; weekday++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(17) });
            if (weekday % 2 != 0) continue;
            var label = CalendarCaption($"周{"一二三四五六日"[weekday]}");
            Grid.SetRow(label, weekday);
            grid.Children.Add(label);
        }
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var day in map.Days)
        {
            FrameworkElement cell;
            if (day.Count > 0)
            {
                var button = new Button
                {
                    MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), BorderThickness = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                    Background = brushes[day.IntensityLevel], CornerRadius = new CornerRadius(3),
                };
                button.Click += (_, _) =>
                {
                    if (active is null && state.OpenCalendarDay(day.Date, day.Currency)) Render(openDetails: true);
                };
                cell = button;
            }
            else
            {
                cell = new Border { Background = brushes[day.IntensityLevel], CornerRadius = new CornerRadius(3) };
            }
            cell.Margin = new Thickness(1);
            AutomationProperties.SetAutomationId(cell, $"DiaryCalendar{map.Currency}{day.Date:yyyyMMdd}");
            AutomationProperties.SetName(cell, day.Label);
            ToolTipService.SetToolTip(cell, day.Label);
            Grid.SetColumn(cell, day.Week + 1);
            Grid.SetRow(cell, day.Weekday);
            grid.Children.Add(cell);
            if (day.Date.Day != 1) continue;
            var month = CalendarCaption($"{day.Date.Month}月");
            month.Margin = new Thickness(0, 4, 0, 0);
            Grid.SetColumn(month, day.Week + 1);
            Grid.SetColumnSpan(month, Math.Min(4, weeks - day.Week));
            Grid.SetRow(month, 7);
            grid.Children.Add(month);
        }

        return new StackPanel
        {
            Spacing = 8,
            Children = { CalendarHeader(map, brushes), grid }
        };
    }

    private static TextBlock CalendarCaption(string text, double rightMargin = 0) => new()
    {
        Text = text, FontSize = 12, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, rightMargin, 0)
    };

    private Grid CalendarHeader(DiaryCalendarHeatmap map, IReadOnlyDictionary<int, SolidColorBrush> brushes)
    {
        var amount = new TextBlock
        {
            Text = $"{map.CurrencyName}   +{map.TotalAmount:N0}", FontSize = 18, FontWeight = FontWeights.SemiBold
        };
        var summary = CalendarCaption($"{map.ActiveDays} 天有收入   ·   {map.TotalEntries:N0} 笔   ·   单日最高 {map.PeakAmount:N0}");
        AutomationProperties.SetAutomationId(amount, $"DiaryCalendar{map.Currency}Total");
        AutomationProperties.SetAutomationId(summary, $"DiaryCalendar{map.Currency}Summary");
        Grid header = new() { ColumnSpacing = 16 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6,
            Children = { new Image { Style = (Style)Resources[$"Diary{map.Currency}Icon"] }, amount }
        });
        Grid.SetColumn(summary, 1);
        header.Children.Add(summary);
        Border Swatch(int level) => new()
        {
            Background = brushes[level], Width = 13, Height = 13, CornerRadius = new CornerRadius(3)
        };
        StackPanel legend = new()
        {
            Orientation = Orientation.Horizontal, Spacing = 4,
            Children =
            {
                Swatch(-1), CalendarCaption("未覆盖", 10), Swatch(0), CalendarCaption("无收入", 14),
                CalendarCaption("少"), Swatch(1), Swatch(2), Swatch(3), Swatch(4), Swatch(5), CalendarCaption("多")
            }
        };
        ToolTipService.SetToolTip(legend, $"颜色按当年{map.CurrencyName}的单日收入分级，每档为单日最高收入的 20%。");
        Grid.SetColumn(legend, 2);
        header.Children.Add(legend);
        return header;
    }
}
