// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Records;
using System.Text.Json.Serialization;

namespace FurinaChronicle.Core.Challenges;

public enum ChallengeMode
{
    SpiralAbyss = 1,
    ImaginariumTheater = 2,
    StygianOnslaught = 3,
}

public readonly record struct ChallengeObservationId
{
    public ChallengeObservationId(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException(
                "Challenge observation ID cannot be empty.",
                nameof(value));
        }
        Value = value;
    }

    public Guid Value { get; }

    public static ChallengeObservationId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString("D");
}

public sealed record SpiralAbyssChamberResult
{
    public SpiralAbyssChamberResult(
        int chamber,
        int stars,
        OccurrenceTime completedAt,
        IEnumerable<SpiralAbyssBattleResult>? battles = null)
    {
        if (chamber <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(chamber));
        }
        if (stars is < 0 or > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(stars));
        }
        ArgumentNullException.ThrowIfNull(completedAt);

        SpiralAbyssBattleResult[] orderedBattles = (battles ?? []).OrderBy(battle => battle.Half).ToArray();
        if (orderedBattles.Select(battle => battle.Half).Distinct().Count() != orderedBattles.Length)
        {
            throw new ArgumentException("A chamber cannot contain duplicate battle halves.", nameof(battles));
        }

        Chamber = chamber;
        Stars = stars;
        CompletedAt = completedAt;
        Battles = orderedBattles;
    }

    public int Chamber { get; }

    public int Stars { get; }

    public OccurrenceTime CompletedAt { get; }
    public IReadOnlyList<SpiralAbyssBattleResult> Battles { get; }
}

public sealed record SpiralAbyssBattleResult
{
    public SpiralAbyssBattleResult(
        int half,
        OccurrenceTime completedAt,
        IEnumerable<ChallengeParticipant>? participants = null,
        IEnumerable<ChallengeEnemy>? enemies = null,
        string? settleDateTime = null)
    {
        if (half is not (1 or 2))
        {
            throw new ArgumentOutOfRangeException(nameof(half));
        }
        ArgumentNullException.ThrowIfNull(completedAt);
        Half = half;
        CompletedAt = completedAt;
        Participants = (participants ?? []).ToArray();
        Enemies = (enemies ?? []).ToArray();
        SettleDateTime = settleDateTime;
    }

    public int Half { get; }
    public OccurrenceTime CompletedAt { get; }
    public IReadOnlyList<ChallengeParticipant> Participants { get; }
    public IReadOnlyList<ChallengeEnemy> Enemies { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SettleDateTime { get; }
}

public sealed record SpiralAbyssFloorResult
{
    public SpiralAbyssFloorResult(
        int floor,
        DataCompleteness completeness,
        IEnumerable<SpiralAbyssChamberResult> chambers,
        SpiralAbyssFloorDetails? details = null)
    {
        if (floor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(floor));
        }
        if (!Enum.IsDefined(completeness))
        {
            throw new ArgumentOutOfRangeException(nameof(completeness));
        }
        SpiralAbyssChamberResult[] normalized = chambers
            .OrderBy(chamber => chamber.Chamber)
            .ToArray();
        if (normalized.Select(chamber => chamber.Chamber).Distinct().Count() !=
            normalized.Length)
        {
            throw new ArgumentException(
                "A floor cannot contain duplicate chambers.",
                nameof(chambers));
        }

        Floor = floor;
        Completeness = completeness;
        Chambers = normalized;
        Details = details;
    }

    public int Floor { get; }

    public DataCompleteness Completeness { get; }

    public IReadOnlyList<SpiralAbyssChamberResult> Chambers { get; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpiralAbyssFloorDetails? Details { get; }

    public int Stars => Chambers.Sum(chamber => chamber.Stars);
}

public sealed record ChallengeParticipant
{
    public ChallengeParticipant(
        string id,
        string? name,
        string? iconUrl,
        int? level,
        int? rarity,
        ChallengeParticipantOrigin? origin = null,
        int? constellation = null,
        string? element = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (origin.HasValue && !Enum.IsDefined(origin.Value))
            throw new ArgumentOutOfRangeException(nameof(origin));
        if (constellation is < 0 or > 6) throw new ArgumentOutOfRangeException(nameof(constellation));
        if (level is < 0 || rarity is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(level),
                "Participant level and rarity cannot be negative.");
        }
        Id = id.Trim();
        Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        IconUrl = string.IsNullOrWhiteSpace(iconUrl) ? null : iconUrl.Trim();
        Level = level;
        Rarity = rarity;
        Origin = origin;
        Constellation = constellation;
        Element = string.IsNullOrWhiteSpace(element) ? null : element.Trim();
    }

    public string Id { get; }

    public string? Name { get; }

    public string? IconUrl { get; }

    public int? Level { get; }

    public int? Rarity { get; }
    public ChallengeParticipantOrigin? Origin { get; }
    public int? Constellation { get; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Element { get; }
}

public sealed record ChallengeEnemy
{
    public ChallengeEnemy(string? name, int? level, string? iconUrl)
    {
        if (level is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(level),
                "Enemy level cannot be negative.");
        }
        Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        Level = level;
        IconUrl = string.IsNullOrWhiteSpace(iconUrl) ? null : iconUrl.Trim();
    }

    public string? Name { get; }

    public int? Level { get; }

    public string? IconUrl { get; }
}

public sealed record ChallengeStageResult
{
    public ChallengeStageResult(
        string stageId,
        int? score,
        OccurrenceTime completedAt,
        IEnumerable<ChallengeParticipant>? participants = null,
        IEnumerable<string>? buffs = null,
        IEnumerable<ChallengeEnemy>? enemies = null,
        TheaterRoundDetails? theaterRound = null,
        StygianStageDetails? stygianDetails = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stageId);
        if (score is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(score),
                "Challenge stage score cannot be negative.");
        }
        ArgumentNullException.ThrowIfNull(completedAt);

        StageId = stageId.Trim();
        Score = score;
        CompletedAt = completedAt;
        Participants = (participants ?? []).ToArray();
        Buffs = (buffs ?? [])
            .Where(buff => !string.IsNullOrWhiteSpace(buff))
            .Select(buff => buff.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Enemies = (enemies ?? []).ToArray();
        TheaterRound = theaterRound;
        StygianDetails = stygianDetails;
    }

    public TheaterRoundDetails? TheaterRound { get; }
    public StygianStageDetails? StygianDetails { get; }

    /// <summary>Source round or monster identifier. Legacy stage keys are preserved.</summary>
    public string StageId { get; }

    /// <summary>Medal flag for the theater or challenge seconds otherwise.</summary>
    public int? Score { get; }

    public OccurrenceTime CompletedAt { get; }

    public IReadOnlyList<ChallengeParticipant> Participants { get; }

    public IReadOnlyList<string> Buffs { get; }

    public IReadOnlyList<ChallengeEnemy> Enemies { get; }
}

public sealed record ChallengeObservation
{
    public ChallengeObservation(
        ChallengeObservationId observationId,
        Guid gameAccountId,
        ChallengeMode mode,
        string seasonId,
        DateTimeOffset? periodStart,
        DateTimeOffset? periodEnd,
        DataCompleteness completeness,
        IEnumerable<SpiralAbyssFloorResult> spiralAbyssFloors,
        RecordProvenance provenance,
        IEnumerable<ChallengeStageResult>? stages = null,
        int? difficulty = null,
        int? medalCount = null,
        SpiralAbyssStatistics? spiralAbyssStatistics = null,
        TheaterStatistics? theaterStatistics = null,
        StygianStatistics? stygianStatistics = null,
        IEnumerable<ChallengeStageResult>? multiplayerStages = null)
    {
        if (gameAccountId == Guid.Empty)
        {
            throw new ArgumentException(
                "Game account ID cannot be empty.",
                nameof(gameAccountId));
        }
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(seasonId);
        if (periodStart is not null && periodEnd is not null &&
            periodEnd.Value.ToUniversalTime() <
            periodStart.Value.ToUniversalTime())
        {
            throw new ArgumentOutOfRangeException(
                nameof(periodEnd),
                "Challenge period end cannot precede its start.");
        }
        if (!Enum.IsDefined(completeness))
        {
            throw new ArgumentOutOfRangeException(nameof(completeness));
        }
        ArgumentNullException.ThrowIfNull(provenance);
        SpiralAbyssFloorResult[] normalized = spiralAbyssFloors
            .OrderBy(floor => floor.Floor)
            .ToArray();
        if (normalized.Select(floor => floor.Floor).Distinct().Count() !=
            normalized.Length)
        {
            throw new ArgumentException(
                "A challenge observation cannot contain duplicate floors.",
                nameof(spiralAbyssFloors));
        }
        if (mode != ChallengeMode.SpiralAbyss && normalized.Length > 0)
        {
            throw new ArgumentException(
                "Spiral Abyss floors cannot be attached to another challenge mode.",
                nameof(spiralAbyssFloors));
        }
        if (difficulty is < 0 || medalCount is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(difficulty),
                "Challenge difficulty and medal counts cannot be negative.");
        }
        ChallengeStageResult[] normalizedStages = (stages ?? [])
            .OrderBy(stage => stage.StageId, StringComparer.Ordinal)
            .ToArray();
        if (normalizedStages.Select(stage => stage.StageId)
            .Distinct(StringComparer.Ordinal).Count() != normalizedStages.Length)
        {
            throw new ArgumentException(
                "A challenge observation cannot contain duplicate stages.",
                nameof(stages));
        }
        if (mode == ChallengeMode.SpiralAbyss && normalizedStages.Length > 0)
        {
            throw new ArgumentException(
                "Generic stages cannot be attached to Spiral Abyss.",
                nameof(stages));
        }

        if (spiralAbyssStatistics is not null && mode != ChallengeMode.SpiralAbyss)
            throw new ArgumentException("Abyss statistics cannot be attached to another mode.", nameof(spiralAbyssStatistics));

        if (mode != ChallengeMode.ImaginariumTheater &&
            (theaterStatistics is not null || normalizedStages.Any(stage => stage.TheaterRound is not null)))
            throw new ArgumentException("Theater details cannot be attached to another mode.", nameof(theaterStatistics));
        ChallengeStageResult[] multiplayer = (multiplayerStages ?? []).OrderBy(stage => stage.StageId, StringComparer.Ordinal).ToArray();
        if (multiplayer.Select(stage => stage.StageId).Distinct(StringComparer.Ordinal).Count() != multiplayer.Length)
            throw new ArgumentException("Multiplayer stages cannot contain duplicate identifiers.", nameof(multiplayerStages));
        if (mode != ChallengeMode.StygianOnslaught &&
            (stygianStatistics is not null || multiplayer.Length > 0 || normalizedStages.Any(stage => stage.StygianDetails is not null)))
            throw new ArgumentException("Stygian details cannot be attached to another mode.", nameof(stygianStatistics));
        if (multiplayer.Any(stage => stage.TheaterRound is not null))
            throw new ArgumentException("Theater rounds cannot be attached to multiplayer Stygian runs.", nameof(multiplayerStages));
        if (stygianStatistics?.SinglePlayer is { HasData: false } && normalizedStages.Length > 0 ||
            stygianStatistics?.Multiplayer is { HasData: false } && multiplayer.Length > 0)
            throw new ArgumentException("An empty run cannot contain stages.", nameof(stygianStatistics));
        if (stygianStatistics?.SinglePlayer is { } single)
        {
            if (!single.HasData && difficulty.HasValue)
                throw new ArgumentException("An empty single-player run cannot have a difficulty.", nameof(difficulty));
            if (single.Difficulty is int officialDifficulty)
            {
                if (difficulty.HasValue && difficulty != officialDifficulty)
                    throw new ArgumentException("Single-player difficulty conflicts with its summary.", nameof(difficulty));
                difficulty = officialDifficulty;
            }
        }
        StygianStatistics = stygianStatistics;
        MultiplayerStages = Array.AsReadOnly(multiplayer);
        TheaterStatistics = theaterStatistics;
        SpiralAbyssStatistics = spiralAbyssStatistics;
        ObservationId = observationId;
        GameAccountId = gameAccountId;
        Mode = mode;
        SeasonId = seasonId.Trim();
        PeriodStart = periodStart;
        PeriodEnd = periodEnd;
        Completeness = completeness;
        SpiralAbyssFloors = normalized;
        Stages = normalizedStages;
        Difficulty = difficulty;
        MedalCount = medalCount;
        Provenance = provenance;
    }

    public ChallengeObservationId ObservationId { get; }

    public Guid GameAccountId { get; }

    public ChallengeMode Mode { get; }

    public string SeasonId { get; }

    public DateTimeOffset? PeriodStart { get; }

    public DateTimeOffset? PeriodEnd { get; }

    public DataCompleteness Completeness { get; }

    public IReadOnlyList<SpiralAbyssFloorResult> SpiralAbyssFloors { get; }
    public bool HasSpiralAbyssBattleDetails =>
        SpiralAbyssFloors.Any(floor => floor.Chambers.Any(chamber => chamber.Battles.Count > 0));

    /// <summary>Mode-specific rounds or challenges for non-Abyss modes.</summary>
    public IReadOnlyList<ChallengeStageResult> Stages { get; }

    public int? Difficulty { get; }

    public int? MedalCount { get; }

    public SpiralAbyssStatistics? SpiralAbyssStatistics { get; }
    public TheaterStatistics? TheaterStatistics { get; }
    public StygianStatistics? StygianStatistics { get; }
    public IReadOnlyList<ChallengeStageResult> MultiplayerStages { get; }
    public bool HasStygianDetails => StygianStatistics is not null || MultiplayerStages.Count > 0 ||
        Stages.Any(stage => stage.StygianDetails is not null);
    public bool HasConstellations => ParticipantsForVersioning().Any(participant => participant.Constellation.HasValue);

    private IEnumerable<ChallengeParticipant> ParticipantsForVersioning()
    {
        foreach (var stage in Stages.Concat(MultiplayerStages))
        {
            foreach (var participant in stage.Participants) yield return participant;
            foreach (var performance in stage.StygianDetails?.BestAvatars ?? []) yield return performance.Participant;
        }
        foreach (var bling in StygianStatistics?.BlingAvatars ?? []) yield return bling.Participant;
        foreach (var battle in SpiralAbyssFloors.SelectMany(floor => floor.Chambers).SelectMany(chamber => chamber.Battles))
            foreach (var participant in battle.Participants) yield return participant;
        if (TheaterStatistics is not { } theater) yield break;
        foreach (var participant in theater.BackupAvatars) yield return participant;
        foreach (var metric in new[] { theater.MaxDefeat, theater.MaxDamage, theater.MaxTakeDamage })
            if (metric is not null) yield return metric.Participant;
        foreach (var metric in theater.ShortestAvatars) yield return metric.Participant;
    }
    public bool HasExtendedSeasonDetails =>
        SpiralAbyssStatistics is { IsJustSkippedFloor: not null } or { SkippedFloor: not null } ||
        SpiralAbyssFloors.Any(floor => floor.Details is not null ||
            floor.Chambers.Any(chamber => chamber.Battles.Any(battle => battle.SettleDateTime is not null))) ||
        TheaterStatistics?.DetailCounters is not null ||
        ParticipantsForVersioning().Any(participant => participant.Element is not null) ||
        Stages.Concat(MultiplayerStages).Any(stage =>
            stage.StygianDetails?.StageName is not null ||
            stage.TheaterRound?.SplendourTotalLevel is not null ||
            stage.TheaterRound?.BuffDetails?.Any(buff => buff.EffectDetails is not null) == true);

    public bool HasTheaterBuffDetails => Stages.Any(stage =>
        stage.TheaterRound is { } round && (round.BuffDetails is { Count: > 0 } || round.BuffSummary is not null));
    public bool HasTheaterDetails => TheaterStatistics is not null || Stages.Any(stage => stage.TheaterRound is not null);
    public bool HasParticipantOrigins => Stages.Any(stage => stage.Participants.Any(participant => participant.Origin.HasValue)) ||
        SpiralAbyssFloors.Any(floor => floor.Chambers.Any(chamber => chamber.Battles.Any(battle =>
            battle.Participants.Any(participant => participant.Origin.HasValue))));
    public bool RequiresDetailedPortableFormat => HasSpiralAbyssBattleDetails || SpiralAbyssStatistics is not null ||
        HasTheaterDetails || HasParticipantOrigins || HasStygianDetails || HasConstellations || HasExtendedSeasonDetails;

    public RecordProvenance Provenance { get; }
}
