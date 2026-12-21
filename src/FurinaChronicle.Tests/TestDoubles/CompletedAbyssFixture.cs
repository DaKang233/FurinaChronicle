// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Tests.TestDoubles;

internal static class CompletedAbyssFixture
{
    // Two automatically cleared floors, then six played chambers. A zero-star
    // clear requires both timestamps, so use one star for the undated variant.
    public static ChallengeObservation Create(
        Guid accountId, string seasonId, DateTimeOffset completedAt, RecordProvenance provenance,
        bool hasCompletionTime = true)
    {
        var first = new ChallengeParticipant("10000089", null, null, 90, 5);
        var second = new ChallengeParticipant("10000093", null, null, 90, 5);
        int lastStars = hasCompletionTime ? 0 : 1;
        return new ChallengeObservation(
            ChallengeObservationId.New(), accountId, ChallengeMode.SpiralAbyss,
            seasonId, completedAt.AddDays(-1), completedAt.AddDays(1), DataCompleteness.Complete,
            [Floor(11), Floor(12)], provenance,
            spiralAbyssStatistics: new(6, 6, "12-3", 33 + lastStars, isJustSkippedFloor: false, skippedFloor: "10-3"));

        SpiralAbyssFloorResult Floor(int floor) => new(floor, DataCompleteness.Complete,
            Enumerable.Range(1, 3).Select(chamber =>
            {
                int remaining = (12 - floor) * 3 + 3 - chamber;
                var end = completedAt.AddMinutes(-2 * remaining);
                var upper = OccurrenceTime.At(end.AddMinutes(-1), TimePrecision.Second);
                var lower = remaining == 0 && !hasCompletionTime
                    ? OccurrenceTime.Unknown : OccurrenceTime.At(end, TimePrecision.Second);
                return new SpiralAbyssChamberResult(chamber, remaining == 0 ? lastStars : 3, lower,
                    [new SpiralAbyssBattleResult(1, upper, [first]),
                     new SpiralAbyssBattleResult(2, lower, [second])]);
            }));
    }
}
