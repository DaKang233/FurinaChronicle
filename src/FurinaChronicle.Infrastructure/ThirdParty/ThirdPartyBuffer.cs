// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using SQLite;

namespace FurinaChronicle.Infrastructure.ThirdParty;

public enum ThirdPartySource { Hutao, Starward, Fufu }
public enum ThirdPartyDomain { Gacha, Achievements, Challenges, Diary }

public sealed class ThirdPartyGroup(string key, string label, string? uid)
{
    internal readonly List<GachaRecord> Pulls = [];
    internal readonly List<AchievementRecord> Progress = [];
    internal readonly List<ChallengeObservation> Seasons = [];
    internal readonly List<DiaryMonth> Months = [];
    internal Guid Placeholder { get; } = Guid.NewGuid();
    public string Key { get; } = key;
    public string Label { get; } = label;
    public string? Uid { get; } = uid;
    public IReadOnlyList<GachaRecord> Gacha => Pulls;
    public int LegacyHutaoOdeCount => Pulls.Count(HutaoReader.HasLegacyOdeTime);
    public IReadOnlyList<AchievementRecord> Achievements => Progress;
    public IReadOnlyList<ChallengeObservation> Challenges => Seasons;
    public IReadOnlyList<DiaryMonth> Diary => Months;
    public int Count(ThirdPartyDomain domain) => domain switch
    {
        ThirdPartyDomain.Gacha => Pulls.Count,
        ThirdPartyDomain.Achievements => Progress.Count,
        ThirdPartyDomain.Challenges => Seasons.Count,
        ThirdPartyDomain.Diary => Months.Count,
        _ => throw new ArgumentOutOfRangeException(nameof(domain))
    };
}

// Contains only parsed gameplay facts. The connection belongs to the isolated scan.
public sealed class ThirdPartyBuffer(SQLiteConnection db, ThirdPartySource source, DateTimeOffset importedAt)
{
    private readonly Dictionary<string, ThirdPartyGroup> groups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> skipped = [];
    private int count;
    public DateTimeOffset ImportedAt { get; } = importedAt;
    public ThirdPartySource Source { get; } = source;
    public IReadOnlyList<ThirdPartyGroup> Groups => groups.Values.ToList();
    public IReadOnlyDictionary<string, int> Skipped => skipped;

    public bool HasTable(string table, params string[] columns)
    {
        if (!table.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ||
            db.ExecuteScalar<int>("SELECT count(*) FROM pragma_table_list WHERE schema='main' AND type='table' AND name=? COLLATE NOCASE", table) != 1)
            return false;
        var available = db.GetTableInfo(table).Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return columns.All(available.Contains);
    }

    public void Skip(string reason, int count = 1)
    {
        if (count > 0) skipped[reason] = checked(skipped.GetValueOrDefault(reason) + count);
    }

    private ThirdPartyGroup? Account(string uid)
    {
        if (!GameUidValidation.IsValidUid(uid))
        {
            Skip("账号 UID 无效或服务器无法识别");
            return null;
        }
        string key = "uid:" + uid;
        if (!groups.TryGetValue(key, out var group))
            groups.Add(key, group = new(key, $"UID {uid}", uid));
        Limit(1);
        return group;
    }

    private void Limit(int added)
    {
        count = checked(count + added);
        if (count > 500000 || groups.Count > 500)
            throw new InvalidDataException("导入数据过多，请按账号拆分来源文件。");
    }

    public void Gacha(string uid, GachaRecord record)
    {
        if (record.Time <= DateTimeOffset.UnixEpoch || record.Count != 1 ||
            !long.TryParse(record.ExternalRecordId, out long id) || id <= 0 ||
            !record.ExternalRecordId.All(char.IsAsciiDigit) ||
            !int.TryParse(record.ItemId, out int item) || item <= 0 ||
            record.GachaType is not ("100" or "200" or "301" or "302" or "400" or "500") ||
            record.RankType is < 3 or > 5)
        {
            Skip("抽卡编号、物品、卡池、时间或星级无效");
            return;
        }
        Account(uid)?.Pulls.Add(record with
        {
            GameAccountId = Guid.Empty,
            UigfGachaType = record.GachaType == "400" ? "301" : record.GachaType,
            Provenance = Provenance(null)
        });
    }

    internal static DateTimeOffset GachaServerTime(string uid, DateTime localTime) =>
        new(localTime, TimeSpan.FromHours(GameServerRegionResolver.Resolve(uid) switch
        {
            GameServerRegion.America => -5,
            GameServerRegion.Europe => 1,
            _ => 8
        }));

    internal void Ode(string uid, GachaRecord raw, string? isUp)
    {
        if (raw.System != GachaSystem.Ode || !Positive(raw.ExternalRecordId) ||
            !Positive(raw.ItemId) || !Positive(raw.ScheduleId) || isUp is not (null or "0" or "1") ||
            raw.Time.Year < 2025 || raw.UigfGachaType != GachaSystems.NormalizeType(raw.GachaType!))
        {
            Skip("颂愿编号、物品、期次、卡池、UP 标记或时间无效");
            return;
        }

        var record = ThirdPartyItemCatalog.Enrich(raw with
        {
            ExternalRecordId = GachaSystems.RecordId(GachaSystem.Ode, raw.ExternalRecordId),
            // Hutao also writes zero when importing a record without the UP flag.
            IsUp = isUp switch { "1" => 1, "0" when Source == ThirdPartySource.Starward => 0, _ => null },
            Provenance = Provenance(null),
        });
        if (!GachaSystems.ValidRank(record.GachaType, record.RankType))
        {
            Skip("颂愿物品星级未知或与卡池不符，请更新物品目录后重试");
            return;
        }
        GachaSystems.Validate(record);
        Account(uid)?.Pulls.Add(record);

        static bool Positive(string? value) =>
            GachaSystems.IsNumber(value) && long.TryParse(value, out long number) && number > 0;
    }

    public void Achievements(string key, string label, string? uid, IEnumerable<AchievementRecord> records)
    {
        if (uid is not null && !GameUidValidation.IsValidUid(uid))
        {
            Skip("成就档案 UID 无效");
            return;
        }
        var group = new ThirdPartyGroup("achievement:" + key, label, uid);
        var ids = new HashSet<int>();
        foreach (var record in records)
        {
            if (record.Origin != DataOrigin.StandardImport || !record.IsValid() || !ids.Add(record.Id))
            {
                Skip("成就档案存在无效值或重复编号，请先在来源程序中核对");
                return;
            }
            group.Progress.Add(record);
            Limit(1);
        }
        if (group.Progress.Count != 0 && !groups.TryAdd(group.Key, group))
            throw new InvalidDataException("来源中的成就档案标识重复。");
    }

    public void Diary(string uid, DiaryMonth month)
    {
        if (Source != ThirdPartySource.Starward || month.StarwardImportedAt is null || !month.IsComplete())
        {
            Skip("札记缺少必要明细或月报金额不一致");
            return;
        }
        Limit(month.Entries.Count);
        Account(uid)?.Months.Add(month);
    }

    public void Abyss(string uid, SpiralAbyssSnapshot snapshot, DateTimeOffset? observedAt) =>
        AddSeason(uid, account => new(ChallengeObservationId.New(), account, ChallengeMode.SpiralAbyss,
            snapshot.SeasonId, snapshot.PeriodStart, snapshot.PeriodEnd, DataCompleteness.Complete,
            snapshot.Floors, Provenance(observedAt), spiralAbyssStatistics: snapshot.Statistics));

    public void Challenge(string uid, ChallengeModeSnapshot snapshot, DateTimeOffset? observedAt) =>
        AddSeason(uid, account => new(ChallengeObservationId.New(), account, snapshot.Mode,
            snapshot.SeasonId, snapshot.PeriodStart, snapshot.PeriodEnd, snapshot.Completeness,
            [], Provenance(observedAt), snapshot.Stages, snapshot.Difficulty, snapshot.MedalCount,
            theaterStatistics: snapshot.TheaterStatistics, stygianStatistics: snapshot.StygianStatistics,
            multiplayerStages: snapshot.MultiplayerStages));

    private RecordProvenance Provenance(DateTimeOffset? observedAt) =>
        new(DataOrigin.StandardImport, new RecordTimestamps(ObservedAt: observedAt, ImportedAt: ImportedAt),
            new DataSourceReference(provider: Source switch
            {
                ThirdPartySource.Hutao => "hutao",
                ThirdPartySource.Starward => "starward",
                _ => "fufulauncher"
            }));

    private void AddSeason(string uid, Func<Guid, ChallengeObservation> create)
    {
        if (Account(uid) is not { } group) return;
        var item = create(group.Placeholder);
        if (item.PeriodStart is null || item.PeriodEnd is null || item.PeriodStart >= item.PeriodEnd ||
            !ChallengeSeasonCoverage.IsComplete(item))
            Skip("挑战期次缺少必要战绩");
        else group.Seasons.Add(item);
    }
}
