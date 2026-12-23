// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Core.Records;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Chronicle;

/// <summary>
/// Renders Chronicle time semantics without substituting one basis for another.
/// An entry with only an observation or fetch time is never shown as an exact
/// occurrence time, and the original offset is always preserved in detail text.
/// </summary>
public sealed record ChronicleTimeDisplay
{
    private ChronicleTimeDisplay(
        string primaryText,
        string secondaryText,
        string basisText,
        string precisionText,
        string? originalOffsetText,
        string sortBasisText,
        bool isUndated,
        DateTimeOffset? sortAtUtc,
        DateTimeOffset? localSortAt,
        ChronicleSortBasis sortBasis,
        TimePrecision? precision)
    {
        PrimaryText = primaryText;
        SecondaryText = secondaryText;
        BasisText = basisText;
        PrecisionText = precisionText;
        OriginalOffsetText = originalOffsetText;
        SortBasisText = sortBasisText;
        IsUndated = isUndated;
        SortAtUtc = sortAtUtc;
        LocalSortAt = localSortAt;
        SortBasis = sortBasis;
        Precision = precision;
    }

    public string PrimaryText { get; }

    public string SecondaryText { get; }

    public string BasisText { get; }

    public string PrecisionText { get; }

    public string? OriginalOffsetText { get; }

    public string SortBasisText { get; }

    public bool IsUndated { get; }

    public DateTimeOffset? SortAtUtc { get; }

    /// <summary>Sort anchor converted to the configured display zone.</summary>
    public DateTimeOffset? LocalSortAt { get; }

    public ChronicleSortBasis SortBasis { get; }

    public TimePrecision? Precision { get; }

    public string DetailText => string.Join(
        " · ",
        new[] { PrecisionText, OriginalOffsetText, SortBasisText, SecondaryText }
            .Where(value => !string.IsNullOrWhiteSpace(value)));

    public IReadOnlyList<string> Lines =>
        string.IsNullOrWhiteSpace(SecondaryText)
            ? [PrimaryText]
            : [PrimaryText, SecondaryText];

    public static ChronicleTimeDisplay From(
        ChronicleTime time,
        TimeZoneInfo? displayTimeZone = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        TimeZoneInfo zone = displayTimeZone ?? TimeZoneInfo.Local;
        DateTimeOffset? localSort = time.SortAtUtc is { } anchor
            ? TimeZoneInfo.ConvertTime(anchor, zone)
            : null;

        if (time.Occurred is { } occurred)
        {
            return FromOccurrence(time, occurred, zone, localSort);
        }

        if (time.ObservedAt is { } observed)
        {
            string observedText = Format(observed, null, zone);
            string secondary = AppLanguage.Text("This entry has no confirmed event time. The observation time is shown.");
            if (time.FetchedAt is { } fetched)
            {
                secondary += AppLanguage.Format($" Collected {Format(fetched, null, zone)}.");
            }
            return new ChronicleTimeDisplay(
                AppLanguage.Format($"Observed {observedText}"),
                secondary,
                AppLanguage.Text("Observation"),
                AppLanguage.Text("Event precision is not applicable to observation times"),
                OffsetText(observed.Offset),
                AppLanguage.Format($"Sorted by {ChronicleDisplayText.SortBasis(time.SortBasis)}"),
                isUndated: false,
                time.SortAtUtc,
                localSort,
                time.SortBasis,
                precision: null);
        }

        if (time.FetchedAt is { } fetchOnly)
        {
            return new ChronicleTimeDisplay(
                AppLanguage.Format($"Collected {Format(fetchOnly, null, zone)}"),
                AppLanguage.Text("This entry has no event or observation time. The collection time is shown."),
                AppLanguage.Text("Collection"),
                AppLanguage.Text("Event precision is not applicable to collection times"),
                OffsetText(fetchOnly.Offset),
                AppLanguage.Format($"Sorted by {ChronicleDisplayText.SortBasis(time.SortBasis)}"),
                isUndated: false,
                time.SortAtUtc,
                localSort,
                time.SortBasis,
                precision: null);
        }

        return new ChronicleTimeDisplay(
            AppLanguage.Text("Time unavailable"),
            AppLanguage.Text("This entry has no event, observation, or collection time."),
            AppLanguage.Text("Unknown"),
            AppLanguage.Text("Unknown precision"),
            originalOffsetText: null,
            AppLanguage.Text("No time for sorting"),
            isUndated: true,
            sortAtUtc: null,
            localSortAt: null,
            ChronicleSortBasis.Unknown,
            precision: null);
    }

    private static ChronicleTimeDisplay FromOccurrence(
        ChronicleTime time,
        OccurrenceTime occurred,
        TimeZoneInfo zone,
        DateTimeOffset? localSort)
    {
        TimePrecision? precision = occurred.Precision;
        string precisionText = PrecisionTextValue(precision);
        string observedNote = time.ObservedAt is { } observed
            ? AppLanguage.Format($" Observed {Format(observed, null, zone)}.")
            : string.Empty;
        string fetchedNote = time.FetchedAt is { } fetched
            ? AppLanguage.Format($" Collected {Format(fetched, null, zone)}.")
            : string.Empty;
        string extra = observedNote + fetchedNote;

        if (occurred.Kind == OccurrenceTimeKind.Instant)
        {
            DateTimeOffset start = occurred.Start!.Value;
            return new ChronicleTimeDisplay(
                AppLanguage.Format($"Occurred {Format(start, precision, zone)}"),
                AppLanguage.Text("The event occurred at this time.") + extra,
                AppLanguage.Text("Event"),
                precisionText,
                OffsetText(start.Offset),
                AppLanguage.Format($"Sorted by {ChronicleDisplayText.SortBasis(time.SortBasis)}"),
                isUndated: false,
                time.SortAtUtc,
                localSort,
                time.SortBasis,
                precision);
        }

        DateTimeOffset rangeStart = occurred.Start!.Value;
        DateTimeOffset rangeEnd = occurred.End!.Value;
        string offsetText = rangeStart.Offset == rangeEnd.Offset
            ? OffsetText(rangeStart.Offset)
            : $"{OffsetText(rangeStart.Offset)} / {OffsetText(rangeEnd.Offset)}";
        if (occurred.Kind == OccurrenceTimeKind.UncertainInterval)
        {
            return new ChronicleTimeDisplay(
                AppLanguage.Format($"Occurred between {Format(rangeStart, precision, zone)} and {Format(rangeEnd, precision, zone)} (approximate)"),
                AppLanguage.Text("The event occurred somewhere within this range.") + extra,
                AppLanguage.Text("Event"),
                precisionText,
                offsetText,
                AppLanguage.Format($"Sorted by {ChronicleDisplayText.SortBasis(time.SortBasis)}"),
                isUndated: false,
                time.SortAtUtc,
                localSort,
                time.SortBasis,
                precision);
        }

        return new ChronicleTimeDisplay(
            AppLanguage.Format($"Occurred from {Format(rangeStart, precision, zone)} to {Format(rangeEnd, precision, zone)}"),
            AppLanguage.Text("This is the confirmed interval for the event.") + extra,
            AppLanguage.Text("Event"),
            precisionText,
            offsetText,
            AppLanguage.Format($"Sorted by {ChronicleDisplayText.SortBasis(time.SortBasis)}"),
            isUndated: false,
            time.SortAtUtc,
            localSort,
            time.SortBasis,
            precision);
    }

    private static string Format(
        DateTimeOffset value,
        TimePrecision? precision,
        TimeZoneInfo zone)
    {
        DateTimeOffset local = TimeZoneInfo.ConvertTime(value, zone);
        string format = precision switch
        {
            TimePrecision.Second => "yyyy-MM-dd HH:mm:ss",
            TimePrecision.Minute => "yyyy-MM-dd HH:mm",
            TimePrecision.Hour => "yyyy-MM-dd HH:00",
            TimePrecision.Day => "yyyy-MM-dd",
            TimePrecision.Week => "yyyy-MM-dd",
            _ => "yyyy-MM-dd HH:mm:ss",
        };
        return local.ToString(format, CultureInfo.InvariantCulture);
    }

    private static string PrecisionTextValue(TimePrecision? precision) =>
        precision switch
        {
            TimePrecision.Second => AppLanguage.Text("Second precision"),
            TimePrecision.Minute => AppLanguage.Text("Minute precision"),
            TimePrecision.Hour => AppLanguage.Text("Hour precision"),
            TimePrecision.Day => AppLanguage.Text("Day precision"),
            TimePrecision.Week => AppLanguage.Text("Week precision"),
            _ => AppLanguage.Text("Unknown precision"),
        };

    private static string OffsetText(TimeSpan offset)
    {
        string sign = offset < TimeSpan.Zero ? "-" : "+";
        TimeSpan magnitude = offset.Duration();
        return AppLanguage.Format($"Original offset UTC{sign}{magnitude.Hours:D2}:{magnitude.Minutes:D2}");
    }
}
