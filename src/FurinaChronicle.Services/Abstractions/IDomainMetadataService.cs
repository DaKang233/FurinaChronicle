// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Metadata;

namespace FurinaChronicle.Services.Abstractions;

/// <summary>
/// Resolves display metadata for domain type IDs and challenge schedules.
/// Implementations must never fail the surrounding history query: a missing
/// source degrades to null so the caller can fall back to raw IDs.
/// </summary>
public interface IDomainMetadataService
{
    /// <summary>Offline display names only. Never resolves a data identity from text.</summary>
    IReadOnlyDictionary<string, string>? GetDisplayNames(DisplayNameKind kind, string typeId) => null;

    ValueTask<DomainItemMetadata?> ResolveItemAsync(
        InventoryItemKind kind,
        string typeId,
        CancellationToken cancellationToken = default);

    ValueTask<CharacterMechanicsMetadata?> ResolveCharacterMechanicsAsync(
        string typeId, IReadOnlyList<CharacterTalent> observedTalents,
        CancellationToken cancellationToken = default) => ValueTask.FromResult<CharacterMechanicsMetadata?>(null);

    ValueTask<ChallengeScheduleMetadata?> ResolveScheduleAsync(
        ChallengeMode mode,
        string seasonId,
        CancellationToken cancellationToken = default);
}
