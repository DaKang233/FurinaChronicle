// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;

namespace FurinaChronicle.Core.Challenges;

/// <summary>Checks one performance using only evidence retained in that snapshot.</summary>
public static class TheaterCoverage
{
    public static bool IsComplete(IReadOnlyList<ChallengeStageResult> stages,
        TheaterStatistics? statistics, int? difficulty, int? medalCount)
    {
        if (difficulty is not > 0 || medalCount is not >= 0 ||
            statistics?.MaxRoundId is not > 0 || statistics.TarotFinishedCount is not >= 0 ||
            (long)statistics.MaxRoundId + statistics.TarotFinishedCount != stages.Count)
            return false;

        var ordinary = new HashSet<int>();
        var tarot = new HashSet<string>(StringComparer.Ordinal);
        var medals = new HashSet<int>();
        foreach (ChallengeStageResult stage in stages)
        {
            if (stage.Score is not (0 or 1) || stage.Participants.Count == 0 ||
                stage.Participants.DistinctBy(avatar => avatar.Id).Count() != stage.Participants.Count)
                return false;

            if (stage.TheaterRound is { IsTarot: true } round)
            {
                string[] key = stage.StageId.Split(':');
                if (key.Length != 3 || key[0] != "tarot" || !PositiveRound(key[1], out _) ||
                    key[2] != (round.TarotSerialNumber?.ToString(CultureInfo.InvariantCulture) ?? "unknown") ||
                    !tarot.Add(stage.StageId))
                    return false;
                continue;
            }

            if (!PositiveRound(stage.StageId, out int id) || id > statistics.MaxRoundId || !ordinary.Add(id))
                return false;
            if (stage.Score == 1) medals.Add(id);
        }

        // Distinct positive ordinary numbers bounded by the maximum prove coverage
        // even when the response is out of order or a Tarot challenge shares a number.
        return ordinary.Count == statistics.MaxRoundId &&
            tarot.Count == statistics.TarotFinishedCount &&
            medals.Count == medalCount &&
            (statistics.MedalRounds.Count == 0 || medals.SetEquals(statistics.MedalRounds));
    }

    private static bool PositiveRound(string text, out int id) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0 &&
        text == id.ToString(CultureInfo.InvariantCulture);
}
