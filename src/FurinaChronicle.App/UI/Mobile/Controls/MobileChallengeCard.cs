// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.History;

namespace FurinaChronicle.App.UI.Controls;

public sealed class MobileChallengeCard : Border
{
    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (BindingContext is not ChallengeDetailSection section)
        {
            Content = null;
            return;
        }

        var body = new VerticalStackLayout { Spacing = 7 };
        AddText(body, section.Title, 17, true);
        foreach (var line in section.Lines) AddText(body, line);
        foreach (var battle in section.Battles)
        {
            if (battle.HasTitle) AddText(body, battle.Title, 15, true);
            foreach (var line in battle.Lines) AddText(body, line);
            foreach (var group in battle.Groups)
            {
                if (group.HasTitle) AddText(body, group.Title, 13, true);
                foreach (var portrait in group.Portraits)
                {
                    if (portrait.Icon is null)
                    {
                        AddText(body, portrait.Label);
                        continue;
                    }
                    var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 10 };
                    row.Add(new Image
                    {
                        Source = ImageSource.FromUri(portrait.Icon), WidthRequest = 40, HeightRequest = 40,
                        Aspect = Aspect.AspectFit
                    });
                    row.Add(new Label { Text = portrait.Label, FontSize = 14, VerticalOptions = LayoutOptions.Center }, 1);
                    body.Add(row);
                }
            }
        }
        foreach (var buff in section.Buffs)
        {
            AddText(body, buff.Title, 14, true);
            AddText(body, buff.Detail);
        }
        Content = body;
    }

    private static void AddText(VerticalStackLayout body, string line, double size = 14, bool bold = false)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        var label = new Label { Text = line, FontSize = size, FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None };
        if (bold)
            label.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb("#49388F"), Color.FromArgb("#D5C9FF"));
        body.Add(label);
    }
}
