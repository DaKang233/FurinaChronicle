// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.History;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Management;

// Platform port for the presentation state: file staging/publishing and temporary cleanup live in
// the Windows host, while export/restore planning stays platform-neutral.
public interface IArchiveTransferWorkspace
{
    string TemporaryDirectory { get; }

    Task PublishAsync(
        string temporaryPath,
        string destinationPath,
        CancellationToken cancellationToken = default);

    void DeleteTemporary(string path);
}

// Read/export/restore services for the logical .fca workflow. This is the formal production
// implementation (ArchiveLogicalExporter / SqliteArchiveRestoreInputStager / PlanArchiveRestore /
// SqliteGachaAtomicChangeStore), not a SQLite file copy path.
public interface IArchiveTransferSource
{
    Task<IReadOnlyList<PlayerArchive>> GetArchivesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<GameAccount>> GetAccountsAsync(
        Guid archiveId,
        CancellationToken cancellationToken = default);

    Task<ArchiveWriteResult> ExportAsync(
        Stream destination,
        ArchiveExportScope scope,
        ArchiveGeneratorInfo generator,
        CancellationToken cancellationToken = default);

    Task<IArchiveRestoreStagedPackage> StageAsync(
        Stream source,
        CancellationToken cancellationToken = default);

    Task<ArchiveRestorePlan> PlanAsync(
        ArchiveRestorePlanRequest request,
        CancellationToken cancellationToken = default);

    Task<ArchiveRestorePlanFreshness> CheckFreshnessAsync(
        ArchiveRestorePlan plan,
        CancellationToken cancellationToken = default);

    Task<ArchiveRestoreApplyResult> ApplyAsync(
        ArchiveRestoreApplyRequest request,
        CancellationToken cancellationToken = default);

    Task<ArchiveRestoreReceipt?> FindReceiptAsync(
        OperationId operationId,
        CancellationToken cancellationToken = default);

    Task<ArchiveReplaceRecoveryPoint?> FindCurrentRecoveryPointAsync(
        CancellationToken cancellationToken = default);
}

public sealed record ArchiveTransferSnapshot
{
    public IReadOnlyList<PlayerArchive> Archives { get; init; } = [];
    public Guid? SelectedArchiveId { get; init; }
    public bool ExportAllArchives { get; init; } = true;
    public bool HasPackage { get; init; }
    public bool IncludesDiary { get; init; }
    public bool IncludesBags { get; init; }
    public bool IncludesAchievements { get; init; }
    public bool HasPlan { get; init; }
    public bool CanApply { get; init; }
    public ArchiveRestorePlan? Plan { get; init; }
    public bool ApplyPortableSettings { get; init; }
    public ArchiveRestoreMode Mode { get; init; } = ArchiveRestoreMode.Merge;
    public IReadOnlyList<ArchiveReplaceSelection> ReplaceSelections { get; init; } = [];
    public IReadOnlyList<ArchiveCatalogArchive> PackageArchives { get; init; } = [];
    public string PackageSummary { get; init; } = AppLanguage.Text("Choose a backup file.");
    public string PlanSummary { get; init; } = AppLanguage.Text("A restore preview will appear here after you choose a file.");
    public string MappingSummary { get; init; } = AppLanguage.Text("No archive or account mappings.");
    public string DiagnosticSummary { get; init; } = AppLanguage.Text("No conflicts or confirmations.");
    public string RecoveryPointSummary { get; init; } = AppLanguage.Text("Checking for local recovery points…");
    public string Status { get; init; } = AppLanguage.Text("Export a backup or choose an .fca file to preview.");
    public string? Error { get; init; }
    public bool IsBusy { get; init; }

    public PlayerArchive? SelectedArchive =>
        Archives.FirstOrDefault(archive => archive.Id == SelectedArchiveId);

    public string ExportScopeLabel => ExportAllArchives
        ? AppLanguage.Text("All archives")
        : SelectedArchive is null ? AppLanguage.Text("Choose an archive") : AppLanguage.Format($"Selected archive: {SelectedArchive.Name}");

    public bool IsReplaceMode => Mode == ArchiveRestoreMode.Replace;
}

public sealed record ArchiveTransferActionResult(bool Succeeded, string Message);

public sealed record ArchiveTransferApplyOutcome(
    bool Succeeded,
    string Message,
    ArchiveRestoreApplyResult? Result)
{
    public ArchiveRestoreReceipt? Receipt => Result?.Receipt;
}

// Page-local export / staged-package / restore-plan state. It never applies a plan without a
// freshness check and never treats a missing source dataset as a request to clear target facts.
public sealed class ArchiveTransferState(
    IArchiveTransferSource source,
    IArchiveTransferWorkspace workspace,
    TimeProvider timeProvider)
{
    private readonly List<ArchiveRestoreArchiveDecision> archiveDecisions = [];
    private readonly List<ArchiveRestoreAccountDecision> accountDecisions = [];
    private readonly List<ArchiveRestoreConfirmation> confirmations = [];
    private IArchiveRestoreStagedPackage? package;
    private OperationId? operationId;
    private Guid? preferredArchiveId;
    private ArchiveRestoreMode mode = ArchiveRestoreMode.Merge;
    private readonly List<ArchiveReplaceSelection> replaceSelections = [];

    public ArchiveTransferSnapshot Snapshot { get; private set; } = new();

    public async Task EnterAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            IReadOnlyList<PlayerArchive> archives =
                await source.GetArchivesAsync(cancellationToken);
            Guid? selected = preferredArchiveId is Guid preferred &&
                archives.Any(archive => archive.Id == preferred)
                ? preferred
                : archives.FirstOrDefault()?.Id;
            preferredArchiveId = selected;
            Set(Snapshot with
            {
                Archives = archives,
                SelectedArchiveId = selected,
                Status = AppLanguage.Text("Export a backup or choose an .fca file to preview."),
                Error = null
            });
            await RefreshRecoveryPointAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Set(Snapshot with
            {
                Error = Describe(exception),
                Status = AppLanguage.Text("Could not load backup and restore information.")
            });
        }
    }

    public Task SelectArchiveAsync(
        Guid archiveId,
        CancellationToken cancellationToken = default)
    {
        preferredArchiveId = archiveId;
        Set(Snapshot with { SelectedArchiveId = archiveId });
        return Task.CompletedTask;
    }

    public void SetExportAll(bool all) =>
        Set(Snapshot with { ExportAllArchives = all });

    public async Task<ArchiveTransferActionResult> ExportAsync(
        string destinationPath,
        ArchiveGeneratorInfo generator,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(destinationPath))
        {
            return new(false, AppLanguage.Text("Choose where to save the backup."));
        }

        ArchiveExportScope scope;
        try
        {
            scope = Snapshot.ExportAllArchives
                ? ArchiveExportScope.All()
                : ArchiveExportScope.Selected([RequireSelectedArchive().Id]);
        }
        catch (Exception exception)
        {
            return Fail(exception.Message);
        }

        string temporaryPath = Path.Combine(
            workspace.TemporaryDirectory,
            $"furina-archive-{Guid.NewGuid():N}.fca");
        try
        {
            Directory.CreateDirectory(workspace.TemporaryDirectory);
            ArchiveWriteResult result;
            await using (var destination = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.ReadWrite,
                FileShare.None,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                result = await source.ExportAsync(
                    destination,
                    scope,
                    generator,
                    cancellationToken);
            }

            await workspace.PublishAsync(temporaryPath, destinationPath, cancellationToken);
            ArchivePackageSummary summary = result.Summary;
            string message =
                AppLanguage.Text("Exported a complete archive backup for merge or scoped replacement. ") +
                AppLanguage.Format($"{summary.Catalog.Archives.Count} archives, ") +
                AppLanguage.Format($"{summary.Catalog.AccountCount} accounts, ") +
                AppLanguage.Format($"{summary.GachaCurrentFactCount + summary.DomainFactCount} current records, and ") +
                AppLanguage.Format($"{summary.GachaRevisionCount + summary.DomainRevisionCount} revisions.") +
                Environment.NewLine +
                ArchiveDomainPresentation.DescribePackage(summary.Manifest);
            Set(Snapshot with { Status = message, Error = null });
            return new(true, message);
        }
        catch (OperationCanceledException)
        {
            return Fail(AppLanguage.Text("Export canceled. No file was written."));
        }
        catch (Exception exception)
        {
            return Fail(Describe(exception));
        }
        finally
        {
            workspace.DeleteTemporary(temporaryPath);
        }
    }

    public async Task<ArchiveTransferActionResult> OpenPackageAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        await ReleasePackageAsync();
        try
        {
            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            package = await source.StageAsync(stream, cancellationToken);
            operationId = OperationId.New();
            archiveDecisions.Clear();
            accountDecisions.Clear();
            confirmations.Clear();
            replaceSelections.Clear();
            mode = ArchiveRestoreMode.Merge;
            Set(Snapshot with
            {
                PackageSummary = DescribePackage(package),
                PackageArchives = package.Catalog.Archives,
                Mode = ArchiveRestoreMode.Merge,
                ReplaceSelections = [],
                PlanSummary = AppLanguage.Text("File verified. Preparing the merge preview…"),
                MappingSummary = AppLanguage.Text("No archive or account mappings."),
                DiagnosticSummary = AppLanguage.Text("No conflicts or confirmations."),
                ApplyPortableSettings = false,
                Plan = null,
                HasPackage = true,
                IncludesBags = ArchiveDomainPresentation.IncludesBags(package.Summary.Manifest),
                IncludesAchievements = ArchiveDomainPresentation.IncludesAchievements(package.Summary.Manifest),
                IncludesDiary = ArchiveDiaryPresentation.IncludesDiary(package.Summary.Manifest),
                HasPlan = false,
                CanApply = false,
                Status = AppLanguage.Text("The file passed validation. Review the restore preview."),
                Error = null
            });
            ArchiveTransferActionResult plan = await PlanAsync(cancellationToken);
            return new(
                true,
                plan.Succeeded
                    ? AppLanguage.Text("The file passed validation and the preview is ready.")
                    : AppLanguage.Text("Review the outstanding mappings, conflicts, and confirmations before restoring."));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            await ReleasePackageAsync();
            return Fail(Describe(exception));
        }
    }

    public async Task<ArchiveTransferActionResult> PlanAsync(
        CancellationToken cancellationToken = default)
    {
        if (package is null) return Fail(AppLanguage.Text("Choose an .fca file first."));
        try
        {
            ArchiveRestorePlan plan = await ReplanAsync(cancellationToken);
            string modeLabel = plan.Mode == ArchiveRestoreMode.Replace
                ? "Scoped Replace"
                : "Merge";
            return new(
                plan.CanApply,
                plan.CanApply
                    ? AppLanguage.Format($"The {modeLabel} preview is ready to apply.")
                    : AppLanguage.Format($"Resolve the mappings, conflicts, and confirmations in the {modeLabel} preview before applying."));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return FailPlanning(Describe(exception));
        }
    }

    public async Task<ArchiveTransferActionResult> ResolveArchiveAsync(
        Guid sourceArchiveReference,
        Guid? targetArchiveId,
        string? newArchiveName,
        CancellationToken cancellationToken = default)
    {
        archiveDecisions.RemoveAll(item =>
            item.SourceArchiveReference == sourceArchiveReference);
        archiveDecisions.Add(targetArchiveId is Guid target
            ? new ArchiveRestoreArchiveDecision(
                sourceArchiveReference,
                ArchiveRestoreArchiveDecisionKind.MapExisting,
                target)
            : new ArchiveRestoreArchiveDecision(
                sourceArchiveReference,
                ArchiveRestoreArchiveDecisionKind.CreateNew,
                NewArchiveName: newArchiveName));
        return await ReplanActionAsync(cancellationToken);
    }

    public async Task<ArchiveTransferActionResult> ResolveAccountAsync(
        Guid sourceAccountReference,
        Guid? targetAccountId,
        CancellationToken cancellationToken = default)
    {
        accountDecisions.RemoveAll(item =>
            item.SourceAccountReference == sourceAccountReference);
        accountDecisions.Add(targetAccountId is Guid target
            ? new ArchiveRestoreAccountDecision(
                sourceAccountReference,
                ArchiveRestoreAccountDecisionKind.MapExisting,
                target)
            : new ArchiveRestoreAccountDecision(
                sourceAccountReference,
                ArchiveRestoreAccountDecisionKind.CreateNew));
        return await ReplanActionAsync(cancellationToken);
    }

    public async Task<ArchiveTransferActionResult> SetApplyPortableSettingsAsync(
        bool apply,
        CancellationToken cancellationToken = default)
    {
        Set(Snapshot with { ApplyPortableSettings = apply });
        return package is null
            ? new(false, AppLanguage.Text("Choose an .fca file first."))
            : await ReplanActionAsync(cancellationToken);
    }

    public async Task<ArchiveTransferActionResult> SetModeAsync(
        ArchiveRestoreMode requestedMode,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(requestedMode))
        {
            return Fail(AppLanguage.Text("The requested restore mode is unavailable."));
        }

        if (package is null)
        {
            mode = ArchiveRestoreMode.Merge;
            Set(Snapshot with { Mode = mode });
            return Fail(AppLanguage.Text("Choose an .fca file first."));
        }

        mode = requestedMode;
        if (mode == ArchiveRestoreMode.Merge)
        {
            replaceSelections.Clear();
        }

        confirmations.Clear();
        archiveDecisions.Clear();
        accountDecisions.Clear();
        Set(Snapshot with
        {
            Mode = mode,
            ReplaceSelections = replaceSelections.ToArray(),
            Plan = null,
            HasPlan = false,
            CanApply = false,
            Status = mode == ArchiveRestoreMode.Merge
                ? AppLanguage.Text("Changed to Merge. Preparing a preview…")
                : AppLanguage.Text("Changed to Scoped Replace. Choose one or more scopes that do not overlap.")
        });
        return await ReplanActionAsync(cancellationToken);
    }

    public async Task<ArchiveTransferActionResult> AddReplaceSelectionAsync(
        ArchiveReplaceSelection selection,
        CancellationToken cancellationToken = default)
    {
        if (mode != ArchiveRestoreMode.Replace)
        {
            return Fail(AppLanguage.Text("Switch to Scoped Replace first."));
        }

        if (package is null) return Fail(AppLanguage.Text("Choose an .fca file first."));
        List<ArchiveReplaceSelection> next = [.. replaceSelections, selection];
        string? validation = ArchiveReplaceScopeValidator.Validate(
            package.Catalog,
            next,
            Snapshot.IncludesDiary,
            Snapshot.IncludesAchievements,
            Snapshot.IncludesBags);
        if (validation is not null)
        {
            Set(Snapshot with
            {
                Error = validation,
                Status = AppLanguage.Text("Could not add the replacement scope.")
            });
            return new(false, validation);
        }

        replaceSelections.Clear();
        replaceSelections.AddRange(next);
        confirmations.Clear();
        ArchiveTransferActionResult planResult =
            await ReplanActionAsync(cancellationToken);
        return new(
            true,
            planResult.Succeeded
                ? AppLanguage.Text("Added the replacement scope.")
                : AppLanguage.Text("Added the replacement scope. Check the preview for conflicts and confirmations."));
    }

    public async Task<ArchiveTransferActionResult> RemoveReplaceSelectionAsync(
        ArchiveReplaceSelection selection,
        CancellationToken cancellationToken = default)
    {
        replaceSelections.RemoveAll(item => item == selection);
        if (package is null) return Fail(AppLanguage.Text("Choose an .fca file first."));
        confirmations.Clear();
        if (replaceSelections.Count == 0)
        {
            Set(Snapshot with
            {
                ReplaceSelections = [],
                Plan = null,
                HasPlan = false,
                CanApply = false,
                Status = AppLanguage.Text("Choose at least one scope. Scopes cannot overlap."),
                Error = null
            });
            return new(false, AppLanguage.Text("Choose a replacement scope."));
        }

        return await ReplanActionAsync(cancellationToken);
    }

    public async Task<ArchiveTransferActionResult> ClearReplaceSelectionsAsync(
        CancellationToken cancellationToken = default)
    {
        replaceSelections.Clear();
        confirmations.Clear();
        Set(Snapshot with
        {
            ReplaceSelections = [],
            Plan = null,
            HasPlan = false,
            CanApply = false,
            Status = AppLanguage.Text("The replacement scopes were cleared. Select a new scope.")
        });
        return package is null
            ? Fail(AppLanguage.Text("Choose an .fca file first."))
            : new(false, AppLanguage.Text("Choose a replacement scope."));
    }

    public string DescribeReplaceSelection(ArchiveReplaceSelection selection) =>
        ArchiveReplaceScopeValidator.Describe(package?.Catalog, selection);

    public string BuildApplyConfirmationText()
    {
        ArchiveRestorePlan? plan = Snapshot.Plan;
        if (plan is null) return AppLanguage.Text("Prepare a restore preview first.");
        string scopeText = plan.ReplaceSelections.Count == 0
            ? AppLanguage.Text("Merge scope: the entire backup.")
            : AppLanguage.Text("Replacement scopes (no overlap):") + Environment.NewLine +
                string.Join(
                    Environment.NewLine,
                    plan.ReplaceSelections.Select(item =>
                        "• " + ArchiveReplaceScopeValidator.Describe(
                            package?.Catalog,
                            item)));
        string destructive = plan.Mode == ArchiveRestoreMode.Replace
            ? AppLanguage.Text("Scoped Replace removes records that exist only in the destination within the scopes above. ") +
                Environment.NewLine +
                (Snapshot.IncludesDiary
                    ? AppLanguage.Text("Replacing Traveler's Diary removes locally stored months and entries that are absent from the backup.")
                    : ArchiveDiaryPresentation.LegacyScope) +
                Environment.NewLine +
                (Snapshot.IncludesBags
                    ? AppLanguage.Text("Replacing bag history removes local snapshots in scope that are absent from the backup.")
                    : ArchiveDomainPresentation.LegacyBags) +
                Environment.NewLine +
                (Snapshot.IncludesAchievements
                    ? AppLanguage.Text("Replacing achievements removes locally stored achievements in scope that are absent from the backup.")
                    : ArchiveDomainPresentation.LegacyAchievements) +
                Environment.NewLine +
                AppLanguage.Text("Confirm restoration of permanently deleted records separately. If the operation fails, the original records will be kept.")
            : AppLanguage.Text("Merge adds or combines records and keeps data from domains missing in the backup. Confirm restoration of permanently deleted records separately.");
        return scopeText + Environment.NewLine + Environment.NewLine +
            destructive + Environment.NewLine + Environment.NewLine +
            Snapshot.PlanSummary + Environment.NewLine + Environment.NewLine +
            AppLanguage.Text("This confirmation applies to the selected file, the plan, and the current destination. Create a new preview if the destination changes.") +
            Environment.NewLine + Snapshot.DiagnosticSummary;
    }

    public async Task<ArchiveTransferActionResult> AcceptPendingConfirmationsAsync(
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.Plan is not ArchiveRestorePlan plan) return Fail(AppLanguage.Text("Prepare a restore preview first."));
        foreach (ArchiveRestoreConfirmationRequirement requirement in
            plan.Confirmations.Where(item => !item.Satisfied))
        {
            confirmations.RemoveAll(item =>
                item.Kind == requirement.Kind && item.Reference == requirement.Reference);
            confirmations.Add(new ArchiveRestoreConfirmation(
                requirement.Kind,
                requirement.Reference,
                requirement.MarkerKey,
                requirement.MarkerVersion));
        }

        return await ReplanActionAsync(cancellationToken);
    }

    public async Task<ArchiveTransferApplyOutcome> ApplyAsync(
        Guid? cleanupConfirmationId = null,
        CancellationToken cancellationToken = default)
    {
        if (package is null || Snapshot.Plan is not ArchiveRestorePlan plan ||
            operationId is not OperationId id)
        {
            return ApplyFail(AppLanguage.Text("Choose a file and prepare a restore preview."));
        }

        if (plan.PackageFingerprint != package.PackageFingerprint)
        {
            return ApplyFail(AppLanguage.Text("The backup changed after you prepared the preview. Select the file again and create a new preview."));
        }

        if (!plan.CanApply)
        {
            return ApplyFail(AppLanguage.Text("Resolve the outstanding mappings, conflicts, and confirmations before restoring."));
        }

        Set(Snapshot with { IsBusy = true, Error = null, Status = AppLanguage.Text("Checking the destination…") });
        try
        {
            ArchiveRestorePlanFreshness freshness =
                await source.CheckFreshnessAsync(plan, cancellationToken);
            if (!freshness.IsCurrent)
            {
                return ApplyFail(
                    AppLanguage.Text("The destination or schema has changed since the preview was made. ") +
                    AppLanguage.Text("Create a fresh preview and try again."));
            }

            DateTimeOffset startedAt = timeProvider.GetUtcNow();
            ArchiveRestoreApplyResult result;
            try
            {
                result = await source.ApplyAsync(
                    new ArchiveRestoreApplyRequest(
                        package,
                        plan,
                        id,
                        startedAt,
                        timeProvider.GetUtcNow(),
                        "Restore Furina Archive with Merge",
                        cleanupConfirmationId),
                    cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                ArchiveRestoreReceipt? receipt = await source.FindReceiptAsync(
                    id,
                    CancellationToken.None);
                if (receipt is not null)
                {
                    result = new ArchiveRestoreApplyResult(
                        ChangeExecutionStatus.AlreadyCommitted,
                        receipt);
                }
                else
                {
                    throw;
                }
            }

            string message = DescribeApplyResult(result, plan);
            if (result.Status is ChangeExecutionStatus.Applied or
                ChangeExecutionStatus.NoOp or
                ChangeExecutionStatus.AlreadyCommitted)
            {
                await ReleasePackageAsync();
                // Refresh is best-effort once the operation has a committed result.
                try
                {
                    await EnterAsync(CancellationToken.None);
                }
                catch (OperationCanceledException)
                {
                    Set(Snapshot with { Error = AppLanguage.Text("Reopen the page to see the latest data.") });
                }
                Set(Snapshot with { IsBusy = false, Status = message });
                return new(true, message, result);
            }

            Set(Snapshot with { IsBusy = false, Status = AppLanguage.Text("Restore failed. Your previous data is still available."), Error = message });
            return new(false, message, result);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            string message = Describe(exception);
            Set(Snapshot with
            {
                IsBusy = false,
                Status = AppLanguage.Text("The restore result is unknown. Retry with this preview or check the records."),
                Error = message
            });
            return ApplyFail(message);
        }
    }

    public async Task ReleaseAsync()
    {
        await ReleasePackageAsync();
        Set(Snapshot with
        {
            Status = AppLanguage.Text("Closed the restore preview."),
            Error = null
        });
    }

    public Task<IReadOnlyList<GameAccount>> GetTargetAccountsAsync(
        Guid archiveId,
        CancellationToken cancellationToken = default) =>
        source.GetAccountsAsync(archiveId, cancellationToken);

    public async Task RefreshRecoveryPointAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            ArchiveReplaceRecoveryPoint? point =
                await source.FindCurrentRecoveryPointAsync(cancellationToken);
            Set(Snapshot with
            {
                RecoveryPointSummary = point is null
                    ? AppLanguage.Text("No local recovery points for Scoped Replace.")
                    : AppLanguage.Format($"Current recovery point: {point.CreatedAt:yyyy-MM-dd HH:mm:ss zzz} · ") +
                        AppLanguage.Format($"{point.Length} bytes · Schema {point.DatabaseSchemaVersion} · ") +
                        AppLanguage.Format($"{AppLanguage.Text(point.IsValid ? "Verified" : "Invalid")}.") +
                        AppLanguage.Text(" Recovery points are shown here for reference.")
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
                RecoveryPointSummary = AppLanguage.Text("Could not load the recovery point."),
                Error = Describe(exception)
            });
        }
    }

    private async Task<ArchiveTransferActionResult> ReplanActionAsync(
        CancellationToken cancellationToken)
    {
        if (package is null) return Fail(AppLanguage.Text("Choose an .fca file first."));
        try
        {
            ArchiveRestorePlan plan = await ReplanAsync(cancellationToken);
            return new(
                plan.CanApply,
                plan.CanApply
                    ? AppLanguage.Text("The restore preview is ready to apply.")
                    : AppLanguage.Text("Resolve the outstanding mappings, conflicts, and confirmations before restoring."));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return FailPlanning(Describe(exception));
        }
    }

    private async Task<ArchiveRestorePlan> ReplanAsync(CancellationToken cancellationToken)
    {
        if (package is null) throw new InvalidOperationException(AppLanguage.Text("Choose an .fca file first."));
        if (mode == ArchiveRestoreMode.Replace && replaceSelections.Count == 0)
        {
            throw new InvalidOperationException(
                AppLanguage.Text("Choose one or more archive, account, or domain scopes that do not overlap."));
        }

        ArchiveRestorePlan plan = await source.PlanAsync(
            new ArchiveRestorePlanRequest(
                package,
                archiveDecisions,
                accountDecisions,
                confirmations,
                Snapshot.ApplyPortableSettings,
                mode,
                mode == ArchiveRestoreMode.Replace
                    ? replaceSelections.ToArray()
                    : null),
            cancellationToken);
        UpdatePlan(plan);
        return plan;
    }

    private void UpdatePlan(ArchiveRestorePlan plan)
    {
        string domainRemovals = ArchiveDomainPresentation.DescribeRemovals(plan);
        string settings = plan.Settings.Differences.Count == 0
            ? AppLanguage.Text("Settings match.")
            : AppLanguage.Text("Settings differences: ") + string.Join(
                "；",
                plan.Settings.Differences.Select(item =>
                    AppLanguage.Format($"{item.Setting} {item.SourceValue ?? AppLanguage.Text("None")} → {item.TargetValue ?? AppLanguage.Text("None")}")));
        string planSummary =
            AppLanguage.Format($"Mode: {AppLanguage.Text(plan.Mode == ArchiveRestoreMode.Replace ? "Scoped Replace" : "Merge")}. ") +
            AppLanguage.Format($"Archives: {plan.Preview.ArchiveCreateCount} new, {plan.Preview.ArchiveReuseCount} reused. ") +
            AppLanguage.Format($"Accounts: {plan.Preview.AccountCreateCount} new, {plan.Preview.AccountReuseCount} reused") +
            (plan.Mode == ArchiveRestoreMode.Replace
                ? AppLanguage.Format($", {plan.Preview.AccountRemoveCount} removed")
                : "") +
            AppLanguage.Format($". Conflicts: {plan.Preview.ConflictCount}. Permanently deleted records: {plan.Preview.TombstoneCount}.") +
            Environment.NewLine +
            string.Join(
                Environment.NewLine,
                plan.Preview.Datasets.Select(item =>
                    AppLanguage.Format($"{FactKindName(item.Kind)}: {item.AddCount} new, {item.SkipCount} kept, ") +
                    AppLanguage.Format($"{item.ReplaceCount} replaced, {item.RemoveCount} removed, ") +
                    AppLanguage.Format($"{item.ConflictCount} conflicts, {item.TombstoneCount} to restore."))) +
            (domainRemovals.Length == 0 ? "" : Environment.NewLine + domainRemovals) +
            Environment.NewLine + settings +
            Environment.NewLine +
            (plan.Mode == ArchiveRestoreMode.Replace
                ? AppLanguage.Text("Replacement scopes:\n") + string.Join(
                    Environment.NewLine,
                    plan.ReplaceSelections.Select(item =>
                        "• " + ArchiveReplaceScopeValidator.Describe(package?.Catalog, item))) +
                    Environment.NewLine +
                    (Snapshot.IncludesBags ? "" : ArchiveDomainPresentation.LegacyBags + Environment.NewLine) +
                    (Snapshot.IncludesAchievements ? "" : ArchiveDomainPresentation.LegacyAchievements + Environment.NewLine) +
                    (Snapshot.IncludesDiary ? "" : ArchiveDiaryPresentation.LegacyScope) +
                    AppLanguage.Text("Data outside the replacement scope is kept. Required datasets must be present. ") +
                    AppLanguage.Text("Confirm restoration of permanently deleted records separately. ") +
                    AppLanguage.Text("If the operation fails, the previous records are kept.")
                : AppLanguage.Text("Merge keeps data from datasets missing in the backup. ") +
                    AppLanguage.Text("Confirm restoration of permanently deleted records separately."));
        string mapping = string.Join(
            Environment.NewLine,
            plan.Archives.Select(item =>
                AppLanguage.Format($"Archive '{item.SourceName}' → {ArchiveMappingLabel(item)}"))
                .Concat(plan.Accounts.Select(item =>
                    AppLanguage.Format($"Account {SourceAccountLabel(item.SourceAccountReference)} → {AccountMappingLabel(item)}"))));
        List<string> diagnostics = [];
        diagnostics.AddRange(plan.Conflicts.Select(item =>
            AppLanguage.Format($"[Conflict/{ConflictLabel(item.Code)}] {ArchiveDomainPresentation.DescribeConflict(item) ?? item.Message}")));
        diagnostics.AddRange(plan.Confirmations.Where(item => !item.Satisfied)
            .Select(item => AppLanguage.Format($"[Confirmation/{ConfirmationLabel(item.Kind)}] {item.Message}")));
        diagnostics.AddRange(plan.Undo.IneligibleReasons.Select(item =>
            AppLanguage.Format($"[Cannot be undone] {item}")));
        if (plan.Tombstones.Count > 0)
        {
            diagnostics.Add(
                AppLanguage.Format($"[Permanent deletion] {plan.Tombstones.Count} affected records. Confirmation applies to the current markers and versions. ") +
                AppLanguage.Text("Create a new preview if the destination changes."));
        }

        string diagnosis = diagnostics.Count == 0
            ? AppLanguage.Text("No remaining conflicts or required confirmations.")
            : string.Join(Environment.NewLine, diagnostics);
        Set(Snapshot with
        {
            Plan = plan,
            HasPlan = true,
            CanApply = plan.CanApply,
            Mode = plan.Mode,
            ReplaceSelections = plan.ReplaceSelections.ToArray(),
            PackageArchives = package?.Catalog.Archives ?? [],
            PlanSummary = planSummary,
            MappingSummary = string.IsNullOrWhiteSpace(mapping)
                ? AppLanguage.Text("There are no archive or account mappings in this scope.")
                : mapping,
            DiagnosticSummary = diagnosis,
            Status = plan.CanApply
                ? AppLanguage.Text("The restore preview is ready to apply.")
                : AppLanguage.Text("Resolve the outstanding mappings, conflicts, and confirmations before restoring."),
            Error = null
        });
    }

    private async Task ReleasePackageAsync()
    {
        IArchiveRestoreStagedPackage? released = package;
        package = null;
        operationId = null;
        archiveDecisions.Clear();
        accountDecisions.Clear();
        confirmations.Clear();
        replaceSelections.Clear();
        mode = ArchiveRestoreMode.Merge;
        if (released is not null)
        {
            try { await released.DisposeAsync(); } catch (Exception) { }
        }

        Set(Snapshot with
        {
            HasPackage = false,
            IncludesDiary = false,
            IncludesBags = false,
            IncludesAchievements = false,
            HasPlan = false,
            CanApply = false,
            Plan = null,
            PackageArchives = [],
            Mode = ArchiveRestoreMode.Merge,
            ReplaceSelections = [],
            PackageSummary = AppLanguage.Text("Choose a backup file."),
            PlanSummary = AppLanguage.Text("A restore preview will appear here after you choose a file."),
            MappingSummary = AppLanguage.Text("No archive or account mappings."),
            DiagnosticSummary = AppLanguage.Text("No conflicts or confirmations.")
        });
    }

    private string DescribePackage(IArchiveRestoreStagedPackage staged)
    {
        ArchivePackageSummary summary = staged.Summary;
        return $"Archive v{summary.Manifest.FormatVersion}；" +
            AppLanguage.Format($"Generated by {summary.Manifest.Generator.App} {summary.Manifest.Generator.AppVersion}") +
            $" ({summary.Manifest.Generator.SourcePlatform})；" +
            AppLanguage.Format($"{summary.Catalog.Archives.Count} archives, ") +
            AppLanguage.Format($"{summary.Catalog.AccountCount} accounts, ") +
            AppLanguage.Format($"{summary.GachaCurrentFactCount + summary.DomainFactCount} current records, and ") +
            AppLanguage.Format($"{summary.GachaRevisionCount + summary.DomainRevisionCount} revisions.") +
            Environment.NewLine + ArchiveDomainPresentation.DescribePackage(summary.Manifest);
    }

    private string ArchiveMappingLabel(ArchiveRestoreArchiveMapping mapping) =>
        mapping.Kind switch
        {
            ArchiveRestoreArchiveMappingKind.MapExisting =>
                AppLanguage.Format($"Existing archive '{mapping.ProposedName}'"),
            ArchiveRestoreArchiveMappingKind.CreateNew =>
                AppLanguage.Format($"New archive '{mapping.ProposedName}' (unique name)"),
            _ => AppLanguage.Text("Choose manually")
        };

    private string AccountMappingLabel(ArchiveRestoreAccountMapping mapping) =>
        mapping.Kind switch
        {
            ArchiveRestoreAccountMappingKind.MapExisting =>
                AppLanguage.Format($"Existing account {mapping.TargetAccountId:D}"),
            ArchiveRestoreAccountMappingKind.CreateNew =>
                AppLanguage.Format($"New account {mapping.ProposedAccountId:D}"),
            ArchiveRestoreAccountMappingKind.Collision => AppLanguage.Text("Identity conflict"),
            _ => AppLanguage.Text("Choose manually")
        };

    private string SourceAccountLabel(Guid sourceAccountReference)
    {
        ArchiveCatalogAccount? account = package?.Catalog.Archives
            .SelectMany(item => item.Accounts)
            .FirstOrDefault(item => item.AccountReference == sourceAccountReference);
        return account is null
            ? sourceAccountReference.ToString("D")
            : string.IsNullOrWhiteSpace(account.DisplayName)
                ? account.LegacyUid
                : $"{account.DisplayName} ({account.LegacyUid})";
    }

    private static string FactKindName(ArchiveRestoreFactKind kind) => kind switch
    {
        ArchiveRestoreFactKind.GachaCurrent => AppLanguage.Text("Current gacha records"),
        ArchiveRestoreFactKind.GachaRevision => AppLanguage.Text("Gacha revisions"),
        ArchiveRestoreFactKind.ItemObservation => AppLanguage.Text("Character and weapon observations"),
        ArchiveRestoreFactKind.ManualAcquisition => AppLanguage.Text("Manual acquisitions"),
        ArchiveRestoreFactKind.ManualAcquisitionRevision => AppLanguage.Text("Manual acquisition revisions"),
        ArchiveRestoreFactKind.ChallengeObservation => AppLanguage.Text("Challenge observations"),
        ArchiveRestoreFactKind.DiaryMonth => AppLanguage.Text("Traveler's Diary monthly summaries"),
        ArchiveRestoreFactKind.BagSnapshot => AppLanguage.Text("Bag snapshots"),
        ArchiveRestoreFactKind.Achievement => AppLanguage.Text("Achievement records"),
        _ => kind.ToString()
    };

    private static string ConflictLabel(ArchiveRestoreConflictCode code) => code switch
    {
        ArchiveRestoreConflictCode.ArchiveMapping => AppLanguage.Text("Archive mapping"),
        ArchiveRestoreConflictCode.AccountMapping => AppLanguage.Text("Account mapping"),
        ArchiveRestoreConflictCode.IdentityCollision => AppLanguage.Text("Identity conflict"),
        ArchiveRestoreConflictCode.DuplicateSourceIdentity => AppLanguage.Text("Duplicate source identity"),
        ArchiveRestoreConflictCode.CurrentFactDifference => AppLanguage.Text("Record differences"),
        ArchiveRestoreConflictCode.RevisionDifference => AppLanguage.Text("Revision differences"),
        ArchiveRestoreConflictCode.SettingsConflict => AppLanguage.Text("Settings conflict"),
        ArchiveRestoreConflictCode.UnsupportedPartialRestore => AppLanguage.Text("Partial restore unavailable"),
        ArchiveRestoreConflictCode.BagAccountRemoval => AppLanguage.Text("Bag snapshot protection"),
        ArchiveRestoreConflictCode.AchievementAccountRemoval => AppLanguage.Text("Achievement records protection"),
        ArchiveRestoreConflictCode.OdeAccountRemoval => AppLanguage.Text("Ode records protection"),
        ArchiveRestoreConflictCode.TravelersDiaryAccountRemoval => AppLanguage.Text("Traveler's Diary protection"),
        _ => code.ToString()
    };

    private static string ConfirmationLabel(ArchiveRestoreConfirmationKind kind) => kind switch
    {
        ArchiveRestoreConfirmationKind.PartialOptionalDatasets => AppLanguage.Text("Optional datasets are incomplete"),
        ArchiveRestoreConfirmationKind.SimilarArchiveName => AppLanguage.Text("Similar archive name"),
        ArchiveRestoreConfirmationKind.UnresolvedAccountMapping => AppLanguage.Text("Confirm account mapping"),
        ArchiveRestoreConfirmationKind.TombstoneReintroduction => AppLanguage.Text("Restore permanently deleted records"),
        ArchiveRestoreConfirmationKind.ApplyPortableSettings => AppLanguage.Text("Apply backup settings"),
        ArchiveRestoreConfirmationKind.NonUndoableOperation => AppLanguage.Text("Operation cannot be undone"),
        ArchiveRestoreConfirmationKind.DestructiveReplace => AppLanguage.Text("Destructive replacement"),
        _ => kind.ToString()
    };

    private static string DescribeApplyResult(
        ArchiveRestoreApplyResult result,
        ArchiveRestorePlan plan) =>
        result.Status switch
        {
            ChangeExecutionStatus.Applied =>
                AppLanguage.Format($"{AppLanguage.Text(plan.Mode == ArchiveRestoreMode.Replace ? "Scoped Replace" : "Merge")} committed. ") +
                AppLanguage.Format($"Affected records: {result.Receipt?.AffectedRecordCount ?? 0}. ") +
                $"Receipt {result.Receipt?.ReceiptId:D}；" +
                AppLanguage.Format($"Affected archives: {result.Receipt?.Archives.Count ?? 0}. ") +
                AppLanguage.Format($"Account mappings: {result.Receipt?.Accounts.Count ?? 0}."),
            ChangeExecutionStatus.NoOp =>
                AppLanguage.Format($"The backup is already restored. Receipt {result.Receipt?.ReceiptId:D}."),
            ChangeExecutionStatus.AlreadyCommitted =>
                AppLanguage.Format($"This restore already committed. Showing its saved receipt: ") +
                $"{result.Receipt?.ReceiptId:D}。",
            ChangeExecutionStatus.NeedsConfirmation =>
                AppLanguage.Text("There is not enough space. Confirm removal of older undo entries before retrying."),
            ChangeExecutionStatus.Conflict =>
                AppLanguage.Text("The destination or preview changed. Create a new preview."),
            ChangeExecutionStatus.Suppressed =>
                AppLanguage.Text("Restore was blocked because some records were permanently deleted."),
            _ => AppLanguage.Text("Restore did not commit. The previous database is still available.")
        };

    private static string Describe(Exception exception) => exception switch
    {
        ArchivePackageException packageException => DescribePackageError(packageException),
        InvalidDataException or FormatException or System.Text.Json.JsonException =>
            AppLanguage.Text("The selected file is not a valid complete archive backup. No data was written."),
        EndOfStreamException =>
            AppLanguage.Text("The file appears truncated or damaged and could not be opened. No data was written."),
        _ => ManagementTexts.DescribeOperationFailure(exception)
    };

    private static string DescribePackageError(ArchivePackageException packageException) =>
        packageException.Code switch
        {
            ArchivePackageErrorCode.UnsupportedVersion =>
                AppLanguage.Text("This backup version is not supported. No data was written."),
            ArchivePackageErrorCode.HashMismatch =>
                AppLanguage.Text("The backup checksum or hash does not match. The file may be truncated or damaged. No data was written."),
            ArchivePackageErrorCode.MissingEntry or ArchivePackageErrorCode.LengthMismatch =>
                AppLanguage.Text("The backup is incomplete or its length does not match. No data was written."),
            ArchivePackageErrorCode.InvalidPackage =>
                AppLanguage.Text("The selected file is not a valid complete archive backup. No data was written."),
            ArchivePackageErrorCode.ResourceLimitExceeded =>
                AppLanguage.Text("The backup exceeds the current resource limits. No data was written."),
            ArchivePackageErrorCode.InvalidPath or ArchivePackageErrorCode.InvalidReference =>
                AppLanguage.Text("A reference or path in the backup is invalid. No data was written."),
            ArchivePackageErrorCode.UnknownRequiredDataset =>
                AppLanguage.Text("The backup requires a dataset that this version does not support. No data was written."),
            _ => AppLanguage.Text("Could not read the archive backup. No data was written.")
        };

    private PlayerArchive RequireSelectedArchive() =>
        Snapshot.SelectedArchive ??
        throw new InvalidOperationException(AppLanguage.Text("Choose the archive you want to export."));

    private ArchiveTransferActionResult Fail(string message)
    {
        Set(Snapshot with { Error = message, Status = AppLanguage.Text("The operation did not complete.") });
        return new(false, message);
    }

    private ArchiveTransferActionResult FailPlanning(string message)
    {
        Set(Snapshot with
        {
            Error = message,
            Status = AppLanguage.Text("The preview could not be generated."),
            Plan = null,
            HasPlan = false,
            CanApply = false
        });
        return new(false, message);
    }

    private ArchiveTransferApplyOutcome ApplyFail(string message)
    {
        Set(Snapshot with
        {
            IsBusy = false,
            Error = message,
            Status = AppLanguage.Text("Restore did not commit. The previous database is still available.")
        });
        return new(false, message, null);
    }

    private void Set(ArchiveTransferSnapshot snapshot) => Snapshot = snapshot;
}
