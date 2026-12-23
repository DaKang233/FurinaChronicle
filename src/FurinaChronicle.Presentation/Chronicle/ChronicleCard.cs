// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.HistoryDomains;

namespace FurinaChronicle.Presentation.Chronicle;

public sealed record ChronicleMetric(string Label, string Value, ChallengePortrait? Portrait = null, bool IsStar = false);

public sealed record ChronicleMetricGroup(string Title, string? Value, IReadOnlyList<ChronicleMetric> Rows);

public sealed record ChronicleCard
{
    public ChronicleDomain Domain { get; init; }
    public string Subtitle { get; init; } = "";
    private bool HasPeriod { get; init; }
    private IReadOnlyDictionary<string, string>? AvatarNames { get; init; }
    public string? AchievementSeriesIcon { get; init; }
    public ChallengeMode? Mode { get; init; }
    public int? Difficulty { get; init; }
    public ChallengePortrait? Artwork { get; init; }
    public IReadOnlyList<ChronicleMetric> Metrics { get; init; } = [];
    public IReadOnlyList<ChronicleMetric> Appearances { get; init; } = [];
    public IReadOnlyList<ChronicleMetric> Rankings { get; init; } = [];
    public IReadOnlyList<ChronicleMetricGroup> Groups { get; init; } = [];

    internal IEnumerable<string> DescribeStatistics()
    {
        if (Mode is null) yield break;
        if (HasPeriod) yield return Subtitle;
        foreach (var metric in Metrics.Concat(Appearances).Concat(Rankings))
            yield return Describe(metric);
        foreach (var group in Groups)
        {
            string heading = string.IsNullOrEmpty(group.Value) ? group.Title : $"{group.Title} {group.Value}";
            yield return string.Join(" · ", group.Rows.Select(Describe).Prepend(heading));
        }

        static string Describe(ChronicleMetric metric) => metric.Portrait is { } portrait
            ? $"{metric.Label}  {portrait.Label}  {metric.Value}"
            : $"{metric.Label}  {metric.Value}";
    }

    internal static ChronicleCard From(ChronicleEntry entry, ChronicleDisplayContext context, string time)
    {
        if (entry.Challenge is { } challenge)
        {
            string subtitle = (challenge.PeriodStart, challenge.PeriodEnd) switch
            {
                ({ } start, { } end) => $"统计周期  {start:yyyy.MM.dd} – {end:yyyy.MM.dd}",
                ({ } start, null) => $"统计周期自 {start:yyyy.MM.dd} 起",
                (null, { } end) => $"统计周期至 {end:yyyy.MM.dd}",
                _ => time,
            };
            var card = new ChronicleCard
            {
                Domain = entry.Domain,
                Subtitle = subtitle,
                HasPeriod = challenge.PeriodStart.HasValue || challenge.PeriodEnd.HasValue,
                AvatarNames = challenge.AvatarNames,
                Mode = challenge.Mode,
            };
            return challenge.Mode switch
            {
                ChallengeMode.SpiralAbyss when challenge.Abyss is { } abyss => card.WithAbyss(abyss),
                ChallengeMode.ImaginariumTheater when challenge.Theater is { } theater =>
                    card.WithTheater(theater, challenge),
                ChallengeMode.StygianOnslaught => card.WithStygian(challenge),
                _ => card,
            };
        }

        ChallengePortrait? artwork = null;
        if (entry.ItemId is not null || entry.Kind is ChronicleEntryKind.GachaAcquisition or ChronicleEntryKind.ManualAcquisition)
        {
            artwork = new(context.ResolveItemName(entry) ?? entry.ItemId ?? "物品",
                ChallengeArtworkUri.Parse(context.ResolveItemIcon(entry)), entry.RankType,
                ChronicleDisplayText.InventoryKind(entry) == InventoryItemKind.Character ||
                entry.Timelines.HasFlag(ChronicleTimeline.Character));
        }
        return new ChronicleCard
        {
            Domain = entry.Domain,
            Subtitle = time,
            AchievementSeriesIcon = entry.AchievementSeriesIcon,
            Artwork = artwork,
        };
    }

    internal static string Title(ChronicleChallengeSummary summary)
    {
        switch (summary.Mode)
        {
            case ChallengeMode.SpiralAbyss:
                return summary.Abyss?.MaxFloor is { } floor ? $"深境螺旋·最深抵达{floor}" : "深境螺旋";
            case ChallengeMode.ImaginariumTheater:
                string round = summary.Theater?.MaxRoundId is int act ? $"·第{act}幕" : "";
                string tarot = summary.Theater?.TarotFinishedCount is > 0 and int count ? $" 圣牌{count}" : "";
                return $"幻想真境剧诗{round}{tarot}";
            default:
                var run = BestRun(summary);
                string mode = summary.Multiplayer is not { HasData: true } ? "幽境危战"
                    : summary.SinglePlayer is { HasData: true } ? "幽境危战·单人" : "幽境危战·联机";
                return RunTitle(mode, run, summary.Difficulty);
        }
    }

    private static StygianRunSummary? BestRun(ChronicleChallengeSummary value) =>
        value.SinglePlayer is { HasData: true } solo ? solo :
        value.Multiplayer is { HasData: true } multi ? multi : null;

    private static string RunTitle(string label, StygianRunSummary? run, int? difficulty)
    {
        if ((run?.Difficulty ?? difficulty) is int level)
            label += "·" + ChallengeObservationCard.StygianDifficultyLabel(level);
        return run?.Seconds is int seconds ? $"{label}·{seconds}s" : label;
    }

    private ChronicleCard WithAbyss(SpiralAbyssStatistics stats)
    {
        var metrics = new List<ChronicleMetric>();
        if (stats.TotalBattleTimes is int battles) metrics.Add(new("战斗次数", Number(battles)));
        if (stats.TotalStars is int stars) metrics.Add(new("获取星数", Number(stars), IsStar: true));

        var rankings = new List<ChronicleMetric>();
        Add("最多击破数", stats.DefeatRank);
        Add("承受最多伤害", stats.TakeDamageRank);
        Add("元素战技释放次数", stats.NormalSkillRank);
        Add("最强一击", stats.DamageRank);
        Add("元素爆发释放次数", stats.EnergySkillRank);
        return this with
        {
            Metrics = metrics,
            Rankings = rankings,
            Appearances = stats.RevealRank.Select(row => Metric("出战次数", row, false)).ToArray(),
        };

        void Add(string label, IReadOnlyList<SpiralAbyssRankEntry> rows)
        {
            if (rows.Count > 0) rankings.Add(Metric(label, rows[0], true));
        }

        ChronicleMetric Metric(string label, SpiralAbyssRankEntry row, bool side) =>
            new(label, Number(row.Value), new ChallengePortrait(AvatarLabel(row.AvatarId),
                ChallengeArtworkUri.Parse(row.IconUrl), row.Rarity, true) { IsSidePortrait = side });
    }

    private ChronicleCard WithTheater(TheaterStatistics stats, ChronicleChallengeSummary summary)
    {
        var metrics = new List<ChronicleMetric>();
        if (summary.Difficulty is int level)
            metrics.Add(new("演出难度", ChallengeObservationCard.TheaterDifficultyName(level)));
        if ((summary.MedalCount ?? stats.DetailCounters?.MedalCount) is int medals)
            metrics.Add(new("明星挑战星章", Number(medals), IsStar: true));
        if ((stats.CoinCount ?? stats.DetailCounters?.CoinCount) is int coins)
            metrics.Add(new("消耗「幻剧之花」", Number(coins)));
        if ((stats.AvatarBonusCount ?? stats.DetailCounters?.AvatarBonusCount) is int bonus)
            metrics.Add(new("场外观众声援", Number(bonus)));
        if ((stats.RentCount ?? stats.DetailCounters?.RentCount) is int rents)
            metrics.Add(new("助演角色支援次数", Number(rents)));

        var rankings = new List<ChronicleMetric>();
        Add("最多击破数", stats.MaxDefeat);
        Add("最强一击", stats.MaxDamage);
        Add("承受最多伤害", stats.MaxTakeDamage);
        return this with { Metrics = metrics, Rankings = rankings, Difficulty = stats.Heraldry };

        void Add(string label, TheaterAvatarStatistic? row)
        {
            if (row?.Value is { Length: > 0 } value) rankings.Add(new(label, value, Portrait(row.Participant)));
        }
    }

    private ChronicleCard WithStygian(ChronicleChallengeSummary summary)
    {
        var run = BestRun(summary);
        bool both = summary.SinglePlayer is { HasData: true } && summary.Multiplayer is { HasData: true };
        return this with
        {
            Artwork = StygianDifficultyArtwork.FromSource(run?.IconUrl, Title(summary)),
            Difficulty = run?.Difficulty ?? summary.Difficulty,
            Metrics = both ? [new("联机战绩", RunTitle("", summary.Multiplayer, null).TrimStart('·'))] : [],
            Groups = summary.Stages.Select(stage => new ChronicleMetricGroup(
                (both ? stage.IsMultiplayer ? "联机 · " : "单人 · " : "") + stage.Name,
                stage.Seconds is int seconds ? $"{seconds}s" : null,
                stage.Performances.Where(row => row.Value.HasValue).Select(row =>
                    new ChronicleMetric(ChallengeObservationCard.StygianPerformanceLabel(row.Type),
                        Number(row.Value!.Value), Portrait(row.Participant))).ToArray())).ToArray(),
        };
    }

    private string AvatarLabel(string id) => AvatarNames?.GetValueOrDefault(id) ?? $"角色 {id}";

    private ChallengePortrait Portrait(ChallengeParticipant participant) =>
        new(participant.Name ?? AvatarLabel(participant.Id), ChallengeArtworkUri.Parse(participant.IconUrl),
            participant.Rarity, true) { IsSidePortrait = true };

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}
