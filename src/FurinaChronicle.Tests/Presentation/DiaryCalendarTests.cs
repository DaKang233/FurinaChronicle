// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.TravelersDiary;

namespace FurinaChronicle.Tests.Presentation;

public sealed class DiaryCalendarTests
{
    private static DiaryMonth Month(int month, DateOnly asOf, params DiaryEntry[] entries)
    {
        long primogems = entries.Where(e => e.Currency == DiaryCurrency.Primogems).Sum(e => e.Amount);
        long mora = entries.Where(e => e.Currency == DiaryCurrency.Mora).Sum(e => e.Amount);
        return new(asOf.Year, month, asOf, new(primogems, mora),
            new(50, 90000), new(30, 20000), new(20, 70000), 0, 0, 0,
            primogems == 0 ? [] : [new(1, "活动", primogems, 100)], entries,
            new DateTimeOffset(asOf.ToDateTime(new TimeOnly(20, 0)), TimeSpan.FromHours(-7)));
    }

    [Fact]
    public void LeapDayAndMidnightUseProviderDateAndKeepEqualRewardsInSeparateCurrencies()
    {
        var midnight = new DateTime(2024, 3, 1, 0, 0, 0);
        var gem = new DiaryEntry(DiaryCurrency.Primogems, 1, "活动", 10, midnight.AddSeconds(-1));
        var gold = new DiaryEntry(DiaryCurrency.Mora, 2, "任务", 50000, midnight);
        var february = Month(2, new(2024, 3, 2), gem, gem, gold with { Time = gem.Time, Amount = 10000 });
        var march = Month(3, new(2024, 3, 2), gold, gem with { Time = midnight, Amount = 100 });
        var calendar = DiaryCalendarYear.FromMonths(2024, [march, DiarySample.Create(), february]);

        Assert.Equal(366, calendar.Primogems.Days.Count);
        Assert.Equal(31, calendar.CoveredDays);
        Assert.Equal(53, calendar.Weeks);
        Assert.Equal(120m, calendar.Primogems.TotalAmount);
        Assert.Equal(60000m, calendar.Mora.TotalAmount);
        Assert.Equal(2, calendar.Primogems.ActiveDays);
        Assert.Equal(3, calendar.Primogems.TotalEntries);
        Assert.Equal(2, calendar.Mora.TotalEntries);
        Assert.Equal(100, calendar.Primogems.PeakAmount);
        Assert.Equal(50000, calendar.Mora.PeakAmount);
        var leap = calendar.Primogems.Days[59];
        Assert.Equal(new DateOnly(2024, 2, 29), leap.Date);
        Assert.Equal((8, 3, 20L, 2, 1), (leap.Week, leap.Weekday, leap.Amount, leap.Count, leap.IntensityLevel));
        Assert.Contains("Primogems", leap.Label);
        Assert.Equal(1, calendar.Mora.Days[59].IntensityLevel);
        Assert.Equal(5, calendar.Primogems.Days[60].IntensityLevel);
        Assert.Equal(5, calendar.Mora.Days[60].IntensityLevel);
        Assert.Contains("Mora", calendar.Mora.Days[60].Label);
        foreach (var map in new[] { calendar.Primogems, calendar.Mora })
        {
            Assert.False(map.Days[30].IsCovered);
            Assert.Equal(0, map.Days[31].IntensityLevel);
            Assert.True(map.Days[61].IsCovered);
            Assert.Equal(0, map.Days[61].IntensityLevel);
            Assert.Equal(-1, map.Days[62].IntensityLevel);
            Assert.Contains("No diary coverage", map.Days[62].Label);
        }
    }

    [Fact]
    public void EmptyMonthHasZeroDaysAndDoesNotPaintUncollectedMonths()
    {
        var calendar = DiaryCalendarYear.FromMonths(2040, [Month(1, new(2040, 2, 10))]);
        Assert.Equal(31, calendar.CoveredDays);
        Assert.Equal(54, calendar.Weeks);
        Assert.Equal(6, calendar.Primogems.Days[0].Weekday);
        Assert.Equal(53, calendar.Primogems.Days[^1].Week);
        foreach (var map in new[] { calendar.Primogems, calendar.Mora })
        {
            Assert.Equal(0, map.PeakAmount);
            Assert.Equal(0, map.ActiveDays);
            Assert.Equal(0, map.TotalAmount);
            Assert.All(map.Days.Take(31), day => Assert.Equal(0, day.IntensityLevel));
            Assert.All(map.Days.Skip(31), day => Assert.False(day.IsCovered));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LegendSeparatesCoverageAndBothIncomeScales(bool dark)
    {
        var calendar = DiaryCalendarYear.FromMonths(2026, [DiarySample.Create()]);
        foreach (var map in new[] { calendar.Primogems, calendar.Mora })
            Assert.Equal(7, Enumerable.Range(-1, 7).Select(level => map.ColorHex(level, dark)).Distinct().Count());
        for (int level = 1; level <= 5; level++)
            Assert.NotEqual(calendar.Primogems.ColorHex(level, dark), calendar.Mora.ColorHex(level, dark));
    }

    [Fact]
    public void LargeValidMonthsDoNotOverflowScaleOrYearTotal()
    {
        DiaryEntry entry = new(DiaryCurrency.Mora, 1, "任务", long.MaxValue, new(2026, 1, 1));
        var a = Month(1, new(2026, 2, 5), entry);
        var b = Month(2, new(2026, 2, 5), entry with { Time = entry.Time.AddMonths(1) });
        var map = DiaryCalendarYear.FromMonths(2026, [a, b]).Mora;
        Assert.Equal(2m * long.MaxValue, map.TotalAmount);
        Assert.Equal(5, map.Days[0].IntensityLevel);
    }

    [Fact]
    public void ImportedCoverageAndMarkdownUseOnlyRecordedIncomeWithoutFillingDailyComparisons()
    {
        var imported = new DateTimeOffset(2024, 3, 5, 10, 0, 0, TimeSpan.FromHours(8));
        var month = DiaryMonth.FromStarward(2024, 1, new(10, 500), new(20, 2000), 0, -50, -75,
            [new(1, "活动", 10, 100)],
            [new(DiaryCurrency.Primogems, 1, "活动", 10, new(2024, 1, 5, 23, 55, 0)),
             new(DiaryCurrency.Mora, 2, "任务", 500, new(2024, 1, 8, 0, 10, 0))], imported);
        var year = DiaryCalendarYear.FromMonths(2024, [month, Month(2, new(2024, 2, 1))]);

        Assert.True(year.IncludesStarward);
        Assert.Contains("Starward", year.CoverageText);
        Assert.Equal(3, year.CoveredDays);
        Assert.Equal(2, year.Primogems.CoveredDays);
        Assert.Equal(2, year.Mora.CoveredDays);
        Assert.False(year.Primogems.Days[0].IsCovered);
        Assert.Equal(10, year.Primogems.Days[4].Amount);
        Assert.False(year.Mora.Days[4].IsCovered);
        Assert.False(year.Primogems.Days[7].IsCovered);
        Assert.Equal(500, year.Mora.Days[7].Amount);
        Assert.Equal(0, year.Mora.Days[31].IntensityLevel);
        Assert.Throws<InvalidDataException>(() => DiaryCalendarYear.FromMonths(2024, [month, month]));

        string report = DiaryReport.ToMarkdown(month, "档案", "测试", "米游社");
        Assert.Contains("来源 Starward", report);
        Assert.Contains($"导入时间 {imported:O}", report);
        Assert.Contains("统计日和原始采集时间未知", report);
        Assert.DoesNotContain("米游社", report);
        Assert.DoesNotContain("0001-01-01", report);
        Assert.DoesNotContain("| 当日 |", report);
        Assert.DoesNotContain("| 前日 |", report);
        Assert.Contains("2024-01-05 23:55:00", report);
    }

    [Fact]
    public void PartialAndRepeatedMonthsCannotInflateCalendar()
    {
        var month = DiarySample.Create();
        Assert.Throws<InvalidDataException>(() => DiaryCalendarYear.FromMonths(month.Year, [month, month]));
        Assert.Throws<InvalidDataException>(() =>
            DiaryCalendarYear.FromMonths(month.Year, [month with { Entries = [] }]));
    }
}
