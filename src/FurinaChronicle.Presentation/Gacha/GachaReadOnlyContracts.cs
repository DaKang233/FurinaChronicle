// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Services.Gacha;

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
    [new(GachaReadOnlyView.Overview, "总览"), new(GachaReadOnlyView.Records, "明细"),
        new(GachaReadOnlyView.History, "历史"), new(GachaReadOnlyView.Calendar, "日历"), new(GachaReadOnlyView.Items, "物品")];
}

public sealed record GachaSystemOption(GachaSystem System, string Label)
{
    public static IReadOnlyList<GachaSystemOption> Options { get; } =
        [new(GachaSystem.Prayer, "原神·祈愿"), new(GachaSystem.Ode, "原神·颂愿")];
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
            throw new ArgumentException("结束日期不能早于开始日期。");
    }

    private DateTimeOffset? Boundary(DateOnly? date, bool end)
    {
        if (date is not DateOnly day) return null;
        DateTime local = day.ToDateTime(end ? TimeOnly.MaxValue : TimeOnly.MinValue);
        TimeSpan offset = Day.HasValue ? DayOffset :
            RangeOffset ?? TimeZoneInfo.Local.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
    }

    public static IReadOnlyList<string> Ranks { get; } = ["全部星级", "三星", "四星", "五星"];
    private static readonly ReadOnlyCollection<GachaPoolGroup> PrayerGroups = CreateGroups(GachaSystem.Prayer);
    private static readonly ReadOnlyCollection<GachaPoolGroup> OdeGroups = CreateGroups(GachaSystem.Ode);

    private static ReadOnlyCollection<GachaPoolGroup> CreateGroups(GachaSystem system) =>
        Array.AsReadOnly(Enum.GetValues<GachaPoolGroup>()
            .Where(pool => (GachaPoolGroupResolver.Definition(pool)?.System ?? GachaSystem.Prayer) == system)
            .ToArray());

    public static ReadOnlyCollection<GachaPoolGroup> GroupsFor(GachaSystem system) =>
        system == GachaSystem.Ode ? OdeGroups : PrayerGroups;

    private static IReadOnlyList<string> PoolLabels(IEnumerable<GachaPoolGroup> groups) =>
        ["全部卡池", .. groups.Select(GachaPoolGroupResolver.GetDisplayName)];

    public static IReadOnlyList<string> Pools { get; } = PoolLabels(PrayerGroups);
    private static IReadOnlyList<string> OdePools { get; } = PoolLabels(OdeGroups);
    public IReadOnlyList<string> AvailableRanks => System == GachaSystem.Ode ? ["全部星级", "二星", "三星", "四星", "五星"] : Ranks;
    public IReadOnlyList<string> AvailablePools => System == GachaSystem.Ode ? OdePools : Pools;
    public static IReadOnlyList<string> SortOrders { get; } = ["最新在前", "最早在前"];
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
    public string HighRanks => $"五星 {FiveStarCount} · 四星 {FourStarCount}";
    public string Label => $"{Date:yyyy-MM-dd} · {Pulls} 抽";
    public static IReadOnlyList<string> Weekdays { get; } = ["一", "二", "三", "四", "五", "六", "日"];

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
    public GachaGame MetadataGame => System == GachaSystem.Ode ? GachaGame.GenshinBeyond : GachaGame.GenshinImpact;
    public GachaReadOnlyView View { get; init; }
    public GachaCalendarFilter Calendar { get; init; } = new(null, true);
    public DateOnly? VisibleMonth { get; init; }
    public IReadOnlyList<GachaReadOnlyRow> Rows { get; init; } = [];
    public int TotalCount { get; init; }
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = GachaReadOnlyState.PageSize;
    public int TotalPages { get; init; } = 1;
    public bool IsBusy { get; init; }
    public string Status { get; init; } = "尚未载入";
    public string Summary => View == GachaReadOnlyView.Calendar
        ? $"有抽卡记录 {TotalCount} 天"
        : $"{(View == GachaReadOnlyView.Records ? "本地记录" : "分析条目")} {TotalCount} 条 · 第 {PageNumber}/{TotalPages} 页";
    public bool CanPrevious => !IsBusy && PageNumber > 1;
    public bool CanNext => !IsBusy && PageNumber < TotalPages;
}
