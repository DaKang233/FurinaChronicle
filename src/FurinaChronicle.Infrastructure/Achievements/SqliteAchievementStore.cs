// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Serialization;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Achievements;
using SQLite;

namespace FurinaChronicle.Infrastructure.Achievements;

[JsonSerializable(typeof(AchievementRecord))]
[JsonSourceGenerationOptions(IgnoreReadOnlyProperties = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
    AllowDuplicateProperties = false)]
internal partial class AchievementStorageJson : JsonSerializerContext;

public sealed class SqliteAchievementStore(FurinaDatabase database) : IAchievementStore
{
    internal sealed class RecordRow
    {
        public int AchievementId { get; set; }
        public string Payload { get; set; } = "";

        public static RecordRow FromRecord(AchievementRecord record)
        {
            if (!record.IsValid()) throw new InvalidDataException("成就记录校验失败。");
            return new()
            {
                AchievementId = record.Id,
                Payload = JsonSerializer.Serialize(record, AchievementStorageJson.Default.AchievementRecord),
            };
        }

        public AchievementRecord ToRecord()
        {
            var record = JsonSerializer.Deserialize(Payload, AchievementStorageJson.Default.AchievementRecord);
            if (record is null || record.Id != AchievementId || !record.IsValid())
                throw new InvalidDataException("成就记录校验失败。");
            return record;
        }
    }

    internal sealed class CorrectionRow
    {
        public string ChangeSetId { get; set; } = "";
        public int AchievementId { get; set; }
        public string? BeforePayload { get; set; }
        public string AfterPayload { get; set; } = "";
        public int OperationKind { get; set; }
        public int Origin { get; set; }
        public long CommittedAtUtcTicks { get; set; }
        public int CommittedAtOffsetMinutes { get; set; }

        public AchievementCorrection ToCorrection(Guid accountId)
        {
            if (!Guid.TryParse(ChangeSetId, out var changeSetId) || changeSetId == Guid.Empty ||
                !Enum.IsDefined(typeof(DataChangeOperationKind), OperationKind) ||
                !Enum.IsDefined(typeof(DataOrigin), Origin) ||
                CommittedAtUtcTicks < DateTimeOffset.UnixEpoch.UtcTicks ||
                CommittedAtUtcTicks > DateTimeOffset.MaxValue.UtcTicks)
                throw new InvalidDataException("成就更正记录校验失败。");

            var after = ReadRecord(AfterPayload);
            var before = BeforePayload is null ? null : ReadRecord(BeforePayload);
            var offset = CommittedAtOffsetMinutes is >= -840 and <= 840
                ? TimeSpan.FromMinutes(CommittedAtOffsetMinutes)
                : TimeSpan.Zero;
            var correction = new AchievementCorrection(changeSetId, accountId, AchievementId,
                (DataChangeOperationKind)OperationKind, (DataOrigin)Origin,
                new DateTimeOffset(CommittedAtUtcTicks, TimeSpan.Zero).ToOffset(offset), before, after);
            if (!correction.IsValid()) throw new InvalidDataException("成就更正记录校验失败。");
            return correction;
        }

        private AchievementRecord ReadRecord(string payload)
        {
            try
            {
                return new RecordRow { AchievementId = AchievementId, Payload = payload }.ToRecord();
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                throw new InvalidDataException("成就更正记录校验失败。", ex);
            }
        }
    }

    private const string Query = """
        SELECT r.AchievementId, r.Payload FROM AchievementRecords r JOIN GameAccounts a
          ON a.Id = r.GameAccountId AND a.GameRoleIdentityId = r.RoleIdentityId
        WHERE a.Id = ? ORDER BY r.AchievementId
        """;

    // The current record and account must still exist: correction history is local to the record
    // and disappears when the record is replaced or deleted, even if orphan rows survive.
    private const string CorrectionQuery = """
        SELECT c.ChangeSetId, c.AchievementId, c.BeforePayload, c.AfterPayload,
               d.OperationKind, d.Origin, d.CommittedAtUtcTicks, d.CommittedAtOffsetMinutes
        FROM AchievementCorrections c
        JOIN AchievementRecords r ON r.GameAccountId = c.GameAccountId
          AND r.RoleIdentityId = c.RoleIdentityId AND r.AchievementId = c.AchievementId
        JOIN GameAccounts a ON a.Id = r.GameAccountId AND a.GameRoleIdentityId = r.RoleIdentityId
        JOIN DataChangeSets d ON d.ChangeSetId = c.ChangeSetId
        WHERE c.GameAccountId = ? AND c.AchievementId = ?
        ORDER BY d.CommittedAtUtcTicks, d.StartedAtUtcTicks, c.rowid
        """;

    public async Task<IReadOnlyList<AchievementRecord>> ReadAsync(Guid accountId,
        CancellationToken cancellationToken = default)
    {
        await database.InitializeAsync(cancellationToken);
        var rows = await database.Connection.QueryAsync<RecordRow>(Query, accountId.ToString("D"));
        cancellationToken.ThrowIfCancellationRequested();
        return rows.Select(row => row.ToRecord()).ToArray();
    }

    public async Task<IReadOnlyList<AchievementCorrection>> ReadCorrectionsAsync(Guid accountId,
        int achievementId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (accountId == Guid.Empty || achievementId <= 0) return [];
        await database.InitializeAsync(cancellationToken);
        var rows = await database.Connection.QueryAsync<CorrectionRow>(CorrectionQuery,
            accountId.ToString("D"), achievementId);
        cancellationToken.ThrowIfCancellationRequested();
        return rows.Select(row => row.ToCorrection(accountId)).ToArray();
    }

    public async Task ApplyAsync(AchievementPlan plan, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!plan.CanApply) return;
        var started = DateTimeOffset.UtcNow;
        await database.InitializeAsync(cancellationToken);
        await database.Connection.RunInTransactionAsync(connection =>
        {
            string account = plan.AccountId.ToString("D");
            string? identity = connection.ExecuteScalar<string>(
                """
                SELECT r.Id FROM GameAccounts a JOIN GameRoleIdentities r ON a.GameRoleIdentityId = r.Id
                WHERE a.Id = ? AND a.PlayerArchiveId = ? AND r.GameBiz = ? AND r.Server = ? AND r.Uid = ?
                """, account, plan.ArchiveId.ToString("D"), plan.Role.GameBiz, plan.Role.Server, plan.Role.Uid);
            if (string.IsNullOrEmpty(identity) ||
                !connection.Query<RecordRow>(Query, account).Select(row => Snapshot(row.ToRecord()))
                    .SequenceEqual(plan.Baseline.Select(Snapshot)))
                throw new InvalidOperationException("预览后账号身份或成就记录发生变化，请重新导入。");

            string changeSet = AddChangeSet(connection, plan, started);
            foreach (var change in plan.Changes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                RecordRow row = RecordRow.FromRecord(change.After);
                int count = change.Before is null
                    ? connection.Execute("""
                        INSERT INTO AchievementRecords (GameAccountId, RoleIdentityId, AchievementId, Payload)
                        VALUES (?, ?, ?, ?)
                        """, account, identity, row.AchievementId, row.Payload)
                    : connection.Execute("""
                        UPDATE AchievementRecords SET Payload = ?
                        WHERE GameAccountId = ? AND RoleIdentityId = ? AND AchievementId = ?
                        """, row.Payload, account, identity, row.AchievementId);
                if (count != 1) throw new InvalidOperationException("成就写入失败，已回滚本次导入。");
                if (change.After.Origin == DataOrigin.UserEntered || change.Before?.Origin == DataOrigin.UserEntered)
                {
                    string? before = change.Before is null ? null : RecordRow.FromRecord(change.Before).Payload;
                    if (connection.Execute("""
                        INSERT INTO AchievementCorrections
                            (GameAccountId, RoleIdentityId, AchievementId, ChangeSetId, BeforePayload, AfterPayload)
                        VALUES (?, ?, ?, ?, ?, ?)
                        """, account, identity, row.AchievementId, changeSet, before, row.Payload) != 1)
                        throw new InvalidOperationException("成就更正记录写入失败，已回滚本次操作。");
                }
                connection.Execute("""
                    INSERT INTO EntityChanges (ChangeSetId, EntityKind, EntityReference, ChangeKind)
                    VALUES (?, 'achievement', ?, ?)
                    """, changeSet, FormattableString.Invariant($"{account}/{row.AchievementId}"),
                    (int)(change.Before is null ? EntityChangeKind.Insert : EntityChangeKind.Update));
            }
            AdvanceChronicleScopes(connection, plan.AccountId, destructive: plan.Updated != 0);
            cancellationToken.ThrowIfCancellationRequested();
        });
    }

    // Match the Chronicle fact triggers once per affected account, in the same transaction as the write.
    internal static void AdvanceChronicleScopes(SQLiteConnection connection, Guid accountId, bool destructive)
    {
        string account = accountId.ToString("D");
        const string affected = """
            (ScopeKind = 1 AND ScopeId = ?)
            OR (ScopeKind = 2 AND ScopeId = (SELECT PlayerArchiveId FROM GameAccounts WHERE Id = ?))
            """;
        connection.Execute($"""
            UPDATE ChronicleScopeStates
            SET SourceEpoch = SourceEpoch + 1, DestructiveEpoch = DestructiveEpoch + ?
            WHERE {affected};
            """, destructive ? 1 : 0, account, account);
        if (!destructive) return;

        connection.Execute($"UPDATE ChronicleGenerations SET IsInvalidated = 1 WHERE {affected};", account, account);
        connection.Execute($"""
            DELETE FROM ChronicleEntries WHERE GenerationId IN
                (SELECT GenerationId FROM ChronicleGenerations WHERE {affected});
            """, account, account);
    }

    // DateTimeOffset equality compares instants. A restore may also change the recorded offsets.
    private static (AchievementRecord, TimeSpan, TimeSpan?) Snapshot(AchievementRecord row) =>
        (row, row.RecordedAt.Offset, row.CompletedAt?.Offset);

    private static string AddChangeSet(SQLiteConnection connection, AchievementPlan plan, DateTimeOffset started)
    {
        string id = Guid.NewGuid().ToString("D");
        bool manual = plan.Origin == DataOrigin.UserEntered;
        var kind = manual ? DataChangeOperationKind.Correction : DataChangeOperationKind.Import;
        string source = plan.ImportProvider is { } provider ? $"第三方导入（{provider}）" :
            plan.Origin == DataOrigin.LocalCollector ? "本地采集" : "UIAF 导入";
        string summary = manual
            ? CorrectionSummary(plan.Changes.Single())
            : $"成就记录 · {source}，新增 {plan.Added} 项，更新 {plan.Updated} 项";
        connection.Execute("""
            INSERT INTO DataChangeSets (ChangeSetId, OperationId, OperationKind, StartedAtUtcTicks,
                StartedAtOffsetMinutes, CommittedAtUtcTicks, CommittedAtOffsetMinutes, Origin, Summary, AffectedRecordCount)
            VALUES (?, ?, ?, ?, 0, ?, 0, ?, ?, ?)
            """, id, OperationId.New().ToString(), (int)kind, started.UtcTicks,
            DateTimeOffset.UtcNow.UtcTicks, (int)plan.Origin, summary, plan.Changes.Count);
        connection.Execute("INSERT INTO DataChangeSetArchives (ChangeSetId, ArchiveId) VALUES (?, ?)",
            id, plan.ArchiveId.ToString("D"));
        return id;
    }

    private static string CorrectionSummary(AchievementChange change)
    {
        static string Describe(AchievementRecord? record)
        {
            if (record is null) return "未记录";
            string status = record.Status switch
            {
                AchievementStatus.Unfinished => "未完成",
                AchievementStatus.Finished => "已完成",
                AchievementStatus.RewardTaken => "已领取",
                _ => "无效",
            };
            return $"{status}（进度 {record.Current}）";
        }

        string time = change.Before?.CompletedAt != change.After.CompletedAt ? "，完成时间已修改" : "";
        return $"成就记录 · 手动更正 #{change.After.Id}，{Describe(change.Before)} → {Describe(change.After)}{time}";
    }
}
