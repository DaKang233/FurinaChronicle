// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Infrastructure.TravelersDiary;
using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.Infrastructure.ThirdParty;

public sealed partial class ThirdPartyImporter
{
    private async Task<ThirdPartyPlan> PlanDiaryAsync(ThirdPartyMapping mapping, CancellationToken token)
    {
        var account = mapping.Target;
        var store = new SqliteTravelersDiaryStore(database);
        var existing = (await store.ReadAsync(account.Id, token)).ToDictionary(x => x.YearMonth);
        var months = new List<DiaryMonth>();
        var disputed = new List<int>();
        int duplicates = 0, conflicts = 0;
        foreach (var group in mapping.Group.Diary.GroupBy(x => x.YearMonth))
        {
            var month = group.First();
            if (group.Count() != 1 || month.StarwardImportedAt is null || !month.IsComplete())
            {
                conflicts += group.Count();
                disputed.Add(group.Key);
                continue;
            }
            if (!existing.TryGetValue(month.YearMonth, out var saved)) months.Add(month);
            else if (saved.StarwardImportedAt is not null &&
                ArchiveRestoreSemanticDigest.ForDiaryMonth(saved with { StarwardImportedAt = month.StarwardImportedAt }) ==
                ArchiveRestoreSemanticDigest.ForDiaryMonth(month)) duplicates++;
            else { conflicts++; disputed.Add(group.Key); }
        }
        var rows = months.Select(SqliteTravelersDiaryStore.MonthRow.FromMonth).ToArray();
        string note = $"共 {months.Sum(m => m.Entries.Count):N0} 笔收入，来源未保存统计日" + ConflictHint("札记月份", disputed);
        return new(mapping, rows.Length, duplicates, conflicts, note, async ct =>
        {
            string target = account.Id.ToString("D");
            string archive = account.PlayerArchiveId.ToString("D");
            var role = account.RoleIdentity!.NaturalIdentity;
            string changeSet = Guid.NewGuid().ToString("D");
            // External months can only fill holes. A simultaneous official save wins:
            // a unique-key violation rolls back every insert in this batch.
            await database.Connection.RunInTransactionAsync(connection =>
            {
                ct.ThrowIfCancellationRequested();
                string? identity = connection.ExecuteScalar<string>("""
                    SELECT r.Id FROM GameAccounts a JOIN GameRoleIdentities r ON a.GameRoleIdentityId=r.Id
                    WHERE a.Id=? AND a.PlayerArchiveId=? AND r.GameBiz=? AND r.Server=? AND r.Uid=?
                    """, target, archive, role.GameBiz, role.Server, role.Uid);
                if (string.IsNullOrEmpty(identity)) throw new InvalidOperationException("目标账号已变更。");
                long now = DateTimeOffset.UtcNow.UtcTicks;
                connection.Execute("""
                    INSERT INTO DataChangeSets (ChangeSetId, OperationId, OperationKind, StartedAtUtcTicks,
                        StartedAtOffsetMinutes, CommittedAtUtcTicks, CommittedAtOffsetMinutes, Origin, Summary, AffectedRecordCount)
                    VALUES (?, ?, ?, ?, 0, ?, 0, ?, ?, ?)
                    """, changeSet, OperationId.New().ToString(), (int)DataChangeOperationKind.Import, now, now,
                    (int)DataOrigin.StandardImport, "第三方导入 · Starward · 旅行者札记", rows.Length);
                connection.Execute("INSERT INTO DataChangeSetArchives (ChangeSetId, ArchiveId) VALUES (?, ?)", changeSet, archive);
                foreach (var row in rows)
                {
                    ct.ThrowIfCancellationRequested();
                    connection.Execute("""
                        INSERT INTO TravelersDiaryMonths (GameAccountId, RoleIdentityId, YearMonth, FetchedUtcTicks, Payload)
                        VALUES (?, ?, ?, ?, ?)
                        """, target, identity, row.YearMonth, row.FetchedUtcTicks, row.Payload);
                    connection.Execute("""
                        INSERT INTO EntityChanges (ChangeSetId, EntityKind, EntityReference, ChangeKind)
                        VALUES (?, 'travelers_diary', ?, ?)
                        """, changeSet, FormattableString.Invariant($"{target}/{row.YearMonth}"), (int)EntityChangeKind.Insert);
                }
                ct.ThrowIfCancellationRequested();
            });
            return new(rows.Length);
        });
    }
}
