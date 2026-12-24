// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.History;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Management;

// Page-local archive/account management state. Selection is kept only as stable IDs inside this
// page instance; entering the page always re-queries the database and repairs stale selections.
public interface IArchiveManagementSource
{
    Task<IReadOnlyList<PlayerArchive>> GetArchivesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<GameAccount>> GetAccountsAsync(
        Guid playerArchiveId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UnresolvedGameAccountDiagnostic>> GetUnresolvedAsync(
        CancellationToken cancellationToken = default);

    Task<PlayerArchive> CreateArchiveAsync(string name, CancellationToken cancellationToken = default);

    Task<PlayerArchive> RenameArchiveAsync(
        Guid archiveId,
        string name,
        CancellationToken cancellationToken = default);

    Task DeleteArchiveAsync(
        Guid archiveId,
        CancellationToken cancellationToken = default,
        IProgress<ArchiveDeletionProgress>? progress = null);

    Task<GameAccount> AddAccountAsync(
        Guid playerArchiveId,
        string uid,
        GameServerRegion serverRegion,
        string? displayName,
        CancellationToken cancellationToken = default);

    Task<GameAccount> UpdateAccountAsync(
        Guid gameAccountId,
        string uid,
        GameServerRegion serverRegion,
        string? displayName,
        CancellationToken cancellationToken = default);

    Task DeleteAccountAsync(
        Guid gameAccountId,
        CancellationToken cancellationToken = default,
        IProgress<ArchiveDeletionProgress>? progress = null);
}

public sealed record ArchiveManagementSnapshot
{
    public IReadOnlyList<PlayerArchive> Archives { get; init; } = [];
    public IReadOnlyList<GameAccount> Accounts { get; init; } = [];
    public IReadOnlyList<UnresolvedGameAccountDiagnostic> Unresolved { get; init; } = [];
    public Guid? SelectedArchiveId { get; init; }
    public Guid? SelectedAccountId { get; init; }
    public bool IsBusy { get; init; }
    public string Status { get; init; } = AppLanguage.Text("Ready to load");
    public string? Error { get; init; }

    public PlayerArchive? SelectedArchive =>
        Archives.FirstOrDefault(archive => archive.Id == SelectedArchiveId);

    public GameAccount? SelectedAccount =>
        Accounts.FirstOrDefault(account => account.Id == SelectedAccountId);

    public int ArchiveCount => Archives.Count;

    public int AccountCount => Accounts.Count;

    public int UnresolvedCount => Unresolved.Count;

    public bool IsSelectedArchiveUnresolved =>
        SelectedArchiveId is Guid archiveId &&
        Unresolved.Any(item => item.PlayerArchiveId == archiveId);
}

public sealed class ArchiveManagementState(IArchiveManagementSource source)
{
    private Guid? preferredArchiveId;
    private Guid? preferredAccountId;

    public ArchiveManagementSnapshot Snapshot { get; private set; } = new();

    public Task EnterAsync(CancellationToken cancellationToken = default) =>
        LoadAsync(null, cancellationToken);

    public Task SelectArchiveAsync(Guid archiveId, CancellationToken cancellationToken = default)
    {
        preferredArchiveId = archiveId;
        preferredAccountId = null;
        return LoadAsync(null, cancellationToken);
    }

    public Task SelectAccountAsync(Guid? gameAccountId, CancellationToken cancellationToken = default)
    {
        preferredAccountId = gameAccountId;
        return LoadAsync(null, cancellationToken);
    }

    public async Task CreateArchiveAsync(string name, CancellationToken cancellationToken = default)
    {
        try
        {
            PlayerArchive created = await source.CreateArchiveAsync(name, cancellationToken);
            preferredArchiveId = created.Id;
            preferredAccountId = null;
            await LoadAsync(AppLanguage.Format($"Created archive '{created.Name}'."), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Fail(ManagementTexts.DescribeOperationFailure(exception));
        }
    }

    public async Task RenameArchiveAsync(string name, CancellationToken cancellationToken = default)
    {
        if (Snapshot.SelectedArchiveId is not Guid archiveId)
        {
            Fail(AppLanguage.Text("Choose the archive to rename."));
            return;
        }

        try
        {
            PlayerArchive renamed = await source.RenameArchiveAsync(archiveId, name, cancellationToken);
            await LoadAsync(AppLanguage.Format($"Renamed the archive to '{renamed.Name}'."), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Fail(ManagementTexts.DescribeOperationFailure(exception));
        }
    }

    public async Task DeleteArchiveAsync(
        CancellationToken cancellationToken = default,
        IProgress<ArchiveDeletionProgress>? progress = null)
    {
        if (Snapshot.SelectedArchiveId is not Guid archiveId)
        {
            Fail(AppLanguage.Text("Choose the archive to delete."));
            return;
        }

        try
        {
            await source.DeleteArchiveAsync(archiveId, cancellationToken, progress);
            // Keep the deleted ID as the preferred one so reload reports the fallback explicitly.
            preferredArchiveId = archiveId;
            await LoadAsync(AppLanguage.Text("The archive and its local data were permanently deleted."), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Fail(ManagementTexts.DescribeOperationFailure(exception));
        }
    }

    public async Task AddAccountAsync(
        string uid,
        GameServerRegion serverRegion,
        string? displayName,
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.SelectedArchiveId is not Guid archiveId)
        {
            Fail(AppLanguage.Text("Choose an archive for the new account."));
            return;
        }

        try
        {
            GameAccount created = await source.AddAccountAsync(
                archiveId,
                uid,
                serverRegion,
                displayName,
                cancellationToken);
            preferredAccountId = created.Id;
            await LoadAsync(AppLanguage.Format($"Added account UID {created.Uid}."), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Fail(ManagementTexts.DescribeOperationFailure(exception));
        }
    }

    public async Task UpdateAccountAsync(
        string uid,
        GameServerRegion serverRegion,
        string? displayName,
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.SelectedAccountId is not Guid accountId)
        {
            Fail(AppLanguage.Text("Choose the game account to edit."));
            return;
        }

        try
        {
            GameAccount updated = await source.UpdateAccountAsync(
                accountId,
                uid,
                serverRegion,
                displayName,
                cancellationToken);
            await LoadAsync(AppLanguage.Format($"Updated account UID {updated.Uid}."), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Fail(ManagementTexts.DescribeOperationFailure(exception));
        }
    }

    public async Task DeleteAccountAsync(
        CancellationToken cancellationToken = default,
        IProgress<ArchiveDeletionProgress>? progress = null)
    {
        if (Snapshot.SelectedAccountId is not Guid accountId)
        {
            Fail(AppLanguage.Text("Choose the game account to delete."));
            return;
        }

        try
        {
            await source.DeleteAccountAsync(accountId, cancellationToken, progress);
            preferredAccountId = accountId;
            await LoadAsync(AppLanguage.Text("The game account and its local data were permanently deleted."), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Fail(ManagementTexts.DescribeOperationFailure(exception));
        }
    }

    public string BuildDeleteArchiveWarning() =>
        ManagementTexts.DeleteArchiveConfirmation + Environment.NewLine + Environment.NewLine +
        ManagementTexts.ArchiveCascadeWarning(Snapshot.Accounts.Count);

    public string BuildDeleteAccountWarning() =>
        ManagementTexts.DeleteAccountConfirmation + Environment.NewLine + Environment.NewLine +
        ManagementTexts.AccountCascadeWarning();

    public UnresolvedGameAccountDiagnostic? DiagnosticFor(GameAccount account) =>
        Snapshot.Unresolved.FirstOrDefault(item => item.GameAccountId == account.Id);

    private async Task LoadAsync(string? operationStatus, CancellationToken cancellationToken)
    {
        Set(Snapshot with { IsBusy = true, Status = AppLanguage.Text("Loading local archives…"), Error = null });
        try
        {
            IReadOnlyList<PlayerArchive> archives = await source.GetArchivesAsync(cancellationToken);
            List<string> notes = [];
            Guid? archiveId = preferredArchiveId is Guid preferredArchive &&
                archives.Any(archive => archive.Id == preferredArchive)
                ? preferredArchive
                : archives.FirstOrDefault()?.Id;
            if (preferredArchiveId is not null && archiveId != preferredArchiveId)
            {
                notes.Add(archives.Count == 0
                    ? AppLanguage.Text("The previous archive no longer exists. Create an archive to continue.")
                    : AppLanguage.Text("The previous archive no longer exists. Selected the first available archive."));
            }

            IReadOnlyList<GameAccount> accounts = archiveId is Guid selectedArchive
                ? await source.GetAccountsAsync(selectedArchive, cancellationToken)
                : [];
            Guid? accountId = preferredAccountId is Guid preferredAccount &&
                accounts.Any(account => account.Id == preferredAccount)
                ? preferredAccount
                : accounts.FirstOrDefault()?.Id;
            if (preferredAccountId is not null && accountId != preferredAccountId)
            {
                notes.Add(accounts.Count == 0
                    ? AppLanguage.Text("The previous account no longer exists. This archive has no accounts.")
                    : AppLanguage.Text("The previous account no longer exists. Selected the first account in this archive."));
            }

            IReadOnlyList<UnresolvedGameAccountDiagnostic> unresolved =
                await source.GetUnresolvedAsync(cancellationToken);
            preferredArchiveId = archiveId;
            preferredAccountId = accountId;
            string status = operationStatus ??
                (archives.Count == 0
                    ? AppLanguage.Text("Create an archive before adding a game account.")
                    : AppLanguage.Format($"Loaded {archives.Count} archives and {accounts.Count} accounts in the current selection."));
            if (notes.Count > 0)
            {
                status = string.Join(Environment.NewLine, notes) + Environment.NewLine + status;
            }

            Set(new ArchiveManagementSnapshot
            {
                Archives = archives,
                Accounts = accounts,
                Unresolved = unresolved,
                SelectedArchiveId = archiveId,
                SelectedAccountId = accountId,
                Status = status
            });
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Set(Snapshot with
            {
                IsBusy = false,
                Status = AppLanguage.Text("Could not load archives and accounts."),
                Error = ManagementTexts.DescribeOperationFailure(exception)
            });
        }
    }

    private void Fail(string message)
    {
        Set(Snapshot with { IsBusy = false, Error = message });
    }

    private void Set(ArchiveManagementSnapshot snapshot) => Snapshot = snapshot;
}
