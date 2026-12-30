// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Gacha.Analytics;

namespace FurinaChronicle.Presentation.Gacha;

public sealed class GachaOverviewSummary
{
    public GachaOverviewSummary(IReadOnlyList<GachaPoolStatistics> pools, bool archiveMode, GachaDisplayNames? names = null)
    {
        TotalPulls = pools.Sum(pool => pool.TotalPulls);
        FiveStarCount = pools.Sum(pool => pool.FiveStarCount);
        FourStarCount = pools.Sum(pool => pool.FourStarCount);
        DateTimeOffset? start = pools.Min(pool => pool.StartTime);
        DateTimeOffset? end = pools.Max(pool => pool.EndTime);
        Period = start.HasValue && end.HasValue
            ? $"{start:yyyy.MM.dd} – {end:yyyy.MM.dd}"
            : string.Empty;
        Pools = pools.Select(pool => new GachaPoolSummary(pool, archiveMode, names)).ToArray();
    }

    public int TotalPulls { get; }
    public int FiveStarCount { get; }
    public int FourStarCount { get; }
    public string Period { get; }
    public IReadOnlyList<GachaPoolSummary> Pools { get; }

    public GachaPoolSummary? SelectPool(GachaPoolGroup? preferred) =>
        Pools.FirstOrDefault(pool => pool.Group == preferred) ?? Pools.FirstOrDefault();
}

public sealed class GachaPoolSummary
{
    public GachaPoolSummary(GachaPoolStatistics pool, bool archiveMode, GachaDisplayNames? names = null)
    {
        Group = pool.PoolGroup;
        Card = new GachaOverviewCard(pool, archiveMode, _ => null, names);
        TotalPulls = pool.TotalPulls;
        int rank = pool.Ode?.TopRank ?? 5;
        string rarity = rank == 4 ? AppLanguage.Text("4-star") : AppLanguage.Text("5-star");
        AverageLabel = AppLanguage.Format($"{rarity} average");
        Average = FormatAverage(pool.Ode is { } ode ? ode.Average : pool.AverageFiveStarPulls);

        if (Group is GachaPoolGroup.CharacterEvent or GachaPoolGroup.WeaponEvent)
        {
            ExtraLabel = AppLanguage.Text("Featured avg.");
            ExtraValue = FormatAverage(pool.AverageUpFiveStarPulls);
        }
        else
        {
            ExtraLabel = AppLanguage.Format($"{rarity} count");
            ExtraValue = (rank == 4 ? pool.FourStarCount : pool.FiveStarCount).ToString();
        }

        if (!archiveMode)
        {
            SinceTop = pool.Ode is { } stats ? stats.SinceTop : pool.PullsSinceLastFiveStar;
            SinceLabel = AppLanguage.Format($"Since last {rarity}");
        }
    }

    public GachaPoolGroup Group { get; }
    public GachaOverviewCard Card { get; }
    public int TotalPulls { get; }
    public string AverageLabel { get; }
    public string Average { get; }
    public string ExtraLabel { get; }
    public string ExtraValue { get; }
    public int? SinceTop { get; }
    public string? SinceLabel { get; }

    public string ShortTitle => Group switch
    {
        GachaPoolGroup.CharacterEvent => AppLanguage.Text("Character"),
        GachaPoolGroup.WeaponEvent => AppLanguage.Text("Weapon"),
        GachaPoolGroup.Standard or GachaPoolGroup.StandardOde => AppLanguage.Text("Standard banner"),
        GachaPoolGroup.Novice => AppLanguage.Text("Beginner"),
        GachaPoolGroup.Chronicled => AppLanguage.Text("Chronicled"),
        GachaPoolGroup.EventOde => AppLanguage.Text("Event banner"),
        _ => Card.Title
    };

    private static string FormatAverage(double? value) => value?.ToString("0.0") ?? "—";
}
