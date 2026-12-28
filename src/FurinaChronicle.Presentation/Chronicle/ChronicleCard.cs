// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.HistoryDomains;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Chronicle;

public sealed record ChronicleMetric(string Label, string Value, ChallengePortrait? Portrait = null, bool IsStar = false);

public sealed record ChronicleMetricGroup(string Title, string? Value, IReadOnlyList<ChronicleMetric> Rows);

public sealed record ChronicleCard
{
    public ChronicleDomain Domain { get; init; }
    public string Subtitle { get; init; } = "";
    private bool HasPeriod { get; init; }
    private IReadOnlyDictionary<string, string>? AvatarNames { get; init; }
    private IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? AvatarLocalizations { get; init; }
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
                ({ } start, { } end) => AppLanguage.Format($"Season dates: {start:yyyy.MM.dd} – {end:yyyy.MM.dd}"),
                ({ } start, null) => AppLanguage.Format($"Season starts {start:yyyy.MM.dd}"),
                (null, { } end) => AppLanguage.Format($"Season ends {end:yyyy.MM.dd}"),
                _ => time,
            };
            var card = new ChronicleCard
            {
                Domain = entry.Domain,
                Subtitle = subtitle,
                HasPeriod = challenge.PeriodStart.HasValue || challenge.PeriodEnd.HasValue,
                AvatarNames = challenge.AvatarNames,
                AvatarLocalizations = context.ItemLocalizations,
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
            artwork = new(context.ResolveItemName(entry) ?? entry.ItemId ?? AppLanguage.Text("Item"),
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
                return summary.Abyss?.MaxFloor is { } floor ? AppLanguage.Format($"Spiral Abyss · Reached {floor}") : AppLanguage.Text("Spiral Abyss");
            case ChallengeMode.ImaginariumTheater:
                string round = summary.Theater?.MaxRoundId is int act ? AppLanguage.Format($" · Act {act}") : "";
                string tarot = summary.Theater?.TarotFinishedCount is > 0 and int count ? AppLanguage.Format($" · {count} Arcana cards") : "";
                return AppLanguage.Format($"Imaginarium Theater{round}{tarot}");
            default:
                var run = BestRun(summary);
                string mode = summary.Multiplayer is not { HasData: true } ? AppLanguage.Text("Stygian Onslaught")
                    : summary.SinglePlayer is { HasData: true } ? AppLanguage.Text("Stygian Onslaught · Solo") : AppLanguage.Text("Stygian Onslaught · Co-op");
                return RunTitle(mode, run, summary.Difficulty);
        }
    }

    private static StygianRunSummary? BestRun(ChronicleChallengeSummary value) =>
        value.SinglePlayer is { HasData: true } solo ? solo :
        value.Multiplayer is { HasData: true } multi ? multi : null;

    private static string RunTitle(string label, StygianRunSummary? run, int? difficulty)
    {
        if ((run?.Difficulty ?? difficulty) is int level)
        {
            string name = ChallengeObservationCard.StygianDifficultyLabel(level);
            label = label.Length > 0 ? AppLanguage.Format($"{label} · {name}") : name;
        }
        return run?.Seconds is int seconds
            ? label.Length > 0 ? AppLanguage.Format($"{label} · {seconds}s") : AppLanguage.Format($"{seconds}s")
            : label;
    }

    private ChronicleCard WithAbyss(SpiralAbyssStatistics stats)
    {
        var metrics = new List<ChronicleMetric>();
        if (stats.TotalBattleTimes is int battles) metrics.Add(new(AppLanguage.Text("Battles"), Number(battles)));
        if (stats.TotalStars is int stars) metrics.Add(new(AppLanguage.Text("Stars earned"), Number(stars), IsStar: true));

        var rankings = new List<ChronicleMetric>();
        Add(AppLanguage.Text("Most defeats"), stats.DefeatRank);
        Add(AppLanguage.Text("Most damage taken"), stats.TakeDamageRank);
        Add(AppLanguage.Text("Elemental Skills used"), stats.NormalSkillRank);
        Add(AppLanguage.Text("Strongest single strike"), stats.DamageRank);
        Add(AppLanguage.Text("Elemental Bursts used"), stats.EnergySkillRank);
        return this with
        {
            Metrics = metrics,
            Rankings = rankings,
            Appearances = stats.RevealRank.Select(row => Metric(AppLanguage.Text("Appearances"), row, false)).ToArray(),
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
        var shared = stats.DetailProgress is null ? stats.DetailCounters : null;
        if (summary.Difficulty is int level)
            metrics.Add(new(AppLanguage.Text("Difficulty"), ChallengeObservationCard.TheaterDifficultyName(level)));
        if ((summary.MedalCount ?? shared?.MedalCount) is int medals)
            metrics.Add(new(AppLanguage.Text("Star Challenge medals"), Number(medals), IsStar: true));
        if ((stats.CoinCount ?? shared?.CoinCount) is int coins)
            metrics.Add(new(AppLanguage.Text("Fantasia Flowers spent"), Number(coins)));
        if ((stats.AvatarBonusCount ?? shared?.AvatarBonusCount) is int bonus)
            metrics.Add(new(AppLanguage.Text("Audience support"), Number(bonus)));
        if ((stats.RentCount ?? shared?.RentCount) is int rents)
            metrics.Add(new(AppLanguage.Text("Supporting cast appearances"), Number(rents)));

        var rankings = new List<ChronicleMetric>();
        Add(AppLanguage.Text("Most defeats"), stats.MaxDefeat);
        Add(AppLanguage.Text("Strongest single strike"), stats.MaxDamage);
        Add(AppLanguage.Text("Most damage taken"), stats.MaxTakeDamage);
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
            Metrics = both ? [new(AppLanguage.Text("Co-op results"), RunTitle("", summary.Multiplayer, null))] : [],
            Groups = summary.Stages.Select(stage => new ChronicleMetricGroup(
                (both ? stage.IsMultiplayer ? AppLanguage.Text("Co-op · ") : AppLanguage.Text("Solo · ") : "") + stage.Name,
                stage.Seconds is int seconds ? $"{seconds}s" : null,
                stage.Performances.Where(row => row.Value.HasValue).Select(row =>
                    new ChronicleMetric(ChallengeObservationCard.StygianPerformanceLabel(row.Type),
                        Number(row.Value!.Value), Portrait(row.Participant))).ToArray())).ToArray(),
        };
    }

    private string AvatarLabel(string id, string? source = null) =>
        GameText.ItemName(AvatarLocalizations?.GetValueOrDefault(id), source ?? AvatarNames?.GetValueOrDefault(id))
            ?? AppLanguage.Format($"Character {id}");

    private ChallengePortrait Portrait(ChallengeParticipant participant) =>
        new(AvatarLabel(participant.Id, participant.Name), ChallengeArtworkUri.Parse(participant.IconUrl),
            participant.Rarity, true) { IsSidePortrait = true };

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}
