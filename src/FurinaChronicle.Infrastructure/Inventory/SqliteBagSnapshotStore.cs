// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Serialization;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Inventory;
using SQLite;

namespace FurinaChronicle.Infrastructure.Inventory;

[JsonSerializable(typeof(StoredBag))]
[JsonSourceGenerationOptions(UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, AllowDuplicateProperties = false)]
internal partial class BagStorageJson : JsonSerializerContext;

internal sealed record StoredBag(BagItemCategory Category, string[] Scope, DataCompleteness Coverage,
    DataOrigin Origin, DateTimeOffset ObservedAt, DateTimeOffset ImportedAt, Dictionary<string, long> Counts,
    BagEntry[]? Entries = null);

internal class BagHeaderRow
{
    public string GameAccountId { get; set; } = "";
    public string RoleIdentityId { get; set; } = "";
    public string SnapshotId { get; set; } = "";
    public long ObservedUtcTicks { get; set; }
    public int Category { get; set; }
    public int EntryCount { get; set; }
    public int OffsetMinutes { get; set; }

    public BagSnapshotHeader ToHeader() => new(Guid.ParseExact(SnapshotId, "D"), Guid.ParseExact(GameAccountId, "D"),
        Guid.ParseExact(RoleIdentityId, "D"), new DateTimeOffset(ObservedUtcTicks, TimeSpan.Zero)
            .ToOffset(TimeSpan.FromMinutes(OffsetMinutes)), (BagItemCategory)Category, EntryCount);

    internal const string Columns =
        "GameAccountId, RoleIdentityId, SnapshotId, ObservedUtcTicks, Category, EntryCount, OffsetMinutes";
}

internal sealed class BagRow : BagHeaderRow
{
    public string Payload { get; set; } = "";

    public static BagRow FromSnapshot(BagSnapshot snapshot)
    {
        if (!BagObservations.IsValidObservation(snapshot))
            throw new InvalidDataException("Invalid bag observation.");
        var observed = snapshot.ObservedAt!.Value;
        var value = new StoredBag(snapshot.Scope.Category, snapshot.Scope.DeclaredItemIds.Select(id => id.Value).ToArray(),
            snapshot.Completeness, snapshot.Origin, observed, snapshot.ImportedAt,
            snapshot.Items.ToDictionary(item => item.ItemId.Value, item => item.Quantity),
            snapshot.Inventory?.Entries.ToArray());
        return new()
        {
            SnapshotId = snapshot.SnapshotId.ToString("D"),
            GameAccountId = snapshot.GameAccountId.ToString("D"),
            RoleIdentityId = snapshot.GameRoleIdentityId.ToString("D"),
            ObservedUtcTicks = observed.UtcTicks,
            Category = (int)snapshot.Scope.Category,
            EntryCount = snapshot.Inventory?.Entries.Count ?? snapshot.Items.Count,
            OffsetMinutes = (int)observed.Offset.TotalMinutes,
            Payload = JsonSerializer.Serialize(value, BagStorageJson.Default.StoredBag),
        };
    }

    public BagSnapshot ToSnapshot(bool legacy = false)
    {
        try
        {
            var data = JsonSerializer.Deserialize(Payload, BagStorageJson.Default.StoredBag)
                ?? throw new InvalidDataException("Missing bag data.");
            var snapshot = new BagSnapshot(Guid.ParseExact(SnapshotId, "D"), Guid.ParseExact(GameAccountId, "D"),
                Guid.ParseExact(RoleIdentityId, "D"), new(data.Category, data.Scope.Select(id => new BagItemId(id))),
                data.Coverage, data.Origin, data.ObservedAt, data.ImportedAt,
                data.Counts.Select(item => new BagSnapshotItem(new(item.Key), item.Value)),
                data.Entries is null ? null : new BagInventory(data.Entries));
            if (data.ObservedAt.UtcTicks != ObservedUtcTicks || !BagObservations.IsValidObservation(snapshot) ||
                (legacy ? snapshot.Inventory is not null :
                    Category != (int)snapshot.Scope.Category ||
                    EntryCount != (snapshot.Inventory?.Entries.Count ?? snapshot.Items.Count) ||
                    OffsetMinutes != (int)data.ObservedAt.Offset.TotalMinutes))
                throw new InvalidDataException("Inconsistent bag observation.");
            return snapshot;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException)
        {
            throw new InvalidDataException("Invalid stored bag observation.");
        }
    }

    internal const string Query = "SELECT " + Columns + ", Payload FROM BagSnapshots WHERE GameAccountId = ?";

    public void Insert(SQLiteConnection connection)
    {
        if (connection.Execute("""
            INSERT INTO BagSnapshots(GameAccountId, RoleIdentityId, SnapshotId, ObservedUtcTicks,
                Category, EntryCount, OffsetMinutes, Payload)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?)
            """, GameAccountId, RoleIdentityId, SnapshotId, ObservedUtcTicks,
            Category, EntryCount, OffsetMinutes, Payload) != 1)
            throw new InvalidDataException("Bag observation could not be saved.");
    }
}

public sealed class SqliteBagSnapshotStore(FurinaDatabase database) : IBagSnapshotStore
{
    public async Task<IReadOnlyList<BagSnapshotHeader>> ListAsync(Guid accountId, CancellationToken token = default)
    {
        await database.InitializeAsync(token);
        var rows = await database.Connection.QueryAsync<BagHeaderRow>(
            $"SELECT {BagHeaderRow.Columns} FROM BagSnapshots WHERE GameAccountId = ? ORDER BY ObservedUtcTicks DESC, SnapshotId",
            accountId.ToString("D")).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return rows.Select(row => row.ToHeader()).ToArray();
    }

    public async Task<BagSnapshot?> FindAsync(Guid accountId, Guid id, CancellationToken token = default)
    {
        await database.InitializeAsync(token);
        var row = await database.Connection.FindWithQueryAsync<BagRow>(BagRow.Query + " AND SnapshotId = ?",
            accountId.ToString("D"), id.ToString("D")).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return row?.ToSnapshot();
    }

    public async Task<IReadOnlyList<BagSnapshot>> ReadAsync(Guid accountId, CancellationToken token = default)
    {
        await database.InitializeAsync(token);
        var rows = await database.Connection.QueryAsync<BagRow>(
            BagRow.Query + " ORDER BY ObservedUtcTicks DESC, SnapshotId", accountId.ToString("D"));
        var results = new List<BagSnapshot>(rows.Count);
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            results.Add(row.ToSnapshot());
        }
        return results;
    }

    public async Task<bool> AppendAsync(GameAccount target, BagSnapshot observation, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var started = DateTimeOffset.UtcNow;
        SqliteGameAccountRepository.ValidateRoleIdentity(target);
        if (target.IsPlaceholder || target.RoleIdentity is not { } role ||
            target.Id != observation.GameAccountId || role.Id.Value != observation.GameRoleIdentityId)
            throw new InvalidOperationException("Invalid bag target.");

        var row = await Task.Run(() => BagRow.FromSnapshot(observation), token);
        await database.InitializeAsync(token);
        bool inserted = false;
        await database.Connection.RunInTransactionAsync(db =>
        {
            token.ThrowIfCancellationRequested();
            string archive = target.PlayerArchiveId.ToString("D");
            if (db.ExecuteScalar<int>("""
                SELECT count(*) FROM GameAccounts a JOIN GameRoleIdentities r ON a.GameRoleIdentityId = r.Id
                WHERE a.Id = ? AND a.PlayerArchiveId = ? AND r.Id = ? AND r.GameBiz = ? AND r.Server = ?
                    AND r.Uid = ? AND a.Uid = ? AND a.IsPlaceholder = 0
                """, row.GameAccountId, archive, row.RoleIdentityId, role.NaturalIdentity.GameBiz,
                role.NaturalIdentity.Server, role.NaturalIdentity.Uid, target.Uid) != 1)
                throw new InvalidOperationException("The confirmed game account changed.");

            var existing = db.FindWithQuery<BagRow>(BagRow.Query + " AND SnapshotId = ?", row.GameAccountId, row.SnapshotId);
            if (existing is not null)
            {
                if (BagObservations.SameObservation(existing.ToSnapshot(), observation)) return;
                throw new InvalidDataException("Conflicting bag observation ID.");
            }

            row.Insert(db);
            var change = Guid.NewGuid().ToString("D");
            db.Execute("""
                INSERT INTO DataChangeSets (ChangeSetId, OperationId, OperationKind, StartedAtUtcTicks,
                    StartedAtOffsetMinutes, CommittedAtUtcTicks, CommittedAtOffsetMinutes, Origin, Summary, AffectedRecordCount)
                VALUES (?, ?, ?, ?, 0, ?, 0, ?, ?, 1)
                """, change, OperationId.New().ToString(), (int)DataChangeOperationKind.Refresh,
                started.UtcTicks, DateTimeOffset.UtcNow.UtcTicks, (int)observation.Origin,
                observation.Inventory is null
                    ? FormattableString.Invariant($"背包 · 材料 {observation.Items.Count}/{BagMaterials.Ids.Count}")
                    : FormattableString.Invariant($"背包 · {row.EntryCount} 条"));
            db.Execute("INSERT INTO DataChangeSetArchives (ChangeSetId, ArchiveId) VALUES (?, ?)", change, archive);
            db.Execute("""
                INSERT INTO EntityChanges (ChangeSetId, EntityKind, EntityReference, ChangeKind)
                VALUES (?, 'bag-snapshot', ?, ?)
                """, change, $"{row.GameAccountId}/{row.SnapshotId}", (int)EntityChangeKind.Insert);
            token.ThrowIfCancellationRequested();
            inserted = true;
        });
        return inserted;
    }
}
