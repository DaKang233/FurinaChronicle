// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Metadata;
using FurinaChronicle.Services.Abstractions;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.History;

public sealed partial record ChallengeObservationCard
{
    private static IEnumerable<ChallengeStageResult> StagesForDisplay(ChallengeObservation observation) =>
        observation.Mode != ChallengeMode.ImaginariumTheater ? observation.Stages :
        observation.Stages.OrderBy(stage => stage.TheaterRound?.IsTarot == true ? 1 : 0)
            .ThenBy(stage => stage.TheaterRound?.IsTarot == true && stage.TheaterRound.TarotSerialNumber is > 0
                ? stage.TheaterRound.TarotSerialNumber.Value
                : int.TryParse(stage.StageId, NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : int.MaxValue)
            .ThenBy(stage => stage.StageId, StringComparer.Ordinal);

    private static string TheaterStageTitle(ChallengeStageResult stage) =>
        stage.TheaterRound?.IsTarot == true
            ? AppLanguage.Format($"Arcana Challenge {(stage.TheaterRound.TarotSerialNumber is > 0 ? stage.TheaterRound.TarotSerialNumber.Value.ToString(CultureInfo.InvariantCulture) : stage.StageId)}")
            : int.TryParse(stage.StageId, out int id) ? AppLanguage.Format($"Act {id}") : stage.StageId;

    private static string DescribeParticipant(ChallengeParticipant participant, string? name = null) =>
        DescribeCombatant(name ?? participant.Name ?? participant.Id, participant.Level) +
        (participant.Element is { } element ? $" · {CharacterElement.DisplayName(element)}" : "") +
        (participant.Constellation is int constellation ? AppLanguage.Format($" · C{constellation}") : "") +
        (participant.Origin switch
        {
            ChallengeParticipantOrigin.Owned => AppLanguage.Text(" · Owned"),
            ChallengeParticipantOrigin.Trial => AppLanguage.Text(" · Trial"),
            ChallengeParticipantOrigin.Support => AppLanguage.Text(" · Supporting"),
            _ => string.Empty,
        });

    private static async Task AddTheaterDetailsAsync(
        List<ChallengeDetailSection> sections, ChallengeObservation observation,
        ChallengeScheduleMetadata? schedule, IDomainMetadataService metadata,
        Dictionary<string, DomainItemMetadata?> names, CancellationToken cancellationToken)
    {
        if (schedule?.Theater is { } setup)
        {
            if (setup.AllowedElements.Count > 0)
                sections.Add(new ChallengeDetailSection(AppLanguage.Text("Season setup"),
                    [AppLanguage.Format($"Eligible elements: {string.Join(", ", setup.AllowedElements.Select(CharacterElement.TheaterName))}")], []) { Kind = ChallengeSectionKind.TheaterSetup });
            await AddRosterSectionAsync(sections, AppLanguage.Text("Opening cast (season setup)"),
                setup.InitialAvatarIds.Select(id => new ChallengeParticipant(id, null, null, null, null)).ToArray(),
                metadata, names, cancellationToken);
            await AddRosterSectionAsync(sections, AppLanguage.Text("Special guests (season configuration)"),
                setup.SpecialAvatarIds.Select(id => new ChallengeParticipant(id, null, null, null, null)).ToArray(),
                metadata, names, cancellationToken);
        }
        if (observation.TheaterStatistics is not { } statistics) return;
        var lines = new List<string>();
        if (statistics.DetailProgress is not null)
            lines.Add(AppLanguage.Format($"Season overview · Act {statistics.MaxRoundId} · Arcana Challenges {statistics.TarotFinishedCount}"));
        else
        {
            if (statistics.MaxRoundId is int round) lines.Add(AppLanguage.Format($"Highest act: {round}"));
            if (statistics.TarotFinishedCount is int tarot) lines.Add(AppLanguage.Format($"Arcana Challenges completed: {tarot}"));
        }
        int? totalMedals = TheaterCoverage.CountOverviewMedals(observation);
        if (statistics.TarotFinishedCount > 0 && totalMedals is int total)
            lines.Add(AppLanguage.Format($"Medals including Arcana Challenges: {total}"));
        if (statistics.Heraldry is int heraldry) lines.Add(AppLanguage.Format($"Performance emblems: {heraldry}"));
        if (statistics.CoinCount is int coins) lines.Add(AppLanguage.Format($"Fantasia Flowers spent: {coins}"));
        if (statistics.AvatarBonusCount is int bonus) lines.Add(AppLanguage.Format($"Audience support: {bonus}"));
        if (statistics.RentCount is int rents) lines.Add(AppLanguage.Format($"Supporting appearances: {rents}"));
        if (statistics.MedalRounds.Count > 0) lines.Add(AppLanguage.Format($"Medal acts: {string.Join(", ", statistics.MedalRounds)}"));
        if (statistics.DetailProgress is { } detail)
        {
            lines.Add(AppLanguage.Format($"Battle details · Act {detail.MaxRoundId} · Arcana Challenges {detail.TarotFinishedCount}"));
            if (detail.Difficulty is int difficulty && difficulty != observation.Difficulty)
                lines.Add(AppLanguage.Format($"Difficulty: {TheaterDifficultyName(difficulty)}"));
            if (detail.Heraldry is int emblem && emblem != statistics.Heraldry)
                lines.Add(AppLanguage.Format($"Performance emblems: {emblem}"));
        }
        if (statistics.TotalUseTime is int seconds)
        {
            TimeSpan duration = TimeSpan.FromSeconds(seconds);
            lines.Add(AppLanguage.Format($"Total performance time: {seconds} sec ({(int)duration.TotalHours:D2}:{duration.Minutes:D2}:{duration.Seconds:D2})"));
        }
        if (statistics.TotalCoinsConsumed is { } consumed)
            lines.Add(AppLanguage.Format($"Fantasia Flowers spent (battle statistics): {consumed}"));
        if (statistics.DetailCounters is { } counters)
        {
            var differences = new List<string>();
            if (counters.MedalCount is int medal && (statistics.DetailProgress is not null || medal != totalMedals))
                differences.Add(AppLanguage.Format($"Medals {medal}"));
            if (counters.CoinCount is int coin && coin != statistics.CoinCount) differences.Add(AppLanguage.Format($"Fantasia Flowers {coin}"));
            if (counters.AvatarBonusCount is int bonusCount && bonusCount != statistics.AvatarBonusCount)
                differences.Add(AppLanguage.Format($"Audience support {bonusCount}"));
            if (counters.RentCount is int rent && rent != statistics.RentCount) differences.Add(AppLanguage.Format($"Support appearances {rent}"));
            if (differences.Count > 0)
                lines.Add(statistics.DetailProgress is not null ? string.Join(" · ", differences) :
                    AppLanguage.Format($"The official details and overview differ. Detail values: {string.Join(", ", differences)}."));
        }
        if (statistics.ShowBattleStats == false) lines.Add(AppLanguage.Text("Official battle statistics are unavailable."));
        if (lines.Count > 0) sections.Add(new ChallengeDetailSection(AppLanguage.Text("Performance overview"), lines, []) { Kind = ChallengeSectionKind.TheaterSummary });
        await AddRosterSectionAsync(sections, AppLanguage.Text("Alternate cast"), statistics.BackupAvatars,
            metadata, names, cancellationToken);
        if (statistics.ShowBattleStats == false) return;
        (string Title, TheaterAvatarStatistic? Value)[] metrics =
        [
            (AppLanguage.Text("Most defeats"), statistics.MaxDefeat), (AppLanguage.Text("Strongest single strike"), statistics.MaxDamage),
            (AppLanguage.Text("Damage taken"), statistics.MaxTakeDamage),
        ];
        foreach (var metric in metrics.Where(metric => metric.Value is not null))
            sections.Add(await TheaterMetricSectionAsync(metric.Title, [metric.Value!], metadata, names, cancellationToken));
        if (statistics.ShortestAvatars.Count > 0)
            {
            var groups = await BuildPortraitGroupsAsync(statistics.ShortestAvatars.Select(item => item.Participant).ToArray(),
                [], metadata, names, cancellationToken);
            var team = new ChallengePortraitGroup(string.Empty, groups[0].Portraits.Select(portrait => portrait with
            {
                IsSidePortrait = true, Label = portrait.ShortName ?? portrait.Label, LevelText = null, Badge = null,
            }).ToArray());
            sections.Add(new ChallengeDetailSection(AppLanguage.Text("Fastest performance"), [], [new ChallengeCombatDetail(string.Empty, [], [team])])
            { Kind = ChallengeSectionKind.TheaterTeam });
        }
    }

    private static async Task AddRosterSectionAsync(
        List<ChallengeDetailSection> sections, string title, IReadOnlyList<ChallengeParticipant> roster,
        IDomainMetadataService metadata, Dictionary<string, DomainItemMetadata?> names,
        CancellationToken cancellationToken)
    {
        if (roster.Count == 0) return;
        var groups = await BuildPortraitGroupsAsync(roster, [], metadata, names, cancellationToken);
        sections.Add(new ChallengeDetailSection(title, [],
            [new ChallengeCombatDetail(string.Empty, [], groups.Select(group => group with { Title = string.Empty }).ToArray())]) { Kind = ChallengeSectionKind.TheaterRoster });
    }

    private static async Task<ChallengeDetailSection> TheaterMetricSectionAsync(
        string title, IReadOnlyList<TheaterAvatarStatistic> metrics, IDomainMetadataService metadata,
        Dictionary<string, DomainItemMetadata?> names, CancellationToken cancellationToken)
    {
        var groups = await BuildPortraitGroupsAsync(metrics.Select(metric => metric.Participant).ToArray(),
            [], metadata, names, cancellationToken);
        var portraits = groups[0].Portraits.Select((portrait, index) => portrait with
        {
            Label = portrait.Label + " · " + (metrics[index].Value ?? AppLanguage.Text("Unknown")),
            IsSidePortrait = true,
        }).ToArray();
        return new ChallengeDetailSection(title, [],
            [new ChallengeCombatDetail(string.Empty, [], [new ChallengePortraitGroup(string.Empty, portraits)])])
        {
            Kind = ChallengeSectionKind.Metric,
            Metrics = metrics.Select((metric, index) => new ChallengeMetric(title, metric.Value ?? AppLanguage.Text("Unknown"), portraits[index])).ToArray(),
        };
    }

    private static IReadOnlyList<ChallengeBuffDetail> BuildTheaterBuffCards(ChallengeStageResult stage) =>
        (stage.TheaterRound?.BuffDetails ?? []).Select(buff =>
        {
            string category = buff.Kind switch
            {
                TheaterBuffKind.ChoiceCard => AppLanguage.Text("Choice card"), TheaterBuffKind.Buff => AppLanguage.Text("Buff"),
                TheaterBuffKind.Splendour => AppLanguage.Text("Splendorous Blessing"), _ => AppLanguage.Text("Unknown category"),
            };
            string title = buff.Name + (buff.Level is int level ? $" · Lv.{level}" : "") +
                (buff.IsEnhanced is bool enhanced ? enhanced ? AppLanguage.Text(" · Enhanced") : AppLanguage.Text(" · Unenhanced") : "");
            IEnumerable<string> effects = buff.EffectDetails is { Count: > 0 } entries
                ? entries.SelectMany(entry => new[] { entry.Name, entry.Description }
                    .Concat((entry.Links ?? []).Select(link => $"{link.Name} {link.Description}".Trim()))
                    .Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value!))
                : buff.Effects;
            string details = string.Join("\n", new[] { category, buff.Description }
                .Where(value => !string.IsNullOrWhiteSpace(value)).Concat(effects).Select(value => HoYoDescriptionText.Plain(value!)));
            return new ChallengeBuffDetail(title, details,
                new ChallengePortrait(title, ReadArtworkUri(buff.IconUrl)))
            {
                IsSplendour = buff.Kind == TheaterBuffKind.Splendour,
                Level = buff.Level,
                RichDetail = string.Join("\n", new[] { category, buff.Description }.Where(value => !string.IsNullOrWhiteSpace(value)).Concat(effects)),
            };
        }).ToArray();

    internal static string TheaterDifficultyName(int? difficulty) => difficulty switch
    {
        1 => AppLanguage.Text("Easy Mode"), 2 => AppLanguage.Text("Normal Mode"), 3 => AppLanguage.Text("Hard Mode"),
        4 => AppLanguage.Text("Visionary Mode"), 5 => AppLanguage.Text("Lunar Mode"), 0 => AppLanguage.Text("Unrated"),
        null => AppLanguage.Text("Unknown"), _ => AppLanguage.Format($"Unknown difficulty ({difficulty})"),
    };

    internal static string TheaterTarotDifficultyName(int? difficulty) => difficulty switch
    {
        0 => "",
        1 => AppLanguage.Text(" Arcana 1"),
        2 => AppLanguage.Text(" Arcana 2"),
        null => "",
        _ => "",
    };
}
