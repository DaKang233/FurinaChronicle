// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Windows.Converters;

namespace FurinaChronicle.Windows.Pages.Gacha;

public sealed partial class GachaPage
{
    private IReadOnlyList<GachaReadOnlyRow>? artworkRows;
    private GachaArtworkConverter Artwork => (GachaArtworkConverter)Resources["GachaArtwork"];

    private void UpdateArtworkScope(IReadOnlyList<GachaReadOnlyRow> rows)
    {
        if (ReferenceEquals(artworkRows, rows)) return;
        artworkRows = rows;
        Artwork.BeginScope();
    }
}
