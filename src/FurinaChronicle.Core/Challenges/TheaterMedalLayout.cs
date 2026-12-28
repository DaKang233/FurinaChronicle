// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.Core.Challenges;

/// <summary>Positions reserved for a difficulty, independent of how many battles were played.</summary>
public readonly record struct TheaterMedalLayout(int Ordinary, int Tarot)
{
    public static TheaterMedalLayout? Reserved(int? difficulty, int length, int? tarotCount) =>
        (difficulty, length, tarotCount) switch
    {
        (1, 3, 0) => new(3, 0),
        (2, 6, 0) => new(6, 0),
        (3, 8, 0) => new(8, 0),
        // Some lists reserve all ordinary positions even on a shorter difficulty.
        (>= 1 and <= 5, 10, 0) => new(10, 0),
        (5, 12, _) or (>= 1 and <= 4, 12, 0) => new(10, 2),
        _ => null,
    };

    public static int[] AwardedActs(IReadOnlyList<int> flags, int maxRound) =>
        Enumerable.Range(1, Math.Min(maxRound, flags.Count)).Where(id => flags[id - 1] == 1).ToArray();
}
