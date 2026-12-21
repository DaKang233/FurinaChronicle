// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.TravelersDiary;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using ShapePath = Microsoft.UI.Xaml.Shapes.Path;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class TravelersDiaryPage
{
    private static readonly uint[] SourceColors =
    [
        0x388BD4, 0x2AA38E, 0xD39B36, 0x8869D8, 0xD86985, 0x4AB3CE, 0x9EAE50, 0xC1784F,
    ];

    private void DrawSources(Grid host, DiaryCurrency currency, IReadOnlyList<DiarySource> sources,
        IReadOnlyList<DiaryEntry> entries)
    {
        host.Children.Clear();
        long sum = sources.Sum(source => source.Amount);
        if (sum == 0)
        {
            host.Children.Add(new TextBlock { Text = "该月没有收入记录。" });
            return;
        }

        Grid panel = new() { ColumnSpacing = 12 };
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid ring = new() { Width = 116, Height = 116, VerticalAlignment = VerticalAlignment.Top };
        panel.Children.Add(ring);
        StackPanel legend = new() { Spacing = 4 };
        var scroll = new ScrollViewer
        {
            Content = legend, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        AutomationProperties.SetAutomationId(scroll, $"Diary{currency}Sources");
        Grid.SetColumn(scroll, 1);
        panel.Children.Add(scroll);

        // Arc lengths follow amounts, even when rounded percentages do not add up to 100.
        long offset = 0;
        int index = 0;
        foreach (DiarySource source in sources.OrderByDescending(item => item.Amount))
        {
            uint rgb = SourceColors[index++ % SourceColors.Length];
            var brush = new SolidColorBrush(ColorHelper.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            if (source.Amount > 0)
            {
                var segment = Arc(offset, source.Amount, sum, brush);
                ToolTipService.SetToolTip(segment, $"{source.Action}   {source.Amount:N0}   {source.Percent}%");
                ring.Children.Add(segment);
            }
            offset += source.Amount;

            Grid line = new() { ColumnSpacing = 8 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            line.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = brush });
            var label = new TextBlock { Text = source.Action, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(label, 1);
            line.Children.Add(label);
            var amount = new TextBlock { Text = $"{source.Amount:N0}" };
            Grid.SetColumn(amount, 2);
            line.Children.Add(amount);
            var percent = new TextBlock
            {
                Text = $"{source.Percent}%", TextAlignment = TextAlignment.Right, Opacity = 0.8
            };
            Grid.SetColumn(percent, 3);
            line.Children.Add(percent);
            // Some official breakdown names are broader than individual action labels.
            // Offer a shortcut only if the resulting filter reproduces this row.
            string term = source.Action.Trim();
            long matching = entries.Where(entry => entry.Currency == currency &&
                entry.Action.Contains(term, StringComparison.OrdinalIgnoreCase)).Sum(entry => entry.Amount);
            if (matching != source.Amount || matching == 0)
            {
                line.Margin = new Thickness(7, 5, 7, 5);
                legend.Children.Add(line);
                continue;
            }
            var button = new Button
            {
                Content = line, Padding = new Thickness(6, 4, 6, 4),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Style = (Style)Application.Current.Resources["SubtleButtonStyle"]
            };
            AutomationProperties.SetName(button, $"{source.Action}，{source.Amount:N0}，{source.Percent}%，查看明细");
            ToolTipService.SetToolTip(button, "查看该来源的收入明细");
            button.Click += (_, _) => ShowSource(currency, term);
            legend.Children.Add(button);
        }
        ring.Children.Add(new TextBlock
        {
            Text = $"{sources.Count} 项来源", FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        host.Children.Add(panel);
    }

    private static Shape Arc(long offset, long amount, long total, Brush brush)
    {
        const double radius = 48;
        if (amount == total)
            return new Ellipse { Width = 112, Height = 112, Stroke = brush, StrokeThickness = 16 };

        static Point Position(long cumulative, long sum)
        {
            double angle = Math.Tau * cumulative / sum;
            return new Point(58 + radius * Math.Sin(angle), 58 - radius * Math.Cos(angle));
        }
        var figure = new PathFigure { StartPoint = Position(offset, total), IsClosed = false };
        figure.Segments.Add(new ArcSegment
        {
            Point = Position(offset + amount, total),
            Size = new Size(radius, radius),
            IsLargeArc = amount > total / 2,
            SweepDirection = SweepDirection.Clockwise
        });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return new ShapePath
        {
            Data = geometry, Stroke = brush, StrokeThickness = 16, Stretch = Stretch.None,
            Width = 116, Height = 116
        };
    }

    private void ShowSource(DiaryCurrency currency, string action)
    {
        state.ClearCalendarDay();
        state.SetFilter(currency, action);
        Render(openDetails: true);
    }
}
