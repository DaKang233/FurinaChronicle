// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Presentation.Management;

namespace FurinaChronicle.App.Exporting;

internal static class GachaExportLayout
{
    internal static VerticalStackLayout Accounts(
        IReadOnlyList<GameAccount> accounts, Guid? lockedAccountId, Dictionary<Guid, CheckBox> checks)
    {
        var layout = new VerticalStackLayout { Spacing = 4 };
        foreach (GameAccount account in accounts)
        {
            bool locked = lockedAccountId == account.Id;
            var check = new CheckBox
            {
                IsChecked = lockedAccountId is null || locked,
                IsEnabled = lockedAccountId is null
            };
            checks.Add(account.Id, check);
            if (OperatingSystem.IsAndroid() && lockedAccountId is not null)
            {
                if (locked) layout.Add(new Label { Text = ManagementTexts.AccountLabel(account) });
                continue;
            }

            string text = OperatingSystem.IsAndroid() ? ManagementTexts.AccountLabel(account) : account.DisplayName ?? account.Uid;
            layout.Add(Option(text, check));
        }
        return layout;
    }

    internal static Grid Option(string text, CheckBox check)
    {
        var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 6 };
        row.Add(new Label { Text = text, VerticalTextAlignment = TextAlignment.Center });
        SemanticProperties.SetDescription(check, text);
        row.Add(check, 1);
        return row;
    }

    internal static Grid Presets(Button compatible, Button minimal, Button reset)
    {
        var presets = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) } };
        presets.Add(compatible);
        presets.Add(minimal, 1);
        if (OperatingSystem.IsAndroid())
        {
            presets.RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)];
            presets.ColumnSpacing = presets.RowSpacing = 8;
            presets.Add(reset, 0, 1);
            Grid.SetColumnSpan(reset, 2);
            foreach (Button button in presets.Children.Cast<Button>())
            {
                button.LineBreakMode = LineBreakMode.WordWrap;
                button.Padding = new Thickness(6, 8);
                button.MinimumHeightRequest = 48;
                button.SetAppThemeColor(VisualElement.BackgroundColorProperty, Color.FromArgb("#EFECFC"), Color.FromArgb("#37314C"));
                button.SetAppThemeColor(Button.TextColorProperty, Color.FromArgb("#422996"), Color.FromArgb("#E3DAFF"));
            }
        }
        else
        {
            presets.ColumnDefinitions.Add(new(GridLength.Star));
            presets.Add(reset, 2);
        }
        return presets;
    }

    internal static View Page(VerticalStackLayout options, Button cancel, Button export)
    {
        var actions = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 10 };
        actions.Add(cancel);
        actions.Add(export, 1);
        var scroll = new ScrollView { Content = options };
        if (!OperatingSystem.IsAndroid())
        {
            options.Add(actions);
            return scroll;
        }

        cancel.BackgroundColor = Colors.Transparent;
        cancel.SetAppThemeColor(Button.TextColorProperty, Color.FromArgb("#5036B4"), Color.FromArgb("#CDBDFF"));
        cancel.MinimumHeightRequest = export.MinimumHeightRequest = 48;
        actions.Padding = new Thickness(20, 6, 20, 12);
        var page = new Grid { RowDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        page.Add(scroll);
        page.Add(actions, 0, 1);
        return page;
    }
}
