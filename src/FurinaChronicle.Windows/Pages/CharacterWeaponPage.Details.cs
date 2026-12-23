// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using System.Globalization;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Metadata;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Windows.Converters;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class CharacterWeaponPage
{
    private sealed record CharacterChoice(InventoryStateEntry Entry, string Label);
    private ItemStateObservation? displayedCharacterObservation;
    private CancellationTokenSource? metadataRequest;

    private void RenderCharacterChoices(ItemStateObservation? observation)
    {
        if (observation?.Kind != InventoryItemKind.Character)
            observation = null;
        DetailBodyText.Visibility = observation is null ? Visibility.Visible : Visibility.Collapsed;
        CharacterList.Visibility = observation is null ? Visibility.Collapsed : Visibility.Visible;
        if (ReferenceEquals(observation, displayedCharacterObservation))
            return;

        string? selectedId = (CharacterList.SelectedItem as CharacterChoice)?.Entry.TypeId;
        displayedCharacterObservation = observation;
        var language = observation is null ? null : GameText.RecordLanguage(observation.Provenance);
        var choices = observation is null ? [] : CharacterDetailPresentation.Characters(observation)
            .Select(entry => new CharacterChoice(entry, $"{CharacterDetailPresentation.DisplayName(entry, characterMetadata, language)}  {CharacterDetailPresentation.Level(entry.Level)}"))
            .ToArray();
        CharacterList.ItemsSource = choices;
        CharacterList.SelectedItem = choices.FirstOrDefault(choice => choice.Entry.TypeId == selectedId) ??
            choices.FirstOrDefault();
        if (choices.Length == 0) SelectCharacterProfile();
    }

    private void OnCharacterChanged(object sender, SelectionChangedEventArgs args) => SelectCharacterProfile();

    private void CancelCharacterMetadata() => metadataRequest?.Cancel();

    private async void SelectCharacterProfile()
    {
        CancelCharacterMetadata();
        RenderCharacterProfile();
        if (CharacterList.SelectedItem is not CharacterChoice choice || displayedCharacterObservation is not { } observation)
            return;
        using var request = new CancellationTokenSource();
        metadataRequest = request;
        try
        {
            if (choice.Entry.CharacterDetail is null)
            {
                var avatar = await characterMetadata.ResolveItemAsync(InventoryItemKind.Character, choice.Entry.TypeId, request.Token);
                if (avatar is not null && ReferenceEquals(metadataRequest, request) && !request.IsCancellationRequested)
                    RenderCharacterProfile(avatar: avatar);
            }
            else
            {
                var enriched = await CharacterDetailPresentation.WithMetadataAsync(choice.Entry, characterMetadata,
                    request.Token, GameText.RecordLanguage(observation.Provenance));
                if (ReferenceEquals(metadataRequest, request) && !request.IsCancellationRequested)
                    RenderCharacterProfile(enriched);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            // The saved official detail is already rendered and remains available.
        }
        finally
        {
            if (ReferenceEquals(metadataRequest, request)) metadataRequest = null;
        }
    }

    private void RenderCharacterProfile(CharacterDetail? enriched = null, DomainItemMetadata? avatar = null)
    {
        for (int i = CharacterDetailStack.Children.Count - 1; i > 0; i--)
            CharacterDetailStack.Children.RemoveAt(i);
        if (displayedCharacterObservation is not { } observation ||
            CharacterList.SelectedItem is not CharacterChoice choice)
            return;

        var entry = choice.Entry;
        var detail = enriched ?? CharacterDetailPresentation.DisplayDetail(entry, characterMetadata,
            GameText.RecordLanguage(observation.Provenance));
        CharacterDetailScroll.ChangeView(null, 0, null, true);
        CharacterDetailStack.Children.Add(BuildCharacterHeader(observation, entry, detail, avatar));
        if (detail is null) return;

        var constellations = new ChallengeWrapPanel();
        foreach (var item in (detail.Constellations ?? []).OrderBy(item => item.Position))
            constellations.Children.Add(SkillButton(item.Name ?? AppLanguage.Format($"Constellation {item.Position}"), item.Icon,
                item.Unlocked, CharacterDetailPresentation.Mechanics(item.Description, item.Enhancement),
                position: item.Position));
        if (constellations.Children.Count > 0)
            CharacterDetailStack.Children.Add(CharacterCard(AppLanguage.Text("Constellations"), constellations));

        var talents = new ChallengeWrapPanel();
        foreach (var item in CharacterDetailPresentation.VisibleTalents(detail, developerMode.IsEnabled))
            talents.Children.Add(SkillButton(item.Name ?? AppLanguage.Format($"Talent {item.Id}"), item.Icon, item.Unlocked,
                CharacterDetailPresentation.Mechanics(item.Description, item.Enhancement), talent: item));
        if (talents.Children.Count > 0)
            CharacterDetailStack.Children.Add(CharacterCard(AppLanguage.Text("Talents"), talents));

        var properties = CharacterDetailPresentation.DisplayProperties(observation);
        CharacterDetailStack.Children.Add(BuildAttributeCard(detail, properties));
        if (detail.Weapon is { } weapon)
            CharacterDetailStack.Children.Add(BuildWeaponCard(weapon, properties));
        if (detail.Artifacts is { Count: > 0 } artifacts)
        {
            var cards = artifacts.OrderBy(item => item.Slot)
                .Select(item => ArtifactCard(item, properties));
            CharacterDetailStack.Children.Add(CharacterCard(AppLanguage.Text("Artifacts"), DetailColumns(cards, 520, 8)));
        }
    }

    private FrameworkElement BuildCharacterHeader(ItemStateObservation observation, InventoryStateEntry entry,
        CharacterDetail? detail, DomainItemMetadata? avatar)
    {
        var name = CharacterDetailPresentation.First(detail?.Name, detail?.Roster?.Name, avatar?.Name)
            ?? CharacterDetailPresentation.DisplayName(entry, characterMetadata, GameText.RecordLanguage(observation.Provenance));
        var icon = CharacterDetailPresentation.First(detail?.Icon, detail?.Roster?.Icon, avatar?.IconUrl);
        var rarity = detail?.Rarity ?? detail?.Roster?.Rarity ?? avatar?.Rarity;
        var info = new StackPanel { Spacing = 8 };
        var title = new Grid { ColumnSpacing = 8 };
        if (CharacterDetailPresentation.ElementAssetName(detail?.Element ?? detail?.Roster?.Element) is { } asset)
        {
            title.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            title.Children.Add(CharacterAsset(asset, 24));
        }
        title.ColumnDefinitions.Add(new());
        var heading = CharacterText(name, 26, true);
        heading.Inlines.Add(new Run { Text = "  " + CharacterDetailPresentation.Level(entry.Level),
            FontSize = 16, FontWeight = FontWeights.Normal });
        AddCell(title, heading, title.ColumnDefinitions.Count - 1);
        title.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var stars = GoldText(CharacterDetailPresentation.Rarity(rarity), 14);
        stars.Margin = new(0, 0, 11, 0);
        AddCell(title, stars, title.ColumnDefinitions.Count - 1);
        info.Children.Add(title);

        var progression = new ChallengeWrapPanel { Spacing = 10 };
        progression.Children.Add(CharacterText(CharacterDetailPresentation.Ascension(detail?.Ascension), 16));
        var friendship = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        friendship.Children.Add(new BitmapIcon
        {
            UriSource = new("ms-appx:///Assets/Character/ui_icon_fetter.png"),
            Width = 18, Height = 18, ShowAsMonochrome = true,
        });
        friendship.Children.Add(CharacterText(detail?.Friendship is int value ? AppLanguage.Format($"Friendship {value}") : AppLanguage.Text("Friendship unknown")));
        progression.Children.Add(friendship);
        info.Children.Add(progression);

        var actions = new ChallengeWrapPanel { Spacing = 6 };
        actions.Children.Add(ClipboardAction(AppLanguage.Text("Copy current character"), () => CharacterDetailPresentation.Export(observation, entry)));
        actions.Children.Add(ClipboardAction(AppLanguage.Text("Copy every character in this snapshot"), () => CharacterDetailPresentation.Export(observation)));
        info.Children.Add(actions);
        if (detail is null)
            info.Children.Add(CharacterText(entry.Progression is int count
                ? AppLanguage.Format($"Constellation {count} · This snapshot contains a character summary") : AppLanguage.Text("This snapshot contains a character summary")));

        return ItemSummary(icon, rarity, "CharacterPortrait", name + AppLanguage.Text(" portrait"), info);
    }

    private FrameworkElement BuildWeaponCard(CharacterWeaponDetail weapon, CharacterResponseMetadata? metadata)
    {
        string name = weapon.Name ?? AppLanguage.Format($"Weapon {weapon.Id}");
        var info = new StackPanel { Spacing = 5 };
        info.Children.Add(DetailPair(CharacterText(name, 18, true),
            GoldText(CharacterDetailPresentation.Rarity(weapon.Rarity), 14)));
        var progression = new ChallengeWrapPanel { Spacing = 12 };
        progression.Children.Add(CharacterText(AppLanguage.Format(
            $"{CharacterDetailPresentation.Level(weapon.Level)} · Refinement {weapon.Refinement?.ToString() ?? AppLanguage.Text("Unknown")}")));
        progression.Children.Add(CharacterText(CharacterDetailPresentation.Ascension(weapon.Ascension)));
        info.Children.Add(progression);
        var stats = CharacterDetailPresentation.WeaponStats(weapon, metadata);
        if (stats.Count > 0) info.Children.Add(StatTable(stats));
        return CharacterCard(AppLanguage.Text("Weapons"), ItemSummary(weapon.Icon, weapon.Rarity, "CharacterWeaponIcon", name + AppLanguage.Text(" icon"), info));
    }

    private static FrameworkElement ItemSummary(string? icon, int? rarity, string id, string label, FrameworkElement info) =>
        icon is null && rarity is null ? info :
            new ItemSummaryPanel(CharacterIcon(icon, rarity, double.NaN, id, label), info);

    private FrameworkElement BuildAttributeCard(CharacterDetail detail, CharacterResponseMetadata? metadata)
    {
        var body = new StackPanel { Spacing = 8 };
        var overview = CharacterDetailPresentation.Overview(detail, metadata);
        body.Children.Add(DetailColumns(overview.Chunk(5).Select(StatTable), 510, 18));
        var sections = new StackPanel { Spacing = 6 };
        foreach (var (name, stats) in CharacterDetailPresentation.AllGroups(detail))
        {
            sections.Children.Add(CharacterText(name, 14, true));
            sections.Children.Add(StatTable(stats.Select(stat => CharacterDetailPresentation.Project(stat, metadata))));
        }
        body.Children.Add(DetailExpander(AppLanguage.Text("All attributes"), sections));
        return CharacterCard(AppLanguage.Text("Character attributes"), body);
    }

    private Grid StatTable(IEnumerable<CharacterStatView> stats)
    {
        // Only the label stretches. Base ends and signed bonus starts at the same two column edges in every row.
        var table = new Grid { ColumnSpacing = 4 };
        table.ColumnDefinitions.Add(new() { Width = new(15) });
        table.ColumnDefinitions.Add(new());
        table.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        table.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        table.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        foreach (var stat in stats)
        {
            int row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new() { Height = GridLength.Auto, MinHeight = 30 });
            // Official property icons are translucent white masks. Keep their alpha, tint with the theme foreground.
            if (CharacterDetailPresentation.ArtworkUri(stat.Icon) is { } uri)
                AddCell(table, new BitmapIcon { UriSource = uri, ShowAsMonochrome = true, Width = 15, Height = 15 }, 0, row);
            var label = CharacterText(stat.Name, 13);
            label.HorizontalAlignment = HorizontalAlignment.Left;
            AddCell(table, label, 1, row);
            if (stat.Base is { } basic && stat.SignedBonus is { } bonus)
            {
                AddCell(table, RightAligned(CharacterText(basic, 13)), 2, row);
                var increase = CharacterText(bonus, 13);
                increase.HorizontalAlignment = HorizontalAlignment.Left;
                increase.Style = (Style)Resources["CharacterBonus"];
                AddCell(table, increase, 3, row);
            }
            else
            {
                Grid.SetColumnSpan(label, 3);
            }
            var total = RightAligned(CharacterText(stat.Total, 13, true));
            total.Margin = new(9, 0, 0, 0);
            AddCell(table, total, 4, row);
        }
        return table;
    }

    private Border ArtifactCard(CharacterArtifact artifact, CharacterResponseMetadata? metadata)
    {
        var body = new StackPanel { Spacing = 6 };
        string name = artifact.Name ?? AppLanguage.Format($"Artifact {artifact.Id}");
        var heading = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var title = CharacterText(name, 16, true);
        heading.Children.Add(artifact.Level is int level ? DetailPair(title, GoldText($"+{level}", 14)) : title);
        var subtitle = string.Join(" · ", new[] { artifact.Set?.Name, artifact.SlotName }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (subtitle.Length != 0) heading.Children.Add(CharacterText(subtitle, 12));
        var icon = CharacterIcon(artifact.Icon, artifact.Rarity, 48, $"CharacterArtifactIcon{artifact.Slot}", name);
        body.Children.Add(WithTrailingIcon(icon, heading));

        if (artifact.MainStat is { } main)
        {
            body.Children.Add(Divider());
            body.Children.Add(ArtifactStat(main, metadata, main: true));
        }
        if (artifact.SubStats is { Count: > 0 } subs)
        {
            body.Children.Add(Divider());
            foreach (var sub in subs) body.Children.Add(ArtifactStat(sub, metadata, main: false));
        }
        return CharacterCardBorder(body);
    }

    private Grid ArtifactStat(CharacterArtifactStat stat, CharacterResponseMetadata? metadata, bool main)
    {
        var label = CharacterText(CharacterDetailPresentation.StatName(stat.PropertyId, metadata), main ? 14 : 13, main);
        FrameworkElement caption = label;
        if (!main && stat.Hits is int hits)
        {
            var group = DetailPair(label, GoldText($"×{hits}", 13));
            group.HorizontalAlignment = HorizontalAlignment.Left;
            caption = group;
        }
        return DetailPair(caption, CharacterText(stat.Value ?? "—", main ? 15 : 13, main));
    }

    private static Button SkillButton(string name, string? icon, bool? unlocked, string? description,
        int? position = null, CharacterTalent? talent = null)
    {
        string? badge = talent?.Level is int rank ? $"Lv.{rank}" : position is int pos ? $"C{pos}" : null;
        // The game supplies white glyphs on transparent backgrounds, including in the light theme.
        var picture = new Grid { Width = 48, Height = 48, CornerRadius = new(5),
            Background = CharacterColor(0x4B, 0x50, 0x5E) };
        var fallback = CharacterText(talent is null ? badge ?? AppLanguage.Text("Info") : AppLanguage.Text("Talents"), 13, true);
        fallback.HorizontalAlignment = HorizontalAlignment.Center;
        fallback.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
        if (talent?.Level is not null) fallback.Margin = new(0, 0, 0, 12);
        picture.Children.Add(fallback);
        if (OfficialCharacterImage(icon, 40) is { } image)
        {
            image.ImageOpened += (_, _) => fallback.Visibility = Visibility.Collapsed;
            picture.Children.Add(image);
        }
        if (talent?.Level is int level)
        {
            var number = CharacterText(level.ToString(CultureInfo.InvariantCulture), 13);
            number.FontWeight = FontWeights.Bold;
            number.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
            AutomationProperties.SetAutomationId(number, $"CharacterTalentLevel{talent.Id}");
            picture.Children.Add(new Border
            {
                Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(220, 22, 24, 31)),
                CornerRadius = new(5), Padding = new(4, 0, 4, 0), Child = number,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            });
        }
        if (unlocked == false)
        {
            var locked = CharacterAsset("ui_icon_locked.png", 16);
            locked.HorizontalAlignment = talent?.Level is null ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            locked.VerticalAlignment = talent?.Level is null ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            picture.Children.Add(locked);
        }
        var button = new Button { Content = picture, Padding = new(2) };
        if (talent is not null) AutomationProperties.SetAutomationId(button, $"CharacterTalent{talent.Id}");
        string label = talent?.Level is null ? name : $"{name} · {badge}";
        AutomationProperties.SetName(button, unlocked == false ? label + AppLanguage.Text(" (locked)") : label);
        ToolTipService.SetToolTip(button, label);
        var mechanics = new StackPanel { Spacing = 6, MaxWidth = 380 };
        mechanics.Children.Add(CharacterText(name + (badge is null ? "" : " · " + badge), 16, true));
        mechanics.Children.Add(CharacterRichText(description ?? AppLanguage.Text("No description available")));
        if (talent?.Attributes is { Count: > 0 } attributes)
        {
            mechanics.Width = 360;
            var stats = new StackPanel { Spacing = 4 };
            foreach (var stat in attributes)
                stats.Children.Add(DetailPair(CharacterRichText(stat.Name ?? "—"), CharacterRichText(stat.Value ?? "—"), wrapValue: true));
            mechanics.Children.Add(DetailExpander(AppLanguage.Text("Detailed attributes"), stats));
        }
        button.Flyout = new Flyout { Content = new ScrollViewer
        {
            MaxHeight = 480,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = mechanics,
        } };
        return button;
    }

    private Button ClipboardAction(string label, Func<string> content)
    {
        var button = new Button { Content = label };
        button.Click += (_, _) =>
        {
            try
            {
                var package = new DataPackage();
                package.SetText(content());
                Clipboard.SetContent(package);
                button.Content = AppLanguage.Text("Copied");
            }
            catch (Exception)
            {
                button.Content = AppLanguage.Text("Could not copy. Try again.");
            }
        };
        return button;
    }

    private static Grid WithTrailingIcon(FrameworkElement icon, FrameworkElement body)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.Children.Add(body);
        Grid.SetColumn(icon, 1);
        grid.Children.Add(icon);
        return grid;
    }

    private static Grid CharacterIcon(string? icon, int? rarity, double size, string? automationId = null, string? label = null)
    {
        var tile = new Grid { Width = size, Height = size, CornerRadius = new(6), VerticalAlignment = VerticalAlignment.Top };
        if (rarity is int quality &&
            new ItemRarityBackgroundConverter().Convert(quality, typeof(ImageSource), null!, "") is ImageSource background)
        {
            var backdrop = new Image { Source = background, Stretch = Stretch.UniformToFill };
            if (automationId is not null) AutomationProperties.SetAutomationId(backdrop, automationId);
            if (label is not null) AutomationProperties.SetName(backdrop, label);
            tile.Children.Add(backdrop);
            tile.Children.Add(new Image { Source = new BitmapImage(new Uri("ms-appx:///Assets/ItemRarity/ui_imgsign_itemicon.png")),
                Stretch = Stretch.UniformToFill });
        }
        if (OfficialCharacterImage(icon, size) is { } image) tile.Children.Add(image);
        return tile;
    }

    private static Image? OfficialCharacterImage(string? url, double size) =>
        CharacterDetailPresentation.ArtworkUri(url) is { } uri
            ? new Image { Source = new BitmapImage(uri), Width = size, Height = size, Stretch = Stretch.Uniform }
            : null;

    private static Image CharacterAsset(string asset, double size) => new()
    {
        Source = new BitmapImage(new Uri("ms-appx:///Assets/Character/" + asset)),
        Width = size, Height = size, Stretch = Stretch.Uniform,
    };

    private Border CharacterCard(string title, FrameworkElement content)
    {
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(CharacterText(title, 16, true));
        body.Children.Add(content);
        return CharacterCardBorder(body);
    }

    private Border CharacterCardBorder(FrameworkElement body) =>
        new() { Child = body, Style = (Style)Resources["CharacterCard"] };

    private static TextBlock CharacterText(string text, double size = 14, bool bold = false) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
    };

    private static TextBlock CharacterRichText(string value)
    {
        var block = CharacterText("");
        foreach (var token in HoYoRichText.Parse(value))
        {
            var run = new Run { Text = token.Text, FontWeight = token.Bold ? FontWeights.Bold : FontWeights.Normal };
            if (token.Italic) run.FontStyle = global::Windows.UI.Text.FontStyle.Italic;
            if (token.Underline) run.TextDecorations = global::Windows.UI.Text.TextDecorations.Underline;
            if (token.Size is int size) run.FontSize = size;
            if (token.Color is { Length: >= 7 } color &&
                uint.TryParse(color.AsSpan(1, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
                run.Foreground = CharacterColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            block.Inlines.Add(run);
        }
        return block;
    }

    private static SolidColorBrush CharacterColor(byte red, byte green, byte blue) =>
        new(global::Windows.UI.Color.FromArgb(255, red, green, blue));
}
