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
    IReadOnlyList<ChronicleStygianStage> Stages);

public sealed record ChronicleStygianStage(
    string Name,
    int? Seconds,
    bool IsMultiplayer,
    IReadOnlyList<StygianAvatarPerformance> Performances);
