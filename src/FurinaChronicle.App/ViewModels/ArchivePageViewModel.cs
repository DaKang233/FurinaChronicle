// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.History;
using System.Collections.ObjectModel;

namespace FurinaChronicle.App.ViewModels;

public partial class ArchivePageViewModel(
    GetPlayerArchives getPlayerArchives,
    GetGameAccounts getGameAccounts,
    CreatePlayerArchive createPlayerArchive,
    RenamePlayerArchive renamePlayerArchive,
    DeletePlayerArchive deletePlayerArchive,
    AddGameAccount addGameAccount,
    UpdateGameAccount updateGameAccount,
    DeleteGameAccount deleteGameAccount)
    : ObservableObject
{
    private object? activeDeletion;

    public ObservableCollection<PlayerArchive> Archives { get; } = [];

    public ObservableCollection<GameAccount> Accounts { get; } = [];

    public IReadOnlyList<GameServerRegion> ServerRegions { get; } =
        Enum.GetValues<GameServerRegion>()
            .Where(region => region != GameServerRegion.Unknown)
            .ToArray();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReloadCommand))]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    [NotifyPropertyChangedFor(nameof(ShowBusyIndicator))]
    public partial bool IsBusy { get; set; }

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasArchive))]
    public partial PlayerArchive? SelectedArchive { get; set; }

    public bool HasArchive => SelectedArchive is not null;

    [ObservableProperty]
    public partial GameAccount? SelectedAccount { get; set; }

    [ObservableProperty]
    public partial string NewAccountUid { get; set; } = string.Empty;

    [ObservableProperty]
    public partial GameServerRegion SelectedServerRegion { get; set; } =
        GameServerRegion.Unknown;

    [ObservableProperty]
    public partial string? NewAccountDisplayName { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedStatusMessage))]
    public partial string StatusMessage { get; set; } = AppLanguage.Text("Loading archives.");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDeletionInProgress))]
    [NotifyPropertyChangedFor(nameof(IsNavigationAvailable))]
    [NotifyPropertyChangedFor(nameof(DisplayedStatusMessage))]
    private partial string? DeletionInProgressMessage { get; set; }

    public bool IsDeletionInProgress => DeletionInProgressMessage is not null;

    public bool IsNavigationAvailable => !IsDeletionInProgress;

    public string DisplayedStatusMessage => DeletionInProgressMessage ?? StatusMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeletionProgressDetail))]
    [NotifyPropertyChangedFor(nameof(DeletionProgressValue))]
    [NotifyPropertyChangedFor(nameof(HasDeterminateDeletionProgress))]
    [NotifyPropertyChangedFor(nameof(ShowBusyIndicator))]
    private partial ArchiveDeletionProgress? DeletionProgress { get; set; }

    public string? DeletionProgressDetail => DeletionProgress is { } progress
        ? ArchiveDeletionProgressText.Format(progress)
        : null;

    public double DeletionProgressValue => DeletionProgress?.Fraction ?? 0d;

    public bool HasDeterminateDeletionProgress => DeletionProgress?.Fraction is not null;

    public bool ShowBusyIndicator => IsBusy && !HasDeterminateDeletionProgress;

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    public Task InitializeAsync() => ReloadAsync();

    [RelayCommand(CanExecute = nameof(CanRun))]
    public async Task ReloadAsync()
    {
        Guid? archiveId = SelectedArchive?.Id;
        Guid? accountId = SelectedAccount?.Id;

        await ExecuteBusyAsync(async () =>
        {
            await LoadArchivesCoreAsync(archiveId);
            await LoadAccountsCoreAsync(accountId);
            StatusMessage = SelectedArchive is null
                ? AppLanguage.Text("No archives yet.")
                : AppLanguage.Format($"Loaded archive '{SelectedArchive.Name}'.");
        });
    }

    public async Task SelectArchiveAsync(PlayerArchive? archive)
    {
        await ExecuteBusyAsync(async () =>
        {
            SelectedArchive = archive;
            await LoadAccountsCoreAsync();
            StatusMessage = archive is null
                ? AppLanguage.Text("Select an archive first.")
                : AppLanguage.Format($"Selected archive '{archive.Name}'.");
        });
    }

    public void SelectAccount(GameAccount? account)
    {
        if (account is not null &&
            account.PlayerArchiveId != SelectedArchive?.Id)
        {
            ErrorMessage = AppLanguage.Text("The selected account does not belong to the current archive.");
            return;
        }

        SelectedAccount = account;
        ErrorMessage = null;
        StatusMessage = account is null
            ? AppLanguage.Text("No account is selected in this archive.")
            : AppLanguage.Format($"Selected account {account.Uid}.");
    }

    public async Task CreateArchiveAsync(string name)
    {
        await ExecuteBusyAsync(async () =>
        {
            PlayerArchive archive =
                await createPlayerArchive.ExecuteAsync(name);
            await LoadArchivesCoreAsync(archive.Id);
            await LoadAccountsCoreAsync();
            StatusMessage = AppLanguage.Format($"Created archive '{archive.Name}'.");
        });
    }

    public async Task RenameSelectedArchiveAsync(string name)
    {
        await ExecuteBusyAsync(async () =>
        {
            if (SelectedArchive is null)
            {
                throw new InvalidOperationException(AppLanguage.Text("Select an archive to rename."));
            }

            PlayerArchive archive = await renamePlayerArchive.ExecuteAsync(
                SelectedArchive.Id,
                name);
            await LoadArchivesCoreAsync(archive.Id);
            await LoadAccountsCoreAsync(SelectedAccount?.Id);
            StatusMessage = AppLanguage.Format($"Renamed the archive to '{archive.Name}'.");
        });
    }

    public async Task DeleteSelectedArchiveAsync()
    {
        await ExecuteDeletionAsync(async progress =>
        {
            if (SelectedArchive is null)
            {
                throw new InvalidOperationException(AppLanguage.Text("Select an archive to delete."));
            }

            string archiveName = SelectedArchive.Name;
            await deletePlayerArchive.ExecuteAsync(SelectedArchive.Id, progress: progress);
            SelectedArchive = null;
            SelectedAccount = null;
            await LoadArchivesCoreAsync();
            await LoadAccountsCoreAsync();
            // Selection is by stable archive id; after a delete the page falls back
            // explicitly instead of silently keeping a stale selection.
            StatusMessage = SelectedArchive is null
                ? AppLanguage.Format($"Deleted archive '{archiveName}'. No archives remain.")
                : AppLanguage.Format($"Deleted archive '{archiveName}' and selected '{SelectedArchive.Name}'.");
        }, permanentDeletionMessage: AppLanguage.Text("Permanently deleting the archive…"));
    }

    public async Task CreateAccountAsync()
    {
        await ExecuteBusyAsync(async () =>
        {
            if (SelectedArchive is null)
            {
                throw new InvalidOperationException(AppLanguage.Text("Select an archive first."));
            }

            string displayName = string.IsNullOrWhiteSpace(NewAccountDisplayName)
                ? NewAccountUid
                : $"{NewAccountUid} ({NewAccountDisplayName.Trim()})";
            GameAccount account = await addGameAccount.ExecuteAsync(
                SelectedArchive.Id,
                NewAccountUid,
                SelectedServerRegion,
                displayName);

            await LoadAccountsCoreAsync(account.Id);
            NewAccountUid = string.Empty;
            SelectedServerRegion = GameServerRegion.Unknown;
            NewAccountDisplayName = null;
            StatusMessage = AppLanguage.Format($"Created account {account.Uid}.");
        });
    }

    public async Task EditSelectedAccountAsync(
        string displayName,
        string uid)
    {
        await ExecuteBusyAsync(async () =>
        {
            if (SelectedAccount is null)
            {
                throw new InvalidOperationException(AppLanguage.Text("Select an account to edit."));
            }

            string previousUid = SelectedAccount.Uid;
            string finalUid = uid == string.Empty ? previousUid : uid;
            string finalName = string.IsNullOrWhiteSpace(displayName)
                ? finalUid
                : $"{finalUid} ({displayName.Trim()})";
            GameServerRegion region = GameServerRegionResolver.Resolve(finalUid);
            GameAccount account = await updateGameAccount.ExecuteAsync(
                SelectedAccount.Id,
                finalUid,
                region,
                finalName);

            await LoadAccountsCoreAsync(account.Id);
            StatusMessage = AppLanguage.Format($"Updated account {previousUid}.");
        });
    }

    public async Task DeleteSelectedAccountAsync()
    {
        await ExecuteDeletionAsync(async progress =>
        {
            if (SelectedAccount is null)
            {
                throw new InvalidOperationException(AppLanguage.Text("Select an account to delete."));
            }

            string uid = SelectedAccount.Uid;
            await deleteGameAccount.ExecuteAsync(SelectedAccount.Id, progress: progress);
            SelectedAccount = null;
            await LoadAccountsCoreAsync();
            StatusMessage = AppLanguage.Format($"Deleted account {uid}.");
        }, permanentDeletionMessage: AppLanguage.Text("Permanently deleting the game account…"));
    }

    partial void OnNewAccountUidChanged(string value)
    {
        SelectedServerRegion = GameServerRegionResolver.Resolve(value);
    }

    private bool CanRun() => !IsBusy;

    private async Task LoadArchivesCoreAsync(Guid? selectedArchiveId = null)
    {
        IReadOnlyList<PlayerArchive> archives =
            await getPlayerArchives.ExecuteAsync();

        Archives.Clear();
        foreach (PlayerArchive archive in archives)
        {
            Archives.Add(archive);
        }

        SelectedArchive = selectedArchiveId is null
            ? Archives.FirstOrDefault()
            : Archives.FirstOrDefault(archive => archive.Id == selectedArchiveId) ??
              Archives.FirstOrDefault();
    }

    private async Task LoadAccountsCoreAsync(Guid? selectedAccountId = null)
    {
        Accounts.Clear();
        SelectedAccount = null;
        if (SelectedArchive is null)
        {
            return;
        }

        IReadOnlyList<GameAccount> accounts =
            await getGameAccounts.ExecuteAsync(SelectedArchive.Id);
        foreach (GameAccount account in accounts)
        {
            Accounts.Add(account);
        }

        SelectedAccount = selectedAccountId is null
            ? Accounts.FirstOrDefault()
            : Accounts.FirstOrDefault(account => account.Id == selectedAccountId) ??
              Accounts.FirstOrDefault();
    }

    private Task ExecuteDeletionAsync(
        Func<IProgress<ArchiveDeletionProgress>, Task> operation,
        string permanentDeletionMessage)
    {
        return ExecuteBusyAsync(async () =>
        {
            var currentDeletion = new object();
            activeDeletion = currentDeletion;
            try
            {
                DeletionInProgressMessage = permanentDeletionMessage;
                DeletionProgress = new(ArchiveDeletionStage.Preparing);
                var progress = new Progress<ArchiveDeletionProgress>(value =>
                {
                    if (ReferenceEquals(activeDeletion, currentDeletion))
                    {
                        DeletionProgress = value;
                    }
                });
                await operation(progress);
            }
            finally
            {
                activeDeletion = null;
                DeletionProgress = null;
                DeletionInProgressMessage = null;
            }
        });
    }

    private async Task ExecuteBusyAsync(Func<Task> operation)
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            IsBusy = true;
            ErrorMessage = null;
            await operation();
        }
        catch (OperationCanceledException)
        {
            ErrorMessage = AppLanguage.Text("Operation canceled.");
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
