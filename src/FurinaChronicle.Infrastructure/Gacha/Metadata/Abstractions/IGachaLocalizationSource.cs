// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Gacha;

namespace FurinaChronicle.Infrastructure.Gacha.Metadata.Abstractions;

public interface IGachaLocalizationSource
{
    Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> LoadAsync(
        GachaGame game,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> LoadDisplayAsync(
        GachaGame game,
        CancellationToken cancellationToken = default) => LoadAsync(game, cancellationToken);

    Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> LoadLegacyImportAsync(
        GachaGame game,
        CancellationToken cancellationToken = default) => LoadAsync(game, cancellationToken);
}
