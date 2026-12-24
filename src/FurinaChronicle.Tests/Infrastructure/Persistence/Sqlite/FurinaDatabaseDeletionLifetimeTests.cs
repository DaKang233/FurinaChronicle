// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.History;

namespace FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

public sealed class FurinaDatabaseDeletionLifetimeTests
{
    [Fact]
    public async Task CloseWaitsForActivePurgeAndPreventsAnotherPurgeFromStarting()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        PlayerArchive first = SqliteRepositoryTestContext.CreateArchive("First");
        PlayerArchive second = SqliteRepositoryTestContext.CreateArchive("Second");
        await context.Archives.AddAsync(first);
        await context.Archives.AddAsync(second);

        TimeSpan timeout = TimeSpan.FromSeconds(15);
        using var pause = new PausePurge(timeout);
        Task<GachaAtomicChangeResult> purge = context.AtomicGacha.PurgeArchiveAsync(
            CreateRequest(first.Id) with { Progress = pause });
        Task<GachaAtomicChangeResult> queued;
        Task close;
        try
        {
            await pause.Entered.Task.WaitAsync(timeout);
            queued = context.AtomicGacha.PurgeArchiveAsync(CreateRequest(second.Id));
            Assert.False(queued.IsCompleted);

            close = context.Database.DisposeAsync().AsTask();
            Assert.False(close.IsCompleted);
            Assert.Same(close, context.Database.DisposeAsync().AsTask());
            await Assert.ThrowsAsync<ObjectDisposedException>(() =>
                context.AtomicGacha.PurgeArchiveAsync(CreateRequest(second.Id)));
        }
        finally
        {
            pause.Release.Set();
        }

        Assert.Equal(ChangeExecutionStatus.Applied, (await purge.WaitAsync(timeout)).Status);
        await close.WaitAsync(timeout);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => queued.WaitAsync(timeout));

        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
        var archives = new SqlitePlayerArchiveRepository(reopened);
        Assert.Equal(second.Id, Assert.Single(await archives.GetAllAsync()).Id);
    }

    private static GachaScopePurgeRequest CreateRequest(Guid scopeId)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new(OperationId.New(), scopeId, now, now, "Synthetic archive deletion");
    }

    private sealed class PausePurge(TimeSpan timeout) : IProgress<ArchiveDeletionProgress>, IDisposable
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Release { get; } = new();

        public void Report(ArchiveDeletionProgress progress)
        {
            if (progress.Stage != ArchiveDeletionStage.ClearingHistory)
            {
                return;
            }

            Entered.TrySetResult();
            if (!Release.Wait(timeout))
            {
                throw new TimeoutException("The regression test did not release the purge.");
            }
        }

        public void Dispose() => Release.Dispose();
    }
}
