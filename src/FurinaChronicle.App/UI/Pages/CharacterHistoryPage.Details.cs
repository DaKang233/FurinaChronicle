// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.App.UI.Gacha;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Presentation.History;
using Microsoft.Maui.Controls.Shapes;
#if ANDROID
using Microsoft.Maui.Platform;
#endif

namespace FurinaChronicle.App.UI.Pages;

public partial class CharacterHistoryPage
{
    private ItemStateObservation? profileObservation;
    private IReadOnlyList<InventoryStateEntry> profileEntries = [];
    private CancellationTokenSource? profileMetadataRequest;

    private void RenderProfilePicker(ItemStateObservation? observation)
    {
        if (observation?.Kind != InventoryItemKind.Character)
            observation = null;
        ObservationDetailLabel.IsVisible = observation is null;
        HistoryList.IsVisible = observation is null;
#if ANDROID
        ProfileContent.IsVisible = ProfilePicker.IsVisible = observation is not null;
#else
        ProfileScroll.IsVisible = ProfilePicker.IsVisible = observation is not null;
#endif
        if (ReferenceEquals(profileObservation, observation)) return;

#if !ANDROID
        CloseCharacterSheet();
#endif
        string? previous = SelectedProfile()?.TypeId;
        profileObservation = observation;
        var language = observation is null ? null : GameText.RecordLanguage(observation.Provenance);
        profileEntries = observation is null ? [] : CharacterDetailPresentation.Characters(observation);
        ProfilePicker.ItemsSource = profileEntries.Select(entry =>
            $"{CharacterDetailPresentation.DisplayName(entry, metadata, language)} · {CharacterDetailPresentation.Level(entry.Level)}").ToArray();
        int index = Array.FindIndex(profileEntries.ToArray(), entry => entry.TypeId == previous);
        ProfilePicker.SelectedIndex = index >= 0 ? index : profileEntries.Count > 0 ? 0 : -1;
        SelectProfile();
    }

    private InventoryStateEntry? SelectedProfile() => ProfilePicker.SelectedIndex is >= 0 &&
        ProfilePicker.SelectedIndex < profileEntries.Count ? profileEntries[ProfilePicker.SelectedIndex] : null;

    private void OnProfileChanged(object? sender, EventArgs args) => SelectProfile();

    private async void SelectProfile()
    {
        profileMetadataRequest?.Cancel();
        RenderProfile();
        if (SelectedProfile() is not { CharacterDetail: not null } entry || profileObservation is not { } observation) return;
        using var request = new CancellationTokenSource();
        profileMetadataRequest = request;
        try
        {
            var enriched = await CharacterDetailPresentation.WithMetadataAsync(entry, metadata, request.Token,
                GameText.RecordLanguage(observation.Provenance));
            if (ReferenceEquals(profileMetadataRequest, request) && !request.IsCancellationRequested)
                RenderProfile(enriched);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            // Metadata is optional and the official fields are already shown.
        }
        finally
        {
            if (ReferenceEquals(profileMetadataRequest, request)) profileMetadataRequest = null;
        }
    }

    private void RenderProfile(CharacterDetail? enriched = null)
    {
        ProfileContent.Clear();
        if (profileObservation is not { } observation || SelectedProfile() is not { } entry) return;
        var language = GameText.RecordLanguage(observation.Provenance);
        var detail = enriched ?? CharacterDetailPresentation.DisplayDetail(entry, metadata, language);
        var properties = CharacterDetailPresentation.DisplayProperties(observation);

        var header = ProfileHeader(entry, detail, detail?.Name ??
            CharacterDetailPresentation.DisplayName(entry, metadata, language));
#if ANDROID
        ProfileContent.Add(ProfileCard(header));
#else
        ProfileContent.Add(header);
        var copy = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 6 };
        copy.Add(ProfileButton(AppLanguage.Text("Copy character"), () => CopyProfileAsync(CharacterDetailPresentation.Export(observation, entry))));
        copy.Add(ProfileButton(AppLanguage.Text("Copy full snapshot"), () => CopyProfileAsync(CharacterDetailPresentation.Export(observation))), 1, 0);
        ProfileContent.Add(copy);
#endif
        if (detail is null)
        {
            ProfileContent.Add(ProfileLabel(AppLanguage.Text("This snapshot contains a character summary.")));
            return;
        }

        var constellations = ProfileWrap();
        foreach (var item in (detail.Constellations ?? []).OrderBy(item => item.Position))
            constellations.Add(ProfileSkill(item.Name ?? AppLanguage.Format($"Constellation {item.Position}"), item.Icon, item.Unlocked,
                item.Position is int pos ? $"C{pos}" : AppLanguage.Text("Constellations"), AppLanguage.Text("Constellation details"), CharacterDetailPresentation.Mechanics(item.Description, item.Enhancement), null));
        if (constellations.Children.Count != 0) ProfileContent.Add(ProfileCard(AppLanguage.Text("Constellations"), constellations));

        var talents = ProfileWrap();
        foreach (var item in CharacterDetailPresentation.VisibleTalents(detail, developerMode.IsEnabled))
            talents.Add(ProfileSkill(item.Name ?? AppLanguage.Format($"Talent {item.Id}"), item.Icon, item.Unlocked,
                item.Level is int level ? $"Lv.{level}" : AppLanguage.Text("Talents"), AppLanguage.Text("Talent details"), CharacterDetailPresentation.Mechanics(item.Description, item.Enhancement),
                item.Attributes, item.Level));
        if (talents.Children.Count != 0) ProfileContent.Add(ProfileCard(AppLanguage.Text("Talents"), talents));

        var attributes = new VerticalStackLayout { Spacing = 3 };
        attributes.Add(ProfileStats(CharacterDetailPresentation.Overview(detail, properties)));
        attributes.Add(ProfileButton(AppLanguage.Text("All attributes"), async () =>
        {
            var groups = new VerticalStackLayout { Spacing = 6 };
            foreach (var (name, stats) in CharacterDetailPresentation.AllGroups(detail))
            {
                groups.Add(ProfileLabel(name, 16, true));
                groups.Add(ProfileStats(stats.Select(stat => CharacterDetailPresentation.Project(stat, properties))));
            }
            await ShowCharacterSheetAsync(AppLanguage.Text("All attributes"), groups);
        }));
        ProfileContent.Add(ProfileCard(AppLanguage.Text("Character attributes"), attributes));

        if (detail.Weapon is { } weapon)
        {
            var card = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 10 };
            card.Add(ProfileItemIcon(weapon.Icon, weapon.Rarity));
            var info = new VerticalStackLayout { Spacing = 3 };
            info.Add(ProfileLabel(weapon.Name ?? AppLanguage.Format($"Weapon {weapon.Id}"), 16, true));
            info.Add(ProfileLabel(AppLanguage.Format($"{CharacterDetailPresentation.Level(weapon.Level)} · Refinement {weapon.Refinement?.ToString() ?? AppLanguage.Text("Unknown")}")));
            info.Add(ProfileLabel(CharacterDetailPresentation.Ascension(weapon.Ascension)));
            info.Add(ProfileStats(CharacterDetailPresentation.WeaponStats(weapon, properties)));
            card.Add(info, 1, 0);
            ProfileContent.Add(ProfileCard(card));
        }
        foreach (var artifact in (detail.Artifacts ?? []).OrderBy(item => item.Slot))
            ProfileContent.Add(ArtifactCard(artifact, properties));
        if (enriched is null) _ = ProfileScroll.ScrollToAsync(0, 0, false);
    }

    private static Grid ProfileHeader(InventoryStateEntry entry, CharacterDetail? detail, string displayName)
    {
        int? rank = detail?.Rarity ?? detail?.Roster?.Rarity;
        var header = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 10 };
        var avatar = ProfileItemIcon(CharacterDetailPresentation.First(detail?.Icon, detail?.Roster?.Icon), rank);
#if ANDROID
        avatar.IconSource ??= "nav_avatar.png";
#endif
        avatar.VerticalOptions = LayoutOptions.Center;
        header.Add(avatar);

#if ANDROID
        return MobileProfileHeader(header, displayName, entry, detail, rank);
#else
        var text = new VerticalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        var name = new Grid
        {
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) },
            ColumnSpacing = 5,
        };
        if (CharacterDetailPresentation.ElementAssetName(detail?.Element) is { } asset)
            name.Add(LocalIcon(asset, 21));
        name.Add(ProfileLabel(displayName, 19, true), 1, 0);
        name.Add(ProfileLabel(CharacterDetailPresentation.Level(entry.Level)), 2, 0);
        name.Add(GoldLabel(CharacterDetailPresentation.Rarity(rank), 13), 3, 0);
        text.Add(name);

        var progress = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing = 5 };
        progress.Add(ProfileLabel(CharacterDetailPresentation.Ascension(detail?.Ascension)));
        progress.Add(MonochromeIcon(LocalIcon("ui_icon_fetter.png", 17)), 1, 0);
        progress.Add(ProfileLabel(detail?.Friendship is int friendship ? AppLanguage.Format($"Companionship {friendship}") : AppLanguage.Text("Unknown companionship level")), 2, 0);
        text.Add(progress);
        header.Add(text, 1, 0);
        return header;
#endif
    }

    private async Task CopyProfileAsync(string value)
    {
        try
        {
            await Clipboard.Default.SetTextAsync(value);
            StatusLabel.Text = AppLanguage.Text("Character data copied");
        }
        catch (Exception)
        {
            StatusLabel.Text = AppLanguage.Text("Could not copy. Try again.");
        }
    }

    private View ProfileSkill(string name, string? icon, bool? unlocked, string badge, string sheetTitle, string? description,
        IReadOnlyList<CharacterTalentValue>? attributes, int? talentLevel = null)
    {
        var tile = new Grid { WidthRequest = 48, HeightRequest = 48 };
        tile.Add(SkillArtwork(icon, 38, talentLevel.HasValue ? AppLanguage.Text("Talents") : badge));
        if (talentLevel is int level)
        {
            var number = ProfileLabel(level.ToString(), 12, true);
            number.TextColor = Colors.White;
            number.HorizontalTextAlignment = TextAlignment.Center;
            tile.Add(new Border
            {
                Content = number, MinimumWidthRequest = 19, Padding = new Thickness(4, 0), StrokeThickness = 0,
                BackgroundColor = Color.FromArgb("#EB232632"), StrokeShape = new RoundRectangle { CornerRadius = 6 },
                HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.End,
            });
        }
        if (unlocked == false)
        {
            var lockIcon = LocalIcon("ui_icon_locked.png", 16);
            lockIcon.HorizontalOptions = talentLevel.HasValue ? LayoutOptions.Start : LayoutOptions.End;
            lockIcon.VerticalOptions = LayoutOptions.End;
            tile.Add(lockIcon);
        }
        SemanticProperties.SetDescription(tile, name + (talentLevel.HasValue ? " " + badge : "") + (unlocked == false ? AppLanguage.Text(" (locked)") : ""));
        var gesture = new TapGestureRecognizer();
        gesture.Tapped += async (_, _) =>
        {
            var panel = new VerticalStackLayout { Spacing = 8 };
            if (ProfileArtwork(icon, 56) is { } sheetArtwork) panel.Add(SkillFrame(sheetArtwork));
            panel.Add(ProfileLabel(name + " · " + badge, 18, true));
            var intro = ProfileRichLabel(description ?? AppLanguage.Text("No description available"));
            panel.Add(intro);
            if (attributes is { Count: > 0 })
            {
                var values = new VerticalStackLayout { Spacing = 5, IsVisible = false };
                foreach (var value in attributes)
                {
                    var row = new Grid
                    {
                        ColumnDefinitions = { new(new GridLength(4, GridUnitType.Star)), new(new GridLength(5, GridUnitType.Star)) },
                        ColumnSpacing = 10,
                    };
                    row.Add(ProfileRichLabel(value.Name ?? "—"));
                    var number = ProfileRichLabel(value.Value ?? "—");
                    number.HorizontalTextAlignment = TextAlignment.End;
                    row.Add(number, 1, 0);
                    values.Add(row);
                }
#if ANDROID
                var tabs = new UI.Controls.MobileSegments();
                tabs.Configure(index =>
                {
                    intro.IsVisible = index == 0;
                    values.IsVisible = index == 1;
                }, AppLanguage.Text("Description"), AppLanguage.Text("Detailed attributes"));
#else
                var tabs = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 8 };
                tabs.Add(ProfileButton(AppLanguage.Text("Description"), () =>
                {
                    intro.IsVisible = true;
                    values.IsVisible = false;
                    return Task.CompletedTask;
                }));
                tabs.Add(ProfileButton(AppLanguage.Text("Detailed attributes"), () =>
                {
                    intro.IsVisible = false;
                    values.IsVisible = true;
                    return Task.CompletedTask;
                }), 1, 0);
#endif
                panel.Children.Insert(panel.Children.IndexOf(intro), tabs);
                panel.Add(values);
            }
            await ShowCharacterSheetAsync(sheetTitle, panel);
        };
        tile.GestureRecognizers.Add(gesture);
        return tile;
    }

    private static Border SkillArtwork(string? icon, double size, string fallback)
    {
        if (ProfileArtwork(icon, size) is { } artwork) return SkillFrame(artwork);
        var text = ProfileLabel(fallback, 12, true);
        text.WidthRequest = text.HeightRequest = size;
        text.HorizontalTextAlignment = text.VerticalTextAlignment = TextAlignment.Center;
        text.TextColor = Colors.White;
        return SkillFrame(text);
    }

    private static Border SkillFrame(View content) =>
        new()
        {
            Padding = 2, StrokeThickness = 0, Margin = 3, HorizontalOptions = LayoutOptions.Start,
            StrokeShape = new RoundRectangle { CornerRadius = 7 },
            Content = content, BackgroundColor = Color.FromArgb("#4B505E"),
        };

    private async Task ShowCharacterSheetAsync(string title, View content)
    {
#if ANDROID
        await UI.Controls.MobileSheet.ShowAsync(this, title, content, closeAutomationId: "CloseCharacterSheet");
#else
        CharacterSheetTitle.Text = title;
        CharacterSheetContent.Clear();
        CharacterSheetContent.Add(content);
        CharacterSheet.TranslationY = Height > 0 ? Height : 600;
        CharacterOverlay.IsVisible = true;
        await CharacterSheetScroll.ScrollToAsync(0, 0, false);
        await CharacterSheet.TranslateToAsync(0, 0, 180, Easing.CubicOut);
#endif
    }

#if !ANDROID
    private void OnCloseCharacterSheet(object? sender, EventArgs args) => CloseCharacterSheet();

    private void CloseCharacterSheet()
    {
        if (CharacterOverlay is null || !CharacterOverlay.IsVisible) return;
        CharacterOverlay.IsVisible = false;
        CharacterSheetContent.Clear();
    }

    protected override bool OnBackButtonPressed()
    {
        if (!CharacterOverlay.IsVisible) return base.OnBackButtonPressed();
        CloseCharacterSheet();
        return true;
    }
#endif

    private static Grid ProfileStats(IEnumerable<CharacterStatView> stats)
    {
        // All rows reserve an icon slot and share the boundary between base and signed bonus.
        var table = new Grid
        {
            ColumnDefinitions = { new(new GridLength(16)), new(GridLength.Star),
                new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto) },
            ColumnSpacing = 5, RowSpacing = 3,
        };
        foreach (var stat in stats)
        {
            int row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new(GridLength.Auto));
            if (ProfileArtwork(stat.Icon, 16) is { } icon) table.Add(MonochromeIcon(icon), 0, row);
            var name = ProfileLabel(stat.Name, 13);
            table.Add(name, 1, row);
            if (stat.Base is { } basic && stat.SignedBonus is { } bonus)
            {
                table.Add(RightLabel(basic, 13), 2, row);
                var addition = ProfileLabel(bonus, 13);
                addition.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb("#457703"), Color.FromArgb("#90CE39"));
                table.Add(addition, 3, row);
            }
            else
            {
                Grid.SetColumnSpan(name, 3);
            }
            var total = RightLabel(stat.Total, 13, true);
            total.MinimumHeightRequest = 28;
            total.VerticalTextAlignment = TextAlignment.Center;
            total.Margin = new Thickness(6, 0, 0, 0);
            table.Add(total, 4, row);
        }
        return table;
    }

    private static Border ArtifactCard(CharacterArtifact artifact, CharacterResponseMetadata? metadata)
    {
        var heading = new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Spacing = 3 };
        var title = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 5 };
        title.Add(ProfileLabel(artifact.Name ?? AppLanguage.Format($"Artifact {artifact.Id}"), 16, true));
        if (artifact.Level is int level) title.Add(GoldLabel($"+{level}", 14), 1, 0);
        heading.Add(title);
        var subtitle = string.Join(" · ", new[] { artifact.Set?.Name, artifact.SlotName }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (subtitle.Length > 0) heading.Add(ProfileLabel(subtitle, 12));

        var content = new VerticalStackLayout { Spacing = 6 };
        content.Add(WithProfileIcon(heading, artifact.Icon, artifact.Rarity));
        if (artifact.MainStat is { } main)
        {
            content.Add(ProfileDivider());
            content.Add(ArtifactLine(main, metadata, true));
        }
        if (artifact.SubStats is { Count: > 0 } subs)
        {
            content.Add(ProfileDivider());
            foreach (var sub in subs) content.Add(ArtifactLine(sub, metadata, false));
        }
        return ProfileCard(content);
    }

    private static Grid ArtifactLine(CharacterArtifactStat stat, CharacterResponseMetadata? metadata, bool main)
    {
        var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8 };
        var name = ProfileLabel(CharacterDetailPresentation.StatName(stat.PropertyId, metadata), main ? 15 : 13, main);
        if (!main && stat.Hits is int hits)
        {
            var count = new Span { Text = $"  ×{hits}", FontAttributes = FontAttributes.Bold };
            count.SetAppThemeColor(Span.TextColorProperty, GoldLight, GoldDark);
            name.FormattedText = new FormattedString { Spans = { new Span { Text = name.Text }, count } };
        }
        row.Add(name);
        row.Add(RightLabel(stat.Value ?? "—", main ? 15 : 13, main), 1, 0);
        return row;
    }

    private static BoxView ProfileDivider() => new() { HeightRequest = 1, Opacity = 0.18 };

    private static GachaItemIconView ProfileItemIcon(string? icon, int? rarity) =>
        new() { IconSource = ArtworkSource(icon), IconSize = 57, CardWidth = 57, RankType = rarity,
            ShowItemName = false, ShowDetailText = false, VerticalOptions = LayoutOptions.Start };

    private static Grid WithProfileIcon(View body, string? icon, int? rarity)
    {
        var grid = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8 };
        grid.Add(body);
        grid.Add(ProfileItemIcon(icon, rarity), 1, 0);
        return grid;
    }

    private static Border ProfileCard(string title, View body)
    {
        var content = new VerticalStackLayout { Spacing = 6 };
        content.Add(ProfileLabel(title, 16, true));
        content.Add(body);
        return ProfileCard(content);
    }

    private static Border ProfileCard(View content)
    {
#if ANDROID
        return new Border { Content = content, Style = (Style)Application.Current!.Resources["MobileCard"] };
#else
        var card = new Border { Content = content, Padding = 10, StrokeShape = new RoundRectangle { CornerRadius = 9 } };
        card.SetAppThemeColor(BackgroundColorProperty, Color.FromArgb("#F5F5F8"), Color.FromArgb("#262831"));
        return card;
#endif
    }

    private static FlexLayout ProfileWrap() => new() { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };

    private static Label ProfileLabel(string text, double size = 14, bool bold = false) =>
        new() { Text = text, FontSize = size, FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
            VerticalOptions = LayoutOptions.Center };

    private static Label RightLabel(string text, double size, bool bold = false)
    {
        var label = ProfileLabel(text, size, bold);
        label.HorizontalTextAlignment = TextAlignment.End;
        return label;
    }

    private static readonly Color GoldLight = Color.FromArgb("#986300");
    private static readonly Color GoldDark = Color.FromArgb("#E7AA36");

    private static Label GoldLabel(string text, double size)
    {
        var label = ProfileLabel(text, size, true);
        label.SetAppThemeColor(Label.TextColorProperty, GoldLight, GoldDark);
        return label;
    }

    private static Button ProfileButton(string text, Func<Task> action)
    {
        var button = new Button { Text = text };
#if ANDROID
        button.Style = (Style)Application.Current!.Resources["MobileTonal"];
#endif
        button.Clicked += async (_, _) => await action();
        return button;
    }

    private static Label ProfileRichLabel(string source)
    {
        var formatted = new FormattedString();
        foreach (var run in HoYoRichText.Parse(source))
        {
            var span = new Span { Text = run.Text,
                FontAttributes = (run.Bold ? FontAttributes.Bold : FontAttributes.None) |
                    (run.Italic ? FontAttributes.Italic : FontAttributes.None),
                TextDecorations = run.Underline ? TextDecorations.Underline : TextDecorations.None };
            if (run.Size is int size) span.FontSize = size;
            if (run.Color is { Length: >= 7 } color) span.TextColor = Color.FromArgb(color[..7]);
            formatted.Spans.Add(span);
        }
        return new Label { FormattedText = formatted };
    }

    private static Image? ProfileArtwork(string? url, double size) => ArtworkSource(url) is { } source
        ? new Image { Source = source, WidthRequest = size, HeightRequest = size, Aspect = Aspect.AspectFit } : null;

    private static ImageSource? ArtworkSource(string? url) =>
        CharacterDetailPresentation.ArtworkUri(url) is { } uri ? ImageSource.FromUri(uri) : null;

    private static Image LocalIcon(string filename, double size) =>
        new() { Source = filename, WidthRequest = size, HeightRequest = size, Aspect = Aspect.AspectFit };

    private static Image MonochromeIcon(Image image)
    {
#if ANDROID
        // The stat and friendship PNGs are white masks. Tint the view so late image loads
        // and theme changes both preserve transparency, without editing the shared source.
        image.HandlerChanged += static (sender, _) => ApplyIconTint((Image)sender!);
        image.SetAppThemeColor(IconTintProperty, Colors.Black, Colors.White);
#endif
        return image;
    }

#if ANDROID
    private static readonly BindableProperty IconTintProperty = BindableProperty.CreateAttached(
        "IconTint", typeof(Color), typeof(CharacterHistoryPage), Colors.White,
        propertyChanged: static (bindable, _, _) => ApplyIconTint((Image)bindable));

    private static void ApplyIconTint(Image image)
    {
        if (image.Handler?.PlatformView is Android.Widget.ImageView view && image.GetValue(IconTintProperty) is Color color)
            view.ImageTintList = Android.Content.Res.ColorStateList.ValueOf(color.ToPlatform());
    }
#endif
}
