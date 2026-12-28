// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;

namespace FurinaChronicle.Core.Challenges;

/// <summary>Checks the season overview and the performance using only evidence in one snapshot.</summary>
public static class TheaterCoverage
{
    /// <summary>Counts earned medals, including Arcana, without equating completion with earning a medal.</summary>
    public static int? CountOverviewMedals(ChallengeObservation observation)
    {
        if (observation.TheaterStatistics is not { } stats || !ChallengeSeasonCoverage.IsComplete(observation))
            return null;
        if (stats.DetailProgress is null) return observation.Stages.Count(stage => stage.Score == 1);
        return stats.OverviewMedalFlags?.Count(flag => flag == 1) ??
            (stats.TarotFinishedCount == 0 ? observation.MedalCount : null);
    }

    public static bool IsComplete(IReadOnlyList<ChallengeStageResult> stages,
        TheaterStatistics? statistics, int? difficulty, int? medalCount)
    {
        if (difficulty is not > 0 || medalCount is not >= 0 ||
            statistics?.MaxRoundId is not > 0 || statistics.TarotFinishedCount is not >= 0 ||
            medalCount > statistics.MaxRoundId)
            return false;

        TheaterDetailProgress? detail = statistics.DetailProgress;
        int maxRound = detail?.MaxRoundId ?? statistics.MaxRoundId.Value;
        int tarotCount = detail?.TarotFinishedCount ?? statistics.TarotFinishedCount.Value;
        if ((long)maxRound + tarotCount != stages.Count) return false;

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

            if (!PositiveRound(stage.StageId, out int id) || id > maxRound || !ordinary.Add(id))
                return false;
            if (stage.Score == 1) medals.Add(id);
        }

        // Distinct positive ordinary numbers bounded by the maximum prove coverage
        // even when the response is out of order or a Tarot challenge shares a number.
        if (ordinary.Count != maxRound || tarot.Count != tarotCount) return false;
        if (detail is not null)
        {
            if (!MatchesOverview(statistics, difficulty.Value, medalCount.Value))
                return false;
            return detail.MedalStageIds is null ||
                stages.Where(s => s.Score == 1).Select(s => s.StageId).ToHashSet(StringComparer.Ordinal)
                    .SetEquals(detail.MedalStageIds);
        }
        return medals.Count == medalCount &&
            (statistics.MedalRounds.Count == 0 || medals.SetEquals(statistics.MedalRounds));
    }

    private static bool MatchesOverview(TheaterStatistics statistics, int difficulty, int medalCount)
    {
        if (statistics.OverviewMedalFlags is not { } flags) return statistics.MedalRounds.Count == 0;
        int maxRound = statistics.MaxRoundId!.Value;
        int tarotCount = statistics.TarotFinishedCount!.Value;
        int earned = flags.Count(flag => flag == 1);
        if (earned < medalCount || earned - medalCount > tarotCount) return false;
        if (TheaterMedalLayout.Reserved(difficulty, flags.Count, tarotCount) is { } slots)
        {
            if (maxRound > slots.Ordinary || tarotCount > slots.Tarot ||
                flags.Skip(maxRound).Take(slots.Ordinary - maxRound).Any(flag => flag != 0)) return false;
        }
        else
        {
            if (flags.Count != (long)maxRound + tarotCount) return false;
            // A compact, interleaved overview has no matching battle order to assign individual medals.
            if (tarotCount > 0) return statistics.MedalRounds.Count == 0;
        }
        return statistics.MedalRounds.Count == medalCount &&
            statistics.MedalRounds.SequenceEqual(TheaterMedalLayout.AwardedActs(flags, maxRound));
    }

    private static bool PositiveRound(string text, out int id) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0 &&
        text == id.ToString(CultureInfo.InvariantCulture);
}
