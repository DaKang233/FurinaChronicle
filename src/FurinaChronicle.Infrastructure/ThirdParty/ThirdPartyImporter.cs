// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Infrastructure.TravelersDiary;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.HistoryDomains;

namespace FurinaChronicle.Infrastructure.ThirdParty;

public sealed record ThirdPartyMapping(ThirdPartyGroup Group, GameAccount Target, ThirdPartyDomain Domain)
{
    public bool PreserveHutaoOdeUtc { get; init; }
}

public sealed record ThirdPartyResult(int Written, string? Error = null);

public sealed class ThirdPartyPlan
{
    private readonly Func<CancellationToken, Task<ThirdPartyResult>> commit;
    private int started;

    internal ThirdPartyPlan(ThirdPartyMapping mapping, int changes, int duplicates, int conflicts,
        string note, Func<CancellationToken, Task<ThirdPartyResult>> commit)
    {
        Mapping = mapping;
        Changes = changes;
        Duplicates = duplicates;
        Conflicts = conflicts;
        Note = note;
        this.commit = commit;
    }

    public ThirdPartyMapping Mapping { get; }
    public int Changes { get; }
    public int Duplicates { get; }
    public int Conflicts { get; }
    public string Note { get; }

    public async Task<ThirdPartyResult> ApplyAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (Changes == 0) return new(0);
        if (Interlocked.Exchange(ref started, 1) != 0)
            throw new InvalidOperationException("请重新预览后再提交。");
        try { return await commit(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            // Never forward SQL, source paths or untrusted strings to diagnostics.
            return new(0, "此批次未能写入。请核对目标账号和本地数据后重新预览。");
        }
    }
}

public sealed partial class ThirdPartyImporter(FurinaDatabase database, SqliteGachaAtomicChangeStore history)
{
    public async Task<IReadOnlyList<ThirdPartyPlan>> PreviewAsync(ThirdPartyScan scan,
        IReadOnlyList<ThirdPartyMapping> mappings, CancellationToken token = default)
    {
        var plans = new List<ThirdPartyPlan>();
        var destinations = new HashSet<(Guid, ThirdPartyDomain)>();
        var sources = new HashSet<(ThirdPartyGroup, ThirdPartyDomain)>();
        var accounts = new SqliteGameAccountRepository(database);
        string provider = ThirdPartyDatabase.Name(scan.File.Source);
        foreach (var mapping in mappings)
        {
            token.ThrowIfCancellationRequested();
            GameAccount target = mapping.Target;
            if (!scan.Groups.Contains(mapping.Group) || mapping.Group.Count(mapping.Domain) == 0 ||
                !sources.Add((mapping.Group, mapping.Domain)) || !destinations.Add((target.Id, mapping.Domain)))
                throw new InvalidDataException("请为每个目标账号的同类记录只选一个来源档案。多个档案可分次导入。");
            var live = await accounts.GetByIdAsync(target.Id, token);
            if (live?.RoleIdentity is not { NaturalIdentity: var identity } ||
                live.PlayerArchiveId != target.PlayerArchiveId || target.RoleIdentity?.NaturalIdentity != identity ||
                !GenshinGameRoleIdentity.TryCreate(live.Uid, live.ServerRegion, out var natural) || natural != identity ||
                (mapping.Group.Uid is { } uid && uid != live.Uid))
                throw new InvalidDataException("目标账号与来源 UID 不一致，或账号身份已变更。请重新选择。");
            plans.Add(mapping.Domain switch
            {
                ThirdPartyDomain.Gacha => await PlanGachaAsync(mapping, provider, token),
                ThirdPartyDomain.Achievements => await PlanAchievementsAsync(mapping, provider, token),
                ThirdPartyDomain.Challenges => await PlanChallengesAsync(mapping, provider, token),
                ThirdPartyDomain.Diary => await PlanDiaryAsync(mapping, token),
                _ => throw new InvalidDataException("未知的导入类别。")
            });
        }
        return plans.AsReadOnly();
    }

    private static ThirdPartyResult Result(ChangeExecutionStatus status, int affected) => status switch
    {
        ChangeExecutionStatus.Applied => new(affected),
        ChangeExecutionStatus.NoOp or ChangeExecutionStatus.AlreadyCommitted => new(0),
        ChangeExecutionStatus.NeedsConfirmation => new(0, "本机历史记录需要先清理空间，请处理后重试。"),
        _ => new(0, "本地记录或账号发生变化，请重新预览。")
    };

    private static string ConflictHint<T>(string label, IReadOnlyList<T> keys)
    {
        if (keys.Count == 0) return "";
        var ids = string.Join("、", keys.Take(20));
        return $"\n请核对{label} {ids}{(keys.Count > 20 ? " 等" : "")}。本次保留本地记录。";
    }

    private async Task<ThirdPartyPlan> PlanGachaAsync(ThirdPartyMapping mapping, string provider, CancellationToken token)
    {
        var target = mapping.Target;
        int legacyOdes = mapping.Group.LegacyHutaoOdeCount;
        IEnumerable<GachaRecord> pulls = mapping.Group.Gacha;
        if (legacyOdes > 0 && !mapping.PreserveHutaoOdeUtc)
        {
            // Reinterpret wall-clock components, keeping the scan and all existing facts immutable.
            pulls = pulls.Select(record => HutaoReader.HasLegacyOdeTime(record)
                ? record with { Time = ThirdPartyBuffer.GachaServerTime(target.Uid, record.Time.DateTime) }
                : record);
        }
        var groups = pulls.Select(ThirdPartyItemCatalog.Enrich)
            .ToLookup(g => g.ExternalRecordId, StringComparer.Ordinal);
        var repository = new SqliteGachaRecordRepository(database);
        var existing = (await repository.GetByExternalRecordIdsAsync(target.Id,
            groups.Select(g => g.Key).ToArray(), token)).ToDictionary(g => g.ExternalRecordId);
        var mutations = new List<GachaFactMutation>();
        var disputed = new List<string>();
        int conflicts = 0, duplicates = 0;
        foreach (var group in groups)
        {
            token.ThrowIfCancellationRequested();
            // An unknown rank matches either known rank, so it must never mask two different known ranks.
            var candidate = group.FirstOrDefault(item => item.IsUp.HasValue) ??
                group.FirstOrDefault(item => item.RankType.HasValue) ?? group.First();
            string label = candidate.System == GachaSystem.Ode ? $"颂愿 {candidate.SourceRecordId}" : group.Key;
            if (group.Any(item => !SamePull(candidate, item)))
            {
                conflicts += group.Count();
                disputed.Add(label);
                continue;
            }
            duplicates += group.Count() - 1;
            if (existing.TryGetValue(group.Key, out var old))
            {
                if (SamePull(ThirdPartyItemCatalog.Enrich(old), candidate)) duplicates++;
                else { conflicts++; disputed.Add(label); }
                continue;
            }
            var record = candidate with { GameAccountId = target.Id };
            mutations.Add(new(new(target.Id, record.ExternalRecordId), record));
        }
        var deleted = (await history.FindActiveTombstonesAsync(mutations.Select(m => m.Reference).ToArray(), token))
            .Select(w => w.Reference).ToHashSet();
        mutations.RemoveAll(m => deleted.Contains(m.Reference));
        var note = deleted.Count == 0 ? "" : $"另保留本地删除 {deleted.Count} 条";
        note += ConflictHint("抽卡 ID", disputed);
        if (legacyOdes > 0)
        {
            string rule = mapping.PreserveHutaoOdeUtc ? "保留原始 UTC 时间" : "按账号所在服区的当地时间解释";
            note = $"{legacyOdes:N0} 条旧版胡桃颂愿将{rule}。{note}";
        }
        return new(mapping, mutations.Count, duplicates, conflicts, note, async ct =>
        {
            var now = DateTimeOffset.UtcNow;
            var request = new GachaAtomicChangeRequest(OperationId.New(), DataChangeOperationKind.Import,
                DataOrigin.StandardImport, $"第三方导入 · {provider} · 抽卡记录", now, now, mutations)
                { ExpectedTarget = target };
            var result = await history.CommitAsync(request, ct);
            return Result(result.Status, result.AffectedRecordCount);
        });
    }

    // Display strings can differ between clients and languages.
    private static bool SamePull(GachaRecord a, GachaRecord b) =>
        a.ItemId == b.ItemId && a.Time == b.Time && a.Count == b.Count && a.GachaType == b.GachaType &&
        a.ScheduleId == b.ScheduleId && (a.IsUp == b.IsUp || a.IsUp is null || b.IsUp is null) &&
        (a.RankType == b.RankType || a.RankType is null || b.RankType is null);

    private async Task<ThirdPartyPlan> PlanAchievementsAsync(ThirdPartyMapping mapping, string provider, CancellationToken token)
    {
        var store = new SqliteAchievementStore(database);
        var plan = await AchievementPlan.PrepareExternalAsync(store, mapping.Target, provider, mapping.Group.Achievements, token);
        return new(mapping, plan.Changes.Count, plan.Unchanged, plan.Conflicts.Count,
            $"新增 {plan.Added}，更新 {plan.Updated}，保留手动冲突 {plan.ManualConflicts.Count}" +
            ConflictHint("成就 ID", plan.Conflicts), async ct =>
            {
                await store.ApplyAsync(plan, ct);
                return new(plan.Changes.Count);
            });
    }

    private async Task<ThirdPartyPlan> PlanChallengesAsync(ThirdPartyMapping mapping, string provider, CancellationToken token)
    {
        var target = mapping.Target;
        var saved = await history.GetChallengeObservationsAsync(target.Id, cancellationToken: token);
        var bySeason = saved.ToLookup(x => (x.Mode, x.SeasonId));
        var incoming = new List<ChallengeObservation>();
        var disputed = new List<string>();
        int equivalent = 0, covered = 0;
        int conflicts = 0, duplicates = 0;
        foreach (var group in mapping.Group.Challenges.GroupBy(x => (x.Mode, x.SeasonId)))
        {
            token.ThrowIfCancellationRequested();
            var item = group.First();
            string season = (item.Mode switch
            {
                ChallengeMode.SpiralAbyss => "深渊",
                ChallengeMode.ImaginariumTheater => "剧诗",
                _ => "幽境"
            }) + item.SeasonId;
            if (!ChallengeSeasonCoverage.IsComplete(item) || group.Skip(1).Any(x => Digest(x) != Digest(item)))
            {
                conflicts += group.Count();
                disputed.Add(season);
                continue;
            }
            duplicates += group.Count() - 1;
            var known = bySeason[group.Key].Where(ChallengeSeasonCoverage.IsComplete).ToArray();
            if (known.Length > 0)
            {
                var fingerprint = Digest(item);
                if (known.Any(x => Digest(x) == fingerprint)) duplicates++;
                else
                {
                    // A single saved snapshot must account for the entire incoming result.
                    var comparison = known.Select(x => CompareTheater(x, item)).Max();
                    if (comparison == TheaterMatch.Equivalent) { duplicates++; equivalent++; }
                    else if (comparison == TheaterMatch.Covered) { duplicates++; covered++; }
                    else
                    {
                        conflicts++;
                        string why = known.Length == 1 ? ExplainDifference(known[0], item) : "存在多份不同的本地战绩";
                        disputed.Add($"{season}（{why}）");
                    }
                }
                continue;
            }
            var origin = item.Provenance;
            string key = $"{origin.Source!.Provider}:{(int)item.Mode}:{item.SeasonId}";
            // A scan can be mapped to another archive copy in a later preview.
            incoming.Add(Map(item, target.Id, ChallengeObservationId.New(), new RecordProvenance(
                DataOrigin.StandardImport, origin.Timestamps, new DataSourceReference(origin.Source.Provider, key))));
        }
        var detail = $"深渊 {incoming.Count(x => x.Mode == ChallengeMode.SpiralAbyss)}，" +
            $"剧诗 {incoming.Count(x => x.Mode == ChallengeMode.ImaginariumTheater)}，" +
            $"幽境 {incoming.Count(x => x.Mode == ChallengeMode.StygianOnslaught)}";
        if (equivalent + covered > 0)
            detail += $"\n重复中有 {equivalent} 期仅旧版标志或空链接写法不同，{covered} 期本地另有祝福说明链接。";
        if (disputed.Count > 0)
            detail += "\n以下期次保留本地记录，数值按本地 → 来源列出。\n" +
                string.Join("\n", disputed);
        return new(mapping, incoming.Count, duplicates, conflicts, detail, async ct =>
        {
            var now = DateTimeOffset.UtcNow;
            var result = await history.CommitChallengeObservationsAsync(new ChallengeObservationCommitRequest(
                OperationId.New(), DataChangeOperationKind.Import, DataOrigin.StandardImport,
                $"第三方导入 · {provider} · 挑战记录", now, now, incoming, expectedTarget: target), ct);
            return Result(result.Status, result.AffectedRecordCount);
        });
    }

    private static string Digest(ChallengeObservation item, IEnumerable<ChallengeStageResult>? stages = null) =>
        ArchiveRestoreSemanticDigest.ForChallenge(Map(item, item.GameAccountId, default, RecordProvenance.Unknown, stages));

    private static ChallengeObservation Map(ChallengeObservation row, Guid account, ChallengeObservationId id,
        RecordProvenance provenance, IEnumerable<ChallengeStageResult>? stages = null) =>
        new(id, account, row.Mode, row.SeasonId, row.PeriodStart, row.PeriodEnd,
            row.Completeness, row.SpiralAbyssFloors, provenance, stages ?? row.Stages, row.Difficulty, row.MedalCount,
            row.SpiralAbyssStatistics, row.TheaterStatistics, row.StygianStatistics, row.MultiplayerStages);
}
