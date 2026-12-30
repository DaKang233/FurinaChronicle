// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.App.UI.Gacha;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Presentation.Chronicle;
using FurinaChronicle.Presentation.History;
using Microsoft.Maui.Controls.Shapes;

namespace FurinaChronicle.App.UI.Pages;

public sealed class ChronicleEntryCard : ContentView
{
    private const double NodeSize = 48;

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        Content = BindingContext is ChronicleEntryDisplay entry ? Build(entry) : null;
    }

#if ANDROID
    private static View Build(ChronicleEntryDisplay entry)
    {
        var card = entry.Card;
        var header = new Grid
        {
            ColumnDefinitions = { new(new GridLength(NodeSize)), new(GridLength.Star), new(GridLength.Auto) },
            ColumnSpacing = 10,
        };
        var description = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center };
        description.Add(Text(entry.Title, 16, bold: true));
        description.Add(Text(card.Subtitle, 12, subdued: true));
        description.Add(Text(entry.AccountText, 12, subdued: true));
        header.Add(NodeIcon(card));
        header.Add(description, 1);
        var arrow = Text("›", 23, subdued: true);
        AutomationProperties.SetIsInAccessibleTree(arrow, false);
        header.Add(arrow, 2);

        var body = new VerticalStackLayout { Spacing = 10 };
        body.Add(header);
        if (entry.PityText is { Length: > 0 } pity)
        {
            Label interval = Text(pity, 13, bold: true);
            interval.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb("#5036B4"), Color.FromArgb("#CEBDFF"));
            body.Add(interval);
        }
        AddStatistics(body, card);
        return new Border
        {
            Style = (Style)Application.Current!.Resources["MobileCard"],
            Padding = 13,
            Content = body,
        };
    }
#else
    private static View Build(ChronicleEntryDisplay entry)
    {
        ChronicleCard card = entry.Card;
        var body = new VerticalStackLayout { Spacing = 5 };
        body.Add(Text(entry.Title, 16, bold: true));
        body.Add(Text(card.Subtitle, 12, subdued: true));
        body.Add(Text(entry.AccountText, 12, subdued: true));
        if (entry.PityText is { Length: > 0 } pity) body.Add(Text(pity, 12));

        AddStatistics(body, card);

        var grid = new Grid
        {
            ColumnDefinitions = { new(new GridLength(NodeSize)), new(GridLength.Star) },
            ColumnSpacing = 10,
        };
        View icon = NodeIcon(card);
        icon.VerticalOptions = LayoutOptions.Start;
        grid.Add(icon);
        grid.Add(body, 1);

        var border = new Border
        {
            Margin = new Thickness(0, 0, 0, 9),
            Padding = 11,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            Content = grid,
        };
        (string light, string dark) = card.Mode switch
        {
            ChallengeMode.SpiralAbyss => ("#ECF1FF", "#1D2641"),
            ChallengeMode.ImaginariumTheater => ("#F9EFE9", "#372524"),
            ChallengeMode.StygianOnslaught => ("#F5ECFA", "#35233F"),
            _ => ("#F2F4F7", "#24262C"),
        };
        border.SetAppThemeColor(BackgroundColorProperty, Color.FromArgb(light), Color.FromArgb(dark));
        return border;
    }
#endif

    private static void AddStatistics(VerticalStackLayout body, ChronicleCard card)
    {
        var stats = new VerticalStackLayout { Spacing = 6 };
        foreach (ChronicleMetric metric in card.Metrics) stats.Add(Metric(metric, card.Mode));
        if (card.Appearances.Count > 0)
        {
            stats.Add(Text(AppLanguage.Text("Appearances"), 13));
            stats.Add(Appearances(card.Appearances));
        }

        var rankings = new VerticalStackLayout { Spacing = 5 };
        foreach (ChronicleMetric metric in card.Rankings) rankings.Add(Metric(metric, card.Mode));
        if (stats.Count > 0 && rankings.Count > 0)
            body.Add(AdaptivePair(Panel(stats, card.Mode), Panel(rankings, card.Mode)));
        else if (stats.Count > 0 || rankings.Count > 0)
            body.Add(Panel(stats.Count > 0 ? stats : rankings, card.Mode));

        foreach (ChronicleMetricGroup group in card.Groups)
        {
            var rows = new VerticalStackLayout { Spacing = 6 };
            rows.Add(Metric(new(group.Title, group.Value ?? ""), card.Mode, heading: true));
            foreach (ChronicleMetric row in group.Rows) rows.Add(Metric(row, card.Mode));
            body.Add(Panel(rows, card.Mode));
        }
    }

    private static View NodeIcon(ChronicleCard card)
    {
        if (card.Mode == ChallengeMode.SpiralAbyss)
            return Icon("nav_spiralabyss.png", NodeSize);
        if (card.Mode == ChallengeMode.ImaginariumTheater)
            return Icon(card.Difficulty is >= 0 and <= 5
                ? $"theater_medal_{card.Difficulty}.png" : "nav_rolecombat.png", NodeSize);
        if (card.Mode == ChallengeMode.StygianOnslaught)
        {
            if (StygianDifficultyArtwork.IsBundledKey(card.Artwork?.ResourceKey))
                return Icon(card.Artwork!.ResourceKey!.ToLowerInvariant() + ".png", NodeSize);
            return Icon(card.Artwork?.Icon is { } uri ? ImageSource.FromUri(uri) : "nav_hardchallenge.png", NodeSize);
        }
        if (card.Artwork is { } item) return Portrait(item, NodeSize);
        if (card.Domain != ChronicleDomain.Achievement)
            return Icon("nav_avatar_property.png", NodeSize);
        string? key = card.AchievementSeriesIcon;
        return Icon(key?.StartsWith("UI_AchievementIcon_", StringComparison.OrdinalIgnoreCase) == true &&
            key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
                ? key.ToLowerInvariant() + ".png" : "nav_achievement.png", NodeSize);
    }

    private static View Metric(ChronicleMetric metric, ChallengeMode? mode, bool heading = false)
    {
        var row = new Grid
        {
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
            ColumnSpacing = 4,
        };
        if (metric.Portrait is { } portrait) row.Add(Portrait(portrait, 26));
        row.Add(Text(metric.Label, 13, bold: heading), 1);
        var value = new HorizontalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center };
        if (metric.IsStar)
        {
            if (mode == ChallengeMode.SpiralAbyss)
            {
                value.Add(new Border
                {
                    BackgroundColor = Color.FromArgb("#495372"),
                    StrokeShape = new RoundRectangle { CornerRadius = 10 },
                    StrokeThickness = 0,
                    Padding = 1,
                    Content = Icon("abyss_star.png", 17),
                });
            }
            else value.Add(Icon("theater_star.png", 19));
        }
        value.Add(Text(metric.Value, 14, bold: true));
        row.Add(value, 2);
        return row;
    }

    private static View Appearances(IReadOnlyList<ChronicleMetric> appearances)
    {
        var grid = new Grid { RowSpacing = 6 };
        for (int i = 0; i < 4; i++) grid.ColumnDefinitions.Add(new(GridLength.Star));
        for (int i = 0; i < appearances.Count; i++)
        {
            if (i % 4 == 0) grid.RowDefinitions.Add(new(GridLength.Auto));
            var cell = new VerticalStackLayout { Spacing = 2, HorizontalOptions = LayoutOptions.Center };
            ChronicleMetric metric = appearances[i];
            if (metric.Portrait is { } portrait) cell.Add(Portrait(portrait, 36));
            Label count = Text(metric.Value, 13, bold: true);
            count.HorizontalTextAlignment = TextAlignment.Center;
            cell.Add(count);
            grid.Add(cell, i % 4, i / 4);
        }
        return grid;
    }

    private static View Portrait(ChallengePortrait portrait, double size)
    {
        ImageSource source = portrait.Icon is { } uri ? ImageSource.FromUri(uri)
            : portrait.IsCharacter ? "nav_avatar.png" : "nav_weapon.png";
        View view = portrait.IsSidePortrait ? Icon(source, size)
            : new GachaItemIconView
            {
                RankType = portrait.Rarity,
                IconSource = source,
                CardWidth = size,
                IconSize = size,
                ShowItemName = false,
                ShowDetailText = false,
            };
        SemanticProperties.SetDescription(view, portrait.Label);
        return view;
    }

    private static Grid AdaptivePair(View stats, View rankings)
    {
        var grid = new Grid
        {
            ColumnDefinitions = { new(GridLength.Star), new(new GridLength(0)) },
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) },
            RowSpacing = 6,
        };
        grid.Add(stats);
        grid.Add(rankings, 0, 1);
        grid.SizeChanged += (_, _) =>
        {
            bool wide = grid.Width >= 480;
            if (wide == grid.ColumnDefinitions[1].Width.IsStar) return;
            grid.ColumnDefinitions[1].Width = wide ? GridLength.Star : new GridLength(0);
            grid.ColumnSpacing = wide ? 6 : 0;
            grid.RowSpacing = wide ? 0 : 6;
            Grid.SetColumn(rankings, wide ? 1 : 0);
            Grid.SetRow(rankings, wide ? 0 : 1);
        };
        return grid;
    }

    private static Border Panel(View content, ChallengeMode? mode)
    {
        var panel = new Border
        {
            Padding = new Thickness(6, 8),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 9 },
            Content = content,
        };
#if ANDROID
        (string light, string dark) = mode switch
        {
            ChallengeMode.SpiralAbyss => ("#EFF3FF", "#2D3550"),
            ChallengeMode.ImaginariumTheater => ("#FBF1EA", "#432F30"),
            ChallengeMode.StygianOnslaught => ("#F5EEFC", "#402F49"),
            _ => ("#F5F5FB", "#302C3D"),
        };
        panel.Padding = new Thickness(11, 9);
        panel.SetAppThemeColor(BackgroundColorProperty, Color.FromArgb(light), Color.FromArgb(dark));
#else
        panel.SetAppThemeColor(BackgroundColorProperty, Color.FromArgb("#A6FFFFFF"), Color.FromArgb("#18FFFFFF"));
#endif
        return panel;
    }

    private static Image Icon(ImageSource source, double size) => new()
    {
        Source = source,
        WidthRequest = size,
        HeightRequest = size,
        VerticalOptions = LayoutOptions.Center,
        Aspect = Aspect.AspectFit,
    };

    private static Label Text(string text, double size, bool bold = false, bool subdued = false)
    {
        var label = new Label
        {
            Text = text,
            FontSize = size,
            FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
            VerticalOptions = LayoutOptions.Center,
        };
#if ANDROID
        label.SetAppThemeColor(Label.TextColorProperty,
            Color.FromArgb(subdued ? "#635F74" : "#211F38"), Color.FromArgb(subdued ? "#C4C0D2" : "#F7F5FF"));
#else
        label.Opacity = subdued ? 0.76 : 1;
#endif
        return label;
    }
}
