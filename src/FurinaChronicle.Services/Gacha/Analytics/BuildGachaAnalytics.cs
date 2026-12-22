// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Gacha.Metadata;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Gacha.Abstractions;

namespace FurinaChronicle.Services.Gacha.Analytics;

public sealed class BuildGachaAnalytics
{
    private readonly IGachaRecordRepository repository;
    private readonly IGachaItemMetadataProvider metadataProvider;
    private readonly IGachaEventCatalog eventCatalog;

    private static readonly HashSet<string> StandardCharacterIds =
    [
        "10000003", // Jean
        "10000016", // Diluc
        "10000035", // Qiqi
        "10000041", // Mona
        "10000042", // Keqing
        "10000069", // Tighnari
        "10000079", // Dehya
        "10000109"  // Yumemizuki Mizuki
    ];

    private static readonly HashSet<string> StandardWeaponIds =
    [
        "11501", // Aquila Favonia
        "11502", // Skyward Blade
        "12501", // Skyward Pride
        "12502", // Wolf's Gravestone
        "13502", // Skyward Spine
        "13505", // Primordial Jade Winged-Spear
        "14501", // Skyward Atlas
        "14502", // Lost Prayer to the Sacred Winds
        "15501", // Skyward Harp
        "15502"  // Amos' Bow
    ];

    public BuildGachaAnalytics(
        IGachaRecordRepository repository,
        IGachaItemMetadataProvider metadataProvider)
        : this(repository, metadataProvider, EmptyGachaEventCatalog.Instance)
    {
    }

    public BuildGachaAnalytics(
        IGachaRecordRepository repository,
        IGachaItemMetadataProvider metadataProvider,
        IGachaEventCatalog eventCatalog)
    {
        this.repository = repository;
        this.metadataProvider = metadataProvider;
        this.eventCatalog = eventCatalog;
    }

    public Task<GachaAnalyticsReport> ExecuteAsync(
        GachaRecordQuery query,
        CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(
            query,
            GachaAnalyticsComponents.All,
            cancellationToken);
    }

    public async Task<GachaAnalyticsReport> ExecuteAsync(
        GachaRecordQuery query,
        GachaAnalyticsComponents components,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteAsync(
            query,
            components,
            accountRegions: null,
            cancellationToken);
    }

    public async Task<GachaAnalyticsReport> ExecuteAsync(
        GachaRecordQuery query,
        GachaAnalyticsComponents components,
        IReadOnlyDictionary<Guid, GameServerRegion>? accountRegions,
        CancellationToken cancellationToken = default,
        TimeSpan? calendarOffset = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        query.Validate();
        GachaRecordQuery analyticsQuery = query with
        {
            Offset = 0,
            Limit = null,
            SortOrder = GachaRecordSortOrder.OldestFirst
        };
        IReadOnlyList<GachaRecord> records =
            await repository.QueryAsync(analyticsQuery, cancellationToken);
        bool needsMetadata = components.HasFlag(GachaAnalyticsComponents.Pools) ||
            components.HasFlag(GachaAnalyticsComponents.History) ||
            components.HasFlag(GachaAnalyticsComponents.Items);
        Dictionary<string, GachaItemMetadata?> metadata =
            new(StringComparer.Ordinal);
        if (needsMetadata)
        {
            (
                IReadOnlyList<GachaRecord> resolvedRecords,
                Dictionary<string, GachaItemMetadata?> resolvedMetadata) =
                await ResolveMetadataAsync(records, cancellationToken);
            records = resolvedRecords;
            metadata = resolvedMetadata;
        }

        bool singleAccount = query.GameAccountIds.Distinct().Take(2).Count() == 1;
        IReadOnlyList<GachaPoolStatistics> pools =
            components.HasFlag(GachaAnalyticsComponents.Pools)
                ? records
                    .GroupBy(GachaPoolGroupResolver.Resolve)
                    .Select(group => BuildPoolStatistics(group.Key, group, metadata, singleAccount))
                    .OrderBy(statistics => GetPoolOrder(statistics.PoolGroup))
                    .ToArray()
                : [];
        IReadOnlyList<GachaHistoryPeriod> history = [];
        if (components.HasFlag(GachaAnalyticsComponents.History))
        {
            var eventPeriods = new List<GachaEventPeriod>();
            foreach (GachaGame game in records.Select(record => record.MetadataGame).Distinct())
            {
                eventPeriods.AddRange(await eventCatalog.GetAllAsync(game, cancellationToken));
            }
            history = BuildHistory(
                records,
                metadata,
                eventPeriods,
                accountRegions);
        }
        IReadOnlyList<GachaCalendarDay> calendar =
            components.HasFlag(GachaAnalyticsComponents.Calendar)
                ? BuildCalendar(records, calendarOffset)
                : [];
        IReadOnlyList<GachaItemStatistics> items =
            components.HasFlag(GachaAnalyticsComponents.Items)
                ? BuildItems(records, metadata)
                : [];

        return new GachaAnalyticsReport(
            pools,
            history,
            calendar,
            items,
            records.Sum(GetPullCount));
    }

    private async Task<(
        IReadOnlyList<GachaRecord> Records,
        Dictionary<string, GachaItemMetadata?> Metadata)> ResolveMetadataAsync(
        IReadOnlyList<GachaRecord> records,
        CancellationToken cancellationToken)
    {
        var metadataById = new Dictionary<string, GachaItemMetadata?>(
            StringComparer.Ordinal);
        var metadataByName = new Dictionary<string, GachaItemMetadata?>(
            StringComparer.Ordinal);
        var resolvedRecords = new List<GachaRecord>(records.Count);

        foreach (GachaRecord record in records)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GachaItemMetadata? item = null;
            if (!string.IsNullOrWhiteSpace(record.ItemId))
            {
                string itemId = record.ItemId.Trim();
                if (!metadataById.TryGetValue(GetItemKey(record), out item))
                {
                    item = await metadataProvider.FindByIdAsync(
                        record.MetadataGame,
                        itemId,
                        cancellationToken);
                    metadataById.Add(GetItemKey(record), item);
                }
            }
            else if (!string.IsNullOrWhiteSpace(record.ItemName))
            {
                string itemName = record.ItemName.Trim();
                if (!metadataByName.TryGetValue(itemName, out item))
                {
                    item = await metadataProvider.FindByNameAsync(
                        record.MetadataGame,
                        itemName,
                        cancellationToken);
                    metadataByName.Add(itemName, item);
                }
                if (item is not null)
                {
                    metadataById.TryAdd(GetItemKey(record with { ItemId = item.ItemId }), item);
                }
            }

            resolvedRecords.Add(item is null
                ? record
                : record with
                {
                    ItemId = item.ItemId,
                    ItemName = string.IsNullOrWhiteSpace(record.ItemName)
                        ? item.Name
                        : record.ItemName.Trim(),
                    ItemType = record.System == GachaSystem.Ode || string.IsNullOrWhiteSpace(record.ItemType)
                        ? item.ItemType
                        : record.ItemType.Trim(),
                    RankType = record.RankType ?? item.RankType
                });
        }

        return (resolvedRecords, metadataById);
    }

    private static GachaPoolStatistics BuildPoolStatistics(
        GachaPoolGroup pool,
        IEnumerable<GachaRecord> source,
        IReadOnlyDictionary<string, GachaItemMetadata?> metadata,
        bool singleAccount)
    {
        GachaRecord[] records = source
            .OrderBy(record => record.Time)
            .ThenBy(record => record.ExternalRecordId.Length)
            .ThenBy(record => record.ExternalRecordId, StringComparer.Ordinal)
            .ToArray();
        int total = records.Sum(GetPullCount);
        int fiveCount = records.Count(record => record.RankType == 5);
        int fourCount = records.Count(record => record.RankType == 4);
        int threeCount = records.Count(record => record.RankType == 3);
        var fiveStarPities = new List<int>();
        var limitedFiveStarPities = new List<int>();
        var fiveStarHistory = new List<FiveStarGacha>();
        var limitedFiveStarHistory = new List<LimitedFiveStarGacha>();
        int? sinceFive = null;
        int? sinceFour = null;

        OdePoolStatistics? ode = pool is GachaPoolGroup.StandardOde or GachaPoolGroup.EventOde
            ? BuildOdeStatistics(pool, records, metadata, singleAccount) : null;
        if (ode?.TopRank == 5)
        {
            sinceFive = ode.SinceTop;
            fiveStarPities.AddRange(ode.History.Where(item => !item.FromStart && item.Interval.HasValue).Select(item => item.Interval!.Value));
            fiveStarHistory.AddRange(ode.History.Select(item => new FiveStarGacha(
                item.GameAccountId, item.ExternalRecordId, item.ItemName, item.ItemId, item.IconUrl, item.Time, item.Interval) { FromStart = item.FromStart }));
        }
        else if (ode?.TopRank == 4)
        {
            sinceFour = ode.SinceTop;
        }

        var prayerAccounts = ode is null ? records.GroupBy(record => record.GameAccountId) : [];
        foreach (IGrouping<Guid, GachaRecord> accountRecords in prayerAccounts)
        {
            int accountSinceFive = 0;
            int accountSinceFour = 0;
            int accountSinceLimitedFive = 0;
            bool firstFive = true, firstLimited = true;
            bool hasFiveStarBoundary = false;
            bool hasFourStarBoundary = false;
            bool hasLimitedFiveStarBoundary = false;
            foreach (GachaRecord record in accountRecords)
            {
                int count = GetPullCount(record);
                accountSinceFive += count;
                accountSinceFour += count;
                accountSinceLimitedFive += count;
                if (record.RankType == 5)
                {
                    int? completedInterval = null;
                    if (count == 1 && hasFiveStarBoundary &&
                        IsValidFiveStarInterval(pool, accountSinceFive))
                    {
                        completedInterval = accountSinceFive;
                        fiveStarPities.Add(accountSinceFive);
                    }
                    fiveStarHistory.Add(new FiveStarGacha(
                        record.GameAccountId,
                        record.ExternalRecordId,
                        GetItemName(record, metadata),
                        record.ItemId,
                        GetIconUrl(record, metadata),
                        record.Time,
                        firstFive ? accountSinceFive : completedInterval) { FromStart = firstFive });
                    firstFive = false;
                    hasFiveStarBoundary = count == 1;
                    accountSinceFive = 0;

                    if (IsLimitedFiveStar(record, pool))
                    {
                        int? completedLimitedInterval = null;
                        if (count == 1 && hasLimitedFiveStarBoundary &&
                            IsValidLimitedFiveStarInterval(
                                pool,
                                accountSinceLimitedFive))
                        {
                            completedLimitedInterval = accountSinceLimitedFive;
                            limitedFiveStarPities.Add(completedLimitedInterval.Value);
                        }
                        limitedFiveStarHistory.Add(new LimitedFiveStarGacha(
                            record.GameAccountId,
                            record.ExternalRecordId,
                            GetItemName(record, metadata),
                            record.ItemId,
                            GetIconUrl(record, metadata),
                            record.Time,
                            firstLimited ? accountSinceLimitedFive : completedLimitedInterval) { FromStart = firstLimited });
                        firstLimited = false;
                        hasLimitedFiveStarBoundary = count == 1;
                        accountSinceLimitedFive = 0;
                    }
                }
                if (record.RankType == 4)
                {
                    hasFourStarBoundary = count == 1;
                    accountSinceFour = 0;
                }
            }
            if (singleAccount)
            {
                sinceFive = hasFiveStarBoundary ? accountSinceFive : null;
                sinceFour = hasFourStarBoundary ? accountSinceFour : null;
            }
        }

        return new GachaPoolStatistics(
            pool,
            GachaPoolGroupResolver.GetDisplayName(pool),
            total,
            records.FirstOrDefault()?.Time,
            records.LastOrDefault()?.Time,
            fiveCount,
            fourCount,
            threeCount,
            Percentage(fiveCount, total),
            Percentage(fourCount, total),
            Percentage(threeCount, total),
            fiveStarPities.Count == 0 ? null : fiveStarPities.Average(),
            limitedFiveStarPities.Count == 0
                ? null
                : limitedFiveStarPities.Average(),
            fiveStarPities.Count == 0 ? null : fiveStarPities.Min(),
            fiveStarPities.Count == 0 ? null : fiveStarPities.Max(),
            sinceFive,
            sinceFour,
            fiveStarHistory
                .OrderByDescending(item => item.Time)
                .ThenByDescending(item => item.ExternalRecordId.Length)
                .ThenByDescending(
                    item => item.ExternalRecordId,
                    StringComparer.Ordinal)
                .ToArray(),
            limitedFiveStarHistory
                .OrderByDescending(item => item.Time)
                .ThenByDescending(item => item.ExternalRecordId.Length)
                .ThenByDescending(
                    item => item.ExternalRecordId,
                    StringComparer.Ordinal)
                .ToArray(),
            records
                .GroupBy(GetItemKey, StringComparer.Ordinal)
                .Select(group =>
                {
                    GachaRecord first = group.First();
                    return new GachaPoolItemCount(
                        GetItemName(first, metadata),
                        first.ItemId,
                        GetIconUrl(first, metadata),
                        first.RankType,
                        group.Count());
                })
                .OrderByDescending(item => item.RankType)
                .ThenByDescending(item => item.Count)
                .ThenBy(item => item.ItemName, StringComparer.Ordinal)
                .ToArray()) { Ode = ode };
    }

    private static OdePoolStatistics BuildOdeStatistics(
        GachaPoolGroup pool, GachaRecord[] records,
        IReadOnlyDictionary<string, GachaItemMetadata?> metadata, bool singleAccount)
    {
        int top = pool == GachaPoolGroup.StandardOde ? 4 : 5;
        int secondaryLimit = top == 4 ? 5 : 10;
        int? sinceTop = null, sinceSecondary = null;
        var history = new List<OdePrize>();
        foreach (var account in records.GroupBy(record => record.GameAccountId))
        {
            bool first = true;
            int high = 0;
            int? low = null;
            foreach (var record in account)
            {
                high++;
                low++;
                if (record.RankType == top)
                {
                    history.Add(new OdePrize(record.GameAccountId, record.ExternalRecordId,
                        GetItemName(record, metadata), record.ItemId, GetIconUrl(record, metadata),
                        record.Time, first || high <= OdePoolStatistics.TopLimit ? high : null, first));
                    first = false;
                    high = 0;
                }
                if (record.RankType >= top - 1) low = 0;
            }
            if (singleAccount)
            {
                sinceTop = !first && high < OdePoolStatistics.TopLimit ? high : null;
                sinceSecondary = low < secondaryLimit ? low : null;
            }
        }
        return new(top, secondaryLimit, records.Count(record => record.RankType == 2),
            sinceTop, sinceSecondary, history.OrderByDescending(item => item.Time)
                .ThenByDescending(item => item.ExternalRecordId.Length)
                .ThenByDescending(item => item.ExternalRecordId, StringComparer.Ordinal).ToArray());
    }

    private static IReadOnlyList<GachaHistoryPeriod> BuildHistory(
        IReadOnlyList<GachaRecord> records,
        IReadOnlyDictionary<string, GachaItemMetadata?> metadata,
        IReadOnlyList<GachaEventPeriod> eventPeriods,
        IReadOnlyDictionary<Guid, GameServerRegion>? accountRegions)
    {
        IReadOnlyDictionary<string, int> resolvedGachaTypes =
            ResolveHistoryGachaTypes(records, eventPeriods);
        GachaHistoryRecordMatch[] matches = records
            .Select(record => MatchEventPeriod(
                record,
                eventPeriods,
                accountRegions,
                resolvedGachaTypes))
            .ToArray();

        IEnumerable<GachaHistoryPeriod> matched = matches
            .Where(match => match.EventPeriod is not null)
            .GroupBy(match => match.EventPeriod!.Id, StringComparer.Ordinal)
            .Select(group =>
            {
                GachaHistoryRecordMatch first = group.First();
                GachaEventPeriod period = first.EventPeriod!;
                GachaRecord[] periodRecords = group
                    .Select(match => match.Record)
                    .ToArray();
                return new GachaHistoryPeriod(
                    period,
                    group.Min(match => match.MatchQuality),
                    period.StartsAt,
                    period.EndsAt,
                    period.PoolGroup,
                    GachaPoolGroupResolver.GetDisplayName(period.PoolGroup),
                    periodRecords.Sum(GetPullCount),
                    periodRecords
                        .Select(record => record.GameAccountId)
                        .Distinct()
                        .ToArray(),
                    BuildHistoryItems(periodRecords, metadata));
            });

        IEnumerable<GachaHistoryPeriod> unmatched = matches
            .Where(match => match.EventPeriod is null)
            .GroupBy(match => new
            {
                match.Record.ScheduleId,
                Date = match.Record.ScheduleId is null ? DateOnly.FromDateTime(match.Record.Time.Date) : default,
                Pool = GachaPoolGroupResolver.Resolve(match.Record)
            })
            .Select(group =>
            {
                GachaRecord[] periodRecords = group
                    .Select(match => match.Record)
                    .ToArray();
                return new GachaHistoryPeriod(
                    null,
                    GachaEventMatchQuality.Unmatched,
                    periodRecords.Min(record => record.Time),
                    periodRecords.Max(record => record.Time),
                    group.Key.Pool,
                    GachaPoolGroupResolver.GetDisplayName(group.Key.Pool),
                    periodRecords.Sum(GetPullCount),
                    periodRecords
                        .Select(record => record.GameAccountId)
                        .Distinct()
                        .ToArray(),
                    BuildHistoryItems(periodRecords, metadata)) { ScheduleId = group.Key.ScheduleId };
            });

        return matched
            .Concat(unmatched)
            .OrderByDescending(period => period.StartTime)
            .ThenBy(period => GetPoolOrder(period.PoolGroup))
            .ToArray();
    }

    private static IReadOnlyList<GachaHistoryItem> BuildHistoryItems(
        IReadOnlyList<GachaRecord> records,
        IReadOnlyDictionary<string, GachaItemMetadata?> metadata)
    {
        return records
            .GroupBy(GetItemKey)
            .Select(items =>
            {
                GachaRecord first = items.First();
                return new GachaHistoryItem(
                    GetItemName(first, metadata),
                    first.ItemId,
                    GetIconUrl(first, metadata),
                    first.RankType,
                    items.Count());
            })
            .OrderByDescending(item => item.RankType)
            .ThenByDescending(item => item.Count)
            .ThenBy(item => item.ItemName, StringComparer.Ordinal)
            .ToArray();
    }

    private static GachaHistoryRecordMatch MatchEventPeriod(
        GachaRecord record,
        IReadOnlyList<GachaEventPeriod> eventPeriods,
        IReadOnlyDictionary<Guid, GameServerRegion>? accountRegions,
        IReadOnlyDictionary<string, int> resolvedGachaTypes)
    {
        GameServerRegion region = accountRegions is not null &&
            accountRegions.TryGetValue(record.GameAccountId, out GameServerRegion value)
                ? value
                : GameServerRegion.Unknown;
        if (record.System == GachaSystem.Ode)
        {
            var period = OdeGachaEventMatcher.Match(record, eventPeriods, region);
            return new(record, period, period is null ? GachaEventMatchQuality.Unmatched :
                region == GameServerRegion.Unknown ? GachaEventMatchQuality.RegionUnverified : GachaEventMatchQuality.Verified);
        }
        GachaPoolGroup poolGroup = GachaPoolGroupResolver.Resolve(record);
        GachaEventPeriod[] candidates = eventPeriods
            .Where(period =>
                period.PoolGroup == poolGroup &&
                period.Contains(record.Time) &&
                period.Supports(region))
            .OrderBy(period => period.StartsAt)
            .ThenBy(period => period.Id, StringComparer.Ordinal)
            .ToArray();
        GachaEventPeriod? eventPeriod = candidates.FirstOrDefault(period =>
                resolvedGachaTypes.TryGetValue(period.Id, out int gachaType) &&
                string.Equals(
                    GetHistoryGachaType(record),
                    gachaType.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    StringComparison.Ordinal))
            ?? candidates.FirstOrDefault();

        return new GachaHistoryRecordMatch(
            record,
            eventPeriod,
            eventPeriod is null
                ? GachaEventMatchQuality.Unmatched
                : region == GameServerRegion.Unknown
                    ? GachaEventMatchQuality.RegionUnverified
                    : GachaEventMatchQuality.Verified);
    }

    private static IReadOnlyDictionary<string, int> ResolveHistoryGachaTypes(
        IReadOnlyList<GachaRecord> records,
        IReadOnlyList<GachaEventPeriod> eventPeriods)
    {
        var result = eventPeriods
            .Where(period => period.Game == GachaGame.GenshinImpact && period.Banners.Count == 1)
            .ToDictionary(
                period => period.Id,
                period => period.Banners[0].GachaType,
                StringComparer.Ordinal);

        foreach (IGrouping<(DateTimeOffset Start, DateTimeOffset End),
                     GachaEventPeriod> window in eventPeriods
            .Where(period =>
                period.PoolGroup == GachaPoolGroup.CharacterEvent &&
                period.Banners.Count == 1)
            .GroupBy(period => (period.StartsAt, period.EndsAt)))
        {
            GachaEventPeriod[] pair = window
                .OrderBy(period => result[period.Id])
                .Take(2)
                .ToArray();
            if (pair.Length != 2)
            {
                continue;
            }

            int firstType = result[pair[0].Id];
            int secondType = result[pair[1].Id];
            int directEvidence = CountHistoryPoolEvidence(
                    records,
                    pair[0],
                    firstType) +
                CountHistoryPoolEvidence(records, pair[1], secondType);
            int swappedEvidence = CountHistoryPoolEvidence(
                    records,
                    pair[0],
                    secondType) +
                CountHistoryPoolEvidence(records, pair[1], firstType);
            if (swappedEvidence > directEvidence)
            {
                result[pair[0].Id] = secondType;
                result[pair[1].Id] = firstType;
            }
        }

        return result;
    }

    private static int CountHistoryPoolEvidence(
        IReadOnlyList<GachaRecord> records,
        GachaEventPeriod period,
        int gachaType)
    {
        GachaEventBanner banner = period.Banners[0];
        HashSet<string> itemIds = banner.UpFiveStarItemIds
            .Concat(banner.UpFourStarItemIds)
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> itemNames = banner.FeaturedItems
            .Select(item => item.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToHashSet(StringComparer.Ordinal);
        string type = gachaType.ToString(
            System.Globalization.CultureInfo.InvariantCulture);
        return records.Count(record =>
            string.Equals(
                GetHistoryGachaType(record),
                type,
                StringComparison.Ordinal) &&
            period.Contains(record.Time) &&
            ((!string.IsNullOrWhiteSpace(record.ItemId) &&
                    itemIds.Contains(record.ItemId)) ||
                (!string.IsNullOrWhiteSpace(record.ItemName) &&
                    itemNames.Contains(record.ItemName))));
    }

    private static string? GetHistoryGachaType(GachaRecord record) =>
        string.IsNullOrWhiteSpace(record.GachaType)
            ? record.UigfGachaType
            : record.GachaType;

    private static bool IsLimitedFiveStar(
        GachaRecord record,
        GachaPoolGroup pool)
    {
        if (record.RankType != 5 ||
            string.IsNullOrWhiteSpace(record.ItemId))
        {
            return false;
        }

        string itemId = record.ItemId.Trim();
        return pool switch
        {
            GachaPoolGroup.CharacterEvent =>
                !StandardCharacterIds.Contains(itemId),
            GachaPoolGroup.WeaponEvent =>
                !StandardWeaponIds.Contains(itemId),
            _ => false
        };
    }

    private static bool IsValidFiveStarInterval(
        GachaPoolGroup pool,
        int pulls)
    {
        int maximum = pool == GachaPoolGroup.WeaponEvent ? 80 : 90;
        return pulls is > 0 && pulls <= maximum;
    }

    private static bool IsValidLimitedFiveStarInterval(
        GachaPoolGroup pool,
        int pulls)
    {
        int maximum = pool == GachaPoolGroup.WeaponEvent ? 160 : 180;
        return pulls is > 0 && pulls <= maximum;
    }

    private static IReadOnlyList<GachaCalendarDay> BuildCalendar(
        IReadOnlyList<GachaRecord> records,
        TimeSpan? displayOffset)
    {
        var grouped = records
            .GroupBy(record => DateOnly.FromDateTime(
                displayOffset is TimeSpan offset ? record.Time.ToOffset(offset).Date : record.Time.Date))
            .Select(group => new
            {
                Date = group.Key,
                Total = group.Sum(GetPullCount),
                Five = group.Count(record => record.RankType == 5),
                Four = group.Count(record => record.RankType == 4)
            })
            .ToArray();
        int maximum = grouped.Length == 0 ? 0 : grouped.Max(day => day.Total);

        return grouped
            .Select(day => new GachaCalendarDay(
                day.Date,
                day.Total,
                day.Five,
                day.Four,
                GetIntensity(day.Total, maximum)))
            .OrderBy(day => day.Date)
            .ToArray();
    }

    private static IReadOnlyList<GachaItemStatistics> BuildItems(
        IReadOnlyList<GachaRecord> records,
        IReadOnlyDictionary<string, GachaItemMetadata?> metadata)
    {
        return records
            .GroupBy(GetItemKey, StringComparer.Ordinal)
            .Select(group =>
            {
                GachaRecord first = group.First();
                return new GachaItemStatistics(
                    group.Key,
                    GetItemName(first, metadata),
                    first.ItemId,
                    first.ItemType,
                    GetIconUrl(first, metadata),
                    first.RankType,
                    group.Count(),
                    group
                        .OrderByDescending(record => record.Time)
                        .Select(record => record.Time)
                        .ToArray());
            })
            .OrderByDescending(item => item.RankType)
            .ThenByDescending(item => item.Count)
            .ThenBy(item => item.ItemName, StringComparer.Ordinal)
            .ToArray();
    }

    private static int GetPullCount(GachaRecord record)
    {
        return Math.Max(1, record.Count);
    }

    private static string GetItemKey(GachaRecord record)
    {
        if (!string.IsNullOrWhiteSpace(record.ItemId))
        {
            return record.System == GachaSystem.Ode ? $"ugc:id:{record.ItemId.Trim()}" : $"id:{record.ItemId.Trim()}";
        }
        return $"name:{record.ItemName?.Trim() ?? "未知物品"}|{record.RankType}";
    }

    private static string GetItemName(
        GachaRecord record,
        IReadOnlyDictionary<string, GachaItemMetadata?> metadata)
    {
        if (!string.IsNullOrWhiteSpace(record.ItemName))
        {
            return record.ItemName.Trim();
        }
        if (record.ItemId is not null &&
            metadata.TryGetValue(
                GetItemKey(record),
                out GachaItemMetadata? item) &&
            item is not null)
        {
            return item.Name;
        }
        return $"物品 {record.ItemId ?? "未知"}";
    }

    private static string? GetIconUrl(
        GachaRecord record,
        IReadOnlyDictionary<string, GachaItemMetadata?> metadata)
    {
        return record.ItemId is not null &&
            metadata.TryGetValue(
                GetItemKey(record),
                out GachaItemMetadata? item)
            ? item?.IconUrl
            : null;
    }

    private static double Percentage(int count, int total)
    {
        return total == 0 ? 0D : count * 100D / total;
    }

    private static int GetIntensity(int count, int maximum)
    {
        if (count <= 0 || maximum <= 0)
        {
            return 0;
        }
        return Math.Clamp(
            (int)Math.Ceiling(count * 5D / maximum),
            1,
            5);
    }

    private static int GetPoolOrder(GachaPoolGroup group)
    {
        return group switch
        {
            GachaPoolGroup.CharacterEvent => 0,
            GachaPoolGroup.WeaponEvent => 1,
            GachaPoolGroup.Chronicled => 2,
            GachaPoolGroup.Standard => 3,
            GachaPoolGroup.Novice => 4,
            GachaPoolGroup.EventOde => 5,
            GachaPoolGroup.StandardOde => 6,
            _ => 5
        };
    }

    private sealed record GachaHistoryRecordMatch(
        GachaRecord Record,
        GachaEventPeriod? EventPeriod,
        GachaEventMatchQuality MatchQuality);

    private sealed class EmptyGachaEventCatalog : IGachaEventCatalog
    {
        public static EmptyGachaEventCatalog Instance { get; } = new();

        public ValueTask<IReadOnlyList<GachaEventPeriod>> GetAllAsync(
            GachaGame game,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<IReadOnlyList<GachaEventPeriod>>([]);
        }
    }
}
