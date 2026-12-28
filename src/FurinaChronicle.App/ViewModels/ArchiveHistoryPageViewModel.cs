// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.HistoryDomains;
using System.Collections.ObjectModel;

namespace FurinaChronicle.App.ViewModels;

public partial class ArchiveHistoryPageViewModel(
    GetPlayerArchives getPlayerArchives,
    IGachaAtomicChangeStore atomicChangeStore,
    IArchiveOperationHistoryStore operationHistoryStore,
    IArchiveDomainHistoryStore domainHistoryStore)
    : ObservableObject
{
    public ObservableCollection<PlayerArchive> Archives { get; } = [];

    public ObservableCollection<GachaOperationHistoryDisplayItem>
        OperationHistory { get; } = [];

    public ObservableCollection<GachaRevisionDisplayItem>
        SelectedOperationRevisions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    [NotifyCanExecuteChangedFor(nameof(ReloadCommand))]
    public partial bool IsBusy { get; set; }

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty]
    public partial PlayerArchive? SelectedArchive { get; set; }

    [ObservableProperty]
    public partial GachaOperationHistoryDisplayItem? SelectedOperation { get; set; }

    [ObservableProperty]
    public partial int UndoLimit { get; set; } = 3;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = AppLanguage.Text("Loading change history.");

    [ObservableProperty]
    public partial string RevisionStatus { get; set; } = AppLanguage.Text("Select an operation to inspect its revisions.");

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    public Task InitializeAsync() => ReloadAsync();

    [RelayCommand(CanExecute = nameof(CanRun))]
    public async Task ReloadAsync()
    {
        if (IsBusy)
        {
            return;
        }

        Guid? selectedArchiveId = SelectedArchive?.Id;
        await ExecuteBusyAsync(async () =>
        {
            Archives.Clear();
            IReadOnlyList<PlayerArchive> archives =
                await getPlayerArchives.ExecuteAsync();
            foreach (PlayerArchive archive in archives)
            {
                Archives.Add(archive);
            }

            SelectedArchive = selectedArchiveId is null
                ? Archives.FirstOrDefault()
                : Archives.FirstOrDefault(item => item.Id == selectedArchiveId) ??
                    Archives.FirstOrDefault();
            await LoadHistoryCoreAsync();
        });
    }

    public async Task SelectArchiveAsync(PlayerArchive? archive)
    {
        if (IsBusy)
        {
            return;
        }

        await ExecuteBusyAsync(async () =>
        {
            SelectedArchive = archive;
            await LoadHistoryCoreAsync();
        });
    }

    public async Task LoadSelectedOperationRevisionsAsync()
    {
        if (IsBusy)
        {
            return;
        }

        await ExecuteBusyAsync(async () =>
        {
            SelectedOperationRevisions.Clear();
            if (SelectedOperation is null)
            {
                RevisionStatus = AppLanguage.Text("Select an operation first.");
                return;
            }

            IReadOnlyList<GachaRevisionItem> revisions =
                await atomicChangeStore.GetRevisionsAsync(
                    SelectedOperation.Item.ChangeSetId);
            foreach (GachaRevisionItem revision in revisions)
            {
                SelectedOperationRevisions.Add(
                    GachaRevisionDisplayItem.FromDomain(revision));
            }
            if (revisions.Count > 0)
            {
                RevisionStatus = AppLanguage.Format($"Loaded gacha revisions ({revisions.Count}).");
                return;
            }

            IReadOnlyList<DomainRevisionItem> domainRevisions =
                await domainHistoryStore.GetDomainRevisionsAsync(
                    SelectedOperation.Item.ChangeSetId);
            RevisionStatus = domainRevisions.Count == 0
                ? AppLanguage.Text("This operation has no retained revisions to display.")
                : AppLanguage.Format($"This operation contains character, weapon, or challenge revisions ({domainRevisions.Count}). Open the corresponding pages for details.");
        });
    }

    public GachaOperationHistoryDisplayItem? GetLatestUndoCandidate() =>
        OperationHistory.FirstOrDefault(item => item.IsUndoEligible);

    public async Task<ArchiveOperationResult> UndoLatestAsync(
        OperationId operationId)
    {
        if (IsBusy)
        {
            throw new InvalidOperationException(AppLanguage.Text("Another change history operation is still in progress."));
        }

        ArchiveOperationResult? result = null;
        await ExecuteBusyAsync(async () =>
        {
            Guid archiveId = SelectedArchive?.Id ??
                throw new InvalidOperationException(AppLanguage.Text("Select an archive first."));
            DateTimeOffset now = DateTimeOffset.Now;
            result = await operationHistoryStore.UndoLatestAsync(
                new ArchiveUndoRequest(
                    operationId,
                    archiveId,
                    now,
                    now));
            if (result.Status is ChangeExecutionStatus.Applied or
                ChangeExecutionStatus.AlreadyCommitted)
            {
                await LoadHistoryCoreAsync();
            }
        }, rethrow: true);
        return result ?? throw new InvalidOperationException(AppLanguage.Text("The undo operation returned no result."));
    }

    public async Task SetUndoLimitAsync(int limit)
    {
        if (IsBusy)
        {
            throw new InvalidOperationException(AppLanguage.Text("Another change history operation is still in progress."));
        }

        await ExecuteBusyAsync(async () =>
        {
            Guid archiveId = SelectedArchive?.Id ??
                throw new InvalidOperationException(AppLanguage.Text("Select an archive first."));
            UndoLimitChangeResult result =
                await operationHistoryStore.SetUndoLimitAsync(archiveId, limit);
            UndoLimit = result.CurrentLimit;
            StatusMessage = result.EvictedChangeSetIds.Count == 0
                ? AppLanguage.Format($"Undo history limit set to {result.CurrentLimit}.")
                : AppLanguage.Format($"Undo history limit set to {result.CurrentLimit}. Older undo entries removed: {result.EvictedChangeSetIds.Count}.");
            await LoadOperationListCoreAsync(updateStatus: false);
        }, rethrow: true);
    }

    partial void OnSelectedOperationChanged(
        GachaOperationHistoryDisplayItem? value)
    {
        SelectedOperationRevisions.Clear();
        RevisionStatus = value is null
            ? AppLanguage.Text("Select an operation to inspect its revisions.")
            : AppLanguage.Text("Choose View revisions to load the selected operation's revisions.");
    }

    private async Task LoadHistoryCoreAsync()
    {
        OperationHistory.Clear();
        SelectedOperation = null;
        SelectedOperationRevisions.Clear();
        if (SelectedArchive is null)
        {
            StatusMessage = AppLanguage.Text("There are no archives to select.");
            UndoLimit = 3;
            return;
        }

        UndoLimit = await operationHistoryStore.GetUndoLimitAsync(
            SelectedArchive.Id);
        await LoadOperationListCoreAsync(updateStatus: true);
    }

    private async Task LoadOperationListCoreAsync(bool updateStatus)
    {
        OperationHistory.Clear();
        SelectedOperation = null;
        SelectedOperationRevisions.Clear();
        if (SelectedArchive is null)
        {
            return;
        }

        IReadOnlyList<OperationHistoryItem> history =
            await operationHistoryStore.GetHistoryAsync(SelectedArchive.Id, 30);
        foreach (OperationHistoryItem item in history)
        {
            OperationHistory.Add(
                GachaOperationHistoryDisplayItem.FromDomain(item));
        }
        if (updateStatus)
        {
            StatusMessage = history.Count == 0
                ? AppLanguage.Format($"Archive '{SelectedArchive.Name}' has no operations to display.")
                : AppLanguage.Format($"Recent operations for archive '{SelectedArchive.Name}': {history.Count}. Undo applies to the latest eligible operation.");
        }
    }

    private bool CanRun() => !IsBusy;

    private async Task ExecuteBusyAsync(
        Func<Task> operation,
        bool rethrow = false)
    {
        try
        {
            IsBusy = true;
            ErrorMessage = null;
            await operation();
        }
        catch (OperationCanceledException)
        {
            ErrorMessage = AppLanguage.Text("Operation canceled.");
            if (rethrow)
            {
                throw;
            }
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
            if (rethrow)
            {
                throw;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }
}
