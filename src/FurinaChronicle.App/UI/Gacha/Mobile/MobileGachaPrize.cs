// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Presentation.Gacha;

namespace FurinaChronicle.App.UI.Gacha;

public sealed class MobileGachaPrize(GachaReadOnlyRow row) : GachaItemArtwork(row.Image)
{
    public GachaReadOnlyRow Row { get; } = row;
    public bool HasInterval => Row.IntervalPulls.HasValue;
    public string Value => Row.HasCount ? $"× {Row.CountText}" : Row.Subtitle ?? "—";
    public string Description => $"{Row.Name} · {Value} {Row.DetailText}";
    public Rect BarBounds => new(0, 0, Row.IntervalRatio, 1);
    public string CompactValue => Row.HasCount ? $"× {Row.CountText}" : Row.IntervalPulls?.ToString() ?? "—";
    public Color BarColor => Color.FromArgb(Row.IntervalRatio switch
    {
        < 0.5 => "#169881",
        < 0.8 => "#D79023",
        _ => "#DF6478"
    });
}
