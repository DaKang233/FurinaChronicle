// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Presentation.Chronicle;

namespace FurinaChronicle.Tests.Presentation;

public sealed class ChronicleTimeDisplayTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    [Fact]
    public void Instant_UsesOccurrenceBasisAndKeepsOriginalOffset()
    {
        ChronicleTimeDisplay display = ChronicleTimeDisplay.From(
            new ChronicleTime(
                OccurrenceTime.At(
                    new DateTimeOffset(2026, 1, 1, 0, 0, 5, TimeSpan.FromHours(8)),
                    TimePrecision.Second),
                observedAt: null,
                fetchedAt: null),
            Utc);

        Assert.Equal("Occurred 2025-12-31 16:00:05", display.PrimaryText);
        Assert.Equal("Event", display.BasisText);
        Assert.Equal("Second precision", display.PrecisionText);
        Assert.Equal("Original offset UTC+08:00", display.OriginalOffsetText);
        Assert.Contains("Sorted by Event time", display.DetailText);
        Assert.False(display.IsUndated);
        Assert.Equal(ChronicleSortBasis.Occurred, display.SortBasis);
    }

    [Fact]
    public void ObservationOnly_IsNeverPresentedAsAnOccurrence()
    {
        var observed =
            new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.FromHours(8));
        ChronicleTimeDisplay display = ChronicleTimeDisplay.From(
            new ChronicleTime(occurred: null, observed, fetchedAt: null),
            Utc);

        Assert.Equal("Observed 2026-01-01 04:00:00", display.PrimaryText);
        Assert.DoesNotContain("Occurred", display.PrimaryText);
        Assert.Contains("no confirmed event time", display.SecondaryText);
        Assert.Equal("Observation", display.BasisText);
        Assert.Equal(ChronicleSortBasis.Observed, display.SortBasis);
    }

    [Fact]
    public void FetchOnly_IsLabelledAsCollectionTime()
    {
        var fetched =
            new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.FromHours(8));
        ChronicleTimeDisplay display = ChronicleTimeDisplay.From(
            new ChronicleTime(occurred: null, observedAt: null, fetched),
            Utc);

        Assert.Equal("Collected 2026-01-01 04:00:00", display.PrimaryText);
        Assert.DoesNotContain("Occurred", display.PrimaryText);
        Assert.DoesNotContain("Observed", display.PrimaryText);
        Assert.Equal("Collection", display.BasisText);
        Assert.Equal(ChronicleSortBasis.Fetched, display.SortBasis);
    }

    [Fact]
    public void Undated_IsExplicitAndNeverSubstitutesAnotherTimestamp()
    {
        ChronicleTimeDisplay display = ChronicleTimeDisplay.From(
            new ChronicleTime(occurred: null, observedAt: null, fetchedAt: null),
            Utc);

        Assert.Equal("Time unavailable", display.PrimaryText);
        Assert.True(display.IsUndated);
        Assert.Null(display.SortAtUtc);
        Assert.Contains("no event, observation, or collection time", display.SecondaryText);
        Assert.Equal(ChronicleSortBasis.Unknown, display.SortBasis);
    }

    [Fact]
    public void Interval_KeepsDayPrecision()
    {
        OccurrenceTime interval = OccurrenceTime.ForInterval(
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(8)),
            new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.FromHours(8)),
            TimePrecision.Day);
        ChronicleTimeDisplay display = ChronicleTimeDisplay.From(
            new ChronicleTime(interval, null, null),
            Utc);

        Assert.Equal(
            "Occurred from 2025-12-31 to 2026-01-01",
            display.PrimaryText);
        Assert.Equal("Day precision", display.PrecisionText);
        Assert.Equal("Event", display.BasisText);
    }

    [Fact]
    public void UncertainInterval_StatesTheRangeExplicitly()
    {
        OccurrenceTime uncertain = OccurrenceTime.Within(
            new DateTimeOffset(2026, 1, 1, 0, 0, 5, TimeSpan.FromHours(8)),
            new DateTimeOffset(2026, 1, 1, 0, 0, 10, TimeSpan.FromHours(8)),
            TimePrecision.Second);
        ChronicleTimeDisplay display = ChronicleTimeDisplay.From(
            new ChronicleTime(uncertain, null, null),
            Utc);

        Assert.Contains("(approximate)", display.PrimaryText);
        Assert.Contains("somewhere within this range", display.SecondaryText);
    }

    [Fact]
    public void OccurrenceWithObservation_KeepsBothSemantics()
    {
        var occurred =
            new DateTimeOffset(2026, 1, 1, 0, 0, 5, TimeSpan.FromHours(8));
        var observed =
            new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.FromHours(8));
        ChronicleTimeDisplay display = ChronicleTimeDisplay.From(
            new ChronicleTime(
                OccurrenceTime.At(occurred, TimePrecision.Second),
                observed,
                observed.AddMinutes(1)),
            Utc);

        Assert.StartsWith("Occurred", display.PrimaryText, StringComparison.Ordinal);
        Assert.Contains("Observed", display.DetailText, StringComparison.Ordinal);
        Assert.Contains("Collected", display.DetailText, StringComparison.Ordinal);
    }

    [Fact]
    public void WeekRange_UsesWeekPrecisionWording()
    {
        OccurrenceTime week = ManualAcquisitionTime.ForWeek(
            new DateOnly(2026, 1, 7),
            TimeSpan.FromHours(8));
        ChronicleTimeDisplay display = ChronicleTimeDisplay.From(
            new ChronicleTime(week, null, null),
            Utc);

        Assert.Equal("Week precision", display.PrecisionText);
        Assert.Contains(" to ", display.PrimaryText, StringComparison.Ordinal);
        Assert.Contains("Original offset UTC+08:00", display.DetailText);
    }
}
