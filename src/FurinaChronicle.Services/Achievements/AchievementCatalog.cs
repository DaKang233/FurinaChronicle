// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.Services.Achievements;

public sealed record AchievementSeries(
    int Id,
    string Name,
    int Order,
    string Icon,
    int? RewardItemId,
    int? RewardCount,
    IReadOnlyDictionary<string, string>? LocalizedNames = null);

public sealed record AchievementDefinition(
    int Id,
    string Name,
    string Description,
    AchievementSeries? Series,
    int? Target,
    int? Primogems,
    bool? IsHidden,
    int? PreviousId,
    int Order,
    string? Version,
    bool? IsDailyQuest,
    IReadOnlyDictionary<string, string>? LocalizedNames = null,
    IReadOnlyDictionary<string, string>? LocalizedDescriptions = null)
{
    // Series 0 is a real group (天地万象). Missing metadata has no series at all.
    public bool IsKnown => Series is not null;
    public int? SeriesId => Series?.Id;
    public string SeriesName => Series?.Name ?? "未知系列";
}

/// <summary>Public display metadata. No player completion state is inferred from this catalog.</summary>
public sealed class AchievementCatalog
{
    private readonly Dictionary<int, AchievementDefinition> byId;

    public AchievementCatalog(IEnumerable<AchievementSeries> series, IEnumerable<AchievementDefinition> entries)
    {
        Series = series.OrderBy(item => item.Order).ThenBy(item => item.Id).ToList().AsReadOnly();
        Entries = entries.OrderBy(item => item.Series?.Order)
            .ThenBy(item => item.Order)
            .ThenBy(item => item.Id)
            .ToList().AsReadOnly();
        byId = Entries.ToDictionary(item => item.Id);
    }

    public IReadOnlyList<AchievementDefinition> Entries { get; }
    public IReadOnlyList<AchievementSeries> Series { get; }

    public AchievementDefinition Resolve(int id) =>
        byId.TryGetValue(id, out AchievementDefinition? definition)
            ? definition
            : new(id, $"未知成就 #{id}", string.Empty, null, null, null, null, null, int.MaxValue, null, null);
}
