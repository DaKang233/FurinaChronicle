// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Gacha.Portable;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Portable;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Infrastructure.Gacha.Portable;

public sealed class Phase12GachaFileExchangeTests
{
    private const string Uid = "800000001";
    private const string SharedRecordId = "7000000000000000001";
    private static readonly DateTimeOffset OccurredAt =
        new DateTimeOffset(2026, 10, 6, 8, 0, 0, TimeSpan.FromHours(8)).AddTicks(1_234_567);
    private static readonly DateTimeOffset ReceivedAt = new(2026, 11, 9, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeProvider Clock = new ReceiptClock();

    // Host-side exchange of actual files; this does not exercise platform pickers or devices.
    [Fact]
    public async Task PortableZipRoundTripsBetweenReopenedDatabasesPreservingOriginsAndTargetIsolation()
    {
        var directory = Directory.CreateTempSubdirectory("FurinaGachaExchange-");
        try
        {
            string sourcePath = Path.Combine(directory.FullName, "source.db3");
            string targetPath = Path.Combine(directory.FullName, "target.db3");
            string outboundFile = Path.Combine(directory.FullName, "outbound.zip");
            string returnFile = Path.Combine(directory.FullName, "return.zip");
            string corruptFile = Path.Combine(directory.FullName, "truncated.zip");
            string staging = Path.Combine(directory.FullName, "staging");

            GameAccount sourceAccount;
            GachaRecord prayer, ode;
            await using (var source = OpenDatabase(sourcePath))
            {
                sourceAccount = await AddCopyAsync(source, "Synthetic source");
                prayer = Prayer(sourceAccount.Id, SharedRecordId, "Synthetic prayer");
                ode = new(sourceAccount.Id, GachaSystems.RecordId(GachaSystem.Ode, SharedRecordId),
                    "Synthetic costume", 5, OccurredAt.AddSeconds(1))
                {
                    ItemId = "501",
                    ItemType = "装扮",
                    GachaType = "20021",
                    UigfGachaType = "2000",
                    ScheduleId = "300",
                    IsUp = 1,
                    Provenance = new(DataOrigin.StandardImport,
                        new(ImportedAt: OccurredAt.AddDays(1).ToOffset(TimeSpan.FromHours(-4))),
                        acquisitionBatchId: new(Guid.Parse("40000000-0000-0000-0000-000000000002"))),
                };
                Assert.Equal(2, (await new SqliteGachaRecordRepository(source).SaveBatchAsync([prayer, ode])).InsertedCount);
            }

            await ExportAsync(sourcePath, sourceAccount, outboundFile, prayer, ode);
            byte[] zip = await File.ReadAllBytesAsync(outboundFile);
            await File.WriteAllBytesAsync(corruptFile, zip[..(zip.Length / 2)]);

            GameAccount targetAccount, siblingAccount;
            GachaRecord targetLocal, siblingLocal;
            LocalReceipt outbound;
            await using (var target = OpenDatabase(targetPath))
            {
                siblingAccount = await AddCopyAsync(target, "Synthetic sibling");
                targetAccount = await AddCopyAsync(target, "Synthetic target");
                Assert.NotEqual(sourceAccount.Id, targetAccount.Id);
                Assert.NotEqual(siblingAccount.Id, targetAccount.Id);
                Assert.Equal(sourceAccount.RoleIdentity, targetAccount.RoleIdentity);
                Assert.Equal(siblingAccount.RoleIdentity, targetAccount.RoleIdentity);

                targetLocal = Prayer(targetAccount.Id, "7000000000000000002", "Target-only prayer");
                // Matching by UID outside the selected archive would incorrectly hit this conflict.
                siblingLocal = Prayer(siblingAccount.Id, SharedRecordId, "Sibling-only prayer");
                Assert.Equal(2, (await new SqliteGachaRecordRepository(target)
                    .SaveBatchAsync([targetLocal, siblingLocal])).InsertedCount);
                outbound = (await ReceiveAsync(target, staging, outboundFile, targetAccount, added: 2, skipped: 0))!;
            }

            await using (var target = OpenDatabase(targetPath))
            {
                await AssertStoredAsync(target, targetAccount, prayer, ode, targetLocal);
                await AssertStoredAsync(target, siblingAccount, siblingLocal);
                Assert.Equal(outbound, await ReadReceiptAsync(target, outbound.OperationId));

                await ReceiveAsync(target, staging, outboundFile, targetAccount, added: 0, skipped: 2);
                Assert.Equal(1, await CountReceiptsAsync(target));
                Assert.Equal(outbound, await ReadReceiptAsync(target, outbound.OperationId));
                int commits = await target.Connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM OperationCommitResults;");
                var rejected = await PrepareAsync(CreateImporter(target, staging), corruptFile, targetAccount);
                Assert.False(rejected.Succeeded);
                Assert.Null(rejected.Session);
                Assert.False(string.IsNullOrWhiteSpace(rejected.FailureMessage));
                Assert.Equal(commits, await target.Connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM OperationCommitResults;"));
                Assert.Equal(1, await CountReceiptsAsync(target));
                await AssertStoredAsync(target, targetAccount, prayer, ode, targetLocal);
                await AssertStoredAsync(target, siblingAccount, siblingLocal);
            }

            await ExportAsync(targetPath, targetAccount, returnFile, prayer, ode, targetLocal);
            LocalReceipt returned;
            await using (var source = OpenDatabase(sourcePath))
            {
                Assert.Equal(0, await CountReceiptsAsync(source));
                returned = (await ReceiveAsync(source, staging, returnFile, sourceAccount, added: 1, skipped: 2))!;
                Assert.NotEqual(outbound.ReceiptId, returned.ReceiptId);
            }

            await using (var source = OpenDatabase(sourcePath))
            {
                await AssertStoredAsync(source, sourceAccount, prayer, ode, targetLocal);
                await ReceiveAsync(source, staging, returnFile, sourceAccount, added: 0, skipped: 3);
                Assert.Equal(1, await CountReceiptsAsync(source));
                Assert.Equal(returned, await ReadReceiptAsync(source, returned.OperationId));
            }
            Assert.Empty(Directory.EnumerateFileSystemEntries(staging));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static FurinaDatabase OpenDatabase(string path) => new(new SqliteDatabaseOptions(path));

    private static async Task<GameAccount> AddCopyAsync(FurinaDatabase database, string name)
    {
        var archive = SqliteRepositoryTestContext.CreateArchive(name);
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id, Uid);
        await new SqlitePlayerArchiveRepository(database).AddAsync(archive);
        await new SqliteGameAccountRepository(database).AddAsync(account);
        return account;
    }

    private static GachaRecord Prayer(Guid accountId, string id, string name) => new(accountId, id, name, 5, OccurredAt)
    {
        ItemId = "10000089",
        ItemType = "角色",
        GachaType = "301",
        UigfGachaType = "301",
        Provenance = new(DataOrigin.OfficialApi, new(FetchedAt: OccurredAt.AddMinutes(1)),
            acquisitionBatchId: new(Guid.Parse("40000000-0000-0000-0000-000000000001"))),
    };

    private static async Task ExportAsync(string databasePath, GameAccount account, string file,
        params GachaRecord[] expected)
    {
        var options = new SqliteDatabaseOptions(databasePath);
        await using var database = new FurinaDatabase(options);
        var exporter = new GachaPortableExportFileService(new SqliteGachaPortableExportSnapshotFactory(database, options, Clock),
            new GachaPortablePackageWriter());
        var written = await exporter.ExportAsync(file, account.PlayerArchiveId, [account.Id]);
        Assert.Equal(expected.Length, written.RecordCount);
        await using var stream = File.OpenRead(file);
        var read = await new GachaPortablePackageReader().ReadAsync(stream);
        Assert.Equal("2.0", read.FormatVersion);
        var exported = Assert.Single(read.Package.Accounts);
        Assert.Equal(account.RoleIdentity, exported.RoleIdentity);
        AssertRecords(expected, exported.Records, account.Id);
    }

    private static GachaPortableImportCoordinator CreateImporter(FurinaDatabase database, string staging) => new(
        new FileGachaPortableInputStager(staging), new GachaPortableIndexedPackageFactory(staging),
        new ServiceGachaPortableImportPlanner(new PlanGachaPortableImport(new SqlitePlayerArchiveRepository(database),
            new SqliteGameAccountRepository(database), new SqliteGachaRecordRepository(database), Clock)),
        new SqliteGachaAtomicChangeStore(database), Clock);

    private static Task<GachaPortableImportPrepareResult> PrepareAsync(GachaPortableImportCoordinator importer,
        string file, GameAccount account) => importer.PrepareAsync(
            new GachaImportSource(Path.GetFileName(file), _ => Task.FromResult<Stream>(File.OpenRead(file))),
            GachaPortableImportTarget.CurrentArchive(account.PlayerArchiveId), GachaImportMode.Incremental);

    private static async Task<LocalReceipt?> ReceiveAsync(FurinaDatabase database, string staging, string file,
        GameAccount account, int added, int skipped)
    {
        var importer = CreateImporter(database, staging);
        var prepared = await PrepareAsync(importer, file, account);
        Assert.True(prepared.Succeeded, prepared.FailureMessage);
        await using var session = prepared.Session!;
        Assert.True(session.Plan.CanApply, session.BlockingMessage);
        Assert.Equal(DataOrigin.FurinaImport, session.Plan.ImportContext.Origin);
        Assert.Equal(account.PlayerArchiveId, session.Plan.Archive.TargetArchiveId);
        Assert.Equal(account.Id, Assert.Single(session.Plan.Accounts).TargetAccountId);
        Assert.Equal(added, session.Plan.Preview.AddCount);
        Assert.Equal(skipped, session.Plan.Preview.SkipCount);
        var outcome = await importer.ApplyAsync(session);
        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal(added == 0 ? GachaPortableApplyOutcomeKind.NoOp : GachaPortableApplyOutcomeKind.Applied, outcome.Kind);
        var applied = Assert.IsType<GachaPortableApplyResult>(outcome.Result);
        Assert.Equal(added, applied.InsertedRecordCount);
        Assert.Equal(skipped, applied.SkippedRecordCount);
        Assert.Equal(0, applied.UpdatedRecordCount);
        if (added == 0)
        {
            Assert.Null(applied.ChangeSetId);
            return null;
        }

        var receipt = await ReadReceiptAsync(database, session.OperationId);
        Assert.False(string.IsNullOrEmpty(receipt.ReceiptId));
        Assert.Equal(session.ReceiptBatchId.ToString("D"), await database.Connection.ExecuteScalarAsync<string>(
            "SELECT ReceiptBatchId FROM PortableImportReceipts WHERE ReceiptId = ?;", receipt.ReceiptId));
        return receipt;
    }

    private static async Task<LocalReceipt> ReadReceiptAsync(FurinaDatabase database, OperationId operationId) => new(operationId,
        await database.Connection.ExecuteScalarAsync<string>(
            """
            SELECT r.ReceiptId FROM PortableImportReceipts r JOIN DataChangeSets c ON r.ChangeSetId = c.ChangeSetId
            WHERE c.OperationId = ? AND c.Origin = ? AND r.ReceivedAtUtcTicks = ?;
            """, operationId.ToString(), (int)DataOrigin.FurinaImport, ReceivedAt.UtcTicks));

    private static Task<int> CountReceiptsAsync(FurinaDatabase database) =>
        database.Connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM PortableImportReceipts;");

    private static async Task AssertStoredAsync(FurinaDatabase database, GameAccount account, params GachaRecord[] expected) =>
        AssertRecords(expected, await new SqliteGachaRecordRepository(database).GetRecentAsync(account.Id, 10), account.Id);

    private static void AssertRecords(IReadOnlyCollection<GachaRecord> expected, IReadOnlyCollection<GachaRecord> actual,
        Guid targetAccount)
    {
        Assert.Equal(expected.Count, actual.Count);
        foreach (var row in expected)
        {
            var found = Assert.Single(actual, record => record.ExternalRecordId == row.ExternalRecordId);
            Assert.Equal(row with { GameAccountId = targetAccount }, found);
            Assert.True(found.Time.EqualsExact(row.Time));
            Assert.Equal(row.Provenance.Timestamps.FetchedAt?.Offset, found.Provenance.Timestamps.FetchedAt?.Offset);
            Assert.Equal(row.Provenance.Timestamps.ImportedAt?.Offset, found.Provenance.Timestamps.ImportedAt?.Offset);
        }
    }

    private sealed record LocalReceipt(OperationId OperationId, string ReceiptId);

    private sealed class ReceiptClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ReceivedAt;
    }
}
