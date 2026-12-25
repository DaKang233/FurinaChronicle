// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.History;
using SQLite;

namespace FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

public sealed class Phase12ArchivePurgeFailureTests
{
    private static readonly DateTimeOffset SeedTime = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task PurgeArchiveAsync_ReceiptWriteFailureRollsBackAfterReopenAndCanRetry()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        (ArchiveCopy target, ArchiveCopy retained) = await SeedCopiesAsync(context);
        var reports = new List<ArchiveDeletionProgress>();
        ArchiveScopePurgeRequest request = CreatePurge(target.Archive.Id) with
        {
            Progress = new InlineProgress(reports.Add),
        };
        const string fault = "synthetic purge receipt failure";
        using (SQLiteConnection raw = context.OpenRawConnection())
        {
            // The receipt is written after history cleanup, tombstones and the parent delete.
            raw.Execute($$"""
                CREATE TRIGGER FailArchivePurgeReceipt
                BEFORE INSERT ON OperationCommitResults
                WHEN NEW.OperationId = '{{request.OperationId}}'
                BEGIN
                    SELECT RAISE(ABORT, '{{fault}}');
                END;
                """);
        }

        IArchiveOperationHistoryStore history = context.AtomicGacha;
        SQLiteException error = await Assert.ThrowsAsync<SQLiteException>(() => history.PurgeArchiveAsync(request));
        Assert.Contains(fault, error.Message);
        Assert.Contains(reports, item => item.Stage == ArchiveDeletionStage.RecordingDeletions &&
            item.Completed == 1 && item.Total == 1);
        Assert.Equal(ArchiveDeletionStage.Finalizing, reports[^1].Stage);

        await context.Database.DisposeAsync();
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
        await AssertPurgeNotAppliedAsync(context, reopened, request, target, retained);
        using (SQLiteConnection raw = context.OpenRawConnection())
        {
            raw.Execute("DROP TRIGGER FailArchivePurgeReceipt;");
        }
        await AssertPurgeRetrySucceedsAsync(context, reopened, request, target, retained);
    }

    [Fact]
    public async Task PurgeArchiveAsync_CanceledWhileQueuedLeavesCopiesIntactAfterReopenAndCanRetry()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        (ArchiveCopy target, ArchiveCopy retained) = await SeedCopiesAsync(context);
        PlayerArchive blocker = SqliteRepositoryTestContext.CreateArchive("Synthetic unrelated empty archive");
        await context.Archives.AddAsync(blocker);
        ArchiveScopePurgeRequest request = CreatePurge(target.Archive.Id);
        IArchiveOperationHistoryStore history = context.AtomicGacha;

        TimeSpan timeout = TimeSpan.FromSeconds(15);
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        Task<ArchiveOperationResult> blockingPurge = history.PurgeArchiveAsync(CreatePurge(blocker.Id) with
        {
            Progress = new InlineProgress(progress =>
            {
                if (progress.Stage != ArchiveDeletionStage.ClearingHistory)
                {
                    return;
                }
                entered.TrySetResult();
                if (!release.Wait(timeout))
                {
                    throw new TimeoutException("The test did not release the unrelated purge.");
                }
            }),
        });
        try
        {
            // Cancel at the deletion gate, not inside the active purge's transaction.
            await entered.Task.WaitAsync(timeout);
            using var cancellation = new CancellationTokenSource();
            Task<ArchiveOperationResult> queuedPurge = history.PurgeArchiveAsync(request, cancellation.Token);
            Assert.False(queuedPurge.IsCompleted);

            cancellation.Cancel();
            OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => queuedPurge.WaitAsync(timeout));
            Assert.Equal(cancellation.Token, error.CancellationToken);
            Assert.False(blockingPurge.IsCompleted);
        }
        finally
        {
            release.Set();
            await blockingPurge.WaitAsync(timeout);
        }
        Assert.Equal(ChangeExecutionStatus.Applied, (await blockingPurge).Status);

        await context.Database.DisposeAsync();
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
        await AssertPurgeNotAppliedAsync(context, reopened, request, target, retained);
        await AssertPurgeRetrySucceedsAsync(context, reopened, request, target, retained);
    }

    private static async Task<(ArchiveCopy Target, ArchiveCopy Retained)> SeedCopiesAsync(
        SqliteRepositoryTestContext context)
    {
        ArchiveCopy target = await SeedCopyAsync(context, "Synthetic target");
        ArchiveCopy retained = await SeedCopyAsync(context, "Synthetic retained copy");
        Assert.Equal(target.Account.Uid, retained.Account.Uid);
        Assert.NotNull(target.Account.GameRoleIdentityId);
        Assert.Equal(target.Account.GameRoleIdentityId, retained.Account.GameRoleIdentityId);
        Assert.NotEqual(target.Account.Id, retained.Account.Id);
        return (target, retained);
    }

    private static async Task<ArchiveCopy> SeedCopyAsync(SqliteRepositoryTestContext context, string name)
    {
        PlayerArchive archive = SqliteRepositoryTestContext.CreateArchive(name);
        GameAccount account = SqliteRepositoryTestContext.CreateAccount(archive.Id, displayName: name);
        await context.Archives.AddAsync(archive);
        await context.Accounts.AddAsync(account);
        var reference = new GachaFactReference(account.Id, "1001");
        var record = new GachaRecord(account.Id, reference.ExternalRecordId, name, 5, SeedTime)
        {
            GachaType = "301",
            UigfGachaType = "301",
            Provenance = new RecordProvenance(DataOrigin.StandardImport),
        };
        OperationId operationId = OperationId.New();
        GachaAtomicChangeResult receipt = await context.AtomicGacha.CommitAsync(new GachaAtomicChangeRequest(
            operationId, DataChangeOperationKind.Import, DataOrigin.StandardImport, name,
            SeedTime, SeedTime.AddSeconds(1), [new GachaFactMutation(reference, record)]));
        Assert.Equal(ChangeExecutionStatus.Applied, receipt.Status);
        GachaFactState fact = Assert.IsType<GachaFactState>(await context.AtomicGacha.GetCurrentAsync(reference));
        Assert.Equal(record, fact.Record);
        GachaRevisionItem revision = Assert.Single(await context.AtomicGacha.GetRevisionsByAccountAsync(account.Id));
        Assert.Equal(record, revision.After);
        OperationHistoryItem history = Assert.Single(await context.AtomicGacha.GetHistoryAsync(archive.Id, 10));
        Assert.Equal(receipt.ChangeSetId, history.ChangeSetId);
        Assert.True(history.IsUndoEligible);
        return new(archive, account, fact, revision, history, operationId);
    }

    private static ArchiveScopePurgeRequest CreatePurge(Guid archiveId) => new(
        OperationId.New(), archiveId, SeedTime.AddDays(1), SeedTime.AddDays(1), "Synthetic archive purge");

    private static async Task AssertPurgeNotAppliedAsync(
        SqliteRepositoryTestContext context, FurinaDatabase database, ArchiveScopePurgeRequest request,
        ArchiveCopy target, ArchiveCopy retained)
    {
        var changes = new SqliteGachaAtomicChangeStore(database);
        await AssertCopyIntactAsync(context, database, changes, target);
        await AssertCopyIntactAsync(context, database, changes, retained);
        Assert.Null(await changes.FindCommittedAsync(request.OperationId));
        using SQLiteConnection raw = context.OpenRawConnection();
        Assert.Equal(0, raw.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM DataChangeSets WHERE OperationId = ?;", request.OperationId.ToString()));
        Assert.Equal(0, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM LocalOnlyTombstones;"));
        Assert.Null(raw.ExecuteScalar<string>("PRAGMA foreign_key_check;"));
    }

    private static async Task AssertPurgeRetrySucceedsAsync(
        SqliteRepositoryTestContext context, FurinaDatabase database, ArchiveScopePurgeRequest request,
        ArchiveCopy target, ArchiveCopy retained)
    {
        var changes = new SqliteGachaAtomicChangeStore(database);
        IArchiveOperationHistoryStore history = changes;
        ArchiveOperationResult applied = await history.PurgeArchiveAsync(request);
        Assert.Equal(ChangeExecutionStatus.Applied, applied.Status);
        Assert.NotNull(applied.ChangeSetId);
        Assert.Equal(1, applied.AffectedRecordCount);
        ArchiveOperationResult replay = await history.PurgeArchiveAsync(request);
        Assert.Equal(ChangeExecutionStatus.AlreadyCommitted, replay.Status);
        Assert.Equal(ChangeExecutionStatus.Applied, replay.OriginalStatus);
        Assert.Equal(applied.ChangeSetId, replay.ChangeSetId);
        Assert.Equal(applied.AffectedRecordCount, replay.AffectedRecordCount);

        Assert.Null(await new SqlitePlayerArchiveRepository(database).GetByIdAsync(target.Archive.Id));
        Assert.Null(await new SqliteGameAccountRepository(database).GetByIdAsync(target.Account.Id));
        Assert.Null(await changes.GetCurrentAsync(target.Revision.Reference));
        Assert.Empty(await changes.GetRevisionsByAccountAsync(target.Account.Id));
        await AssertCopyIntactAsync(context, database, changes, retained);
        Assert.Empty(await changes.FindActiveTombstonesAsync([retained.Revision.Reference]));
        using SQLiteConnection raw = context.OpenRawConnection();
        Assert.Equal(1, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM LocalOnlyTombstones;"));
        Assert.Equal(1, raw.ExecuteScalar<int>(
            """
            SELECT COUNT(*) FROM LocalOnlyTombstones
            WHERE ArchiveId = ? AND DeletedByChangeSetId = ? AND IsActive = 1;
            """, target.Archive.Id.ToString("D"), applied.ChangeSetId.Value.ToString("D")));
    }

    private static async Task AssertCopyIntactAsync(
        SqliteRepositoryTestContext context, FurinaDatabase database, SqliteGachaAtomicChangeStore changes,
        ArchiveCopy expected)
    {
        Assert.Equal(expected.Archive, await new SqlitePlayerArchiveRepository(database).GetByIdAsync(expected.Archive.Id));
        Assert.Equal(expected.Account, await new SqliteGameAccountRepository(database).GetByIdAsync(expected.Account.Id));
        Assert.Equal(expected.Fact, await changes.GetCurrentAsync(expected.Revision.Reference));
        Assert.Equal(expected.Revision, Assert.Single(await changes.GetRevisionsByAccountAsync(expected.Account.Id)));
        Assert.Equivalent(expected.History, Assert.Single(await changes.GetHistoryAsync(expected.Archive.Id, 10)), strict: true);
        var receipt = Assert.IsType<GachaAtomicChangeResult>(await changes.FindCommittedAsync(expected.OperationId));
        Assert.Equal(expected.History.ChangeSetId, receipt.ChangeSetId);
        Assert.Equal(ChangeExecutionStatus.Applied, receipt.OriginalStatus);
        using SQLiteConnection raw = context.OpenRawConnection();
        Assert.Equal(1, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM UndoMaterials WHERE ChangeSetId = ?;",
            expected.History.ChangeSetId.ToString("D")));
    }

    private sealed record ArchiveCopy(PlayerArchive Archive, GameAccount Account, GachaFactState Fact,
        GachaRevisionItem Revision, OperationHistoryItem History, OperationId OperationId);

    private sealed class InlineProgress(Action<ArchiveDeletionProgress> report) : IProgress<ArchiveDeletionProgress>
    {
        public void Report(ArchiveDeletionProgress value) => report(value);
    }
}
