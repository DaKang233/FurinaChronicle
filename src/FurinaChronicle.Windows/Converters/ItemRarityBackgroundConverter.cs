// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FurinaChronicle.Windows.Converters;

public sealed class ItemRarityBackgroundConverter : IValueConverter
{
    public static BitmapImage Create(int? rarity) =>
        new(new Uri($"ms-appx:///Assets/ItemRarity/{ItemRarityPresentation.Background(rarity)}"));

    public object Convert(object value, Type targetType, object parameter, string language) =>
        Create(value as int?);

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
