// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Core.Challenges;

/// <summary>Evaluates a single saved observation, never combining evidence across refreshes.</summary>
public static class ChallengeSeasonCoverage
{
    public static bool IsComplete(ChallengeObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        return observation.Completeness == DataCompleteness.Complete && observation.Mode switch
        {
            ChallengeMode.SpiralAbyss => SpiralAbyssCoverage.IsComplete(
                observation.SpiralAbyssFloors, observation.SpiralAbyssStatistics),
            ChallengeMode.ImaginariumTheater => TheaterCoverage.IsComplete(
                observation.Stages, observation.TheaterStatistics, observation.Difficulty, observation.MedalCount),
            ChallengeMode.StygianOnslaught => StygianCoverage.IsComplete(
                observation.Stages, observation.MultiplayerStages, observation.StygianStatistics),
            _ => false,
        };
    }
}
