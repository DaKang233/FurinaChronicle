// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Metadata;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.HistoryDomains;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.History;

/// <summary>
/// Display-only projection for challenge history. It is shared by current MAUI
/// pages and the ongoing WinUI3 redesign so neither host duplicates wording.
/// </summary>
public sealed partial record ChallengeObservationCard(
    string Title,
    string Evidence,
    string Detail)
{
    public static ChallengeObservationCard FromObservation(
        ChallengeObservation observation,
        string? scheduleName = null,
        IDomainMetadataService? metadata = null)
    {
        string observed = observation.Provenance.Timestamps.ObservedAt is { } time
            ? time.ToLocalTime().ToString("g")
            : AppLanguage.Text("Unknown");
        string evidence = AppLanguage.Format($"Observed {observed}");
        if (observation.Mode == ChallengeMode.SpiralAbyss)
        {
            int stars = observation.SpiralAbyssStatistics?.TotalStars ?? observation.SpiralAbyssFloors.Sum(floor => floor.Stars);
            string floors = string.Join("\n", observation.SpiralAbyssFloors.Where(floor => floor.Chambers.Count > 0).Select(floor =>
                AppLanguage.Format($"Floor {floor.Floor} · {floor.Stars} stars ") +
                string.Join("  ", floor.Chambers.Select(chamber =>
                {
                    string? time = DescribeExactCompletion(chamber.CompletedAt);
                    return AppLanguage.Format($"Chamber {chamber.Chamber} · {chamber.Stars} stars") +
                        (time is null ? string.Empty : $" · {time}");
                }))));
            if (observation.SpiralAbyssStatistics?.GetSkippedProgress() is { } skipped)
                floors = AppLanguage.Format($"Skipped to {skipped}") +
                    (floors.Length == 0 ? "" : "\n" + floors);
            return new(AppLanguage.Format($"Spiral Abyss · Season {observation.SeasonId} · {stars} stars"), evidence, floors);
        }

        string mode = ModeName(observation.Mode);
        string schedule = string.IsNullOrWhiteSpace(scheduleName)
            ? AppLanguage.Format($"Season {observation.SeasonId}")
            : AppLanguage.Format($"{scheduleName} · Season {observation.SeasonId}");
        string summary = observation.Mode == ChallengeMode.ImaginariumTheater
            ? AppLanguage.Format($"Difficulty {TheaterDifficultyName(observation.Difficulty)} · ") +
              (observation.TheaterStatistics?.TarotFinishedCount > 0 && observation.MedalCount is int ordinary
                  ? AppLanguage.Format($"Regular act medals: {ordinary}")
                  : AppLanguage.Format($"Medals {observation.MedalCount?.ToString() ?? AppLanguage.Text("Unknown")}"))
            : observation.StygianStatistics is { } stygian ? StygianDifficultySummary(stygian) :
                AppLanguage.Format($"Highest difficulty {observation.Difficulty?.ToString() ?? AppLanguage.Text("Unknown")}");
        string stages = observation.Mode == ChallengeMode.StygianOnslaught
            ? string.Join("\n", observation.Stages.Select(stage => AppLanguage.Text("Solo · ") + DescribeStage(stage, observation.Mode, metadata))
                .Concat(observation.MultiplayerStages.Select(stage => AppLanguage.Text("Co-op · ") + DescribeStage(stage, observation.Mode, metadata))))
            : string.Join("\n", StagesForDisplay(observation).Select(stage => DescribeStage(stage, observation.Mode, metadata)));
        return new($"{mode} · {schedule}", $"{evidence} · {summary}", stages);
    }

    public static string DescribeStage(
        ChallengeStageResult stage,
        ChallengeMode mode, IDomainMetadataService? metadata = null)
        => string.Join(" · ", new[] { mode == ChallengeMode.ImaginariumTheater ? TheaterStageTitle(stage) : stage.StygianDetails?.StageName ?? stage.StageId }
            .Concat(DescribeStageFields(stage, mode, metadata: metadata)));

    private static IReadOnlyList<string> DescribeStageFields(
        ChallengeStageResult stage, ChallengeMode mode, bool includeCombatants = true, IDomainMetadataService? metadata = null)
    {
        var parts = new List<string>();
        if (stage.Score is int score)
        {
            parts.Add(mode == ChallengeMode.ImaginariumTheater
                ? score > 0 ? AppLanguage.Text("Medal earned") : AppLanguage.Text("Medal not earned")
                : AppLanguage.Format($"{score} sec"));
        }
        if (mode != ChallengeMode.StygianOnslaught &&
            DescribeExactCompletion(stage.CompletedAt) is { } completion)
        {
            parts.Add(completion);
        }
        if (includeCombatants && stage.Participants.Count > 0)
        {
            parts.Add(AppLanguage.Text("Team ") + string.Join(
                "、",
                stage.Participants.Select(participant => DescribeParticipant(participant,
                    GameText.ItemName(metadata?.GetDisplayNames(DisplayNameKind.Character, participant.Id), participant.Name)))));
        }
        if (stage.Buffs.Count > 0 && (includeCombatants || stage.TheaterRound?.BuffDetails is null))
        {
            parts.Add(AppLanguage.Text("Buffs and blessings"));
            parts.AddRange(stage.Buffs.Select(HoYoDescriptionText.Plain));
        }
        if (stage.TheaterRound?.SplendourTotalLevel is int totalLevel)
            parts.Add(AppLanguage.Format($"Total Splendorous Blessing level {totalLevel}"));
        if (stage.TheaterRound is { BuffSummary: { } summary } &&
            (stage.Buffs.Count == 0 || (!includeCombatants && stage.TheaterRound.BuffDetails is not null)))
            parts.Add(AppLanguage.Text("Blessings: ") + HoYoDescriptionText.Plain(summary));
        if (includeCombatants && stage.Enemies.Count > 0)
        {
            parts.Add(AppLanguage.Text("Enemies ") + string.Join(
                "、",
                stage.Enemies.Select(enemy =>
                    enemy.Name is { } enemyName
                        ? enemy.Level is int enemyLevel
                            ? $"{enemyName}(Lv.{enemyLevel})"
                            : enemyName
                        : AppLanguage.Text("Unknown"))));
        }
        return parts;
    }

    internal static async Task<IReadOnlyList<ChallengeDetailSection>> BuildDetailSectionsAsync(
        ChallengeObservation observation,
        IDomainMetadataService metadata,
        ChallengeScheduleMetadata? schedule,
        CancellationToken cancellationToken)
    {
        var sections = new List<ChallengeDetailSection>();
        if (schedule is not null && (schedule.Mode != observation.Mode || schedule.ScheduleId != observation.SeasonId))
            schedule = null;
        var names = new Dictionary<string, DomainItemMetadata?>(StringComparer.Ordinal);
        if (observation.Mode == ChallengeMode.SpiralAbyss)
        {
            if (observation.SpiralAbyssStatistics is { } statistics)
            {
                sections.Add(new ChallengeDetailSection(AppLanguage.Text("Challenge overview"), DescribeAbyssStatistics(statistics), []) { Kind = ChallengeSectionKind.Summary });
                (string Title, IReadOnlyList<SpiralAbyssRankEntry> Entries)[] rankings =
                [
                    (AppLanguage.Text("Appearances"), statistics.RevealRank), (AppLanguage.Text("Defeats"), statistics.DefeatRank),
                    (AppLanguage.Text("Strongest single strike"), statistics.DamageRank), (AppLanguage.Text("Damage taken"), statistics.TakeDamageRank),
                    (AppLanguage.Text("Elemental Skills used"), statistics.NormalSkillRank), (AppLanguage.Text("Elemental Bursts used"), statistics.EnergySkillRank),
                ];
                foreach (var ranking in rankings.Where(ranking => ranking.Entries.Count > 0))
                    sections.Add(await BuildAbyssRankSectionAsync(
                        ranking.Title, ranking.Entries, metadata, names, cancellationToken));
            }
            if (schedule?.Blessing is { } blessing)
            {
                sections.Add(new ChallengeDetailSection(
                    HoYoDescriptionText.Plain(blessing.Name ?? AppLanguage.Text("Blessing of the Abyssal Moon")),
                    blessing.Descriptions.Select(HoYoDescriptionText.Plain).ToArray(), []) { Kind = ChallengeSectionKind.Blessing, RichLines = blessing.Descriptions });
            }
            foreach (SpiralAbyssFloorResult floor in observation.SpiralAbyssFloors)
            {
                if (floor.Chambers.Count == 0) continue;
                AbyssFloorMetadata? layout = schedule?.Mode == observation.Mode &&
                    schedule.ScheduleId == observation.SeasonId
                    ? schedule.Abyss?.Floors.FirstOrDefault(item => item.Floor == floor.Floor) : null;
                IReadOnlyList<string> effects = schedule?.FloorEffects?.GetValueOrDefault(floor.Floor) ?? [];
                sections.Add(await BuildAbyssFloorAsync(floor, layout, effects, metadata, names, cancellationToken));
            }
            return sections;
        }

        if (observation.Mode == ChallengeMode.StygianOnslaught)
        {
            await AddStygianDetailsAsync(sections, observation, metadata, names, cancellationToken);
            return sections;
        }
        if (observation.Mode == ChallengeMode.ImaginariumTheater)
            await AddTheaterDetailsAsync(sections, observation, schedule, metadata, names, cancellationToken);
        foreach (ChallengeStageResult stage in StagesForDisplay(observation))
        {
            string heading = observation.Mode == ChallengeMode.ImaginariumTheater
                ? TheaterStageTitle(stage)
                : stage.StageId;
            IReadOnlyList<ChallengePortraitGroup> groups = await BuildPortraitGroupsAsync(
                stage.Participants, stage.Enemies, metadata, names, cancellationToken);
            sections.Add(new ChallengeDetailSection(
                heading,
                DescribeStageFields(stage, observation.Mode, includeCombatants: false),
                groups.Count > 0 ? [new ChallengeCombatDetail(AppLanguage.Text("Battle details"), [], groups)] : [])
            {
                Kind = ChallengeSectionKind.TheaterRound, Award = stage.Score,
                IsTarot = stage.TheaterRound?.IsTarot == true,
                TimeText = DescribeExactCompletion(stage.CompletedAt),
                BlessingText = stage.TheaterRound?.BuffSummary,
                SplendourTotalLevel = stage.TheaterRound?.SplendourTotalLevel,
                Buffs = BuildTheaterBuffCards(stage),
            });
        }
        return sections;
    }

    private static IReadOnlyList<string> DescribeAbyssStatistics(SpiralAbyssStatistics statistics)
    {
        var lines = new List<string>();
        if (statistics.GetSkippedProgress() is { } skipped)
            lines.Add(AppLanguage.Format($"Skipped to {skipped}") +
                (statistics.IsJustSkippedFloor == true ? AppLanguage.Text(" · No battle records") : ""));
        if (statistics.TotalBattleTimes is int battles) lines.Add(AppLanguage.Format($"Battles: {battles}"));
        if (statistics.TotalWinTimes is int wins) lines.Add(AppLanguage.Format($"Victories: {wins}"));
        if (statistics.MaxFloor is { } floor) lines.Add(AppLanguage.Format($"Deepest chamber: {floor}"));
        if (statistics.TotalStars is int stars) lines.Add(AppLanguage.Format($"Official stars: {stars}"));
        return lines;
    }

    private static async Task<ChallengeDetailSection> BuildAbyssRankSectionAsync(
        string title, IReadOnlyList<SpiralAbyssRankEntry> ranking,
        IDomainMetadataService metadata, Dictionary<string, DomainItemMetadata?> names,
        CancellationToken cancellationToken)
    {
        var portraits = new List<ChallengePortrait>(ranking.Count);
        var metrics = new List<ChallengeMetric>(ranking.Count);
        foreach (SpiralAbyssRankEntry entry in ranking)
        {
            var label = GameText.ItemName(metadata.GetDisplayNames(DisplayNameKind.Character, entry.AvatarId), null);
            if (!names.TryGetValue(entry.AvatarId, out DomainItemMetadata? item) &&
                (label is null || entry.IconUrl is null || entry.Rarity is null))
            {
                item = await metadata.ResolveItemAsync(
                    InventoryItemKind.Character, entry.AvatarId, cancellationToken);
                names.Add(entry.AvatarId, item);
            }
            label ??= item?.Name ?? entry.AvatarId;
            portraits.Add(new ChallengePortrait(
                $"{label} · {entry.Value.ToString(CultureInfo.InvariantCulture)}",
                ReadArtworkUri(entry.IconUrl) ?? ReadArtworkUri(item?.IconUrl), entry.Rarity ?? item?.Rarity, true)
                { IsSidePortrait = true, ShortName = label });
            metrics.Add(new(title, entry.Value.ToString(CultureInfo.InvariantCulture), portraits[^1]));
        }
        return new ChallengeDetailSection(title, [],
            [new ChallengeCombatDetail(string.Empty, [], [new ChallengePortraitGroup(string.Empty, portraits)])])
            { Kind = ChallengeSectionKind.Metric, Metrics = metrics };
    }

    private static async Task<IReadOnlyList<ChallengePortraitGroup>> BuildPortraitGroupsAsync(
        IReadOnlyList<ChallengeParticipant> participants,
        IReadOnlyList<ChallengeEnemy> enemies,
        IDomainMetadataService metadata,
        Dictionary<string, DomainItemMetadata?> names,
        CancellationToken cancellationToken)
    {
        var groups = new List<ChallengePortraitGroup>(2);
        if (participants.Count > 0)
        {
            var portraits = new List<ChallengePortrait>(participants.Count);
            foreach (ChallengeParticipant participant in participants)
            {
                DomainItemMetadata? item = null;
                var localName = GameText.ItemName(metadata.GetDisplayNames(DisplayNameKind.Character, participant.Id),
                    participant.Name);
                if (localName is null || participant.IconUrl is null)
                {
                    if (!names.TryGetValue(participant.Id, out item))
                    {
                        item = await metadata.ResolveItemAsync(
                            InventoryItemKind.Character, participant.Id, cancellationToken);
                        names.Add(participant.Id, item);
                    }
                }
                string name = localName ?? item?.Name ?? participant.Id;
                portraits.Add(new ChallengePortrait(
                    DescribeParticipant(participant, name),
                    ReadArtworkUri(participant.IconUrl) ?? ReadArtworkUri(item?.IconUrl), participant.Rarity ?? item?.Rarity, true)
                {
                    ShortName = name,
                    LevelText = participant.Level?.ToString(CultureInfo.InvariantCulture),
                    Badge = participant.Origin switch { ChallengeParticipantOrigin.Support => AppLanguage.Text("Supporting"), ChallengeParticipantOrigin.Trial => AppLanguage.Text("Trial"), _ => null },
                });
            }
            groups.Add(new ChallengePortraitGroup(AppLanguage.Text("Team"), portraits));
        }
        if (enemies.Count > 0)
        {
            groups.Add(new ChallengePortraitGroup(AppLanguage.Text("Enemies"), enemies.Select(enemy =>
                new ChallengePortrait(
                    DescribeCombatant(enemy.Name ?? AppLanguage.Text("Unknown enemy"), enemy.Level),
                    ReadArtworkUri(enemy.IconUrl))).ToArray()));
        }
        return groups;
    }

    internal static Uri? ReadArtworkUri(string? value) => ChallengeArtworkUri.Parse(value);

    private static string WithCompletion(string label, OccurrenceTime time) =>
        DescribeExactCompletion(time) is { } completion ? $"{label} · {completion}" : label;

    private static string DescribeCombatant(string name, int? level) =>
        level is int knownLevel ? $"{name}(Lv.{knownLevel})" : name;

    private static string? DescribeExactCompletion(OccurrenceTime time) =>
        time.Kind == OccurrenceTimeKind.Instant && time.Precision == TimePrecision.Second &&
        time.UtcStart is { } start
            ? AppLanguage.Text("Completed ") + start.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : null;

    public static string ModeName(ChallengeMode mode) => mode switch
    {
        ChallengeMode.ImaginariumTheater => AppLanguage.Text("Imaginarium Theater"),
        ChallengeMode.StygianOnslaught => AppLanguage.Text("Stygian Onslaught"),
        _ => AppLanguage.Text("Spiral Abyss"),
    };
}

/// <summary>
/// Display-only projection for character/weapon observations. Names come from
/// the metadata service; a missing source keeps the raw type id.
/// </summary>
public sealed record CharacterObservationCard(
    string Title,
    string Evidence,
    string Detail)
{
    private const int NamedEntryLimit = 8;

    public static async Task<CharacterObservationCard> FromObservationAsync(
        ItemStateObservation observation,
        IDomainMetadataService metadata,
        CancellationToken cancellationToken = default)
    {
        string kind = observation.Kind == InventoryItemKind.Character
            ? AppLanguage.Text("Character")
            : AppLanguage.Text("Weapon");
        string coverage = observation.CollectionCompleteness switch
        {
            DataCompleteness.Complete => AppLanguage.Text("Complete observation"),
            DataCompleteness.Partial => AppLanguage.Text("Partial observation"),
            _ => AppLanguage.Text("Unknown coverage"),
        };
        string observed = observation.Provenance.Timestamps.ObservedAt is { } time
            ? time.ToLocalTime().ToString("g")
            : AppLanguage.Text("Unknown");
        string provider = observation.Provenance.Source?.Provider ?? AppLanguage.Text("Unknown source");
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var language = GameText.RecordLanguage(observation.Provenance);
        var category = observation.Kind == InventoryItemKind.Character ? DisplayNameKind.Character : DisplayNameKind.Weapon;
        foreach (InventoryStateEntry entry in observation.Entries.Take(NamedEntryLimit))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var original = CharacterDetailPresentation.First(entry.CharacterDetail?.Name, entry.CharacterDetail?.Roster?.Name);
            names[entry.StableItemKey] = GameText.ItemName(metadata.GetDisplayNames(category, entry.TypeId), original, language)
                ?? (await metadata.ResolveItemAsync(observation.Kind, entry.TypeId, cancellationToken))?.Name ?? entry.TypeId;
        }
        string detail = observation.Kind == InventoryItemKind.Character
            ? DescribeCharacters(observation.Entries, names)
            : DescribeWeapons(observation.Entries, names);
        return new(
            observation.Entries.Count == 1 ? AppLanguage.Format($"{kind} · 1 record") :
                AppLanguage.Format($"{kind} · {observation.Entries.Count} records"),
            AppLanguage.Format($"{coverage} · Observed {observed} · {provider}"),
            detail);
    }

    private static string DescribeCharacters(
        IReadOnlyList<InventoryStateEntry> entries,
        IReadOnlyDictionary<string, string> names)
    {
        string listed = string.Join(
            "、",
            entries.Take(NamedEntryLimit).Select(entry =>
            {
                string name = names[entry.StableItemKey];
                string level = entry.Level is int value ? $" Lv.{value}" : string.Empty;
                string constellation = entry.Progression is > 0
                    ? AppLanguage.Format($" C{entry.Progression}")
                    : string.Empty;
                return $"{name}{level}{constellation}";
            }));
        int knownLevel = entries.Count(entry => entry.Level is not null);
        int maximum = entries
            .Where(entry => entry.Level is not null)
            .Select(entry => entry.Level!.Value)
            .DefaultIfEmpty(0)
            .Max();
        string suffix = entries.Count > NamedEntryLimit
            ? AppLanguage.Format($" … {entries.Count} records total")
            : string.Empty;
        return AppLanguage.Format($"Levels known for {knownLevel} records · Max Lv.{maximum}\n{listed}{suffix}");
    }

    private static string DescribeWeapons(
        IReadOnlyList<InventoryStateEntry> entries,
        IReadOnlyDictionary<string, string> names)
    {
        string listed = string.Join(
            "、",
            entries.Take(NamedEntryLimit).Select(entry =>
            {
                string name = names[entry.StableItemKey];
                string quantity = entry.Quantity is int count && count > 1
                    ? $" ×{count}"
                    : string.Empty;
                return $"{name}{quantity}";
            }));
        int total = entries.Sum(entry => entry.Quantity ?? 0);
        string suffix = entries.Count > NamedEntryLimit
            ? AppLanguage.Format($" … {entries.Count} records total")
            : string.Empty;
        return AppLanguage.Format($"{total} equipped weapons\n{listed}{suffix}");
    }
}
