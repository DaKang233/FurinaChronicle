// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Core.Achievements;

public enum AchievementStatus
{
    Invalid = 0,
    Unfinished = 1,
    Finished = 2,
    RewardTaken = 3,
}

// Account ownership is supplied by the containing archive copy. Labels and targets are catalog data.
public sealed record AchievementRecord(
    int Id,
    long Current,
    AchievementStatus Status,
    DateTimeOffset? CompletedAt,
    DateTimeOffset RecordedAt,
    DataOrigin Origin,
    string? CollectorVersion = null,
    string? GameVersion = null)
{
    public bool IsCompleted => IsCompletedStatus(Status);

    public static bool IsCompletedStatus(AchievementStatus status) =>
        status is AchievementStatus.Finished or AchievementStatus.RewardTaken;

    public bool IsValid() =>
        Id > 0 && Current is >= 0 and <= uint.MaxValue && Enum.IsDefined(Status) &&
        RecordedAt > DateTimeOffset.UnixEpoch &&
        (CompletedAt is not { } date ||
            IsCompleted && date > DateTimeOffset.UnixEpoch && date.Ticks % TimeSpan.TicksPerSecond == 0 &&
            date < DateTimeOffset.MaxValue.AddHours(-8).AddSeconds(-1)) &&
        Origin switch
        {
            DataOrigin.StandardImport => CollectorVersion is null && GameVersion is null,
            DataOrigin.UserEntered => Status != AchievementStatus.Invalid &&
                (CompletedAt is null || CompletedAt <= RecordedAt) && CollectorVersion is null && GameVersion is null,
            DataOrigin.LocalCollector => IsVersion(CollectorVersion) && IsVersion(GameVersion),
            _ => false,
        };

    public static bool IsVersion(string? text) =>
        text is { Length: > 0 and <= 32 } && Version.TryParse(text, out _) &&
        text.All(c => char.IsAsciiDigit(c) || c == '.');

    // Provenance is kept on the accepted observation, never overwritten by a repeated import.
    public bool SameProgress(AchievementRecord other) =>
        Id == other.Id && Current == other.Current && Status == other.Status && CompletedAt == other.CompletedAt;

    public bool Advances(AchievementRecord previous) =>
        Id == previous.Id && !SameProgress(previous) &&
        Status >= previous.Status && Current >= previous.Current &&
        (previous.CompletedAt is null || CompletedAt == previous.CompletedAt);
}
