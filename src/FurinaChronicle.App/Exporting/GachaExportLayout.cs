// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Presentation.Management;

namespace FurinaChronicle.App.Exporting;

internal static class GachaExportLayout
{
    internal static async Task<T?> ShowAsync<T>(Page owner, ContentPage options, Task<T?> selection) where T : class
    {
        var modal = new NavigationPage(options);
        if (!OperatingSystem.IsAndroid() || owner.Window is not { } window)
        {
            await owner.Navigation.PushModalAsync(modal);
            return await selection;
        }

        options.SetDynamicResource(VisualElement.StyleProperty, "MobilePage");
        modal.SetAppThemeColor(NavigationPage.BarTextColorProperty, Color.FromArgb("#211F38"), Color.FromArgb("#F7F5FF"));
        modal.SetAppThemeColor(NavigationPage.BarBackgroundColorProperty, Colors.White, Color.FromArgb("#211F2C"));

        using var lifetime = new CancellationTokenSource();
        void OnDestroying(object? sender, EventArgs args) => lifetime.Cancel();
        window.Destroying += OnDestroying;
        try
        {
            await owner.Navigation.PushModalAsync(modal);
            return await selection.WaitAsync(lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            window.Destroying -= OnDestroying;
        }
    }

    internal static Picker Selector(string title, System.Collections.IList items)
    {
        Picker picker = OperatingSystem.IsAndroid() ? new MobilePicker() : new Picker();
        picker.Title = title;
        picker.ItemsSource = items;
        picker.SelectedIndex = 0;
        if (OperatingSystem.IsAndroid()) picker.SetDynamicResource(VisualElement.StyleProperty, "MobileSelector");
        return picker;
    }

    internal static View Field(Picker picker)
    {
        if (!OperatingSystem.IsAndroid()) return picker;

        var title = new Label { Text = picker.Title };
        title.SetDynamicResource(VisualElement.StyleProperty, "MobileTitle");
        var card = new Border { Content = new VerticalStackLayout { Children = { title, picker } } };
        card.SetDynamicResource(VisualElement.StyleProperty, "MobileCard");
        card.Padding = new Thickness(16, 12, 16, 4);
        return card;
    }

    internal static Border Accounts(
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
        var card = new Border { Content = layout };
        if (OperatingSystem.IsAndroid()) card.SetDynamicResource(VisualElement.StyleProperty, "MobileCard");
        else card.Padding = 12;
        return card;
    }

    internal static Grid Option(string text, CheckBox check)
    {
        var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 6 };
        var label = new Label { Text = text, VerticalTextAlignment = TextAlignment.Center };
        if (OperatingSystem.IsAndroid())
        {
            check.MinimumWidthRequest = check.MinimumHeightRequest = 48;
            var toggle = new TapGestureRecognizer();
            toggle.Tapped += (_, _) =>
            {
                if (check.IsEnabled) check.IsChecked = !check.IsChecked;
            };
            label.GestureRecognizers.Add(toggle);
        }
        row.Add(label);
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
                button.SetDynamicResource(VisualElement.StyleProperty, "MobileTonal");
                button.Padding = new Thickness(6, 8);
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

        options.Padding = 16;
        options.MaximumWidthRequest = actions.MaximumWidthRequest = 620;
        cancel.SetDynamicResource(VisualElement.StyleProperty, "MobileQuiet");
        export.SetDynamicResource(VisualElement.StyleProperty, "MobileButton");
        actions.Padding = new Thickness(16, 6, 16, 12);
        var page = new Grid { RowDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        page.Add(scroll);
        page.Add(actions, 0, 1);
        return page;
    }
}
