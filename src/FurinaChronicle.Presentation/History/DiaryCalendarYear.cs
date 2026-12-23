// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.TravelersDiary;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.History;

public sealed record DiaryCalendarDay(
    DateOnly Date, int Week, DiaryCurrency Currency, long Amount, int Count, int IntensityLevel)
{
    public int Weekday => ((int)Date.DayOfWeek + 6) % 7;
    public bool IsCovered => IntensityLevel >= 0;
    public string Label
    {
        get
        {
            string name = Currency == DiaryCurrency.Primogems ? AppLanguage.Text("Primogems") : AppLanguage.Text("Mora");
            return IsCovered
                ? AppLanguage.Format($"{Date:yyyy-MM-dd} · {name} {Amount:N0} · {Count:N0} entries")
                : AppLanguage.Format($"{Date:yyyy-MM-dd} · {name} · No diary coverage");
        }
    }
}

public sealed record DiaryCalendarHeatmap(
    DiaryCurrency Currency, IReadOnlyList<DiaryCalendarDay> Days, long PeakAmount)
{
    public string CurrencyName => Currency == DiaryCurrency.Primogems ? AppLanguage.Text("Primogems") : AppLanguage.Text("Mora");
    public decimal TotalAmount { get; } = Days.Sum(day => (decimal)day.Amount);
    public int CoveredDays { get; } = Days.Count(day => day.IsCovered);
    public int ActiveDays { get; } = Days.Count(day => day.Count > 0);
    public int TotalEntries { get; } = Days.Sum(day => day.Count);

    // Empty covered days are neutral. Unobserved dates have a separate swatch.
    private static readonly string[] LightBlue = ["#D4E9FF", "#97CCFC", "#53A9F2", "#187FD3", "#11549F"];
    private static readonly string[] DarkBlue = ["#16446A", "#165C97", "#1D82CF", "#45A7F2", "#96D4FF"];
    private static readonly string[] LightGold = ["#FFE7B0", "#F8C861", "#EFA22E", "#C8780D", "#935108"];
    private static readonly string[] DarkGold = ["#61421F", "#8A591B", "#BB791E", "#ECA735", "#FFDC83"];

    public string ColorHex(int intensityLevel, bool darkTheme)
    {
        if (intensityLevel < 0) return darkTheme ? "#292929" : "#F2F2F2";
        if (intensityLevel == 0) return darkTheme ? "#555555" : "#C9C9C9";
        var palette = Currency == DiaryCurrency.Primogems
            ? (darkTheme ? DarkBlue : LightBlue)
            : (darkTheme ? DarkGold : LightGold);
        return palette[intensityLevel - 1];
    }
}

/// <summary>One account's local income history, grouped by the provider's original calendar date.</summary>
public sealed record DiaryCalendarYear(
    int Year, DiaryCalendarHeatmap Primogems, DiaryCalendarHeatmap Mora)
{
    public int Weeks => Primogems.Days[^1].Week + 1;
    public int CoveredDays { get; } = Primogems.Days.Zip(Mora.Days).Count(d => d.First.IsCovered || d.Second.IsCovered);
    public bool IncludesStarward { get; private init; }
    public string CoverageText => IncludesStarward
        ? AppLanguage.Format($"Primogems: {Primogems.CoveredDays} days · Mora: {Mora.CoveredDays} days. Starward covers only dates with recorded entries for each currency.")
        : AppLanguage.Format($"{CoveredDays} days covered");

    public static DiaryCalendarYear FromMonths(int year, IEnumerable<DiaryMonth> months)
    {
        DateOnly first = new(year, 1, 1);
        int length = DateTime.IsLeapYear(year) ? 366 : 365;
        int shift = ((int)first.DayOfWeek + 6) % 7;
        var covered = new bool[length];
        var seen = new HashSet<int>();
        bool includesStarward = false;
        var gems = new (long Amount, int Count)[length];
        var mora = new (long Amount, int Count)[length];
        foreach (var month in months.Where(m => m.Year == year))
        {
            if (!month.IsComplete()) throw new InvalidDataException(AppLanguage.Text("Diary monthly report validation failed."));
            if (!seen.Add(month.Month)) throw new InvalidDataException(AppLanguage.Text("Duplicate diary month for the same account."));
            if (month.StarwardImportedAt.HasValue)
                includesStarward = true;
            else
            {
                int start = new DateOnly(year, month.Month, 1).DayOfYear - 1;
                int days = month.IsCurrentMonth ? month.AsOf.Day : DateTime.DaysInMonth(year, month.Month);
                Array.Fill(covered, true, start, days);
            }
            // Equal entries may be distinct awards. Never infer daily totals from the comparison fields.
            foreach (var entry in month.Entries)
            {
                var totals = entry.Currency == DiaryCurrency.Primogems ? gems : mora;
                ref var day = ref totals[entry.Time.DayOfYear - 1];
                day.Amount += entry.Amount;
                day.Count++;
            }
        }

        return new(year, Build(DiaryCurrency.Primogems, gems), Build(DiaryCurrency.Mora, mora))
        { IncludesStarward = includesStarward };

        DiaryCalendarHeatmap Build(DiaryCurrency currency, (long Amount, int Count)[] totals)
        {
            long peak = totals.Max(day => day.Amount);
            var cells = new DiaryCalendarDay[length];
            for (int i = 0; i < length; i++)
            {
                var (amount, count) = totals[i];
                int level = count > 0 ? (int)Math.Ceiling(5m * amount / peak) : covered[i] ? 0 : -1;
                cells[i] = new(first.AddDays(i), (shift + i) / 7, currency, amount, count, level);
            }
            return new(currency, cells, peak);
        }
    }
}
