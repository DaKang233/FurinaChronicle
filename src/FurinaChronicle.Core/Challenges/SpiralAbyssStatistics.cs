// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json.Serialization;

namespace FurinaChronicle.Core.Challenges;

public sealed record SpiralAbyssFloorDetails(
    bool? IsUnlocked,
    long? SettleTime,
    string? SettleDateTime,
    IReadOnlyList<string>? LeyLineDisorder,
    IReadOnlyList<string>? LeyLineDisorderUpper,
    IReadOnlyList<string>? LeyLineDisorderLower);

/// <summary>Official per-avatar ranking value for one Abyss observation.</summary>
public sealed record SpiralAbyssRankEntry
{
    public SpiralAbyssRankEntry(string avatarId, long value, string? iconUrl, int? rarity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(avatarId);
        if (value < 0 || rarity is < 0) throw new ArgumentOutOfRangeException(nameof(value));
        AvatarId = avatarId.Trim();
        Value = value;
        IconUrl = string.IsNullOrWhiteSpace(iconUrl) ? null : iconUrl.Trim();
        Rarity = rarity;
    }

    public string AvatarId { get; }
    public long Value { get; }
    public string? IconUrl { get; }
    public int? Rarity { get; }
}

/// <summary>
/// Official season totals and ordered rankings. Missing counters remain unknown;
/// they are not reconstructed from the locally available chambers.
/// </summary>
public sealed record SpiralAbyssStatistics
{
    public SpiralAbyssStatistics(
        int? totalBattleTimes, int? totalWinTimes, string? maxFloor, int? totalStars,
        IReadOnlyList<SpiralAbyssRankEntry>? revealRank = null,
        IReadOnlyList<SpiralAbyssRankEntry>? defeatRank = null,
        IReadOnlyList<SpiralAbyssRankEntry>? damageRank = null,
        IReadOnlyList<SpiralAbyssRankEntry>? takeDamageRank = null,
        IReadOnlyList<SpiralAbyssRankEntry>? normalSkillRank = null,
        IReadOnlyList<SpiralAbyssRankEntry>? energySkillRank = null,
        bool? isJustSkippedFloor = null,
        string? skippedFloor = null)
    {
        if (totalBattleTimes is < 0 || totalWinTimes is < 0 || totalStars is < 0)
            throw new ArgumentOutOfRangeException(nameof(totalBattleTimes));
        TotalBattleTimes = totalBattleTimes;
        TotalWinTimes = totalWinTimes;
        MaxFloor = string.IsNullOrWhiteSpace(maxFloor) ? null : maxFloor.Trim();
        TotalStars = totalStars;
        RevealRank = Copy(revealRank);
        DefeatRank = Copy(defeatRank);
        DamageRank = Copy(damageRank);
        TakeDamageRank = Copy(takeDamageRank);
        NormalSkillRank = Copy(normalSkillRank);
        EnergySkillRank = Copy(energySkillRank);
        IsJustSkippedFloor = isJustSkippedFloor;
        SkippedFloor = skippedFloor;
    }

    public int? TotalBattleTimes { get; }
    public int? TotalWinTimes { get; }
    public string? MaxFloor { get; }
    public int? TotalStars { get; }
    public IReadOnlyList<SpiralAbyssRankEntry> RevealRank { get; }
    public IReadOnlyList<SpiralAbyssRankEntry> DefeatRank { get; }
    public IReadOnlyList<SpiralAbyssRankEntry> DamageRank { get; }
    public IReadOnlyList<SpiralAbyssRankEntry> TakeDamageRank { get; }
    public IReadOnlyList<SpiralAbyssRankEntry> NormalSkillRank { get; }
    public IReadOnlyList<SpiralAbyssRankEntry> EnergySkillRank { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IsJustSkippedFloor { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SkippedFloor { get; }

    // Some skip-only responses give the endpoint just once. Keep both source
    // fields intact so a later reader can independently verify the evidence.
    public string? GetSkippedProgress() => SkippedFloor switch
    {
        null or "" when IsJustSkippedFloor == true => MaxFloor,
        "" or "0" or "0-0" => null,
        _ => SkippedFloor,
    };

    public bool HasRankings() =>
        RevealRank.Count + DefeatRank.Count + DamageRank.Count + TakeDamageRank.Count +
        NormalSkillRank.Count + EnergySkillRank.Count > 0;

    private static IReadOnlyList<SpiralAbyssRankEntry> Copy(IReadOnlyList<SpiralAbyssRankEntry>? values)
    {
        if (values?.Any(value => value is null) == true)
            throw new ArgumentException("A ranking cannot contain null entries.", nameof(values));
        return Array.AsReadOnly((values ?? []).ToArray());
    }
}
