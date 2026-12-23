// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Presentation.Chronicle;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Windows.Converters;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace FurinaChronicle.Windows.Pages;

// Create the heavier challenge visuals only for realized ListView items.
public sealed class ChronicleCardConverter : IValueConverter
{
    private readonly AchievementIconConverter seriesIcons = new();
    private readonly ItemRarityBackgroundConverter rarityBackgrounds = new();

    internal ChallengeArtworkSource? Artwork { get; set; }
    public Style? MetricStyle { get; set; }

    public object? Convert(object value, Type targetType, object parameter, string language) =>
        value is ChronicleCard card ? parameter switch
        {
            "Icon" => Icon(card),
            "Statistics" => Statistics(card),
            _ => null,
        } : null;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();

    private FrameworkElement Icon(ChronicleCard card)
    {
        const double size = 56;
        if (card.Mode == ChallengeMode.SpiralAbyss)
            return Asset("Challenge/Navigation/SpiralAbyss.png", size);
        if (card.Mode == ChallengeMode.ImaginariumTheater)
            return Asset(card.Difficulty is >= 0 and <= 5
                ? $"Challenge/RoleCombat/UI_RoleCombat_Medal_S_{card.Difficulty}.png"
                : "Challenge/Navigation/RoleCombat.png", size);
        if (card.Mode == ChallengeMode.StygianOnslaught)
        {
            const string fallback = "Challenge/Navigation/HardChallenge.png";
            if (StygianDifficultyArtwork.IsBundledKey(card.Artwork?.ResourceKey))
                return Asset($"ChallengeDifficulty/{card.Artwork!.ResourceKey!.ToLowerInvariant()}.png", size);
            return card.Artwork is { } medal ? Portrait(medal, size, fallback) : Asset(fallback, size);
        }
        if (card.Artwork is { } item)
            return Portrait(item, size, item.IsCharacter
                ? "Challenge/Navigation/WikiAvatar.png" : "Challenge/Navigation/WikiWeapon.png", rarity: true);
        if (card.Domain != ChronicleDomain.Achievement)
            return Asset(card.Domain == ChronicleDomain.Challenge
                ? "Challenge/Navigation/HardChallenge.png" : "Challenge/Navigation/AvatarProperty.png", size);
        return new Image
        {
            Width = size,
            Height = size,
            Source = (ImageSource)seriesIcons.Convert(card.AchievementSeriesIcon!, typeof(ImageSource), null!, ""),
        };
    }

    private FrameworkElement Portrait(
        ChallengePortrait portrait, double size, string fallback = "Challenge/Navigation/WikiAvatar.png",
        bool rarity = false, bool round = false)
    {
        var tile = new Grid { Width = size, Height = size, CornerRadius = new(round ? size / 2 : 6) };
        if (rarity && rarityBackgrounds.Convert(portrait.Rarity!, typeof(ImageSource), null!, "") is ImageSource background)
        {
            tile.Children.Add(new Image { Source = background, Stretch = Stretch.UniformToFill });
            tile.Children.Add(Asset("ItemRarity/ui_imgsign_itemicon.png", size));
        }

        var placeholder = Asset(fallback, size * 0.8);
        tile.Children.Add(placeholder);
        if (Artwork is not null && portrait.Icon is not null)
        {
            var view = Artwork.Get(portrait);
            placeholder.SetBinding(UIElement.VisibilityProperty, new Binding
            {
                Source = view, Path = new(nameof(ChallengeArtworkView.MissingVisibility)),
            });
            var image = new Image { Stretch = Stretch.Uniform };
            image.SetBinding(Image.SourceProperty, new Binding
            {
                Source = view, Path = new(nameof(ChallengeArtworkView.Source)),
            });
            tile.Children.Add(image);
        }
        ToolTipService.SetToolTip(tile, portrait.Label);
        AutomationProperties.SetName(tile, portrait.Label);
        return tile;
    }

    private FrameworkElement? Statistics(ChronicleCard card)
    {
        if (card.Metrics.Count + card.Appearances.Count + card.Rankings.Count + card.Groups.Count == 0) return null;

        var body = new StackPanel { Margin = new(0, 8, 0, 0), Spacing = 6 };
        if (card.Appearances.Count > 0 || card.Rankings.Count > 0)
        {
            var columns = new ChronicleColumns();
            var summary = new StackPanel { Spacing = 6 };
            foreach (var metric in card.Metrics) summary.Children.Add(Row(metric, card.Mode));
            if (card.Appearances.Count > 0)
            {
                summary.Children.Add(Text("出战次数"));
                var portraits = new ChallengeWrapPanel { Spacing = 6 };
                foreach (var appearance in card.Appearances)
                {
                    var item = new StackPanel { Spacing = 2 };
                    item.Children.Add(appearance.Portrait is { } avatar
                        ? Portrait(avatar, 38, rarity: true, round: true)
                        : Text(appearance.Label));
                    var count = Text(appearance.Value, true);
                    count.TextAlignment = TextAlignment.Center;
                    item.Children.Add(count);
                    portraits.Children.Add(item);
                }
                summary.Children.Add(portraits);
            }
            if (summary.Children.Count > 0) columns.Children.Add(Panel(summary));
            if (card.Rankings.Count > 0)
            {
                var rankings = new StackPanel { Spacing = 3 };
                foreach (var rank in card.Rankings) rankings.Children.Add(Row(rank, card.Mode));
                columns.Children.Add(Panel(rankings));
            }
            body.Children.Add(columns);
        }
        else if (card.Metrics.Count > 0)
        {
            body.Children.Add(Panel(Rows(card.Metrics, card.Mode)));
        }

        foreach (var group in card.Groups)
        {
            var section = new StackPanel { Spacing = 4 };
            section.Children.Add(Aligned(group.Title, Text(group.Value ?? "", true), bold: true));
            if (group.Rows.Count > 0) section.Children.Add(Rows(group.Rows, card.Mode));
            body.Children.Add(Panel(section));
        }
        return body;
    }

    private Border Panel(UIElement child) => new() { Style = MetricStyle, Child = child };

    private ChronicleColumns Rows(IReadOnlyList<ChronicleMetric> metrics, ChallengeMode? mode)
    {
        var columns = new ChronicleColumns();
        foreach (var metric in metrics) columns.Children.Add(Row(metric, mode));
        return columns;
    }

    private Grid Row(ChronicleMetric metric, ChallengeMode? mode)
    {
        var value = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        if (metric.IsStar)
        {
            value.Children.Add(mode == ChallengeMode.ImaginariumTheater
                ? Asset("Challenge/RoleCombat/UI_Icon_Tower_Star1.png", 20)
                : new Border
                {
                    Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(255, 54, 64, 93)),
                    CornerRadius = new(5), Padding = new(2), VerticalAlignment = VerticalAlignment.Center,
                    Child = Asset("Challenge/Abyss/UI_Icon_Tower_Star.png", 17),
                });
        }
        value.Children.Add(Text(metric.Value, true));
        return Aligned(metric.Label, value, metric.Portrait is { } portrait ? Portrait(portrait, 28) : null);
    }

    private static Grid Aligned(string label, FrameworkElement value, FrameworkElement? icon = null, bool bold = false)
    {
        var row = new Grid { ColumnSpacing = 6 };
        if (icon is not null)
        {
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            row.Children.Add(icon);
        }
        var title = Text(label, bold);
        Grid.SetColumn(title, row.ColumnDefinitions.Count);
        row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        row.Children.Add(title);
        Grid.SetColumn(value, row.ColumnDefinitions.Count);
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.Children.Add(value);
        return row;
    }

    private static TextBlock Text(string text, bool bold = false) => new()
    {
        Text = text, FontSize = bold ? 14 : 12, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
    };

    private static Image Asset(string path, double size) => new()
    {
        Width = size, Height = size, Stretch = Stretch.Uniform,
        Source = new BitmapImage(new Uri("ms-appx:///Assets/" + path)),
    };
}

internal sealed class ChronicleColumns : Panel
{
    private const double Gap = 12;

    protected override Size MeasureOverride(Size availableSize) => Layout(availableSize.Width, false);

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width, true);
        return finalSize;
    }

    private Size Layout(double width, bool arrange)
    {
        int columns = Children.Count > 1 && width >= 432 ? 2 : 1;
        double cellWidth = columns == 2 ? (width - Gap) / 2 : width;
        double y = 0, desiredWidth = 0;
        for (int first = 0; first < Children.Count; first += columns)
        {
            if (first > 0) y += 6;
            double height = 0;
            int count = Math.Min(columns, Children.Count - first);
            for (int i = 0; i < count; i++)
            {
                var child = Children[first + i];
                if (!arrange) child.Measure(new(cellWidth, double.PositiveInfinity));
                height = Math.Max(height, child.DesiredSize.Height);
                desiredWidth = Math.Max(desiredWidth, child.DesiredSize.Width);
            }
            if (arrange)
            {
                for (int i = 0; i < count; i++)
                    Children[first + i].Arrange(new(i * (cellWidth + Gap), y, cellWidth, height));
            }
            y += height;
        }
        return new(columns == 2 ? desiredWidth * 2 + Gap : desiredWidth, y);
    }
}
