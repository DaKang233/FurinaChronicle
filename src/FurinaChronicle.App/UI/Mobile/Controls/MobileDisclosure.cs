// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using Microsoft.Maui.Controls.Shapes;

namespace FurinaChronicle.App.UI.Controls;

[ContentProperty(nameof(Body))]
public sealed class MobileDisclosure : ContentView
{
    private readonly Label heading = new() { FontAttributes = FontAttributes.Bold, FontSize = 16, VerticalOptions = LayoutOptions.Center };
    private readonly Button target = new();
    private readonly Label arrow = new() { Text = "›", FontSize = 22, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center };
    private readonly ContentView body = new() { Padding = new Thickness(14, 0, 14, 16), IsVisible = false };

    public MobileDisclosure()
    {
        var title = new Grid
        {
            ColumnDefinitions = { new(GridLength.Star), new(48) },
            MinimumHeightRequest = 56
        };
        heading.Margin = new Thickness(16, 0, 0, 0);
        title.Add(heading);
        title.Add(arrow, 1);
        target.SetDynamicResource(StyleProperty, "MobileHitArea");
        target.Clicked += (_, _) => IsExpanded = !IsExpanded;
        title.Add(target);
        Grid.SetColumnSpan(target, 2);
        var card = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 18 },
            Content = new VerticalStackLayout { Children = { title, body } }
        };
        card.SetAppThemeColor(BackgroundColorProperty, Colors.White, Color.FromArgb("#262432"));
        Content = card;
    }

    public string Title
    {
        get => heading.Text;
        set
        {
            heading.Text = value;
            SemanticProperties.SetDescription(target, value);
        }
    }

    public bool IsExpanded
    {
        get => body.IsVisible;
        set
        {
            body.IsVisible = value;
            arrow.Rotation = value ? 90 : 0;
        }
    }

    public View Body
    {
        get => body.Content;
        set => body.Content = value;
    }
}
