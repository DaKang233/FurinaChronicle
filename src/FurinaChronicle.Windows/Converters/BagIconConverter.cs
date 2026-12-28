// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.History;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FurinaChronicle.Windows.Converters;

public sealed class BagIconConverter : IValueConverter
{
    private readonly Dictionary<string, BitmapImage> cache = new(StringComparer.Ordinal);
    private readonly Queue<string> order = new();

    public object? Convert(object value, Type targetType, object parameter, string language) =>
        value is BagItemCard card ? Load(card) : null;

    internal BitmapImage? Load(BagItemCard card)
    {
        if (card.Icon.Length == 0) return null;
        if (cache.TryGetValue(card.Icon, out var image)) return image;
        try
        {
            using var data = card.OpenIcon();
            if (data is null) return null;
            using var input = data.AsRandomAccessStream();
            image = new BitmapImage();
            image.SetSource(input);
            if (order.Count >= 192) cache.Remove(order.Dequeue());
            order.Enqueue(card.Icon);
            cache[card.Icon] = image;
            return image;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
