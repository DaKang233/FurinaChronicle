// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;

namespace FurinaChronicle.Core.Challenges;

/// <summary>Validates the single and multiplayer evidence independently.</summary>
public static class StygianCoverage
{
    public const int MaxEncountersPerBranch = 3;

    public static bool IsComplete(IReadOnlyList<ChallengeStageResult> stages,
        IReadOnlyList<ChallengeStageResult> multiplayerStages, StygianStatistics? statistics) =>
        statistics is { SinglePlayer: { } single, Multiplayer: { } multiplayer } &&
        (single.HasData || multiplayer.HasData) &&
        CoversRun(stages, single) && CoversRun(multiplayerStages, multiplayer);

    private static bool CoversRun(IReadOnlyList<ChallengeStageResult> stages, StygianRunSummary run)
    {
        if (!run.HasData) return stages.Count == 0;
        // Three is the capacity of a branch. Its independent total must account for
        // every recorded encounter, including when only one or two have been played.
        if (run is not { Difficulty: >= 0, Seconds: > 0 } || stages.Count is < 1 or > MaxEncountersPerBranch)
            return false;

        var encountered = new HashSet<long>();
        long totalSeconds = 0;
        foreach (ChallengeStageResult stage in stages)
        {
            if (stage.Score is not > 0 || stage.Participants.Count == 0 ||
                stage.Enemies.Count != 1 || string.IsNullOrWhiteSpace(stage.Enemies[0].Name) ||
                !long.TryParse(stage.StygianDetails?.MonsterId, NumberStyles.None,
                    CultureInfo.InvariantCulture, out long monsterId) ||
                monsterId <= 0 || !encountered.Add(monsterId))
                return false;
            totalSeconds += stage.Score.Value;
        }
        return totalSeconds == run.Seconds;
    }
}
