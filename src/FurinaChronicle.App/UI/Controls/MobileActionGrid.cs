// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App.UI.Controls;

public sealed class MobileActionGrid : Grid
{
    private int displayedColumns;

    public MobileActionGrid() => SizeChanged += OnGridSizeChanged;

    private void OnGridSizeChanged(object? sender, EventArgs e)
    {
        if (Width <= 0 || Children.Count == 0) return;

        bool dataGrid = Children[0] is MobileActionRow;
        bool chinese = AppLanguage.Culture.Name == AppLanguage.SimplifiedChinese;
        double scale = MobileFontScale;
        bool Fits(int count, double minWidth) =>
            Width >= minWidth * scale * count + ColumnSpacing * (count - 1);

        int columns;
        if (!dataGrid) columns = Fits(4, chinese ? 54 : 77) ? 4 : 2;
        else if (Fits(3, chinese ? 192 : 220)) columns = 3;
        else columns = Fits(2, chinese ? 128 : 152) ? 2 : 1;
        if (columns == displayedColumns) return;
        displayedColumns = columns;

        if (ColumnDefinitions.Count != columns)
        {
            ColumnDefinitions.Clear();
            for (int i = 0; i < columns; i++)
                ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        }
        RowDefinitions.Clear();
        for (int i = 0; i < Children.Count; i++)
        {
            if (i % columns == 0) RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            IView child = Children[i];
            SetRow(child, i / columns);
            SetColumn(child, i % columns);
            if (child is MobileActionRow row) row.DisplayAsTile(columns == 2);
        }
    }

    internal static double MobileFontScale
    {
        get
        {
#if ANDROID
            return Math.Max(1, Platform.CurrentActivity?.Resources?.Configuration?.FontScale ?? 1);
#else
            return 1;
#endif
        }
    }
}
