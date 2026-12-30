// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.App.UI.Gacha;

public partial class GachaAnalysisTabs : ContentView
{
    public GachaAnalysisTabs()
    {
        InitializeComponent();
        if (!OperatingSystem.IsAndroid()) return;

        Content = null;
        var scroller = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = Strip
        };
        Content = scroller;
        foreach (var column in Strip.ColumnDefinitions) column.Width = GridLength.Auto;
        var tabs = Strip.Children.OfType<Button>().ToArray();
        foreach (var tab in tabs)
        {
            tab.Padding = new Thickness(5, 4);
            tab.Clicked += async (_, _) => await scroller.ScrollToAsync(tab, ScrollToPosition.MakeVisible, true);
        }
        scroller.SizeChanged += (_, _) =>
        {
            double minimumWidth = Math.Max(48, Math.Floor(scroller.Width / tabs.Length));
            foreach (var tab in tabs) tab.MinimumWidthRequest = minimumWidth;
        };
    }
}
