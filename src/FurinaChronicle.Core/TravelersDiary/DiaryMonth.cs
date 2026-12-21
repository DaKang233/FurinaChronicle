// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.Core.TravelersDiary;

public enum DiaryCurrency { Primogems = 1, Mora = 2 }

public sealed record DiaryAmounts(long Primogems, long Mora);

public sealed record DiarySource(int ActionId, string Action, long Amount, int Percent);

// Provider wall time has no offset. Equal rows can represent distinct rewards.
public sealed record DiaryEntry(
    DiaryCurrency Currency, int ActionId, string Action, long Amount, DateTime Time);

public sealed record DiaryMonth(
    int Year, int Month, DateOnly AsOf,
    DiaryAmounts Total, DiaryAmounts Previous, DiaryAmounts? Today, DiaryAmounts? Yesterday,
    int PrimogemsLevel, int PrimogemsRate, int MoraRate,
    IReadOnlyList<DiarySource> Sources,
    IReadOnlyList<DiaryEntry> Entries,
    DateTimeOffset FetchedAt,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? StarwardImportedAt = null)
{
    public int YearMonth => Year * 100 + Month;
    public bool IsCurrentMonth => StarwardImportedAt is null && Year == AsOf.Year && Month == AsOf.Month;

    // Starward persists monthly aggregates and detail lines, but no server date or daily comparison.
    // The unset value types remain local sentinels. The portable representation uses explicit nulls.
    public static DiaryMonth FromStarward(int year, int month, DiaryAmounts total, DiaryAmounts previous,
        int primogemsLevel, int primogemsRate, int moraRate, IReadOnlyList<DiarySource> sources,
        IReadOnlyList<DiaryEntry> entries, DateTimeOffset importedAt) =>
        new(year, month, default, total, previous, null, null, primogemsLevel, primogemsRate,
            moraRate, sources, entries, default, importedAt);

    public bool IsComplete()
    {
        static bool Valid(DiaryAmounts? values) => values is { Primogems: >= 0, Mora: >= 0 };
        static bool Named(int id, string name) =>
            id >= 0 && !string.IsNullOrWhiteSpace(name) && name.Length <= 256 && !name.Any(char.IsControl);

        if (Month is < 1 or > 12 || Year is < 2020 or > 9999 ||
            !Valid(Total) || !Valid(Previous) || Sources is null || Entries is null)
            return false;
        if (StarwardImportedAt is { } imported)
        {
            if (imported <= DateTimeOffset.UnixEpoch || FetchedAt != default || AsOf != default ||
                Today is not null || Yesterday is not null) return false;
        }
        else if (Year != (Month > AsOf.Month ? AsOf.Year - 1 : AsOf.Year) ||
                 FetchedAt == default || !Valid(Today) || !Valid(Yesterday)) return false;

        long gems = Total.Primogems, mora = Total.Mora, grouped = Total.Primogems;
        foreach (var source in Sources)
        {
            if (source is null || !Named(source.ActionId, source.Action) ||
                source.Percent is < 0 or > 100 || source.Amount < 0 || source.Amount > grouped)
                return false;
            grouped -= source.Amount;
        }
        foreach (var entry in Entries)
        {
            if (entry is null || !Named(entry.ActionId, entry.Action) || entry.Amount <= 0 ||
                entry.Time.Kind != DateTimeKind.Unspecified ||
                entry.Time.Ticks % TimeSpan.TicksPerSecond != 0 ||
                entry.Time.Year != Year || entry.Time.Month != Month ||
                StarwardImportedAt is null && DateOnly.FromDateTime(entry.Time) > AsOf)
                return false;
            switch (entry.Currency)
            {
                case DiaryCurrency.Primogems when entry.Amount <= gems: gems -= entry.Amount; break;
                case DiaryCurrency.Mora when entry.Amount <= mora: mora -= entry.Amount; break;
                default: return false;
            }
        }
        return gems == 0 && mora == 0 && grouped == 0;
    }
}
