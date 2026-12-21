// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Core.Challenges;

/// <summary>Checks a single saved snapshot against the reported progress and star total.</summary>
public static class SpiralAbyssCoverage
{
    public static bool IsComplete(
        IReadOnlyList<SpiralAbyssFloorResult> floors, SpiralAbyssStatistics? statistics)
    {
        if (statistics?.TotalStars is not int totalStars ||
            floors.Any(floor => floor.Completeness != DataCompleteness.Complete || floor.Floor > 12) ||
            !TryGetSkippedFloor(statistics, out int skippedThrough))
            return false;

        // Only explicit automatic clearance can account for a missing leading floor.
        // Its stars must be counted once, even when the API includes empty floor slots.
        int creditedStars = skippedThrough > 0 ? (skippedThrough - 8) * 9 : 0;
        if (statistics.IsJustSkippedFloor == true)
        {
            return creditedStars > 0 && totalStars == creditedStars &&
                statistics.MaxFloor == $"{skippedThrough}-3" &&
                statistics.TotalWinTimes is null or 0 && statistics.TotalBattleTimes is null or 0 &&
                floors.All(floor => floor.Chambers.Count == 0 || IsCreditedFloor(floor, skippedThrough));
        }

        if (!TryReadProgress(statistics.MaxFloor, out int lastFloor, out int lastChamber) ||
            lastFloor <= skippedThrough)
            return false;

        // The permanent corridor and the recurring 9–12 cycle have separate progress.
        int nextFloor = lastFloor < 9 ? 1 : Math.Max(9, skippedThrough + 1);
        int stars = creditedStars;
        var seen = new HashSet<int>();
        foreach (SpiralAbyssFloorResult floor in floors.OrderBy(item => item.Floor))
        {
            if (!seen.Add(floor.Floor))
                return false;
            if (floor.Chambers.Count == 0 || IsCreditedFloor(floor, skippedThrough))
                continue;
            if (floor.Floor != nextFloor || floor.Floor > lastFloor || floor.Details?.IsUnlocked == false)
                return false;
            int expected = floor.Floor == lastFloor ? lastChamber : 3;
            if (floor.Chambers.Count != expected)
                return false;
            for (int index = 0; index < expected; index++)
            {
                SpiralAbyssChamberResult chamber = floor.Chambers[index];
                if (chamber.Chamber != index + 1 || !HasBattleEvidence(chamber, floor.Floor))
                    return false;
            }
            stars += floor.Stars;
            nextFloor++;
        }
        return nextFloor == lastFloor + 1 && stars == totalStars;
    }

    private static bool TryGetSkippedFloor(SpiralAbyssStatistics statistics, out int skippedThrough)
    {
        skippedThrough = statistics.SkippedFloor switch
        {
            null or "" or "0" or "0-0" => 0,
            "9" or "9-3" => 9,
            "10" or "10-3" => 10,
            _ => -1,
        };
        return skippedThrough >= 0;
    }

    private static bool IsCreditedFloor(SpiralAbyssFloorResult floor, int skippedThrough) =>
        floor.Floor >= 9 && floor.Floor <= skippedThrough && floor.Chambers.Count == 3 &&
        floor.Chambers.All(chamber => chamber.Chamber <= 3 && chamber.Stars == 3 &&
            chamber.Battles.Count == 0 && chamber.CompletedAt.Kind == OccurrenceTimeKind.Unknown);

    private static bool TryReadProgress(string? text, out int floor, out int chamber)
    {
        floor = chamber = 0;
        if (string.IsNullOrEmpty(text)) return false;
        int separator = text.IndexOf('-');
        return separator > 0 &&
            int.TryParse(text.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out floor) &&
            int.TryParse(text.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out chamber) &&
            floor is >= 1 and <= 12 && chamber is >= 1 and <= 3;
    }

    private static bool HasBattleEvidence(SpiralAbyssChamberResult chamber, int floor)
    {
        int halves = floor <= 4 ? 1 : 2;
        if (chamber.Battles.Count != halves)
            return false;
        for (int index = 0; index < halves; index++)
        {
            SpiralAbyssBattleResult battle = chamber.Battles[index];
            if (battle.Half != index + 1 || battle.Participants.Count is < 1 or > 4 ||
                battle.Participants.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != battle.Participants.Count)
                return false;
        }
        if (chamber.Stars != 0) return true;
        return halves == 2 && chamber.Battles[0].CompletedAt.Kind == OccurrenceTimeKind.Instant &&
            chamber.Battles[1].CompletedAt.Kind == OccurrenceTimeKind.Instant &&
            chamber.Battles[0].CompletedAt.UtcStart <= chamber.Battles[1].CompletedAt.UtcStart &&
            chamber.CompletedAt == chamber.Battles[1].CompletedAt;
    }
}
