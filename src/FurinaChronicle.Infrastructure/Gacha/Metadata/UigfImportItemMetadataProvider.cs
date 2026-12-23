// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Gacha.Metadata;
using FurinaChronicle.Infrastructure.ThirdParty;
using FurinaChronicle.Services.Gacha.Abstractions;

namespace FurinaChronicle.Infrastructure.Gacha.Metadata;

/// <summary>Completes missing descriptive fields in UIGF files by their explicit item ID.</summary>
public sealed class UigfImportItemMetadataProvider(IGachaItemMetadataProvider? fallback = null)
    : IGachaItemMetadataProvider
{
    public ValueTask<GachaItemMetadata?> FindByIdAsync(
        GachaGame game, string itemId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        GachaItemMetadata? item = game switch
        {
            GachaGame.GenshinImpact => ThirdPartyItemCatalog.FindPrayerById(itemId),
            GachaGame.GenshinBeyond => OdeGachaItems.FindById(itemId, "chs"),
            _ => null,
        };
        return item is not null || fallback is null
            ? ValueTask.FromResult(item)
            : fallback.FindByIdAsync(game, itemId, cancellationToken);
    }
}
