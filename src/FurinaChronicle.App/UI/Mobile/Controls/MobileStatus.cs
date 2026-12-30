// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.App.UI.Controls;

public sealed class MobileStatus : Label
{
    public MobileStatus()
    {
        IsVisible = false;
        FontSize = 13;
        Margin = new Thickness(2, 4);
        this.SetAppThemeColor(TextColorProperty, Color.FromArgb("#564C77"), Color.FromArgb("#D8CEFA"));
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == TextProperty.PropertyName) IsVisible = !string.IsNullOrWhiteSpace(Text);
    }
}
