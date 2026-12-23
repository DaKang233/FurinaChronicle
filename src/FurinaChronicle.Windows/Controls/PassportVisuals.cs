// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using System.Globalization;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Passport;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FurinaChronicle.Windows.Controls;

public static class PassportVisuals
{
    private static readonly HttpClient Images = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    })
    {
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 2 * 1024 * 1024
    };

    // The shell and both pickers share a UI thread. Keep only a bounded set of decoded
    // thumbnails in memory, including in-flight requests for the same public URL.
    private static readonly Dictionary<Uri, (DateTimeOffset Loaded, Task<BitmapImage?> Image)> Thumbnails = [];

    public static string AccountName(IsolatedCredentialSummary account) =>
        !string.IsNullOrWhiteSpace(account.Nickname) ? account.Nickname :
        !string.IsNullOrWhiteSpace(account.Label) ? account.Label :
        account.IsManualBinding ? $"UID {account.BoundRoleUid}" : $"MID {account.MaskedMid}";

    public static string AccountType(IsolatedCredentialSummary account) =>
        account.Realm == PassportRealm.Oversea ? AppLanguage.Text("HoYoverse account") : AppLanguage.Text("miHoYo account");

    public static FrameworkElement Account(IsolatedCredentialSummary account) =>
        Row(account.AvatarUrl, AccountName(account), AccountType(account));

    public static ListViewItem Item(object data, FrameworkElement content)
    {
        var item = new ListViewItem
        {
            Tag = data,
            Content = content,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(item, AutomationProperties.GetName(content));
        return item;
    }

    public static FrameworkElement Role(PassportGameRole role)
    {
        string nickname = string.IsNullOrWhiteSpace(role.Nickname) ? AppLanguage.Text("Game role nickname unavailable") : role.Nickname;
        string game = role.GameBiz is GenshinGameRoleIdentity.MainlandGameBiz or GenshinGameRoleIdentity.GlobalGameBiz
            ? AppLanguage.Text("Genshin Impact") : role.GameBiz;
        string region = string.IsNullOrWhiteSpace(role.RegionName) ? role.Region : role.RegionName;
        string level = role.Level > 0 ? $"Lv. {role.Level}" : AppLanguage.Text("Unknown level");
        return Row(role.AvatarUrl, nickname, $"UID {role.Uid} | {game} | {region} | {level}");
    }

    private static Grid Row(Uri? avatar, string title, string subtitle)
    {
        var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 6, 0, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(Avatar(avatar, title, 44));
        var text = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = subtitle, FontSize = 12, Opacity = 0.78, TextWrapping = TextWrapping.Wrap }
            }
        };
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        AutomationProperties.SetName(row, $"{title}，{subtitle}");
        return row;
    }

    public static FrameworkElement Avatar(Uri? source, string label, double size)
    {
        var picture = new PersonPicture
        {
            Width = size,
            Height = size,
            VerticalAlignment = VerticalAlignment.Center,
            DisplayName = label,
            Initials = string.IsNullOrWhiteSpace(label) ? string.Empty : StringInfo.GetNextTextElement(label.Trim())
        };
        if (PassportAvatar.IsTrusted(source)) _ = SetPictureAsync(picture, source!);
        return picture;
    }

    private static async Task SetPictureAsync(PersonPicture picture, Uri source)
    {
        if (await ThumbnailAsync(source) is { } image) picture.ProfilePicture = image;
    }

    private static Task<BitmapImage?> ThumbnailAsync(Uri source)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (!Thumbnails.TryGetValue(source, out var entry) || now - entry.Loaded > TimeSpan.FromMinutes(5))
        {
            if (Thumbnails.Count >= 32) Thumbnails.Remove(Thumbnails.Keys.First());
            Thumbnails[source] = entry = (now, LoadAsync(source));
        }
        return entry.Image;
    }

    private static async Task<BitmapImage?> LoadAsync(Uri source)
    {
        try
        {
            using var bytes = new MemoryStream(await Images.GetByteArrayAsync(source));
            using var stream = bytes.AsRandomAccessStream();
            // The same thumbnail can move between monitors. Size enough pixels for the
            // 44 DIP list portrait at 400% without changing any XAML layout dimensions.
            var image = new BitmapImage { DecodePixelWidth = 176 };
            await image.SetSourceAsync(stream);
            return image;
        }
        catch (Exception)
        {
            // Offline and invalid images both leave the initials in place.
            return null;
        }
    }
}
