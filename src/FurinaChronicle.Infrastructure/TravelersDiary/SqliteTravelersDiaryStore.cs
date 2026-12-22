// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Serialization;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.TravelersDiary;

namespace FurinaChronicle.Infrastructure.TravelersDiary;

[JsonSerializable(typeof(DiaryMonth))]
[JsonSourceGenerationOptions(IgnoreReadOnlyProperties = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
    AllowDuplicateProperties = false)]
internal partial class DiaryStorageJson : JsonSerializerContext;

public sealed class SqliteTravelersDiaryStore(FurinaDatabase database) : ITravelersDiaryStore
{
    internal sealed class MonthRow
    {
        public int YearMonth { get; set; }
        public long FetchedUtcTicks { get; set; }
        public string Payload { get; set; } = "";

        public static MonthRow FromMonth(DiaryMonth month) => new()
        {
            YearMonth = month.YearMonth,
            FetchedUtcTicks = month.FetchedAt.UtcTicks,
            Payload = JsonSerializer.Serialize(month, DiaryStorageJson.Default.DiaryMonth),
        };

        public DiaryMonth ToMonth()
        {
            DiaryMonth? month = JsonSerializer.Deserialize(Payload, DiaryStorageJson.Default.DiaryMonth);
            if (month is null || YearMonth != month.YearMonth ||
                FetchedUtcTicks != month.FetchedAt.UtcTicks || !month.IsComplete())
                throw new InvalidDataException("札记月份或明细校验失败。");
            return month;
        }
    }

    public async Task<IReadOnlyList<DiaryMonth>> ReadAsync(
        Guid accountId, CancellationToken cancellationToken = default)
    {
        await database.InitializeAsync(cancellationToken);
        var rows = await database.Connection.QueryAsync<MonthRow>(
            """
            SELECT d.YearMonth, d.FetchedUtcTicks, d.Payload
            FROM TravelersDiaryMonths d JOIN GameAccounts a
              ON a.Id = d.GameAccountId AND a.GameRoleIdentityId = d.RoleIdentityId
            WHERE a.Id = ? ORDER BY d.YearMonth DESC
            """, accountId.ToString("D"));
        var result = new List<DiaryMonth>(rows.Count);
        foreach (MonthRow row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Add(row.ToMonth());
        }
        return result;
    }

    public async Task SaveAsync(
        Guid archiveId, Guid accountId, IReadOnlyList<DiaryMonth> months,
        CancellationToken cancellationToken = default, GameRoleNaturalIdentity? expectedRole = null,
        PreparedCollectionTarget? target = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (target is not null && (target.Account.Id != accountId || target.Account.PlayerArchiveId != archiveId ||
            expectedRole is null || target.Account.RoleIdentity?.NaturalIdentity != expectedRole))
            throw new InvalidOperationException("札记采集目标与所选档案或角色不一致。");
        if (months.Count == 0 || months.Any(m => m is null || !m.IsComplete()) ||
            months.DistinctBy(m => m.YearMonth).Count() != months.Count)
            throw new InvalidDataException("札记月份或明细校验失败。");
        var rows = months.Select(MonthRow.FromMonth).ToArray();

        await database.InitializeAsync(cancellationToken);
        await database.Connection.RunInTransactionAsync(connection =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (target is { CreateAccount: true })
                SqliteCollectionAccount.Insert(connection, target.Account);
            string account = accountId.ToString("D");
            string? identity = connection.ExecuteScalar<string>(
                """
                SELECT r.Id FROM GameAccounts a JOIN GameRoleIdentities r ON a.GameRoleIdentityId = r.Id
                WHERE a.Id = ? AND a.PlayerArchiveId = ?
                  AND (? IS NULL OR (r.GameBiz = ? AND r.Server = ? AND r.Uid = ?))
                """, account, archiveId.ToString("D"), expectedRole?.GameBiz,
                expectedRole?.GameBiz, expectedRole?.Server, expectedRole?.Uid);
            if (string.IsNullOrEmpty(identity) ||
                target is not null && identity != target.Account.GameRoleIdentityId?.ToString())
                throw new InvalidOperationException("采集期间档案或账号身份已变更。");

            foreach (var row in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int written = connection.Execute(
                    """
                    INSERT INTO TravelersDiaryMonths
                        (GameAccountId, RoleIdentityId, YearMonth, FetchedUtcTicks, Payload)
                    VALUES (?, ?, ?, ?, ?)
                    ON CONFLICT(GameAccountId, RoleIdentityId, YearMonth) DO UPDATE SET
                        FetchedUtcTicks = excluded.FetchedUtcTicks, Payload = excluded.Payload
                    WHERE excluded.FetchedUtcTicks > TravelersDiaryMonths.FetchedUtcTicks
                       OR (excluded.FetchedUtcTicks = TravelersDiaryMonths.FetchedUtcTicks
                           AND excluded.Payload = TravelersDiaryMonths.Payload)
                    """, account, identity, row.YearMonth, row.FetchedUtcTicks, row.Payload);
                if (written != 1)
                    throw new InvalidOperationException("本地已存在更新或同时采集的不同札记，未覆盖。");
            }
            cancellationToken.ThrowIfCancellationRequested();
        });
    }
}
