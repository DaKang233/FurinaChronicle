// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Chronicle;

/// <summary>
/// Stable keys emitted by the current Chronicle contributors. Display code must
/// map these keys to user-facing text; the key itself is never shown to the
/// user, including when a key is unknown.
/// </summary>
public static class ChronicleKeyCatalog
{
    public const string GachaAcquisitionTitle = "chronicle.gacha.acquisition";
    public const string ManualAcquisitionTitle = "chronicle.manual.acquisition";
    public const string ChallengeObservationTitle = "chronicle.challenge.observation";
    public const string ChallengeCompletedTitle = "chronicle.challenge.completed";
    public const string InventoryObservationTitle = "chronicle.inventory.observation";
    public const string InventoryStateChangeTitle = "chronicle.inventory.state-change";
    public const string AchievementUnlockedTitle = "chronicle.achievement.unlocked";

    public const string FirstAcquisitionMilestone = "first-acquisition";
    public const string LocalFirstRecordMilestone = "local-first-record";
    public const string SeventhAcquisitionMilestone = "seventh-acquisition";
    public const string LocalSeventhRecordMilestone = "local-seventh-record";
    public const string ChallengeCompletedMilestone = "challenge-completed";
    public const string ImportantAchievementMilestone = "important-achievement";

    private static readonly HashSet<string> TitleKeys =
        new(StringComparer.Ordinal)
        {
            GachaAcquisitionTitle,
            ManualAcquisitionTitle,
            ChallengeObservationTitle,
            ChallengeCompletedTitle,
            InventoryObservationTitle,
            InventoryStateChangeTitle,
            AchievementUnlockedTitle,
        };

    private static readonly HashSet<string> MilestoneKeys =
        new(StringComparer.Ordinal)
        {
            FirstAcquisitionMilestone,
            LocalFirstRecordMilestone,
            SeventhAcquisitionMilestone,
            LocalSeventhRecordMilestone,
            ChallengeCompletedMilestone,
            ImportantAchievementMilestone,
        };

    public static IReadOnlyCollection<string> KnownTitleKeys => TitleKeys;

    public static IReadOnlyCollection<string> KnownMilestoneKeys => MilestoneKeys;

    public static bool IsKnownTitleKey(string? key) =>
        key is not null && TitleKeys.Contains(key);

    public static bool IsKnownMilestoneKey(string? key) =>
        key is not null && MilestoneKeys.Contains(key);
}

/// <summary>
/// Localized display wording shared by the MAUI and WinUI Chronicle pages.
/// </summary>
public static class ChronicleDisplayText
{
    public static string Title(ChronicleEntry entry, ChronicleDisplayContext context)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(context);

        if (entry.Challenge is { } challenge) return ChronicleCard.Title(challenge);

        string? milestone = Milestone(entry.Milestone);
        string title = entry.TitleKey switch
        {
            ChronicleKeyCatalog.GachaAcquisitionTitle =>
                Acquisition(entry, context, milestone),
            ChronicleKeyCatalog.ManualAcquisitionTitle =>
                ManualAcquisition(entry, context, milestone),
            ChronicleKeyCatalog.ChallengeObservationTitle =>
                Observation(entry),
            ChronicleKeyCatalog.ChallengeCompletedTitle => Completed(entry),
            ChronicleKeyCatalog.InventoryObservationTitle => InventoryObservation(entry),
            ChronicleKeyCatalog.InventoryStateChangeTitle =>
                InventoryStateChange(entry, context),
            ChronicleKeyCatalog.AchievementUnlockedTitle => Achievement(entry, context),
            _ => UnknownTitle(entry),
        };
        return title;
    }

    private static string Acquisition(
        ChronicleEntry entry,
        ChronicleDisplayContext context,
        string? milestone)
    {
        string item = ItemLabel(entry, context);
        string type = IsWeaponEntry(entry) ? AppLanguage.Text("Weapon") :
            entry.Timelines.HasFlag(ChronicleTimeline.Character) ? AppLanguage.Text("Character") : AppLanguage.Text("Item");
        string rarity = entry.RankType switch
        {
            5 => AppLanguage.Text("5-star"), 4 => AppLanguage.Text("4-star"), 3 => AppLanguage.Text("3-star"),
            int rank => AppLanguage.Format($"{rank}-star"), _ => "",
        };
        return AppendMilestone(AppLanguage.Format($"Acquired {rarity} {type}: {item}"), milestone);
    }

    private static string ItemLabel(ChronicleEntry entry, ChronicleDisplayContext context) =>
        context.ResolveItemName(entry) ?? (entry.ItemId is { Length: > 0 } id ? AppLanguage.Format($"ID {id}") : AppLanguage.Text("Name not recorded"));

    private static string ManualAcquisition(
        ChronicleEntry entry,
        ChronicleDisplayContext context,
        string? milestone)
    {
        string item = ItemLabel(entry, context);
        string sentence = IsWeaponEntry(entry)
            ? AppLanguage.Format($"Manually recorded weapon acquisition · {item}")
            : AppLanguage.Format($"Manually recorded character acquisition · {item}");
        return AppendMilestone(sentence, milestone);
    }

    private static string Observation(ChronicleEntry entry) =>
        AppLanguage.Format($"{ChallengeMode(entry)} · Season {SeasonId(entry)} · Challenge snapshot");

    private static string Completed(ChronicleEntry entry) =>
        AppLanguage.Format($"Completed {ChallengeMode(entry)} · Season {SeasonId(entry)}");

    private static string InventoryObservation(ChronicleEntry entry)
    {
        string kind = InventoryKind(entry) switch
        {
            InventoryItemKind.Character => AppLanguage.Text("Character"),
            InventoryItemKind.Weapon => AppLanguage.Text("Weapon"),
            _ => AppLanguage.Text("Character or weapon"),
        };
        string count = entry.SummaryArguments.TryGetValue("entry_count", out string? value) &&
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                ? AppLanguage.Format($" · {parsed} entries")
                : string.Empty;
        return AppLanguage.Format($"{kind} snapshot{count}");
    }

    private static string InventoryStateChange(
        ChronicleEntry entry,
        ChronicleDisplayContext context)
    {
        string kind = InventoryKind(entry) switch
        {
            InventoryItemKind.Character => AppLanguage.Text("Character"),
            InventoryItemKind.Weapon => AppLanguage.Text("Weapon"),
            _ => AppLanguage.Text("Character or weapon"),
        };
        string change = entry.SummaryArguments.TryGetValue("change", out string? value)
            ? value switch
            {
                "added" => AppLanguage.Text("Added"),
                "removed" => AppLanguage.Text("Removed"),
                "changed" => AppLanguage.Text("Fields changed"),
                _ => AppLanguage.Text("State changed"),
            }
            : AppLanguage.Text("State changed");
        string? item = context.ResolveItemName(entry);
        return item is null
            ? AppLanguage.Format($"{kind} update · {change}")
            : AppLanguage.Format($"{kind} update · {change} · {item}");
    }

    private static string Achievement(ChronicleEntry entry, ChronicleDisplayContext context)
    {
        entry.SummaryArguments.TryGetValue("achievement_id", out string? id);
        entry.SummaryArguments.TryGetValue("achievement_name", out string? name);
        if (int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out int achievementId) &&
            context.Achievements?.Resolve(achievementId) is { IsKnown: true } definition)
            name = AchievementRow.DisplayName(definition);
        if (!string.IsNullOrWhiteSpace(name)) return AppLanguage.Format($"Achievement unlocked: {name}");
        string sentence = AppLanguage.Text("Major achievement unlocked");
        if (!string.IsNullOrWhiteSpace(id))
        {
            sentence += AppLanguage.Format($" · ID {id.Trim()}");
        }
        return sentence;
    }

    private static string UnknownTitle(ChronicleEntry entry)
    {
        return Enum.IsDefined(entry.Kind)
            ? AppLanguage.Format($"{EntryKind(entry.Kind)} · Unrecognized timeline description")
            : AppLanguage.Text("Unrecognized timeline entry");
    }

    private static string AppendMilestone(string sentence, string? milestone) =>
        milestone is null ? sentence : AppLanguage.Format($"{sentence} ({milestone})");

    public static string? Milestone(string? milestoneKey) => milestoneKey switch
    {
        null or "" => null,
        ChronicleKeyCatalog.FirstAcquisitionMilestone => AppLanguage.Text("First acquisition"),
        ChronicleKeyCatalog.LocalFirstRecordMilestone => AppLanguage.Text("First local record"),
        ChronicleKeyCatalog.SeventhAcquisitionMilestone => AppLanguage.Text("Seventh acquisition (C6)"),
        ChronicleKeyCatalog.LocalSeventhRecordMilestone => AppLanguage.Text("Seventh local record (C6)"),
        ChronicleKeyCatalog.ChallengeCompletedMilestone => AppLanguage.Text("Completion"),
        ChronicleKeyCatalog.ImportantAchievementMilestone => AppLanguage.Text("Major achievement"),
        _ => null,
    };

    public static string Origin(DataOrigin origin) => DataOriginLabels.Format(origin);

    public static string Importance(ChronicleImportance importance) => importance switch
    {
        ChronicleImportance.Minor => AppLanguage.Text("Minor"),
        ChronicleImportance.Normal => AppLanguage.Text("Normal"),
        ChronicleImportance.Major => AppLanguage.Text("Major"),
        ChronicleImportance.Critical => AppLanguage.Text("Critical"),
        _ => AppLanguage.Text("Unknown"),
    };

    public static string Domain(ChronicleDomain domain) => domain switch
    {
        ChronicleDomain.Gacha => AppLanguage.Text("Gacha"),
        ChronicleDomain.Acquisition => AppLanguage.Text("Acquisition"),
        ChronicleDomain.Inventory => AppLanguage.Text("Characters & Weapons"),
        ChronicleDomain.Challenge => AppLanguage.Text("Challenge"),
        ChronicleDomain.Achievement => AppLanguage.Text("Achievement"),
        _ => AppLanguage.Text("Unknown category"),
    };

    public static string EntryKind(ChronicleEntryKind kind) => kind switch
    {
        ChronicleEntryKind.GachaAcquisition => AppLanguage.Text("Gacha acquisition"),
        ChronicleEntryKind.ManualAcquisition => AppLanguage.Text("Manual acquisition"),
        ChronicleEntryKind.StateObservation => AppLanguage.Text("State snapshot"),
        ChronicleEntryKind.StateChange => AppLanguage.Text("State changed"),
        ChronicleEntryKind.ChallengeObservation => AppLanguage.Text("Challenge snapshot"),
        ChronicleEntryKind.ChallengeCompleted => AppLanguage.Text("Challenge completion"),
        ChronicleEntryKind.AchievementUnlocked => AppLanguage.Text("Achievement unlocked"),
        _ => AppLanguage.Text("Unknown"),
    };

    public static string Timeline(ChronicleTimeline timeline) => timeline switch
    {
        ChronicleTimeline.Main => AppLanguage.Text("Main timeline"),
        ChronicleTimeline.Character => AppLanguage.Text("Character timeline"),
        ChronicleTimeline.Weapon => AppLanguage.Text("Weapon timeline"),
        ChronicleTimeline.Challenge => AppLanguage.Text("Challenge timeline"),
        ChronicleTimeline.None => AppLanguage.Text("No timeline"),
        _ => AppLanguage.Text("Unknown timeline"),
    };

    public static string Granularity(ChronicleGranularity granularity) => granularity switch
    {
        ChronicleGranularity.Default => AppLanguage.Text("Default"),
        ChronicleGranularity.Detailed => AppLanguage.Text("Detailed"),
        _ => AppLanguage.Text("Unknown"),
    };

    public static string SortBasis(ChronicleSortBasis basis) => basis switch
    {
        ChronicleSortBasis.Occurred => AppLanguage.Text("Event time"),
        ChronicleSortBasis.Observed => AppLanguage.Text("Observation time"),
        ChronicleSortBasis.Fetched => AppLanguage.Text("Collection time"),
        ChronicleSortBasis.Unknown => AppLanguage.Text("No time for sorting"),
        _ => AppLanguage.Text("No time for sorting"),
    };

    public static string ChallengeMode(string? mode) => mode switch
    {
        "SpiralAbyss" => AppLanguage.Text("Spiral Abyss"),
        "ImaginariumTheater" => AppLanguage.Text("Imaginarium Theater"),
        "StygianOnslaught" => AppLanguage.Text("Stygian Onslaught"),
        null or "" => AppLanguage.Text("Unknown challenge mode"),
        _ => AppLanguage.Text("Unknown challenge mode"),
    };

    private static string ChallengeMode(ChronicleEntry entry) =>
        entry.SummaryArguments.TryGetValue("mode", out string? mode)
            ? ChallengeMode(mode)
            : AppLanguage.Text("Unknown challenge mode");

    private static string SeasonId(ChronicleEntry entry) =>
        entry.SummaryArguments.TryGetValue("season_id", out string? season) &&
        !string.IsNullOrWhiteSpace(season)
            ? season.Trim()
            : AppLanguage.Text("Unknown season");

    internal static InventoryItemKind? InventoryKind(ChronicleEntry entry)
    {
        if (entry.SummaryArguments.TryGetValue("item_kind", out string? kind))
        {
            return kind switch
            {
                "Character" => InventoryItemKind.Character,
                "Weapon" => InventoryItemKind.Weapon,
                _ => null,
            };
        }
        if (entry.SummaryArguments.TryGetValue("item_key", out string? key) &&
            ChronicleItemKey.TryParse(key, out InventoryItemKind parsed, out _))
        {
            return parsed;
        }
        bool weapon = (entry.Timelines & ChronicleTimeline.Weapon) != 0 &&
            (entry.Timelines & ChronicleTimeline.Character) == 0;
        return weapon ? InventoryItemKind.Weapon : null;
    }

    private static bool IsWeaponEntry(ChronicleEntry entry) =>
        (entry.Timelines & ChronicleTimeline.Character) == 0 &&
        (entry.Timelines & ChronicleTimeline.Weapon) != 0;
}

/// <summary>
/// Display wording for page/load state. Kept out of the state machine so the
/// same state can be tested without UI and reused on another host.
/// </summary>
public static class ChronicleStatusText
{
    public static string DescribeLoadState(ChronicleLoadState state, int loadedCount) =>
        state switch
        {
            ChronicleLoadState.Idle => AppLanguage.Text("Timeline has not loaded yet."),
            ChronicleLoadState.LoadingFirstPage => AppLanguage.Text("Loading timeline…"),
            ChronicleLoadState.LoadingMore => AppLanguage.Text("Loading earlier entries…"),
            ChronicleLoadState.Loaded when loadedCount == 1 => AppLanguage.Text("Loaded 1 timeline entry."),
            ChronicleLoadState.Loaded => AppLanguage.Format($"Loaded {loadedCount} timeline entries."),
            ChronicleLoadState.Empty => AppLanguage.Text("No timeline entries match the current selection."),
            ChronicleLoadState.Error => AppLanguage.Text("Couldn't load the timeline."),
            _ => AppLanguage.Text("Timeline has not loaded yet."),
        };

    public static string DescribeStale(ChronicleStaleReason reason) => reason switch
    {
        ChronicleStaleReason.None => string.Empty,
        ChronicleStaleReason.CursorInvalidated =>
            AppLanguage.Text("Timeline records changed. Reload to continue."),
        ChronicleStaleReason.CursorExpired =>
            AppLanguage.Text("This timeline snapshot expired. Reload to see the latest entries."),
        ChronicleStaleReason.CursorInvalid =>
            AppLanguage.Text("Pagination has expired or the filters have changed. Reload to continue."),
        ChronicleStaleReason.CursorVersionMismatch =>
            AppLanguage.Text("The pagination version is unsupported. Reload to continue."),
        ChronicleStaleReason.GenerationChanged =>
            AppLanguage.Text("A new timeline snapshot is available. Reload to continue."),
        _ => string.Empty,
    };
}

public enum ChronicleEmptyReason
{
    None = 0,
    NoArchive = 1,
    NoAccount = 2,
    NoData = 3,
    FilteredOut = 4,
}

public static class ChronicleEmptyStateText
{
    public static string Describe(ChronicleEmptyReason reason) => reason switch
    {
        ChronicleEmptyReason.NoArchive =>
            AppLanguage.Text("Create a local archive in Archives & Accounts."),
        ChronicleEmptyReason.NoAccount =>
            AppLanguage.Text("Add a game account in Archives & Accounts."),
        ChronicleEmptyReason.NoData =>
            AppLanguage.Text("Import or refresh gacha, character, weapon, challenge, or achievement records to populate the timeline."),
        ChronicleEmptyReason.FilteredOut =>
            AppLanguage.Text("No timeline entries match. Try adjusting the date range, timeline, or rarity filters."),
        _ => AppLanguage.Text("No timeline entries match the current selection."),
    };
}
