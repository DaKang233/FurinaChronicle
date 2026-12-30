// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using Microsoft.Maui.Controls.Shapes;

namespace FurinaChronicle.App.UI.Controls;

public sealed class MobileSegments : ContentView
{
    private readonly Grid strip = new() { ColumnSpacing = 4 };
    private int current = -1;
    private Action<int>? select;

    public int SelectedIndex => current;

    public MobileSegments()
    {
        var rail = new Border
        {
            Padding = 3,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 20 },
            Content = strip
        };
        rail.SetAppThemeColor(BackgroundColorProperty, Color.FromArgb("#EAE7F5"), Color.FromArgb("#302C3D"));
        Content = rail;
    }

    public void Configure(Action<int> onSelect, params string[] labels)
    {
        select = onSelect;
        strip.Clear();
        strip.ColumnDefinitions.Clear();
        for (int index = 0; index < labels.Length; index++)
        {
            int weight = Math.Clamp(labels[index].Length, 7, 10);
            strip.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(weight, GridUnitType.Star)));
            var button = new Button
            {
                Text = labels[index], CommandParameter = index, FontSize = 13, Padding = new Thickness(5, 4),
                CornerRadius = 17, MinimumHeightRequest = 44, MinimumWidthRequest = 48,
                LineBreakMode = LineBreakMode.WordWrap
            };
            button.Clicked += OnClicked;
            strip.Add(button, index);
        }
        current = -1;
        Choose(0);
    }

    private void OnClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: int index }) Choose(index);
    }

    public void Choose(int index, bool notify = true)
    {
        if (index == current || index < 0 || index >= strip.Count) return;
        current = index;
        foreach (Button button in strip.Children.Cast<Button>())
        {
            bool active = (int)button.CommandParameter == index;
            button.FontAttributes = active ? FontAttributes.Bold : FontAttributes.None;
            button.SetAppThemeColor(BackgroundColorProperty, active ? Color.FromArgb("#5840B7") : Colors.Transparent,
                active ? Color.FromArgb("#CAB9FF") : Colors.Transparent);
            button.SetAppThemeColor(Button.TextColorProperty,
                active ? Colors.White : Color.FromArgb("#554E69"), Color.FromArgb(active ? "#291852" : "#D3CDE0"));
        }
        if (notify) select?.Invoke(index);
    }
}
