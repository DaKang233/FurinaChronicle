// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json.Serialization;

namespace FurinaChronicle.Core.Challenges;

public enum ChallengeParticipantOrigin
{
    Owned = 1,
    Trial = 2,
    Support = 3,
}

public sealed record TheaterRoundDetails
{
    public TheaterRoundDetails(bool? isTarot, int? tarotSerialNumber,
        IReadOnlyList<TheaterBuff>? buffDetails = null, string? buffSummary = null,
        int? splendourTotalLevel = null)
    {
        if (tarotSerialNumber is < 0) throw new ArgumentOutOfRangeException(nameof(tarotSerialNumber));
        if (splendourTotalLevel is < 0) throw new ArgumentOutOfRangeException(nameof(splendourTotalLevel));
        IsTarot = isTarot;
        TarotSerialNumber = tarotSerialNumber;
        if (buffDetails?.Any(buff => buff is null) == true)
            throw new ArgumentException("A Theater buff list cannot contain null entries.", nameof(buffDetails));
        BuffDetails = buffDetails is { Count: > 0 } ? Array.AsReadOnly(buffDetails.ToArray()) : null;
        BuffSummary = string.IsNullOrWhiteSpace(buffSummary) ? null : buffSummary.Trim();
        SplendourTotalLevel = splendourTotalLevel;
    }
    public bool? IsTarot { get; }
    public int? TarotSerialNumber { get; }
    // Absent extensions must not change existing observation payloads or content hashes.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TheaterBuff>? BuffDetails { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BuffSummary { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? SplendourTotalLevel { get; }
}

/// <summary>Source-provided display value; missing values remain unknown.</summary>
public sealed record TheaterAvatarStatistic
{
    public TheaterAvatarStatistic(ChallengeParticipant participant, string? value)
    {
        ArgumentNullException.ThrowIfNull(participant);
        if (value?.Length > 256) throw new ArgumentException("A statistic value is too long.", nameof(value));
        Participant = participant;
        Value = value;
    }
    public ChallengeParticipant Participant { get; }
    public string? Value { get; }
}

/// <summary>Detail counters may differ from the season summary even when progress is identical.</summary>
public sealed record TheaterDetailCounters(int? MedalCount, int? CoinCount, int? AvatarBonusCount, int? RentCount);

/// <summary>The performance covered by the individual battles when it differs from the season overview.</summary>
public sealed record TheaterDetailProgress
{
    public TheaterDetailProgress(int? difficulty, int maxRoundId, int tarotFinishedCount, int? heraldry,
        IReadOnlyList<string>? medalStageIds)
    {
        if (difficulty is <= 0 || maxRoundId <= 0 || tarotFinishedCount < 0 || heraldry is < 0)
            throw new ArgumentOutOfRangeException(nameof(maxRoundId), "Invalid Theater performance progress.");
        if (medalStageIds is not null)
        {
            if (medalStageIds.Any(string.IsNullOrWhiteSpace) ||
                medalStageIds.Distinct(StringComparer.Ordinal).Count() != medalStageIds.Count)
                throw new ArgumentException("Invalid Theater medal stage keys.", nameof(medalStageIds));
            MedalStageIds = Array.AsReadOnly(medalStageIds.Order(StringComparer.Ordinal).ToArray());
        }
        Difficulty = difficulty;
        MaxRoundId = maxRoundId;
        TarotFinishedCount = tarotFinishedCount;
        Heraldry = heraldry;
    }

    public int? Difficulty { get; }
    public int MaxRoundId { get; }
    public int TarotFinishedCount { get; }
    public int? Heraldry { get; }
    // Match the detail medal flags to stable keys before the observation sorts its stages.
    public IReadOnlyList<string>? MedalStageIds { get; }
}

/// <summary>Statistics and actual backup roster for one official Theater observation.</summary>
public sealed record TheaterStatistics
{
    public TheaterStatistics(
        int? maxRoundId = null, int? heraldry = null, int? coinCount = null,
        int? avatarBonusCount = null, int? rentCount = null, int? tarotFinishedCount = null,
        int? totalUseTime = null, bool? showBattleStats = null,
        IReadOnlyList<int>? medalRounds = null,
        IReadOnlyList<ChallengeParticipant>? backupAvatars = null,
        TheaterAvatarStatistic? maxDefeat = null, TheaterAvatarStatistic? maxDamage = null,
        TheaterAvatarStatistic? maxTakeDamage = null, string? totalCoinsConsumed = null,
        IReadOnlyList<TheaterAvatarStatistic>? shortestAvatars = null,
        TheaterDetailCounters? detailCounters = null,
        TheaterDetailProgress? detailProgress = null, IReadOnlyList<int>? overviewMedalFlags = null)
    {
        if (maxRoundId is < 0 || heraldry is < 0 || coinCount is < 0 || avatarBonusCount is < 0 ||
            rentCount is < 0 || tarotFinishedCount is < 0 || totalUseTime is < 0)
            throw new ArgumentOutOfRangeException(nameof(maxRoundId), "Theater counters cannot be negative.");
        if (detailCounters is { MedalCount: < 0 } or { CoinCount: < 0 } or { AvatarBonusCount: < 0 } or { RentCount: < 0 })
            throw new ArgumentOutOfRangeException(nameof(detailCounters), "Theater detail counters cannot be negative.");
        if (medalRounds?.Any(round => round <= 0) == true)
            throw new ArgumentException("Medal round IDs must be positive.", nameof(medalRounds));
        if (detailProgress is not null && detailCounters is null)
            throw new ArgumentException("Independent Theater progress requires detail statistics.", nameof(detailCounters));
        if (overviewMedalFlags is not null &&
            (detailProgress is null || overviewMedalFlags.Count == 0 || overviewMedalFlags.Any(flag => flag is not (0 or 1))))
            throw new ArgumentException("Invalid independent Theater medal flags.", nameof(overviewMedalFlags));
        if (backupAvatars?.Any(avatar => avatar is null) == true ||
            shortestAvatars?.Any(avatar => avatar is null) == true)
            throw new ArgumentException("A Theater roster cannot contain null entries.");
        if (totalCoinsConsumed?.Length > 256)
            throw new ArgumentException("A statistic value is too long.", nameof(totalCoinsConsumed));
        MaxRoundId = maxRoundId;
        Heraldry = heraldry;
        CoinCount = coinCount;
        AvatarBonusCount = avatarBonusCount;
        RentCount = rentCount;
        TarotFinishedCount = tarotFinishedCount;
        TotalUseTime = totalUseTime;
        ShowBattleStats = showBattleStats;
        MedalRounds = Array.AsReadOnly((medalRounds ?? []).Distinct().Order().ToArray());
        BackupAvatars = Array.AsReadOnly((backupAvatars ?? []).ToArray());
        MaxDefeat = maxDefeat;
        MaxDamage = maxDamage;
        MaxTakeDamage = maxTakeDamage;
        TotalCoinsConsumed = totalCoinsConsumed;
        ShortestAvatars = Array.AsReadOnly((shortestAvatars ?? []).ToArray());
        DetailCounters = detailCounters;
        DetailProgress = detailProgress;
        OverviewMedalFlags = overviewMedalFlags is null ? null : Array.AsReadOnly(overviewMedalFlags.ToArray());
    }
    public int? MaxRoundId { get; }
    public int? Heraldry { get; }
    public int? CoinCount { get; }
    public int? AvatarBonusCount { get; }
    public int? RentCount { get; }
    public int? TarotFinishedCount { get; }
    public int? TotalUseTime { get; }
    public bool? ShowBattleStats { get; }
    public IReadOnlyList<int> MedalRounds { get; }
    public IReadOnlyList<ChallengeParticipant> BackupAvatars { get; }
    public TheaterAvatarStatistic? MaxDefeat { get; }
    public TheaterAvatarStatistic? MaxDamage { get; }
    public TheaterAvatarStatistic? MaxTakeDamage { get; }
    public string? TotalCoinsConsumed { get; }
    public IReadOnlyList<TheaterAvatarStatistic> ShortestAvatars { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TheaterDetailCounters? DetailCounters { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TheaterDetailProgress? DetailProgress { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int>? OverviewMedalFlags { get; }
}
