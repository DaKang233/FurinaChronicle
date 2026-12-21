// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FurinaChronicle.Windows.Converters;

public sealed class AchievementIconConverter : IValueConverter
{
    private readonly Dictionary<string, BitmapImage> images = new(StringComparer.Ordinal);

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        string path = value is string { Length: > 0 } key
            ? $"AchievementSeries/{key.ToLowerInvariant()}.png" : "Challenge/Navigation/Achievement.png";
        if (!images.TryGetValue(path, out var image))
            images[path] = image = new BitmapImage(new Uri("ms-appx:///Assets/" + path));
        return image;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
