// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.HistoryDomains;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Management;

// Read/undo port for the operation history page. It intentionally exposes only the production
// history services; the page never infers undo eligibility from its own counters.
public interface IArchiveHistorySource
{
    Task<IReadOnlyList<PlayerArchive>> GetArchivesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OperationHistoryItem>> GetHistoryAsync(
        Guid archiveId,
        int count,
        CancellationToken cancellationToken = default);

    Task<int> GetUndoLimitAsync(Guid archiveId, CancellationToken cancellationToken = default);

    Task<UndoLimitChangeResult> SetUndoLimitAsync(
        Guid archiveId,
        int limit,
        CancellationToken cancellationToken = default);

    Task<ArchiveOperationResult> UndoLatestAsync(
        Guid archiveId,
        OperationId operationId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<GachaRevisionItem>> GetGachaRevisionsAsync(
        Guid changeSetId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DomainRevisionItem>> GetDomainRevisionsAsync(
        Guid changeSetId,
        CancellationToken cancellationToken = default);
}

public sealed record ArchiveHistoryEntry(
    Guid ChangeSetId,
    DataChangeOperationKind OperationKind,
    string Operation,
    string CommittedAt,
    string Summary,
    string Affected,
    string UndoState,
    string Scope,
    bool IsUndoEligible,
    UndoIneligibilityReason IneligibilityReason)
{
    public bool IsCrossArchive { get; init; }

    public bool IsIrreversible =>
        OperationKind == DataChangeOperationKind.IrreversibleDelete ||
        IneligibilityReason == UndoIneligibilityReason.IrreversibleDeletion;

    public string Reversibility => IsIrreversible ? AppLanguage.Text("Irreversible") : AppLanguage.Text("Reversible");
}

public sealed record ArchiveHistoryRevision(
    string Kind,
    string Title,
    string Change,
    string Before,
    string After,
    string CreatedAt,
    bool IsDomainSummary,
    string? Note);

public sealed record ArchiveHistorySnapshot
{
    public IReadOnlyList<PlayerArchive> Archives { get; init; } = [];
    public Guid? SelectedArchiveId { get; init; }
    public IReadOnlyList<ArchiveHistoryEntry> Entries { get; init; } = [];
    public Guid? SelectedChangeSetId { get; init; }
    public IReadOnlyList<ArchiveHistoryRevision> Revisions { get; init; } = [];
    public int UndoLimit { get; init; } = 3;
    public bool IsBusy { get; init; }
    public string Status { get; init; } = AppLanguage.Text("Operation history is ready to load");
    public string RevisionStatus { get; init; } = AppLanguage.Text("Select an operation to view its revisions.");
    public string? Error { get; init; }

    public PlayerArchive? SelectedArchive =>
        Archives.FirstOrDefault(archive => archive.Id == SelectedArchiveId);

    public ArchiveHistoryEntry? LatestUndoCandidate =>
        Entries.FirstOrDefault(entry => entry.IsUndoEligible);
}

public sealed record ArchiveHistoryActionResult(bool Succeeded, string Message);

// Page-local operation history state. Archive selection is a stable ID re-queried on each entry;
// undo eligibility and cross-archive scope come from the history service, not the UI.
public sealed class ArchiveHistoryState(IArchiveHistorySource source)
{
    private Guid? preferredArchiveId;

    public ArchiveHistorySnapshot Snapshot { get; private set; } = new();

    public Task EnterAsync(CancellationToken cancellationToken = default) =>
        LoadAsync(cancellationToken);

    public Task SelectArchiveAsync(Guid archiveId, CancellationToken cancellationToken = default)
    {
        preferredArchiveId = archiveId;
        return LoadAsync(cancellationToken);
    }

    public async Task SelectOperationAsync(
        Guid? changeSetId,
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.SelectedArchiveId is null)
        {
            return;
        }

        Set(Snapshot with
        {
            SelectedChangeSetId = changeSetId,
            Revisions = [],
            RevisionStatus = changeSetId is null
                ? AppLanguage.Text("Select an operation to view its revisions.")
                : AppLanguage.Text("Loading revisions…"),
            Error = null
        });
        if (changeSetId is not Guid id)
        {
            return;
        }

        try
        {
            IReadOnlyList<GachaRevisionItem> gacha =
                await source.GetGachaRevisionsAsync(id, cancellationToken);
            IReadOnlyList<DomainRevisionItem> domain =
                await source.GetDomainRevisionsAsync(id, cancellationToken);
            List<ArchiveHistoryRevision> revisions =
            [
                .. gacha.Select(ToRevision),
                .. domain.Select(ToRevision)
            ];

            string status = revisions.Count == 0
                ? AppLanguage.Text("This operation has no saved revisions to display.")
                : AppLanguage.Format($"Loaded {revisions.Count} revisions") +
                    (revisions.Any(item => item.IsDomainSummary) ? AppLanguage.Text(" (with domain summaries)") : "") + "。";
            Set(Snapshot with
            {
                Revisions = revisions,
                RevisionStatus = status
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
                Revisions = [],
                RevisionStatus = AppLanguage.Text("Could not load revisions."),
                Error = ManagementTexts.DescribeOperationFailure(exception)
            });
        }
    }

    public async Task<ArchiveHistoryActionResult> UndoLatestAsync(
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.SelectedArchiveId is not Guid archiveId)
        {
            return new(false, AppLanguage.Text("Choose an archive first."));
        }

        ArchiveHistoryEntry? candidate = Snapshot.LatestUndoCandidate;
        if (candidate is null)
        {
            return new(false, AppLanguage.Text("This archive has no operations you can undo."));
        }

        try
        {
            ArchiveOperationResult result = await source.UndoLatestAsync(
                archiveId,
                OperationId.New(),
                cancellationToken);
            if (result.Status is ChangeExecutionStatus.Applied or
                ChangeExecutionStatus.AlreadyCommitted)
            {
                await LoadAsync(cancellationToken, keepStatus: true);
            }

            return new(
                result.Status is ChangeExecutionStatus.Applied or
                    ChangeExecutionStatus.AlreadyCommitted,
                DescribeUndoResult(result));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            string message = ManagementTexts.DescribeOperationFailure(exception);
            Set(Snapshot with { Error = message });
            return new(false, message);
        }
    }

    public async Task<ArchiveHistoryActionResult> SetUndoLimitAsync(
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.SelectedArchiveId is not Guid archiveId)
        {
            return new(false, AppLanguage.Text("Choose an archive first."));
        }

        if (limit is < 0 or > 1000)
        {
            string message = AppLanguage.Text("The undo history limit must be a whole number between 0 and 1,000.");
            Set(Snapshot with { Error = message });
            return new(false, message);
        }

        try
        {
            UndoLimitChangeResult result = await source.SetUndoLimitAsync(
                archiveId,
                limit,
                cancellationToken);
            await LoadAsync(cancellationToken, keepStatus: true);
            string message = result.EvictedChangeSetIds.Count == 0
                ? AppLanguage.Format($"Set the undo history limit to {result.CurrentLimit}.")
                : AppLanguage.Format($"Set the undo history limit to {result.CurrentLimit} ") +
                    AppLanguage.Format($"and removed {result.EvictedChangeSetIds.Count} older undo entries.");
            Set(Snapshot with { Status = message, Error = null });
            return new(true, message);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            string message = ManagementTexts.DescribeOperationFailure(exception);
            Set(Snapshot with { Error = message });
            return new(false, message);
        }
    }

    public string BuildUndoConfirmationText()
    {
        ArchiveHistoryEntry? candidate = Snapshot.LatestUndoCandidate;
        if (candidate is null) return AppLanguage.Text("This archive has no operations you can undo.");
        string scope = candidate.IsCrossArchive
            ? AppLanguage.Format($"This operation affects multiple archives ({candidate.Scope}). Undo applies to all of them. ") +
                AppLanguage.Text("If any affected record has changed, the entire undo will be canceled.")
            : AppLanguage.Text("This operation affects only the current archive.");
        return AppLanguage.Format($"Undo {candidate.Operation} · {candidate.Summary}") + Environment.NewLine +
            scope + Environment.NewLine +
            AppLanguage.Text("You can undo the most recent eligible operation. There is no redo.");
    }

    private async Task LoadAsync(
        CancellationToken cancellationToken,
        bool keepStatus = false)
    {
        Set(Snapshot with
        {
            IsBusy = true,
            Error = null,
            Status = keepStatus ? Snapshot.Status : AppLanguage.Text("Loading operation history…")
        });
        try
        {
            IReadOnlyList<PlayerArchive> archives = await source.GetArchivesAsync(cancellationToken);
            List<string> notes = [];
            Guid? archiveId = preferredArchiveId is Guid preferred &&
                archives.Any(archive => archive.Id == preferred)
                ? preferred
                : archives.FirstOrDefault()?.Id;
            if (preferredArchiveId is not null && archiveId != preferredArchiveId)
            {
                notes.Add(archives.Count == 0
                    ? AppLanguage.Text("The previous archive no longer exists. Create an archive to continue.")
                    : AppLanguage.Text("The previous archive no longer exists. Selected the first available archive."));
            }

            IReadOnlyList<ArchiveHistoryEntry> entries = [];
            int undoLimit = 0;
            if (archiveId is Guid selected)
            {
                IReadOnlyList<OperationHistoryItem> history =
                    await source.GetHistoryAsync(selected, 30, cancellationToken);
                entries = history.Select(ToEntry).ToArray();
                undoLimit = await source.GetUndoLimitAsync(selected, cancellationToken);
            }

            preferredArchiveId = archiveId;
            string archiveName = archives.FirstOrDefault(
                archive => archive.Id == archiveId)?.Name ?? AppLanguage.Text("Selected archive");
            string status = notes.Count > 0
                ? string.Join(Environment.NewLine, notes)
                : archiveId is null
                    ? AppLanguage.Text("No archives are available.")
                    : entries.Count == 0
                        ? AppLanguage.Format($"Archive '{archiveName}' has no operations to display.")
                        : AppLanguage.Format($"Showing {entries.Count} recent operations. You can undo the most recent eligible operation.");
            Set(new ArchiveHistorySnapshot
            {
                Archives = archives,
                SelectedArchiveId = archiveId,
                Entries = entries,
                SelectedChangeSetId = null,
                Revisions = [],
                UndoLimit = undoLimit,
                Status = status,
                RevisionStatus = AppLanguage.Text("Select an operation to view its revisions.")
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
                Status = AppLanguage.Text("Could not load operation history."),
                Error = ManagementTexts.DescribeOperationFailure(exception)
            });
        }
    }

    private static ArchiveHistoryEntry ToEntry(OperationHistoryItem item) =>
        new(
            item.ChangeSetId,
            item.OperationKind,
            OperationLabel(item.OperationKind),
            item.CommittedAt.ToString("yyyy-MM-dd HH:mm:ss zzz"),
            item.Summary,
            AppLanguage.Format($"{item.AffectedRecordCount} records"),
            UndoLabel(item),
            item.ArchiveIds.Count <= 1 ? AppLanguage.Text("Current archive") : AppLanguage.Format($"Across {item.ArchiveIds.Count} archives"),
            item.IsUndoEligible,
            item.IneligibilityReason)
        {
            IsCrossArchive = item.ArchiveIds.Count > 1
        };

    private static string OperationLabel(DataChangeOperationKind kind) => kind switch
    {
        DataChangeOperationKind.Import => AppLanguage.Text("Import"),
        DataChangeOperationKind.Refresh => AppLanguage.Text("Refresh"),
        DataChangeOperationKind.Correction => AppLanguage.Text("Manual correction"),
        DataChangeOperationKind.Delete => AppLanguage.Text("Delete"),
        DataChangeOperationKind.Undo => AppLanguage.Text("Undo"),
        DataChangeOperationKind.IrreversibleDelete => AppLanguage.Text("Permanent deletion"),
        _ => kind.ToString()
    };

    private static string UndoLabel(OperationHistoryItem item) =>
        item.IsUndoEligible
            ? AppLanguage.Text("Can be undone")
            : item.IneligibilityReason switch
            {
                UndoIneligibilityReason.Disabled => AppLanguage.Text("Undo data was not retained"),
                UndoIneligibilityReason.CapacityEvicted => AppLanguage.Text("Undo data was removed"),
                UndoIneligibilityReason.AlreadyUndone => AppLanguage.Text("Already undone"),
                UndoIneligibilityReason.Conflict => AppLanguage.Text("Matching records have changed"),
                UndoIneligibilityReason.IrreversibleDeletion => AppLanguage.Text("Permanently deleted"),
                UndoIneligibilityReason.MissingMaterial => AppLanguage.Text("Missing undo data"),
                UndoIneligibilityReason.InverseOperation => AppLanguage.Text("Undo operations cannot be undone"),
                UndoIneligibilityReason.SupersededByArchiveReplace => AppLanguage.Text("Superseded by archive replacement"),
                _ => AppLanguage.Text("Cannot be undone")
            };

    private static string DescribeUndoResult(ArchiveOperationResult result) =>
        result.Status switch
        {
            ChangeExecutionStatus.Applied =>
                AppLanguage.Format($"Committed successfully. Affected records: {result.AffectedRecordCount}."),
            ChangeExecutionStatus.AlreadyCommitted =>
                AppLanguage.Text("This operation was already undone."),
            ChangeExecutionStatus.NoOp =>
                AppLanguage.Text("The operation made no changes that can be undone."),
            ChangeExecutionStatus.Conflict =>
                AppLanguage.Text("The affected records have changed. Reload the page before trying again."),
            ChangeExecutionStatus.Suppressed =>
                AppLanguage.Text("Skipped because the record was permanently deleted."),
            ChangeExecutionStatus.NeedsConfirmation =>
                AppLanguage.Text("Undo requires confirmation to remove older undo history. Use the workflow with the confirmation step."),
            _ => AppLanguage.Text("Could not undo the operation.")
        };

    private static ArchiveHistoryRevision ToRevision(GachaRevisionItem item) =>
        new(
            AppLanguage.Text("Gacha record"),
            item.Reference.ExternalRecordId,
            item.ChangeKind switch
            {
                EntityChangeKind.Insert => AppLanguage.Text("Added"),
                EntityChangeKind.Update => AppLanguage.Text("Updated"),
                EntityChangeKind.Delete => AppLanguage.Text("Deleted"),
                _ => item.ChangeKind.ToString()
            },
            FormatBefore(item.Before, item.BeforeVersion),
            FormatAfter(item.After, item.AfterVersion),
            item.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss zzz"),
            IsDomainSummary: false,
            Note: null);

    private static ArchiveHistoryRevision ToRevision(DomainRevisionItem item) =>
        new(
            AppLanguage.Text("Domain revision"),
            $"{item.EntityKind} · {item.EntityReference}",
            item.ChangeKind switch
            {
                EntityChangeKind.Insert => AppLanguage.Text("Added"),
                EntityChangeKind.Update => AppLanguage.Text("Updated"),
                EntityChangeKind.Delete => AppLanguage.Text("Deleted"),
                _ => item.ChangeKind.ToString()
            },
            SnapshotLabel(item.BeforeVersion, item.BeforeSnapshotJson),
            SnapshotLabel(item.AfterVersion, item.AfterSnapshotJson),
            item.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss zzz"),
            IsDomainSummary: true,
            Note: AppLanguage.Text("Domain revisions show the entity, version, and available snapshot summary."));

    private static string FormatBefore(GachaRecord? record, FactVersion? version) =>
        GachaSnapshot(record, version, AppLanguage.Text("None"));

    private static string FormatAfter(GachaRecord? record, FactVersion? version) =>
        GachaSnapshot(record, version, AppLanguage.Text("None (deleted)"));

    private static string GachaSnapshot(GachaRecord? record, FactVersion? version, string empty) =>
        record is null
            ? empty
            : AppLanguage.Format($"v{version?.Value}: {record.ItemName ?? record.ItemId ?? AppLanguage.Text("Unknown item")}") +
                AppLanguage.Format($" / {record.RankType?.ToString() ?? "?"} stars") +
                $" / {record.Time:yyyy-MM-dd HH:mm:ss zzz}" +
                AppLanguage.Format($" / Source: {record.Provenance.Origin}");

    private static string SnapshotLabel(FactVersion? version, string? snapshot)
    {
        string versionLabel = version is null ? AppLanguage.Text("Unknown version") : $"v{version.Value.Value}";
        if (string.IsNullOrWhiteSpace(snapshot))
        {
            return AppLanguage.Format($"{versionLabel} · Snapshot unavailable");
        }

        string text = snapshot.Length <= 400 ? snapshot : snapshot[..400] + "…";
        return AppLanguage.Format($"{versionLabel} · Raw snapshot: {text}");
    }

    private void Set(ArchiveHistorySnapshot snapshot) => Snapshot = snapshot;
}
