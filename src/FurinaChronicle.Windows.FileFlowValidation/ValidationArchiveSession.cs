// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Windows.Composition;

namespace FurinaChronicle.Windows.FileFlowValidation;

// File-only composition. Do not use the production shell, settings, startup adoption or DI.
internal sealed class ValidationArchiveSession : IAsyncDisposable
{
    private readonly SqliteDatabaseSession lease;
    private readonly FurinaDatabase database;

    private ValidationArchiveSession(ValidationPaths paths, SqliteDatabaseSession lease, FurinaDatabase database)
    {
        this.lease = lease;
        this.database = database;
        var changes = new SqliteGachaAtomicChangeStore(
            database, capacityProvider: null, chatCopies: null, archiveRestoreScratchDirectory: paths.RestoreScratch);
        var workspace = new ValidationArchiveWorkspace(paths);
        ArchiveTransferServiceSet services = WindowsArchiveTransferServices.Create(database, changes, workspace);
        Source = new ServiceArchiveTransferSource(
            new GetPlayerArchives(new SqlitePlayerArchiveRepository(database)),
            new SqliteGameAccountRepository(database),
            services);
        State = new ArchiveTransferState(Source, workspace, TimeProvider.System);
    }

    public IArchiveTransferSource Source { get; }
    public ArchiveTransferState State { get; }

    public static async Task<ValidationArchiveSession> OpenAsync(ValidationPaths paths)
    {
        paths.Prepare();
        var options = new SqliteDatabaseOptions(paths.Database);
        var lease = new SqliteDatabaseSession(options);
        FurinaDatabase? database = null;
        try
        {
            if (!lease.TryAcquire()) throw new IOException("The validation database is already in use.");
            database = new FurinaDatabase(options, lease);
            await database.InitializeAsync();
            return new ValidationArchiveSession(paths, lease, database);
        }
        catch
        {
            try { if (database is not null) await database.DisposeAsync(); }
            finally { lease.Dispose(); }
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { await State.ReleaseAsync(); }
        finally
        {
            try { await database.DisposeAsync(); }
            finally { lease.Dispose(); }
        }
    }
}
