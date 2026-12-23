// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Passport;

namespace FurinaChronicle.Services.Gacha.Refreshing;

public interface ISTokenGachaUrlProvider
{
    Task<Uri> CreateAsync(
        PassportAccount passportAccount,
        GameAccount gameAccount,
        CancellationToken cancellationToken = default);
}

public interface IWindowsGachaCacheUrlProvider
{
    bool IsSupported { get; }

    Task<Uri> FindAsync(
        string gameInstallationPath,
        GameServerRegion region,
        CancellationToken cancellationToken = default,
        GachaSystem system = GachaSystem.Prayer);
}

public sealed class GachaCacheLinkNotFoundException()
    : IOException("No gacha URL was found in the Genshin web cache.");

public interface IGachaLogClient
{
    Task<GachaRemotePage> GetPageAsync(
        Uri sourceUrl,
        string gachaType,
        string? endId,
        CancellationToken cancellationToken = default,
        int page = 1);
}
