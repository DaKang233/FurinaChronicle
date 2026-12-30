// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.App.UI.Controls;

public partial class MobileActionRow : ContentView
{
    public MobileActionRow() => InitializeComponent();

    public Color Tint
    {
        get => Badge.BackgroundColor;
        set => Badge.BackgroundColor = value;
    }

    internal void DisplayAsTile(bool tile)
    {
        Card.Style = (Style)Application.Current!.Resources["MobileCard"];
        Body.Padding = tile ? new Thickness(14) : new Thickness(12, 10, 16, 10);
        Badge.HeightRequest = Badge.WidthRequest = tile ? 47 : 40;
        Badge.Padding = 5;
        Grid.SetRow(TitleBlock, tile ? 1 : 0);
        Grid.SetColumn(TitleBlock, tile ? 0 : 1);
        Grid.SetColumnSpan(TitleBlock, tile ? 3 : 1);
        TitleBlock.Margin = tile ? new Thickness(0, 10, 0, 0) : 0;
    }

    public string Title
    {
        get => Heading.Text;
        set
        {
            Heading.Text = value;
            SemanticProperties.SetDescription(Target, value);
        }
    }

    public string Detail
    {
        get => Caption.Text;
        set
        {
            Caption.Text = value;
            Caption.IsVisible = !string.IsNullOrWhiteSpace(value);
            SemanticProperties.SetHint(Target, value);
        }
    }

    public ImageSource Icon
    {
        get => Symbol.Source;
        set => Symbol.Source = value;
    }

    public event EventHandler? Clicked;

    private void OnClicked(object? sender, EventArgs e) => Clicked?.Invoke(this, e);
}
