// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Services.Gacha;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Gacha;

// Hosts own dispatch, paths, image objects and navigation. No platform objects cross this boundary.
public interface IUiDispatcher
{
    Task InvokeAsync(Action action);
}

public sealed record GachaScopeOption(Guid Id, string Label)
{
    public GameServerRegion? Region { get; init; }
}
public sealed record GachaImageReference(string? ResourceKey, string? CachedPath, string? SourceUrl = null)
{
    public GachaGame Game { get; init; } = GachaGame.GenshinImpact;
}

public sealed record GachaHistoryBannerVisual(
    string Name, string Id, string? ImageUrl, string? BackupImageUrl)
{
    public GachaGame Game { get; init; } = GachaGame.GenshinImpact;
}
public sealed record GachaReadOnlyRow(
    string ExternalRecordId, string Name, string Rank, string Time,
    string Pool, string Source, GachaImageReference Image)
{
    public IReadOnlyList<GachaHistoryBannerVisual> Banners { get; init; } = [];
    public string? AccountLabel { get; init; }
    public string? Subtitle { get; init; }
    public string? CountText { get; init; }
    public bool HasCount => CountText is not null;
    public int? IntervalPulls { get; init; }
    public bool FromStart { get; init; }
    public int IntervalMaximum { get; init; } = 90;
    public double IntervalValue => IntervalPulls ?? 0;
    public double IntervalRatio => IntervalPulls is int pulls ? Math.Clamp((double)pulls / IntervalMaximum, 0, 1) : 0;
    public GachaItemCard? Item { get; init; }
    public GachaOverviewCard? Overview { get; init; }
    public GachaHistoryCard? History { get; init; }
    public string? DetailText { get; init; }
    public DateOnly? CalendarDay { get; init; }
    public int CalendarPulls { get; init; }
    public int CalendarFiveStarCount { get; init; }
    public int CalendarFourStarCount { get; init; }
    public int CalendarIntensity { get; init; }
    public GachaFactReference? Reference { get; init; }
    public string? ItemType { get; init; }
    public int? Rarity { get; init; }
    public string Detail => (Subtitle ?? $"{Rank} · {Pool} · {Time} · {Source}") +
        (AccountLabel is null ? "" : $"\n{AccountLabel}");
}
public sealed record GachaReadOnlyPage(
    IReadOnlyList<GachaReadOnlyRow> Rows, int TotalCount, int PageNumber, int TotalPages)
{
    public DateOnly? VisibleMonth { get; init; }
}

public interface IGachaReadOnlySource
{
    Task<IReadOnlyList<GachaScopeOption>> GetArchivesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<GachaScopeOption>> GetAccountsAsync(Guid archiveId, CancellationToken cancellationToken);
    Task<GachaReadOnlyPage> GetPageAsync(Guid accountId, int pageNumber, int pageSize, CancellationToken cancellationToken);
}

public interface IGachaScopedReadOnlySource : IGachaReadOnlySource
{
    Task<GachaReadOnlyPage> GetPageAsync(GachaRecordQuery query, int pageNumber, int pageSize,
        IReadOnlyDictionary<Guid, string> accountLabels, CancellationToken cancellationToken);
    Task<GachaReadOnlyPage> GetAnalysisAsync(GachaRecordQuery query, GachaReadOnlyView view,
        IReadOnlyList<GachaScopeOption> accounts, int pageNumber, int pageSize, GachaCalendarFilter calendar,
        bool archiveScope, CancellationToken cancellationToken);
}

public enum GachaReadOnlyView { Records, Overview, History, Calendar, Items }

public sealed record GachaReadOnlyViewOption(GachaReadOnlyView View, string Label)
{
    public static IReadOnlyList<GachaReadOnlyViewOption> Options { get; } =
    [new(GachaReadOnlyView.Overview, AppLanguage.Text("Overview")), new(GachaReadOnlyView.Records, AppLanguage.Text("Details")),
        new(GachaReadOnlyView.History, AppLanguage.Text("History")), new(GachaReadOnlyView.Calendar, AppLanguage.Text("Calendar")), new(GachaReadOnlyView.Items, AppLanguage.Text("Items"))];
}

public sealed record GachaSystemOption(GachaSystem System, string Label)
{
    public static IReadOnlyList<GachaSystemOption> Options { get; } =
        [new(GachaSystem.Prayer, AppLanguage.Text("Genshin Impact · Wishes")), new(GachaSystem.Ode, AppLanguage.Text("Genshin Impact · Odes"))];
}

public sealed record GachaReadOnlyFilter(
    int? Rank = null,
    GachaPoolGroup? Pool = null,
    GachaRecordSortOrder SortOrder = GachaRecordSortOrder.NewestFirst,
    DateOnly? Day = null,
    TimeSpan DayOffset = default,
    DateOnly? StartDay = null,
    DateOnly? EndDay = null,
    TimeSpan? RangeOffset = null,
    GachaSystem System = GachaSystem.Prayer)
{
    public DateTimeOffset? StartTime => Boundary(Day ?? StartDay, false);
    public DateTimeOffset? EndTime => Boundary(Day ?? EndDay, true);

    public void Validate()
    {
        if (Day is null && StartDay > EndDay)
            throw new ArgumentException(AppLanguage.Text("The end date must be on or after the start date."));
    }

    private DateTimeOffset? Boundary(DateOnly? date, bool end)
    {
        if (date is not DateOnly day) return null;
        DateTime local = day.ToDateTime(end ? TimeOnly.MaxValue : TimeOnly.MinValue);
        TimeSpan offset = Day.HasValue ? DayOffset :
            RangeOffset ?? TimeZoneInfo.Local.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
    }

    public static IReadOnlyList<string> Ranks { get; } = [AppLanguage.Text("All rarities"), AppLanguage.Text("3-star"), AppLanguage.Text("4-star"), AppLanguage.Text("5-star")];
    private static readonly ReadOnlyCollection<GachaPoolGroup> PrayerGroups = CreateGroups(GachaSystem.Prayer);
    private static readonly ReadOnlyCollection<GachaPoolGroup> OdeGroups = CreateGroups(GachaSystem.Ode);

    private static ReadOnlyCollection<GachaPoolGroup> CreateGroups(GachaSystem system) =>
        Array.AsReadOnly(Enum.GetValues<GachaPoolGroup>()
            .Where(pool => (GachaPoolGroupResolver.Definition(pool)?.System ?? GachaSystem.Prayer) == system)
            .ToArray());

    public static ReadOnlyCollection<GachaPoolGroup> GroupsFor(GachaSystem system) =>
        system == GachaSystem.Ode ? OdeGroups : PrayerGroups;

    private static IReadOnlyList<string> PoolLabels(IEnumerable<GachaPoolGroup> groups) =>
        [AppLanguage.Text("All banners"), .. groups.Select(GachaPoolLabels.DisplayName)];

    public static IReadOnlyList<string> Pools { get; } = PoolLabels(PrayerGroups);
    private static IReadOnlyList<string> OdePools { get; } = PoolLabels(OdeGroups);
    public IReadOnlyList<string> AvailableRanks => System == GachaSystem.Ode ? [AppLanguage.Text("All rarities"), AppLanguage.Text("2-star"), AppLanguage.Text("3-star"), AppLanguage.Text("4-star"), AppLanguage.Text("5-star")] : Ranks;
    public IReadOnlyList<string> AvailablePools => System == GachaSystem.Ode ? OdePools : Pools;
    public static IReadOnlyList<string> SortOrders { get; } = [AppLanguage.Text("Newest first"), AppLanguage.Text("Oldest first")];
    public int RankIndex => Rank is int rank ? rank - (System == GachaSystem.Ode ? 1 : 2) : 0;
    public int PoolIndex => Pool is GachaPoolGroup pool ? GroupsFor(System).IndexOf(pool) + 1 : 0;

    public static GachaReadOnlyFilter FromIndices(int rank, int pool, int sort, GachaSystem system = GachaSystem.Prayer)
    {
        var groups = GroupsFor(system);
        return new(
            rank > 0 ? rank + (system == GachaSystem.Ode ? 1 : 2) : null,
            pool > 0 && pool <= groups.Count ? groups[pool - 1] : null,
            sort == 1 ? GachaRecordSortOrder.OldestFirst : GachaRecordSortOrder.NewestFirst, System: system);
    }
}

public sealed record GachaCalendarFilter(DateOnly? Month, bool UseChinaTime, bool YearView = false)
{
    public TimeSpan Offset => UseChinaTime ? TimeSpan.FromHours(8) : TimeSpan.Zero;
    public string TimeZoneLabel => UseChinaTime ? "UTC+08:00" : "UTC";
    public DateTimeOffset? Start => Month is DateOnly month
        ? new DateTimeOffset(month.Year, YearView ? 1 : month.Month, 1, 0, 0, 0, Offset) : null;
    public DateTimeOffset? End => YearView ? Start?.AddYears(1).AddTicks(-1) : Start?.AddMonths(1).AddTicks(-1);
}

public sealed record GachaCalendarCell(DateOnly Date, int Column, int Week, int Pulls)
{
    public int FiveStarCount { get; init; }
    public int FourStarCount { get; init; }
    public int IntensityLevel { get; init; }
    public string HighRanks => AppLanguage.Format($"5-star: {FiveStarCount} · 4-star: {FourStarCount}");
    public string Label => AppLanguage.Format($"{Date:yyyy-MM-dd} · {Pulls} pulls");
    public static IReadOnlyList<string> Weekdays { get; } = [AppLanguage.Text("Mon"), AppLanguage.Text("Tue"), AppLanguage.Text("Wed"), AppLanguage.Text("Thu"), AppLanguage.Text("Fri"), AppLanguage.Text("Sat"), AppLanguage.Text("Sun")];

    public static IEnumerable<GachaCalendarCell> Build(DateOnly month, IReadOnlyList<GachaReadOnlyRow> rows) =>
        BuildRange(new(month.Year, month.Month, 1), DateTime.DaysInMonth(month.Year, month.Month), rows);

    public static IEnumerable<GachaCalendarCell> BuildYear(int year, IReadOnlyList<GachaReadOnlyRow> rows) =>
        BuildRange(new(year, 1, 1), DateTime.IsLeapYear(year) ? 366 : 365, rows);

    private static IEnumerable<GachaCalendarCell> BuildRange(
        DateOnly first, int length, IReadOnlyList<GachaReadOnlyRow> rows)
    {
        var counts = rows.Where(row => row.CalendarDay.HasValue)
            .ToDictionary(row => row.CalendarDay!.Value);
        int shift = ((int)first.DayOfWeek + 6) % 7;
        for (int i = 0; i < length; i++)
        {
            DateOnly day = first.AddDays(i);
            counts.TryGetValue(day, out GachaReadOnlyRow? entry);
            yield return new(day, (shift + i) % 7, (shift + i) / 7, entry?.CalendarPulls ?? 0)
            {
                FiveStarCount = entry?.CalendarFiveStarCount ?? 0,
                FourStarCount = entry?.CalendarFourStarCount ?? 0,
                IntensityLevel = entry?.CalendarIntensity ?? 0,
            };
        }
    }
}

public sealed record GachaReadOnlySnapshot
{
    public IReadOnlyList<GachaScopeOption> Archives { get; init; } = [];
    public IReadOnlyList<GachaScopeOption> Accounts { get; init; } = [];
    public Guid? ArchiveId { get; init; }
    public Guid? AccountId { get; init; }
    public IReadOnlyList<Guid>? ArchiveAccountIds { get; init; }
    public GachaReadOnlyFilter Filter { get; init; } = new();
    public GachaSystem System => Filter.System;
    public GachaGame MetadataGame => System.GetMetadataGame();
    public GachaReadOnlyView View { get; init; }
    public GachaCalendarFilter Calendar { get; init; } = new(null, true);
    public DateOnly? VisibleMonth { get; init; }
    public IReadOnlyList<GachaReadOnlyRow> Rows { get; init; } = [];
    public int TotalCount { get; init; }
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = GachaReadOnlyState.PageSize;
    public int TotalPages { get; init; } = 1;
    public bool IsBusy { get; init; }
    public string Status { get; init; } = AppLanguage.Text("Not loaded");
    public string Summary => View == GachaReadOnlyView.Calendar
        ? AppLanguage.Format($"{TotalCount} days with gacha records")
        : AppLanguage.Format($"{(View == GachaReadOnlyView.Records ? AppLanguage.Text("Local records") : AppLanguage.Text("Analysis entries"))}: {TotalCount} · Page {PageNumber}/{TotalPages}");
    public bool CanPrevious => !IsBusy && PageNumber > 1;
    public bool CanNext => !IsBusy && PageNumber < TotalPages;
}
