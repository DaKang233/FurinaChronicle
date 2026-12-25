// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Services.Achievements;

/// <summary>
/// One local before/after snapshot written when a player's manual achievement record is created,
/// edited, or explicitly replaced by an imported value. It is stored on this device only and is
/// removed together with the current achievement record; it is not portable history or undo data.
/// </summary>
public sealed record AchievementCorrection(
    Guid ChangeSetId,
    Guid AccountId,
    int AchievementId,
    DataChangeOperationKind OperationKind,
    DataOrigin Origin,
    DateTimeOffset CommittedAt,
    AchievementRecord? Before,
    AchievementRecord After)
{
    public bool IsValid() =>
        ChangeSetId != Guid.Empty &&
        AccountId != Guid.Empty &&
        AchievementId > 0 &&
        CommittedAt > DateTimeOffset.UnixEpoch &&
        Enum.IsDefined(OperationKind) &&
        Enum.IsDefined(Origin) &&
        After is not null && After.IsValid() && After.Id == AchievementId &&
        (Before is null || (Before.IsValid() && Before.Id == AchievementId)) &&
        OperationKind is DataChangeOperationKind.Correction or DataChangeOperationKind.Import;
}
