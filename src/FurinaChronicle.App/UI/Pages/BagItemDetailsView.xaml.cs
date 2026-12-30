// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.History;
using static FurinaChronicle.Presentation.Localization.AppLanguage;

namespace FurinaChronicle.App.UI.Pages;

public partial class BagItemDetailsView : ContentView
{
    public BagItemDetailsView(BagItemCard item, BagDetails details, string differenceHeader)
    {
        InitializeComponent();
        DetailBackground.Source = item.Background;
        DetailIcon.Source = BagIconConverter.Image(item);
        DetailPlaceholder.Text = item.Placeholder;
        DetailName.Text = item.Name;
        DetailId.Text = item.DetailId;
        DetailType.Text = details.Subtitle;
        Details.Children.Add(new Label { Text = details.Period, FontSize = 12, Opacity = .8 });
        if (details.Comparing) AddLine(differenceHeader + " · " + item.Change, Text("Earlier"), Text("Later"), true);
        foreach (var line in details.Lines) AddLine(line.Label, line.Earlier, line.Value, line.Accent || line.Changed);
        foreach (var paragraph in new[] { details.Effects, details.Description, details.Note, details.Identifiers })
            if (paragraph.Length != 0) Details.Children.Add(new Label { Text = paragraph, FontSize = 13 });

        void AddLine(string name, string before, string value, bool strong)
        {
            var line = new Grid { ColumnSpacing = 6 };
            line.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            line.Children.Add(new Label { Text = name, FontSize = 13 });
            if (details.Comparing)
            {
                line.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(.8, GridUnitType.Star)));
                line.Add(new Label { Text = before, FontSize = 13, Opacity = .8, HorizontalTextAlignment = TextAlignment.End }, 1);
            }
            line.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(.8, GridUnitType.Star)));
            line.Add(new Label
            {
                Text = value, FontSize = 13, HorizontalTextAlignment = TextAlignment.End,
                FontAttributes = strong ? FontAttributes.Bold : FontAttributes.None,
            }, line.ColumnDefinitions.Count - 1);
            Details.Children.Add(line);
        }
    }
}
