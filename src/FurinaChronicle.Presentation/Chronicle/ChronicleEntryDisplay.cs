// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Chronicle;

/// <summary>
/// Platform-independent display projection of one Chronicle entry. It keeps
/// time basis, provenance and evidence separate so a host can
/// render them as distinct labels instead of collapsing them into one date.
/// </summary>
public sealed record ChronicleEntryDisplay
{
    public required string EntryId { get; init; }

    public required string Title { get; init; }

    public ChronicleCard Card { get; init; } = new();

    public required ChronicleTimeDisplay Time { get; init; }

    public required string AccountText { get; init; }

    public required string SourceText { get; init; }

    public string? AnnotationText { get; init; }

    public required string EvidenceText { get; init; }

    public string? EvidenceScopeText { get; init; }

    public string? PityText { get; init; }

    private string? LocalIntervalNote { get; init; }

    public string? MilestoneText { get; init; }

    public string? ItemText { get; init; }

    public required string DomainText { get; init; }

    public required string KindText { get; init; }

    public required string ImportanceText { get; init; }

    public string? CoverageNoticeText { get; init; }

    public bool IsUndated => Time.IsUndated;

    public DateTimeOffset? SortAtUtc => Time.SortAtUtc;

    public string MonthKey => Time.IsUndated
        ? "undated"
        : Time.LocalSortAt?.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture) ??
          "undated";

    public string MonthHeading => Time.IsUndated
        ? AppLanguage.Text("Time unavailable")
        : Time.LocalSortAt is { } local
            ? local.ToString("Y", AppLanguage.Culture)
            : AppLanguage.Text("Time unavailable");

    public string SummaryLine => string.Join(
        " · ",
        new[] { AccountText, EvidenceText }
            .Where(value => !string.IsNullOrWhiteSpace(value)));

    public IReadOnlyList<string> Details => new[]
        {
            Time.DetailText,
            AccountText,
            SourceText,
            AnnotationText,
            EvidenceText,
            EvidenceScopeText,
            PityText,
            LocalIntervalNote,
            MilestoneText,
            CoverageNoticeText,
        }
        .Where(value => !string.IsNullOrWhiteSpace(value))
        .Select(value => value!)
        .Concat(Card.DescribeStatistics())
        .ToArray();

    public string DetailsText => string.Join("\n", Details.Prepend(Time.PrimaryText));

    public static ChronicleEntryDisplay FromEntry(
        ChronicleEntry entry,
        ChronicleDisplayContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ChronicleDisplayContext effective = context ?? ChronicleDisplayContext.Empty;
        string? itemName = effective.ResolveItemName(entry);
        var time = ChronicleTimeDisplay.From(entry.Time, effective.DisplayTimeZone);
        string? evidenceScope = ChronicleEvidenceDisplay.DescribeScope(entry.Evidence.Scope);
        return new ChronicleEntryDisplay
        {
            EntryId = entry.EntryId.Value,
            Title = ChronicleDisplayText.Title(entry, effective),
            Time = time,
            Card = ChronicleCard.From(entry, effective, time.PrimaryText),
            AccountText = AppLanguage.Format($"Account: {effective.AccountLabel(entry.GameAccountId)}"),
            SourceText = AppLanguage.Format($"Source: {ChronicleDisplayText.Origin(entry.BaseOrigin)}"),
            AnnotationText = entry.AnnotationOrigin == entry.BaseOrigin
                ? null
                : AppLanguage.Format($"Annotation source: {ChronicleDisplayText.Origin(entry.AnnotationOrigin)}"),
            EvidenceText = AppLanguage.Format($"Evidence: {ChronicleEvidenceDisplay.DescribeReason(entry.Evidence.ReasonKey)}"),
            EvidenceScopeText = evidenceScope is null ? null : AppLanguage.Format($"Evidence scope: {evidenceScope}"),
            PityText = Pity(entry),
            LocalIntervalNote = entry.ExactPity is null && entry.LocalRecordedPulls is not null
                ? AppLanguage.Text("The count starts with the first saved pull in each banner group and resets after every recorded 5-star.")
                : null,
            MilestoneText = ChronicleDisplayText.Milestone(entry.Milestone),
            ItemText = itemName,
            DomainText = AppLanguage.Format($"Category: {ChronicleDisplayText.Domain(entry.Domain)}"),
            KindText = AppLanguage.Format($"Type: {ChronicleDisplayText.EntryKind(entry.Kind)}"),
            ImportanceText = AppLanguage.Format($"Importance: {ChronicleDisplayText.Importance(entry.Importance)}"),
            CoverageNoticeText = CoverageNotice(entry),
        };
    }

    private static string? Pity(ChronicleEntry entry)
    {
        if (entry.ExactPity is int exact)
        {
            if (exact == 1) return AppLanguage.Text("1 pull since the previous 5-star, including this pull");
            return AppLanguage.Format($"Pity: {exact} pulls since the previous 5-star, including this pull");
        }
        if (entry.LocalRecordedPulls is int local)
        {
            if (local == 1) return AppLanguage.Text("Local interval · 1 pull");
            return AppLanguage.Format($"Local interval · {local} pulls");
        }
        return null;
    }

    private static string? CoverageNotice(ChronicleEntry entry) => entry.Kind switch
    {
        ChronicleEntryKind.GachaAcquisition =>
            AppLanguage.Text("This entry comes from local gacha records. Event rewards, mail, shop purchases, and other sources are excluded."),
        ChronicleEntryKind.ManualAcquisition =>
            AppLanguage.Text("This acquisition was entered manually."),
        ChronicleEntryKind.ChallengeObservation =>
            AppLanguage.Text("This challenge entry represents a saved snapshot."),
        ChronicleEntryKind.ChallengeCompleted =>
            AppLanguage.Text("Completion is derived from the local challenge snapshot."),
        ChronicleEntryKind.StateObservation or ChronicleEntryKind.StateChange =>
            AppLanguage.Text("This entry represents a local character or weapon snapshot."),
        ChronicleEntryKind.AchievementUnlocked =>
            AppLanguage.Text("This entry uses the versioned catalog of major achievements."),
        _ => null,
    };
}
