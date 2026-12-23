// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;

namespace FurinaChronicle.Core.Chronicle;

public sealed record ChronicleChallengeSummary(
    ChallengeMode Mode,
    DateTimeOffset? PeriodStart,
    DateTimeOffset? PeriodEnd,
    int? Difficulty,
    int? MedalCount,
    SpiralAbyssStatistics? Abyss,
    TheaterStatistics? Theater,
    StygianRunSummary? SinglePlayer,
    StygianRunSummary? Multiplayer,
    IReadOnlyList<ChronicleStygianStage> Stages)
{
    public IReadOnlyDictionary<string, string>? AvatarNames { get; init; }

    public IEnumerable<string> RankedAvatarIds()
    {
        if (Abyss is { } abyss)
        {
            foreach (var row in abyss.RevealRank) yield return row.AvatarId;
            foreach (var rank in new[] { abyss.DefeatRank, abyss.TakeDamageRank, abyss.NormalSkillRank,
                         abyss.DamageRank, abyss.EnergySkillRank })
                if (rank.Count > 0) yield return rank[0].AvatarId;
        }
        if (Theater is { } theater)
        {
            foreach (var rank in new[] { theater.MaxDefeat, theater.MaxDamage, theater.MaxTakeDamage })
                if (rank is not null) yield return rank.Participant.Id;
        }
        foreach (var row in Stages.SelectMany(stage => stage.Performances)) yield return row.Participant.Id;
    }
}

public sealed record ChronicleStygianStage(
    string Name,
    int? Seconds,
    bool IsMultiplayer,
    IReadOnlyList<StygianAvatarPerformance> Performances);
