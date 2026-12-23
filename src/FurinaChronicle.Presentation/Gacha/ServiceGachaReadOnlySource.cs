// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Gacha.Metadata;
using FurinaChronicle.Services.Gacha.Abstractions;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Analytics;
using FurinaChronicle.Services.Gacha.History;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Gacha;

public sealed class ServiceGachaReadOnlySource(
    GetPlayerArchives archives,
    GetGameAccounts accounts,
    GetGachaRecordPage pages,
    Func<CancellationToken, Task> initialize,
    Func<string?, string?> cachedIconPath,
    BuildGachaAnalytics? analytics = null,
    Func<GachaFactReference, CancellationToken, Task<IReadOnlyList<GachaRevisionItem>>>? readRevisions = null,
    IGachaEventCatalog? eventCatalog = null,
    GachaDisplayNames? displayNames = null) : IGachaScopedReadOnlySource
{
    public GachaDisplayNames? DisplayNames { get; } = displayNames;

    public async Task<IReadOnlyList<GachaScopeOption>> GetArchivesAsync(CancellationToken cancellationToken)
    {
        await initialize(cancellationToken).ConfigureAwait(false);
        return (await archives.ExecuteAsync(cancellationToken).ConfigureAwait(false))
            .OrderBy(a => a.Name, StringComparer.Ordinal).Select(a => new GachaScopeOption(a.Id, a.Name)).ToArray();
    }

    public async Task<IReadOnlyList<GachaScopeOption>> GetAccountsAsync(Guid archiveId, CancellationToken cancellationToken) =>
        (await accounts.ExecuteAsync(archiveId, cancellationToken).ConfigureAwait(false))
            .OrderBy(a => a.DisplayName, StringComparer.Ordinal)
            .Select(a => new GachaScopeOption(a.Id, Management.ManagementTexts.AccountLabel(a))
            {
                Region = a.ServerRegion
            }).ToArray();

    public async Task<GachaReadOnlyPage> GetPageAsync(Guid accountId, int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        GachaRecordPage page = await pages.ExecuteAsync(accountId, pageNumber, pageSize, cancellationToken).ConfigureAwait(false);
        await PrepareNamesAsync(page, cancellationToken).ConfigureAwait(false);
        return new(page.Records.Select(ToRow).ToArray(), page.TotalCount, page.PageNumber, page.TotalPages);
    }

    public async Task<GachaReadOnlyPage> GetPageAsync(GachaRecordQuery query, int pageNumber, int pageSize,
        IReadOnlyDictionary<Guid, string> accountLabels, CancellationToken cancellationToken)
    {
        GachaRecordPage page = await pages.ExecuteAsync(query, pageNumber, pageSize, cancellationToken).ConfigureAwait(false);
        await PrepareNamesAsync(page, cancellationToken).ConfigureAwait(false);
        return new(page.Records.Select(record => ToRow(record) with
        {
            AccountLabel = accountLabels.GetValueOrDefault(record.GameAccountId)
        }).ToArray(), page.TotalCount, page.PageNumber, page.TotalPages);
    }

    private async ValueTask PrepareNamesAsync(GachaRecordPage page, CancellationToken cancellationToken)
    {
        if (DisplayNames is null) return;
        foreach (GachaGame game in page.Records.Select(record => record.MetadataGame).Distinct())
            await DisplayNames.PrepareAsync(game, cancellationToken).ConfigureAwait(false);
    }

    public async Task<GachaReadOnlyPage> GetAnalysisAsync(GachaRecordQuery query, GachaReadOnlyView view,
        IReadOnlyList<GachaScopeOption> accounts, int pageNumber, int pageSize, GachaCalendarFilter calendar,
        bool archiveScope, CancellationToken cancellationToken)
    {
        GachaAnalyticsComponents component = view switch
        {
            GachaReadOnlyView.Overview => GachaAnalyticsComponents.Pools,
            GachaReadOnlyView.History => GachaAnalyticsComponents.History,
            GachaReadOnlyView.Calendar => GachaAnalyticsComponents.Calendar,
            GachaReadOnlyView.Items => GachaAnalyticsComponents.Items,
            _ => throw new ArgumentOutOfRangeException(nameof(view))
        };
        var regions = accounts.Where(account => account.Region.HasValue)
            .ToDictionary(account => account.Id, account => account.Region!.Value);
        GachaAnalyticsReport report = await (analytics ?? throw new InvalidOperationException("Analytics is unavailable."))
            .ExecuteAsync(query, component, regions, cancellationToken, calendar.Offset).ConfigureAwait(false);
        if (view == GachaReadOnlyView.Calendar)
        {
            DateOnly date = calendar.Month ?? report.Calendar.LastOrDefault()?.Date ??
                DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(calendar.Offset).Date);
            var visibleMonth = new DateOnly(date.Year, calendar.YearView ? 1 : date.Month, 1);
            GachaCalendarDay[] visibleDays = report.Calendar
                .Where(day => day.Date.Year == date.Year && (calendar.YearView || day.Date.Month == date.Month)).ToArray();
            int maximum = visibleDays.Select(day => day.TotalPulls).DefaultIfEmpty(0).Max();
            GachaReadOnlyRow[] days = visibleDays
                .Select(day => AnalysisRow($"{day.Date:yyyy-MM-dd}",
                    AppLanguage.Format($"{day.TotalPulls} pulls · 5-star: {day.FiveStarCount} · 4-star: {day.FourStarCount}"), AppLanguage.Text("View this day's gacha records."))
                    with
                    {
                        CalendarDay = day.Date, CalendarPulls = day.TotalPulls,
                        CalendarFiveStarCount = day.FiveStarCount, CalendarFourStarCount = day.FourStarCount,
                        CalendarIntensity = maximum == 0 ? 0 : Math.Clamp((int)Math.Ceiling(day.TotalPulls * 5D / maximum), 1, 5),
                    }).ToArray();
            return new(days, days.Length, 1, 1) { VisibleMonth = visibleMonth };
        }
        var game = (query.System ?? GachaSystem.Prayer).GetMetadataGame();
        if (DisplayNames is not null)
            await DisplayNames.PrepareAsync(game, cancellationToken).ConfigureAwait(false);
        if (view == GachaReadOnlyView.History)
        {
            return await GetHistoryPageAsync(report, query, accounts, cancellationToken).ConfigureAwait(false);
        }

        Func<string?, string?> cache = game == GachaGame.GenshinBeyond ? _ => null : cachedIconPath;
        var labels = accounts.ToDictionary(account => account.Id, account => account.Label);
        int count = view switch
        {
            GachaReadOnlyView.Overview => report.Pools.Count,
            _ => report.Items.Count
        };
        int totalPages = Math.Max(1, (count + pageSize - 1) / pageSize);
        int normalizedPage = Math.Min(pageNumber, totalPages);
        int offset = (normalizedPage - 1) * pageSize;
        IEnumerable<GachaReadOnlyRow> rows = view switch
        {
            GachaReadOnlyView.Overview => report.Pools.Skip(offset).Take(pageSize).Select(pool =>
                pool.Ode is { } ode
                ? AnalysisRow(GachaPoolLabels.DisplayName(pool.PoolGroup), AppLanguage.Format($"{pool.TotalPulls} recorded pulls · {ode.TopRank}-star: {ode.History.Count}"),
                    GachaOverviewCard.OdeStatisticsText(pool, ode, archiveScope))
                    with { Overview = new GachaOverviewCard(pool, archiveScope, cache, DisplayNames) }
                : AnalysisRow(GachaPoolLabels.DisplayName(pool.PoolGroup), AppLanguage.Format($"{pool.TotalPulls} recorded pulls · 5-star: {pool.FiveStarCount}"),
                    AppLanguage.Format($"Record range: {FormatTime(pool.StartTime)} – {FormatTime(pool.EndTime)}\n") +
                    AppLanguage.Format($"Rarity: 5-star {pool.FiveStarCount} · 4-star {pool.FourStarCount} · 3-star {pool.ThreeStarCount}\n") +
                    AppLanguage.Format($"Average 5-star interval: {FormatAverage(pool.AverageFiveStarPulls)} · Featured average: {FormatAverage(pool.AverageUpFiveStarPulls)}\n") +
                    AppLanguage.Format($"5-star intervals: {pool.MinimumFiveStarPulls?.ToString() ?? AppLanguage.Text("Unknown")} – {pool.MaximumFiveStarPulls?.ToString() ?? AppLanguage.Text("Unknown")}\n") +
                    (query.GameAccountIds.Count == 1 && pool.FiveStarCount > 0
                        ? AppLanguage.Format($"{pool.PullsSinceLastFiveStar} recorded pulls since the last 5-star.\n") : "") +
                    AppLanguage.Text("Averages use eligible intervals from the same account.\nLatest 5-star pulls:\n") +
                    string.Join("\n", pool.FiveStarHistory.Take(10).Select(item =>
                        $"{DisplayNames?.Resolve(game, item.ItemId, item.ItemName) ?? item.ItemName} · {FormatTime(item.Time)} · {labels.GetValueOrDefault(item.GameAccountId)}")))
                with { Overview = new GachaOverviewCard(pool, archiveScope, cachedIconPath, DisplayNames) }),
            _ => report.Items.Skip(offset).Take(pageSize).Select(item =>
            {
                var card = new GachaItemCard(item, archiveScope, cache, game, DisplayNames);
                return card.Icon with
                {
                    Item = card,
                    DetailText = AppLanguage.Text("Counts come from recorded gacha pulls.") + (archiveScope || item.RankType is not (4 or 5) ? "" :
                        AppLanguage.Text("\nSelect an item to see how it was obtained.")),
                };
            })
        };
        return new(rows.ToArray(), count, normalizedPage, totalPages);
    }

    private async Task<GachaReadOnlyPage> GetHistoryPageAsync(
        GachaAnalyticsReport report, GachaRecordQuery query, IReadOnlyList<GachaScopeOption> accounts,
        CancellationToken cancellationToken)
    {
        var game = (query.System ?? GachaSystem.Prayer).GetMetadataGame();
        Func<string?, string?> cache = game == GachaGame.GenshinBeyond ? _ => null : cachedIconPath;
        IReadOnlyList<GachaEventPeriod> catalog = eventCatalog is null
            ? report.History.Select(item => item.EventPeriod).OfType<GachaEventPeriod>().ToArray()
            : await eventCatalog.GetAllAsync(game, cancellationToken).ConfigureAwait(false);
        var history = report.History.Where(item => item.EventPeriod is not null)
            .ToDictionary(item => item.EventPeriod!.Id, StringComparer.Ordinal);
        var scope = accounts.Where(account => query.GameAccountIds.Contains(account.Id))
            .Select(account => account.Region ?? FurinaChronicle.Core.Archives.GameServerRegion.Unknown).ToArray();
        DateTimeOffset now = DateTimeOffset.Now;
        GachaReadOnlyRow[] rows = catalog
            .Where(period => GachaPoolGroupResolver.HasEventPeriods(period.PoolGroup, game))
            .Where(period => period.StartsAt <= now && scope.Any(period.Supports))
            .DistinctBy(period => period.Id, StringComparer.Ordinal)
            .OrderByDescending(period => period.Contains(now))
            .ThenByDescending(period => period.StartsAt)
            .ThenBy(period => period.PoolGroup)
            .ThenBy(period => period.Id, StringComparer.Ordinal)
            .Select(period =>
            {
                history.TryGetValue(period.Id, out GachaHistoryPeriod? obtained);
                var card = new GachaHistoryCard(period, obtained, cache, DisplayNames);
                return AnalysisRow(card.Title, $"{card.Version} · {card.Total}", card.ItemsText)
                    with { History = card, Banners = card.Banners };
            }).Concat(report.History.Where(item => item.ScheduleId is not null).Select(item =>
            {
                var card = new GachaHistoryCard(item, cache, DisplayNames);
                return AnalysisRow(card.Title, $"{card.Version} · {card.Total}", card.ItemsText)
                    with { History = card };
            })).ToArray();
        return new GachaReadOnlyPage(rows, rows.Length, 1, 1);
    }

    private GachaReadOnlyRow AnalysisRow(string name, string summary, string detail, string? itemId = null, int? rank = null, string? iconUrl = null) =>
        new("", name, rank is int stars ? AppLanguage.Format($"{stars}-star") : "", "", "", "", new(itemId, cachedIconPath(itemId), iconUrl))
        {
            Subtitle = summary,
            DetailText = detail,
            Rarity = rank,
        };

    private static string FormatTime(DateTimeOffset? time) => time?.ToString("yyyy-MM-dd HH:mm:ss zzz") ?? AppLanguage.Text("Unknown");
    private static string FormatAverage(double? value) => value?.ToString("0.0") ?? AppLanguage.Text("Unknown");

    public async Task<string> GetDetailAsync(GachaReadOnlyRow row, CancellationToken cancellationToken)
    {
        string detail = row.Detail + "\n\n" + row.DetailText;
        if (row.Reference is not GachaFactReference reference || readRevisions is null) return detail;
        IReadOnlyList<GachaRevisionItem> revisions = await readRevisions(reference, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (revisions.Count == 0) return detail + AppLanguage.Text("\n\nNo local revisions.");
        return detail + AppLanguage.Text("\n\nLocal revisions\n") + string.Join("\n\n", revisions.Reverse().Select(revision =>
            $"{FormatTime(revision.CreatedAt)} · {revision.ChangeKind switch
            {
                EntityChangeKind.Insert => AppLanguage.Text("Added"), EntityChangeKind.Update => AppLanguage.Text("Updated"),
                EntityChangeKind.Delete => AppLanguage.Text("Deleted"), _ => AppLanguage.Text("Unknown")
            }}\n变更前：{RevisionRecord(revision.Before)}\n变更后：{RevisionRecord(revision.After)}"));
    }

    private static string RevisionRecord(GachaRecord? record) => record is null ? AppLanguage.Text("None") :
        AppLanguage.Format($"{record.ItemName ?? AppLanguage.Text("Unknown item")} ({record.ItemId ?? AppLanguage.Text("Unknown ID")}) · {record.ItemType ?? AppLanguage.Text("Unknown type")} · {record.RankType?.ToString() ?? AppLanguage.Text("Unknown")}-star · {FormatPool(record)} · {FormatTime(record.Time)} · {FormatOrigin(record.Provenance.Origin)}");

    private GachaReadOnlyRow ToRow(GachaRecord record) => new(
        record.SourceRecordId,
        GachaDisplayNames.RecordName(record, DisplayNames),
        record.RankType is int rank ? AppLanguage.Format($"{rank}-star") : AppLanguage.Text("Unknown rarity"),
        record.Time.ToString("yyyy-MM-dd HH:mm:ss zzz"),
        FormatPool(record),
        FormatOrigin(record.Provenance.Origin),
        new(record.ItemId, record.System == GachaSystem.Ode ? null : cachedIconPath(record.ItemId)) { Game = record.MetadataGame })
        {
            Reference = new(record.GameAccountId, record.ExternalRecordId),
            ItemType = GachaDisplayNames.ItemType(record.ItemType),
            Rarity = record.RankType,
            DetailText = AppLanguage.Format($"Record ID: {record.SourceRecordId}\nItem ID: {record.ItemId ?? AppLanguage.Text("Unknown")}\nItem type: {GachaDisplayNames.ItemType(record.ItemType) ?? AppLanguage.Text("Unknown")}") +
                (record.ScheduleId is null ? "" : AppLanguage.Format($"\nSchedule: {record.ScheduleId}\nBanner ID: {record.GachaType}"))
        };

    private static string FormatPool(GachaRecord record) => GachaPoolLabels.DisplayName(GachaPoolGroupResolver.Resolve(record));

    private static string FormatOrigin(DataOrigin origin) => DataOriginLabels.Format(origin, forGacha: true);
}
