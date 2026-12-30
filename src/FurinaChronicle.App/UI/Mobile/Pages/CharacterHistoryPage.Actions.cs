// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.UI.Pages;

public partial class CharacterHistoryPage
{
    private async void OnMoreClicked(object? sender, EventArgs e)
    {
        if (operation is not null) return;
        var profile = SelectedProfile();
        var observation = profileObservation;
        string compare = AppLanguage.Text("Compare snapshots");
        string validate = AppLanguage.Text("Validate in isolation");
        string copy = AppLanguage.Text("Copy character");
        string copyAll = AppLanguage.Text("Copy full snapshot");
        string? choice = await MobileSheet.ShowAsync(this, AppLanguage.Text("Character options"),
            new Label { Text = ObservationPicker.SelectedItem as string, FontSize = 14 },
            profile is not null && observation is not null ? [compare, copy, copyAll, validate] : [compare, validate]);
        if (choice == compare) OnCompareClicked(sender, e);
        else if (choice == validate) OnValidateClicked(sender, e);
        else if (profile is not null && observation is not null)
        {
            if (choice == copy) await CopyProfileAsync(CharacterDetailPresentation.Export(observation, profile));
            else if (choice == copyAll) await CopyProfileAsync(CharacterDetailPresentation.Export(observation));
        }
    }

    private static Grid MobileProfileHeader(Grid header, string displayName, InventoryStateEntry entry,
        CharacterDetail? detail, int? rank)
    {
        var text = new VerticalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        var name = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 5 };
        if (CharacterDetailPresentation.ElementAssetName(detail?.Element) is { } asset) name.Add(LocalIcon(asset, 21));
        name.Add(ProfileLabel(displayName, 19, true), 1);
        text.Add(name);
        var progress = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        progress.Add(ProfileLabel(CharacterDetailPresentation.Level(entry.Level) + "   "));
        progress.Add(GoldLabel(CharacterDetailPresentation.Rarity(rank), 13));
        text.Add(progress);
        text.Add(ProfileLabel(CharacterDetailPresentation.Ascension(detail?.Ascension) + "  ·  " +
            (detail?.Friendship is int value ? AppLanguage.Format($"Companionship {value}") : AppLanguage.Text("Unknown companionship level")), 13));
        header.Add(text, 1);
        return header;
    }
}
