// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class CharacterWeaponPage
{
    private static void AddCell(Grid table, FrameworkElement child, int column, int row = 0)
    {
        Grid.SetColumn(child, column);
        Grid.SetRow(child, row);
        table.Children.Add(child);
    }

    private static TextBlock RightAligned(TextBlock value)
    {
        value.HorizontalAlignment = HorizontalAlignment.Right;
        value.TextAlignment = TextAlignment.Right;
        return value;
    }

    private static Grid DetailPair(FrameworkElement caption, TextBlock value, bool wrapValue = false)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new() { Width = wrapValue ? new(1, GridUnitType.Star) : GridLength.Auto });
        row.Children.Add(caption);
        AddCell(row, RightAligned(value), 1);
        return row;
    }

    private static Expander DetailExpander(string header, FrameworkElement body) => new()
    {
        Header = header, Content = body,
        HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
    };

    private TextBlock GoldText(string text, double size)
    {
        var block = CharacterText(text, size, true);
        block.Style = (Style)Resources["CharacterGold"];
        return block;
    }

    private Border Divider() => new() { Style = (Style)Resources["CharacterDivider"] };

    // Use the available detail pane, which also changes when the navigation pane opens.
    private static Grid DetailColumns(IEnumerable<FrameworkElement> items, double threshold, double gap)
    {
        var grid = new Grid { ColumnSpacing = gap, RowSpacing = 8 };
        foreach (var item in items) grid.Children.Add(item);
        void Reflow(double width)
        {
            int columns = grid.Children.Count > 1 && width >= threshold ? 2 : 1;
            if (columns == grid.ColumnDefinitions.Count) return;
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (int i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new());
            for (int i = 0; i < grid.Children.Count; i++)
            {
                if (i % columns == 0) grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
                var cell = (FrameworkElement)grid.Children[i];
                Grid.SetColumn(cell, i % columns);
                Grid.SetRow(cell, i / columns);
            }
        }
        Reflow(0);
        grid.SizeChanged += (_, args) => Reflow(args.NewSize.Width);
        return grid;
    }
}

// Measure the text and wrapped buttons first. A downloaded bitmap must never determine the header height.
internal sealed class CharacterHeaderPanel : Panel
{
    private const double Gap = 14;
    private double portraitWidth;

    public CharacterHeaderPanel(FrameworkElement portrait, FrameworkElement info)
    {
        Children.Add(portrait);
        Children.Add(info);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var info = Children[1];
        double width = Math.Max(0, availableSize.Width - Gap);
        portraitWidth = 0;
        // Reserving a square can wrap a button onto a new line. Only grow the reserved column.
        while (true)
        {
            info.Measure(new(width - portraitWidth, double.PositiveInfinity));
            double next = Math.Min(info.DesiredSize.Height, width * 0.35);
            if (next <= portraitWidth) break;
            portraitWidth = next;
        }
        double height = info.DesiredSize.Height;
        Children[0].Measure(new(portraitWidth, height));
        return new(portraitWidth + Gap + info.DesiredSize.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Children[0].Arrange(new(0, 0, portraitWidth, finalSize.Height));
        double left = portraitWidth + Gap;
        Children[1].Arrange(new(left, 0, Math.Max(0, finalSize.Width - left), finalSize.Height));
        return finalSize;
    }
}
