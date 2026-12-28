// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Inventory;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Inventory;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Tests.TestDoubles;
using SQLite;

namespace FurinaChronicle.Tests.Infrastructure.Inventory;

public sealed class BagCollectionTests
{
    private static readonly DateTimeOffset First = new(2026, 11, 2, 3, 4, 5, TimeSpan.FromHours(8));

    private sealed class Source(Func<BagCollectionTarget, CapturedBag> read) : IBagCaptureSource
    {
        public int Started { get; private set; }

        public Task<CapturedBag> CollectAsync(BagCollectionTarget target, CancellationToken token)
        {
            Started++;
            return Task.FromResult(read(target));
        }
    }

    private static async Task<BagCollectionTarget> TargetAsync(SqliteRepositoryTestContext db, string name = "A")
    {
        var archive = SqliteRepositoryTestContext.CreateArchive(name);
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id, "100000001", GameServerRegion.ChinaOfficial);
        await db.Archives.AddAsync(archive);
        await db.Accounts.AddAsync(account);
        return new(archive, account);
    }

    internal static BagSnapshot Sample(GameAccount account, Guid? snapshotId = null, int count = 9,
        long quantity = 12, DateTimeOffset? observedAt = null) =>
        new(snapshotId ?? Guid.NewGuid(), account.Id, account.RoleIdentity!.Id.Value, BagMaterials.Scope,
            count == 9 ? DataCompleteness.Complete : DataCompleteness.Partial, DataOrigin.LocalCollector,
            observedAt ?? First, First.AddDays(2).ToOffset(TimeSpan.FromHours(-5)),
            BagMaterials.Scope.DeclaredItemIds.Take(count).Select(id => new BagSnapshotItem(id, quantity)));

    [Fact]
    public async Task ConsentPrecedesAnyReadAndOnlyTheConfirmedCopyReceivesNewResults()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var target = await TargetAsync(db);
        var other = await TargetAsync(db, "B");
        Assert.Equal(other.Account.GameRoleIdentityId, target.Account.GameRoleIdentityId);
        var store = new SqliteBagSnapshotStore(db.Database);
        var collect = new CollectBag(store);
        bool consented = false;
        var source = new Source(selected =>
        {
            Assert.True(consented);
            Assert.Equal(target, selected);
            return new(First, Sample(target.Account, count: 5).Items);
        });
        Assert.Null(await collect.ExecuteAsync(target, _ => Task.FromResult(false), source));
        await Assert.ThrowsAsync<InvalidOperationException>(() => collect.ExecuteAsync(
            new(target.Archive, other.Account), _ => Task.FromResult(true), source));
        await Assert.ThrowsAsync<InvalidOperationException>(() => collect.ExecuteAsync(
            new(target.Archive, target.Account with { RoleIdentity = null }), _ => Task.FromResult(true), source));
        Assert.Equal(0, source.Started);
        var selection = target;
        var saved = await collect.ExecuteAsync(selection, owner =>
        {
            Assert.Same(target, owner);
            Assert.Equal(0, source.Started);
            selection = other;
            consented = true;
            return Task.FromResult(true);
        }, source);
        Assert.NotNull(saved);
        Assert.Equal(1, source.Started);
        Assert.Equal(DataCompleteness.Partial, saved.Completeness);
        Assert.Equal(5, saved.Items.Count);
        Assert.True(saved.ObservedAt!.Value.EqualsExact(First));
        Assert.True(BagObservations.SameObservation(saved, Assert.Single(await store.ReadAsync(target.Account.Id))));
        Assert.Empty(await store.ReadAsync(selection.Account.Id));
    }

    [Fact]
    public async Task RejectsUnrelatedIdentityCancellationEmptyOrReplacedTarget()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var target = await TargetAsync(db);
        var store = new SqliteBagSnapshotStore(db.Database);
        var collect = new CollectBag(store);
        static Task<bool> Yes(BagCollectionTarget _) => Task.FromResult(true);
        var sample = Sample(target.Account);
        await Assert.ThrowsAsync<InvalidDataException>(() => collect.ExecuteAsync(target, Yes,
            new Source(_ => new(First, sample.Items, GenshinGameRoleIdentity.Create("100000002", GameServerRegion.ChinaOfficial)))));
        await Assert.ThrowsAsync<InvalidDataException>(() => collect.ExecuteAsync(target, Yes,
            new Source(_ => new(First, []))));
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => collect.ExecuteAsync(target, Yes,
            new Source(_ => { cts.Cancel(); return new(First, sample.Items); }), cts.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => collect.ExecuteAsync(target, Yes,
            new Source(_ =>
            {
                using var connection = db.OpenRawConnection();
                connection.Execute("DELETE FROM GameAccounts WHERE Id = ?", target.Account.Id.ToString("D"));
                return new(First, sample.Items);
            })));
        Assert.Empty(await store.ReadAsync(target.Account.Id));
    }

    [Fact]
    public async Task MigrationReplayConflictRollbackAndColdOpenKeepIndependentObservations()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var target = await TargetAsync(db);
        var other = await TargetAsync(db, "B");
        await db.Database.DisposeAsync();
        using (var raw = db.OpenRawConnection())
        {
            raw.Execute("DROP TABLE BagSnapshots");
            raw.Execute("PRAGMA user_version = 15");
        }
        var account = target.Account;
        var first = Sample(account);
        var next = Sample(account, observedAt: First.AddHours(1));
        var options = new SqliteDatabaseOptions(db.DatabasePath);
        await using (var upgraded = new FurinaDatabase(options))
        {
            var store = new SqliteBagSnapshotStore(upgraded);
            Assert.Empty(await store.ReadAsync(account.Id));
            Assert.True(await store.AppendAsync(account, first));
            Assert.False(await store.AppendAsync(account, first));
            await Assert.ThrowsAsync<InvalidDataException>(() => store.AppendAsync(account,
                Sample(account, first.SnapshotId, quantity: 9)));
            Assert.True(await store.AppendAsync(account, next));
            Assert.True(await store.AppendAsync(other.Account, Sample(other.Account, first.SnapshotId, quantity: 0)));

            using (var raw = db.OpenRawConnection())
            {
                Assert.Equal(FurinaDatabase.CurrentSchemaVersion, raw.ExecuteScalar<int>("PRAGMA user_version"));
                raw.Execute("""
                    CREATE TRIGGER AbortBag BEFORE INSERT ON EntityChanges
                    WHEN NEW.EntityKind = 'bag-snapshot' BEGIN SELECT RAISE(ABORT, 'fixture'); END
                    """);
            }
            await Assert.ThrowsAsync<SQLiteException>(() => store.AppendAsync(account, Sample(account)));
        }
        await using var reopened = new FurinaDatabase(options);
        var query = new SqliteBagSnapshotStore(reopened);
        var rows = await query.ReadAsync(account.Id);
        Assert.Equal(2, rows.Count);
        Assert.True(BagObservations.SameObservation(next, rows[0]));
        Assert.True(BagObservations.SameObservation(first, rows[1]));
        Assert.Equal(0, Assert.Single(await query.ReadAsync(other.Account.Id)).Items[0].Quantity);
        using var check = db.OpenRawConnection();
        Assert.Equal(3, check.ExecuteScalar<int>("SELECT count(*) FROM DataChangeSets"));
        Assert.Equal(3, check.ExecuteScalar<int>("SELECT count(*) FROM EntityChanges WHERE EntityKind='bag-snapshot'"));
        check.Execute("PRAGMA foreign_keys=ON");
        check.Execute("DELETE FROM GameAccounts WHERE Id=?", account.Id.ToString("D"));
        Assert.Equal(1, check.ExecuteScalar<int>("SELECT count(*) FROM BagSnapshots"));
    }

    [Fact]
    public async Task Schema16MaterialPayloadSurvivesUpgradeAndCoexistsWithFullSnapshots()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var target = await TargetAsync(db);
        var other = await TargetAsync(db, "Other");
        var legacy = Sample(target.Account, count: 4, quantity: 0,
            observedAt: First.ToOffset(TimeSpan.FromMinutes(345)));
        Assert.True(await new SqliteBagSnapshotStore(db.Database).AppendAsync(target.Account, legacy));
        await db.Database.DisposeAsync();
        string json = DowngradeTo16(db, false);
        var options = new SqliteDatabaseOptions(db.DatabasePath);
        var pack = BagArchiveSample.Pack(250).ToObservation(target.Account.Id, target.Account.RoleIdentity!.Id.Value);
        await using (var upgraded = new FurinaDatabase(options))
        {
            var store = new SqliteBagSnapshotStore(upgraded);
            var header = Assert.Single(await store.ListAsync(target.Account.Id));
            Assert.Equal(4, header.EntryCount);
            Assert.Equal(BagItemCategory.Material, header.Category);
            Assert.True(legacy.ObservedAt!.Value.EqualsExact(header.ObservedAt));
            Assert.True(BagObservations.SameObservation(legacy, (await store.FindAsync(target.Account.Id, legacy.SnapshotId))!));
            using var check = db.OpenRawConnection();
            Assert.Equal(17, check.ExecuteScalar<int>("PRAGMA user_version"));
            Assert.Equal(json, check.ExecuteScalar<string>("SELECT Payload FROM BagSnapshots"));
            Assert.True(await store.AppendAsync(target.Account, pack));
            Assert.False(await store.AppendAsync(target.Account, pack));
            Assert.Null(await store.FindAsync(other.Account.Id, pack.SnapshotId));
        }
        await using var reopened = new FurinaDatabase(options);
        var reader = new SqliteBagSnapshotStore(reopened);
        Assert.Equal(259, Assert.Single(await reader.ListAsync(target.Account.Id), h => h.Category == BagItemCategory.Pack).EntryCount);
        Assert.True(BagObservations.SameObservation(pack, (await reader.FindAsync(target.Account.Id, pack.SnapshotId))!));
        using var tamper = db.OpenRawConnection();
        tamper.Execute("UPDATE BagSnapshots SET EntryCount=2 WHERE Category=2");
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.FindAsync(target.Account.Id, pack.SnapshotId));
        Assert.True(BagObservations.SameObservation(legacy, (await reader.FindAsync(target.Account.Id, legacy.SnapshotId))!));
    }

    [Fact]
    public async Task InvalidSchema16PayloadRollsBackColumnsAndVersion()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var target = await TargetAsync(db);
        Assert.True(await new SqliteBagSnapshotStore(db.Database).AppendAsync(target.Account, Sample(target.Account)));
        await db.Database.DisposeAsync();
        var json = DowngradeTo16(db, true);
        await using var attempt = new FurinaDatabase(new(db.DatabasePath));
        await Assert.ThrowsAsync<InvalidDataException>(() => attempt.InitializeAsync());
        using var check = db.OpenRawConnection();
        Assert.Equal(16, check.ExecuteScalar<int>("PRAGMA user_version"));
        Assert.Equal(5, check.GetTableInfo("BagSnapshots").Count);
        Assert.Equal(json, check.ExecuteScalar<string>("SELECT Payload FROM BagSnapshots"));
    }

    private static string DowngradeTo16(SqliteRepositoryTestContext db, bool damaged)
    {
        using var raw = db.OpenRawConnection();
        string payload = raw.ExecuteScalar<string>("SELECT Payload FROM BagSnapshots");
        var legacy = System.Text.Json.Nodes.JsonNode.Parse(payload)!.AsObject();
        legacy.Remove("Entries");
        if (damaged) legacy.Remove("Counts");
        string json = legacy.ToJsonString();
        raw.Execute("UPDATE BagSnapshots SET Payload=?", json);
        raw.Execute("ALTER TABLE BagSnapshots DROP COLUMN OffsetMinutes");
        raw.Execute("ALTER TABLE BagSnapshots DROP COLUMN EntryCount");
        raw.Execute("ALTER TABLE BagSnapshots DROP COLUMN Category");
        raw.Execute("PRAGMA user_version=16");
        return json;
    }

    [Fact]
    public async Task UnexpectedTableInSchema15AbortsMigration()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        await db.Database.InitializeAsync();
        await db.Database.DisposeAsync();
        using (var raw = db.OpenRawConnection()) raw.Execute("PRAGMA user_version=15");
        await using var attempt = new FurinaDatabase(new(db.DatabasePath));
        await Assert.ThrowsAsync<InvalidDataException>(() => attempt.InitializeAsync());
        using var check = db.OpenRawConnection();
        Assert.Equal(15, check.ExecuteScalar<int>("PRAGMA user_version"));
    }
}
