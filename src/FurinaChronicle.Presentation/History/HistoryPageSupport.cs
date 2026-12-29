// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Metadata;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Presentation.Chronicle;
using FurinaChronicle.Services.Abstractions;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.History;

/// <summary>Selection option shown by a WinUI ComboBox without leaking domain types.</summary>
public sealed record HistoryOption<T>(T Value, string Label);

public sealed record HistoryChoice(Guid Id, string Label);

/// <summary>
/// Metadata placeholder for the isolated host and for callers that have no
/// metadata source. Names fall back to the raw stable type id; a missing name
/// never fails an observation query or hides the entry.
/// </summary>
public sealed class NullDomainMetadataService : IDomainMetadataService
{
    public static NullDomainMetadataService Instance { get; } = new();

    private NullDomainMetadataService()
    {
    }

    public ValueTask<DomainItemMetadata?> ResolveItemAsync(
        InventoryItemKind kind,
        string typeId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<DomainItemMetadata?>(null);

    public ValueTask<ChallengeScheduleMetadata?> ResolveScheduleAsync(
        ChallengeMode mode,
        string seasonId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<ChallengeScheduleMetadata?>(null);
}

public static class HistoryLabels
{
    public static string Origin(DataOrigin origin) => DataOriginLabels.Format(origin);

    public static string Completeness(DataCompleteness completeness, string scope) =>
        completeness switch
        {
            DataCompleteness.Complete => AppLanguage.Format($"Complete ({scope})"),
            DataCompleteness.Partial => AppLanguage.Format($"Partial ({scope})"),
            _ => AppLanguage.Format($"Coverage unknown ({scope})"),
        };

    public static string Kind(InventoryItemKind kind) => kind switch
    {
        InventoryItemKind.Character => AppLanguage.Text("Character"),
        InventoryItemKind.Weapon => AppLanguage.Text("Weapon"),
        _ => AppLanguage.Text("Unknown category"),
    };

    public static string Mode(ChallengeMode mode) => mode switch
    {
        ChallengeMode.ImaginariumTheater => AppLanguage.Text("Imaginarium Theater"),
        ChallengeMode.StygianOnslaught => AppLanguage.Text("Stygian Onslaught"),
        _ => AppLanguage.Text("Spiral Abyss"),
    };

    public static string ServerRegion(GameServerRegion region) => region switch
    {
        GameServerRegion.ChinaOfficial => AppLanguage.Text("Celestia (Mainland China)"),
        GameServerRegion.ChinaBilibili => AppLanguage.Text("Irminsul (Bilibili)"),
        GameServerRegion.America => AppLanguage.Text("America"),
        GameServerRegion.Europe => AppLanguage.Text("Europe"),
        GameServerRegion.Asia => AppLanguage.Text("Asia"),
        GameServerRegion.TaiwanHongKongMacao => AppLanguage.Text("TW, HK, MO"),
        _ => AppLanguage.Text("Unknown server"),
    };

    public static string AccountLabel(GameAccount account) =>
        AppLanguage.Format($"UID {account.Uid} · Genshin Impact · {ServerRegion(account.ServerRegion)}");

    public static string ArchiveChoice(PlayerArchive archive) => archive.Name;

    public static string Timestamp(DateTimeOffset? value) => value is { } time
        ? time.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)
        : AppLanguage.Text("Unknown");

    public static string ObservedText(RecordProvenance provenance) =>
        provenance.Timestamps.ObservedAt is { } observed
            ? AppLanguage.Format($"Observed {Timestamp(observed)}")
            : AppLanguage.Text("Observation time unknown");

    public static string FetchedText(RecordProvenance provenance) =>
        provenance.Timestamps.FetchedAt is { } fetched
            ? AppLanguage.Format($"Collected {Timestamp(fetched)}")
            : AppLanguage.Text("Collection time unknown");
}

/// <summary>
/// Display projection for one item state observation. It reuses the shared
/// character/weapon card wording and keeps occurrence, observation, source and
/// completeness labels separate.
/// </summary>
public sealed record CharacterWeaponObservationView
{
    public required Guid ObservationId { get; init; }

    public ItemStateObservation? Observation { get; init; }

    public required string Title { get; init; }

    public required string Evidence { get; init; }

    public required string Detail { get; init; }

    public required string KindLabel { get; init; }

    public required string SourceText { get; init; }

    public required string OccurredText { get; init; }

    public required string ObservedText { get; init; }

    public required string FetchedText { get; init; }

    public required string CompletenessText { get; init; }

    public required string EvidenceLabel { get; init; }

    public required string AccountLabel { get; init; }

    public required string MissingFieldsNote { get; init; }

    public string DetailText => string.Join(
        Environment.NewLine,
        new[]
        {
            AccountLabel,
            OccurredText,
            ObservedText,
            FetchedText,
            CompletenessText,
            SourceText,
            EvidenceLabel,
            MissingFieldsNote,
            Detail,
        }.Where(value => !string.IsNullOrWhiteSpace(value)));
}

/// <summary>
/// Display projection for one challenge observation. Occurrence, observation,
/// fetch and completeness remain distinct; missing names keep the stable id.
/// </summary>
public sealed record ChallengeObservationView
{
    public required Guid ObservationId { get; init; }

    public required string Title { get; init; }

    public required string Evidence { get; init; }

    public required string Detail { get; init; }

    public required string ModeLabel { get; init; }

    public required string SeasonId { get; init; }

    public required string OccurredText { get; init; }

    public required string ListTimeText { get; init; }

    public required string ObservedText { get; init; }

    public required string FetchedText { get; init; }

    public required string CompletenessText { get; init; }

    public required string SourceText { get; init; }

    public required string DifficultyText { get; init; }

    public required string MedalText { get; init; }

    public required string StarsText { get; init; }

    public required string SecondsText { get; init; }

    public required string AccountLabel { get; init; }

    public IReadOnlyList<ChallengeDetailSection> DetailSections { get; init; } = [];

    public string CollectionTimeText { get; init; } = AppLanguage.Text("Collection time unknown");
    public string PeriodText { get; init; } = string.Empty;
    public int? TheaterHeraldry { get; init; }

    public string SummaryText => string.Join(
        Environment.NewLine,
        new[]
        {
            AccountLabel,
            OccurredText,
            ObservedText,
            FetchedText,
            CompletenessText,
            SourceText,
            DifficultyText,
            MedalText,
            StarsText,
            SecondsText,
            Evidence,
        }.Where(value => !string.IsNullOrWhiteSpace(value)));

    public string DetailText => string.IsNullOrWhiteSpace(Detail)
        ? SummaryText
        : SummaryText + Environment.NewLine + Detail;
}

public sealed record ChallengeDetailSection(
    string Title, IReadOnlyList<string> Lines, IReadOnlyList<ChallengeCombatDetail> Battles)
{
    public ChallengeSectionKind Kind { get; init; }
    public int? Number { get; init; }
    public int? Award { get; init; }
    public bool IsTarot { get; init; }
    public string? Run { get; init; }
    public StygianRunKind? StygianRun { get; init; }
    public string? Heading { get; init; }
    public string? TimeText { get; init; }
    public string? BlessingText { get; init; }
    public int? SplendourTotalLevel { get; init; }
    public StygianStageText? StygianText { get; init; }
    public IReadOnlyList<string> RichLines { get; init; } = [];
    public IReadOnlyList<string> DisplayLines => RichLines.Count > 0 ? RichLines : Lines;
    public IReadOnlyList<ChallengeMetric> Metrics { get; init; } = [];
    public IReadOnlyList<AbyssChamberDetail> Chambers { get; init; } = [];
    public bool IsSingleBattleFloor { get; init; }
    public IReadOnlyList<string> UpperEffects { get; init; } = [];
    public IReadOnlyList<string> LowerEffects { get; init; } = [];
    public bool HasLines => Lines.Count > 0;
    public bool HasBattles => Battles.Count > 0;
    /// <summary>Text equivalent of the desktop combat and roster panels for small screens.</summary>
    public string PlainText => string.Join(Environment.NewLine, EnumerateLines()
        .Where(value => !string.IsNullOrWhiteSpace(value)));

    private IEnumerable<string> EnumerateLines()
    {
        foreach (var line in Lines) yield return line;
        foreach (var battle in Battles)
        {
            yield return battle.Title;
            foreach (var line in battle.Lines) yield return line;
            foreach (var group in battle.Groups)
            {
                yield return group.Title;
                yield return string.Join("、", group.Portraits.Select(portrait => portrait.Label));
            }
        }
        foreach (var buff in Buffs)
        {
            yield return buff.Title;
            yield return buff.Detail;
        }
    }

    public IReadOnlyList<ChallengeBuffDetail> Buffs { get; init; } = [];
    public bool HasBuffs => Buffs.Count > 0;
    public ChallengePortrait? HeaderArtwork { get; init; }
    public bool HasHeaderArtwork => HeaderArtwork?.Icon is not null ||
        StygianDifficultyArtwork.IsBundledKey(HeaderArtwork?.ResourceKey);
}

public sealed record ChallengeCombatDetail(
    string Title, IReadOnlyList<string> Lines, IReadOnlyList<ChallengePortraitGroup> Groups)
{
    public IReadOnlyList<string> RichLines { get; init; } = [];
    public IReadOnlyList<string> DisplayLines => RichLines.Count > 0 ? RichLines : Lines;
    public bool HasTitle => !string.IsNullOrWhiteSpace(Title);
    public bool HasLines => Lines.Count > 0;
}

public sealed record ChallengePortraitGroup(string Title, IReadOnlyList<ChallengePortrait> Portraits)
{
    public bool HasTitle => !string.IsNullOrWhiteSpace(Title);
}

public sealed record ChallengeBuffDetail(string Title, string Detail, ChallengePortrait Artwork)
{
    public string? RichDetail { get; init; }
    public bool IsSplendour { get; init; }
    public int? Level { get; init; }
}

public sealed record ChallengePortrait(string Label, Uri? Icon, int? Rarity = null,
    bool IsCharacter = false, string? ResourceKey = null)
{
    public bool IsSidePortrait { get; init; }
    public bool UseRarityBackground => IsCharacter && !IsSidePortrait;
    public string? ShortName { get; init; }
    public string? LevelText { get; init; }
    public string? Badge { get; init; }
}

public static class HistoryObservationViewBuilder
{
    public static async Task<CharacterWeaponObservationView> CharacterWeaponAsync(
        ItemStateObservation observation,
        IDomainMetadataService metadata,
        string accountLabel,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(metadata);
        CharacterObservationCard card = await CharacterObservationCard
            .FromObservationAsync(observation, metadata, cancellationToken);
        var time = ChronicleTimeDisplay.From(
            new ChronicleTime(
                occurred: null,
                observation.Provenance.Timestamps.ObservedAt,
                observation.Provenance.Timestamps.FetchedAt),
            TimeZoneInfo.Local);
        int unknownLevel = observation.Entries.Count(entry => entry.Level is null);
        int unknownProgression = observation.Entries.Count(
            entry => entry.Progression is null);
        string missingFields = unknownLevel == 0 && unknownProgression == 0
            ? AppLanguage.Text("All fields covered by this snapshot are available.")
            : AppLanguage.Format($"Missing fields: {unknownLevel} without levels, {unknownProgression} without constellation or refinement.");
        return new CharacterWeaponObservationView
        {
            ObservationId = observation.ObservationId.Value,
            Observation = observation,
            Title = card.Title,
            Evidence = card.Evidence,
            Detail = card.Detail,
            KindLabel = HistoryLabels.Kind(observation.Kind),
            SourceText = AppLanguage.Format($"Source: {HistoryLabels.Origin(observation.Provenance.Origin)}"),
            OccurredText = AppLanguage.Text("In-game event time is not applicable to character and weapon snapshots."),
            ObservedText = HistoryLabels.ObservedText(observation.Provenance),
            FetchedText = HistoryLabels.FetchedText(observation.Provenance),
            CompletenessText = AppLanguage.Format($"Coverage: {HistoryLabels.Completeness(observation.CollectionCompleteness, AppLanguage.Text("this observation"))}"),
            EvidenceLabel = AppLanguage.Format($"Evidence: {card.Evidence}"),
            AccountLabel = accountLabel,
            MissingFieldsNote = missingFields,
        };
    }

    public static async Task<ChallengeObservationView> ChallengeAsync(
        ChallengeObservation observation,
        IDomainMetadataService metadata,
        string accountLabel,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(metadata);
        ChallengeScheduleMetadata? schedule = await metadata.ResolveScheduleAsync(
            observation.Mode,
            observation.SeasonId,
            cancellationToken);
        if (schedule is not null && (schedule.Mode != observation.Mode || schedule.ScheduleId != observation.SeasonId)) schedule = null;
        ChallengeObservationCard card = ChallengeObservationCard.FromObservation(
            observation,
            schedule?.Name, metadata);
        OccurrenceTime? occurred = Occurrence(observation);
        var time = ChronicleTimeDisplay.From(
            new ChronicleTime(
                occurred,
                observation.Provenance.Timestamps.ObservedAt,
                observation.Provenance.Timestamps.FetchedAt),
            TimeZoneInfo.Local);
        int stars = observation.SpiralAbyssStatistics?.TotalStars ?? observation.SpiralAbyssFloors.Sum(floor => floor.Stars);
        int? bestSeconds = null;
        if (observation.Mode == ChallengeMode.StygianOnslaught)
        {
            int[] scores = observation.Stages
                .Where(stage => stage.Score is >= 0)
                .Select(stage => stage.Score!.Value)
                .ToArray();
            if (scores.Length > 0)
            {
                bestSeconds = scores.Min();
            }
        }
        return new ChallengeObservationView
        {
            ObservationId = observation.ObservationId.Value,
            Title = card.Title,
            Evidence = card.Evidence,
            Detail = card.Detail,
            TheaterHeraldry = observation.TheaterStatistics?.Heraldry,
            CollectionTimeText = observation.Provenance.Timestamps.ObservedAt is { } collected
                ? AppLanguage.Text("Collected ") + collected.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
                : observation.Provenance.Timestamps.FetchedAt is { } fetched
                    ? AppLanguage.Text("Fetched ") + fetched.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
                    : observation.Provenance.Timestamps.ImportedAt is { } imported
                        ? AppLanguage.Text("Imported ") + imported.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : AppLanguage.Text("Collection time unknown"),
            PeriodText = AppLanguage.Format($"{(observation.PeriodStart is { } start ? start.ToString("yyyy-MM-dd HH:mm zzz") : AppLanguage.Text("Unknown start"))} – {(observation.PeriodEnd is { } end ? end.ToString("yyyy-MM-dd HH:mm zzz") : AppLanguage.Text("Unknown end"))}"),
            ModeLabel = HistoryLabels.Mode(observation.Mode),
            SeasonId = observation.SeasonId,
            DetailSections = await ChallengeObservationCard.BuildDetailSectionsAsync(
                observation, metadata, schedule, cancellationToken),
            OccurredText = occurred is null ||
                observation.Mode == ChallengeMode.StygianOnslaught
                    ? AppLanguage.Text("In-game event time unknown. Sorted by observation or collection time.")
                    : time.PrimaryText,
            ListTimeText = occurred is null || observation.Mode == ChallengeMode.StygianOnslaught
                ? time.PrimaryText + AppLanguage.Text(" · Event time unknown") : time.PrimaryText,
            ObservedText = HistoryLabels.ObservedText(observation.Provenance),
            FetchedText = HistoryLabels.FetchedText(observation.Provenance),
            CompletenessText = ChallengeSeasonCoverage.IsComplete(observation)
                ? string.Empty : AppLanguage.Text("Partial results. Progress for the full season is unverified."),
            SourceText = AppLanguage.Format($"Source: {HistoryLabels.Origin(observation.Provenance.Origin)}"),
            DifficultyText = observation.StygianStatistics is { } stygian
                ? ChallengeObservationCard.StygianDifficultySummary(stygian)
                : observation.Mode == ChallengeMode.ImaginariumTheater
                ? AppLanguage.Format($"Difficulty: {ChallengeObservationCard.TheaterDifficultyName(observation.Difficulty)}")
                : observation.Difficulty is int difficulty
                ? AppLanguage.Format($"Difficulty: {difficulty}")
                : AppLanguage.Text("Difficulty unknown"),
            MedalText = observation.TheaterStatistics?.TarotFinishedCount > 0 && observation.MedalCount is int ordinary
                ? AppLanguage.Format($"Regular act medals: {ordinary}")
                : observation.MedalCount is int medals
                ? AppLanguage.Format($"Medals: {medals}")
                : AppLanguage.Text("Medals unknown"),
            StarsText = observation.Mode == ChallengeMode.SpiralAbyss
                ? AppLanguage.Format($"Stars: {stars}")
                : AppLanguage.Text("Stars not applicable"),
            SecondsText = observation.Mode == ChallengeMode.StygianOnslaught
                ? observation.StygianStatistics is { } stygianStats
                    ? ChallengeObservationCard.StygianSecondsSummary(stygianStats)
                    : bestSeconds is int seconds
                    ? AppLanguage.Format($"Fastest local stage: {seconds} s")
                    : AppLanguage.Text("Clear time unknown")
                : AppLanguage.Text("Clear time not applicable"),
            AccountLabel = accountLabel,
        };
    }

    private static OccurrenceTime? Occurrence(ChallengeObservation observation)
    {
        if (observation.Mode == ChallengeMode.SpiralAbyss)
        {
            SpiralAbyssChamberResult? last = observation.SpiralAbyssFloors
                .SelectMany(floor => floor.Chambers)
                .Where(chamber => chamber.CompletedAt.Kind != OccurrenceTimeKind.Unknown)
                .OrderByDescending(chamber => chamber.CompletedAt.UtcEnd ??
                    chamber.CompletedAt.UtcStart)
                .FirstOrDefault();
            return last?.CompletedAt;
        }
        if (observation.Mode == ChallengeMode.ImaginariumTheater)
        {
            ChallengeStageResult? last = observation.Stages
                .Where(stage => stage.CompletedAt.Kind != OccurrenceTimeKind.Unknown)
                .OrderByDescending(stage => stage.CompletedAt.UtcEnd ??
                    stage.CompletedAt.UtcStart)
                .FirstOrDefault();
            return last?.CompletedAt;
        }
        return null;
    }
}
