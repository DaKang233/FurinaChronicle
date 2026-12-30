// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.App.Persistence;
using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using FurinaChronicle.App.Diagnostics;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Services.Gacha.Exporting;
using FurinaChronicle.Services.HistoryDomains.Portable;

namespace FurinaChronicle.App.ViewModels;

public sealed record ArchiveDatasetOption(
    ArchiveDomainDatasetKind Kind,
    string DisplayName,
    string FileSlug);

public sealed class ArchiveTransferExportArtifact(
    string fileName,
    string temporaryPath,
    string summary) : IAsyncDisposable
{
    public string FileName { get; } = fileName;

    public string TemporaryPath { get; } = temporaryPath;

    public string Summary { get; } = summary;

    public ValueTask DisposeAsync()
    {
        try
        {
            if (File.Exists(TemporaryPath))
            {
                File.Delete(TemporaryPath);
            }
        }
        catch (IOException)
        {
            // The temporary export is best-effort cleanup material.
        }
        catch (UnauthorizedAccessException)
        {
            // A later cache cleanup can remove a provider-held temporary file.
        }
        return ValueTask.CompletedTask;
    }
}

public partial class ArchiveTransferPageViewModel(
    IPlayerArchiveRepository archiveRepository,
    IGameAccountRepository accountRepository,
    IArchiveLogicalExporter logicalExporter,
    IArchiveRestoreInputStager restoreInputStager,
    IArchiveRestorePlanner restorePlanner,
    IArchiveAtomicRestorer atomicRestorer,
    IArchiveDomainPortableFileService domainPortableFiles,
    ExportGachaMarkdown exportGachaMarkdown,
    ApplicationVersionInfo versionInfo,
    TimeProvider timeProvider) : ObservableObject, IAsyncDisposable
{
    private readonly List<ArchiveRestoreArchiveDecision> archiveDecisions = [];
    private readonly List<ArchiveRestoreAccountDecision> accountDecisions = [];
    private readonly List<ArchiveRestoreConfirmation> confirmations = [];
    private readonly List<ArchiveReplaceSelection> replaceSelections = [];
    private IArchiveRestoreStagedPackage? stagedPackage;
    private OperationId? operationId;

    public ObservableCollection<PlayerArchive> Archives { get; } = [];

    public IReadOnlyList<ArchiveDatasetOption> DatasetOptions { get; } =
    [
        new(
            ArchiveDomainDatasetKind.CharacterWeaponHistory,
            AppLanguage.Text("Character and weapon history"),
            "character-weapon-history"),
        new(
            ArchiveDomainDatasetKind.ChallengeHistory,
            AppLanguage.Text("Challenge history"),
            "challenge-history")
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    [NotifyPropertyChangedFor(nameof(CanConfirm))]
    [NotifyPropertyChangedFor(nameof(CanInteractWithPlan))]
    public partial bool IsBusy { get; set; }

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty]
    public partial PlayerArchive? SelectedArchive { get; set; }

    [ObservableProperty]
    public partial ArchiveDatasetOption SelectedDataset { get; set; } = null!;

    [ObservableProperty]
    public partial bool ExportAllArchives { get; set; } = true;

    [ObservableProperty]
    public partial bool ApplyPortableSettings { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlan))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    [NotifyPropertyChangedFor(nameof(CanConfirm))]
    [NotifyPropertyChangedFor(nameof(CanInteractWithPlan))]
    public partial ArchiveRestorePlan? CurrentPlan { get; private set; }

    public bool HasPlan => CurrentPlan is not null;

    public bool CanApply => CurrentPlan?.CanApply == true && !IsBusy;

    public bool CanConfirm =>
        CurrentPlan is ArchiveRestorePlan plan &&
        !IsBusy &&
        plan.Archives.All(item =>
            item.Kind != ArchiveRestoreArchiveMappingKind.RequiresSelection) &&
        plan.Accounts.All(item =>
            item.Kind is not ArchiveRestoreAccountMappingKind.RequiresSelection and
                not ArchiveRestoreAccountMappingKind.Collision) &&
        plan.Conflicts.Count == 0;

    public bool CanInteractWithPlan => HasPlan && !IsBusy;

    [ObservableProperty]
    public partial string PackageSummary { get; private set; } =
        AppLanguage.Text("No full archive selected.");

    [ObservableProperty]
    public partial string PlanSummary { get; private set; } =
        AppLanguage.Text("Select an archive file to preview the restore.");

    [ObservableProperty]
    public partial string MappingSummary { get; private set; } =
        AppLanguage.Text("No archive or account mappings yet.");

    [ObservableProperty]
    public partial string DiagnosticSummary { get; private set; } =
        AppLanguage.Text("No conflicts or confirmations yet.");

    [ObservableProperty]
    public partial string RecoveryPointSummary { get; private set; } =
        AppLanguage.Text("Checking local restore points.");

    [ObservableProperty]
    public partial string StatusMessage { get; private set; } =
        AppLanguage.Text("Export an archive or select one to preview.");

    [ObservableProperty]
    public partial string? ErrorMessage { get; private set; }

    public ArchiveCatalog? StagedCatalog => stagedPackage?.Catalog;

    public bool IncludesBags => stagedPackage is not null &&
        ArchiveDomainPresentation.IncludesBags(stagedPackage.Summary.Manifest);

    public bool IncludesAchievements => stagedPackage is not null &&
        ArchiveDomainPresentation.IncludesAchievements(stagedPackage.Summary.Manifest);

    public bool IncludesDiary => stagedPackage is not null &&
        ArchiveDiaryPresentation.IncludesDiary(stagedPackage.Summary.Manifest);

    public ArchiveRestoreMode RestoreMode { get; private set; } =
        ArchiveRestoreMode.Merge;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedDataset is null)
        {
            SelectedDataset = DatasetOptions[0];
        }

        Guid? selectedId = SelectedArchive?.Id;
        IReadOnlyList<PlayerArchive> archives =
            await archiveRepository.GetAllAsync(cancellationToken);
        Archives.Clear();
        foreach (PlayerArchive archive in archives)
        {
            Archives.Add(archive);
        }
        SelectedArchive = selectedId is Guid id
            ? Archives.FirstOrDefault(item => item.Id == id) ??
              Archives.FirstOrDefault()
            : Archives.FirstOrDefault();
        await RefreshRecoveryPointAsync(cancellationToken);
    }

    public bool TryBeginOperation(string status)
    {
        if (IsBusy)
        {
            return false;
        }
        IsBusy = true;
        ErrorMessage = null;
        StatusMessage = status;
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanConfirm));
        OnPropertyChanged(nameof(CanInteractWithPlan));
        return true;
    }

    public void CompleteOperation(string status, string? error = null)
    {
        StatusMessage = status;
        ErrorMessage = error;
        IsBusy = false;
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanConfirm));
        OnPropertyChanged(nameof(CanInteractWithPlan));
    }

    public async Task<ArchiveTransferExportArtifact> CreateArchiveExportAsync(
        CancellationToken cancellationToken = default)
    {
        ArchiveExportScope scope = ExportAllArchives
            ? ArchiveExportScope.All()
            : ArchiveExportScope.Selected(
                [RequireSelectedArchive().Id]);
        string path = CreateTemporaryPath(".fca");
        try
        {
            ArchiveWriteResult result;
            await using (var destination = new FileStream(
                path,
                FileMode.CreateNew,
                FileAccess.ReadWrite,
                FileShare.None,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                result = await logicalExporter.ExportAsync(
                    destination,
                    scope,
                    CreateGeneratorInfo(),
                    cancellationToken);
            }

            ArchivePackageSummary summary = result.Summary;
            return new ArchiveTransferExportArtifact(
                $"FurinaChronicle_Archive_{timeProvider.GetLocalNow():yyyyMMdd_HHmmss}.fca",
                path,
                AppLanguage.Format($"Full archive: {summary.Catalog.Archives.Count} archives, ") +
                AppLanguage.Format($"{summary.Catalog.AccountCount} accounts, ") +
                AppLanguage.Format($"{summary.GachaCurrentFactCount + summary.DomainFactCount} current records, ") +
                AppLanguage.Format($"{summary.GachaRevisionCount + summary.DomainRevisionCount} revisions.") +
                Environment.NewLine + ArchiveDomainPresentation.DescribePackage(summary.Manifest));
        }
        catch
        {
            DeleteTemporaryFile(path);
            throw;
        }
    }

    public async Task<ArchiveTransferExportArtifact> CreateDomainExportAsync(
        bool markdown,
        CancellationToken cancellationToken = default)
    {
        PlayerArchive archive = RequireSelectedArchive();
        ArchiveDatasetOption dataset = SelectedDataset ??
            throw new InvalidOperationException(AppLanguage.Text("Select a category first."));
        string extension = markdown ? ".md" : ".json";
        string path = CreateTemporaryPath(extension);
        try
        {
            await using var destination = new FileStream(
                path,
                FileMode.CreateNew,
                FileAccess.ReadWrite,
                FileShare.None,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (markdown)
            {
                await using var writer = new StreamWriter(
                    destination,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                    bufferSize: 81920,
                    leaveOpen: true);
                await domainPortableFiles.ExportMarkdownAsync(
                    archive.Id,
                    dataset.Kind,
                    writer,
                    cancellationToken);
                await writer.FlushAsync(cancellationToken);
            }
            else
            {
                await domainPortableFiles.ExportAsync(
                    archive.Id,
                    dataset.Kind,
                    destination,
                    timeProvider.GetUtcNow(),
                    cancellationToken);
            }

            string kind = markdown
                ? AppLanguage.Text("Read-only Markdown report")
                : AppLanguage.Text("Importable Portable category (unpublished format)");
            return new ArchiveTransferExportArtifact(
                $"furina-{dataset.FileSlug}-{timeProvider.GetLocalNow():yyyyMMdd-HHmmss}{extension}",
                path,
                AppLanguage.Format($"{kind}: archive “{archive.Name}”, category “{dataset.DisplayName}”."));
        }
        catch
        {
            DeleteTemporaryFile(path);
            throw;
        }
    }

    public async Task<ArchiveTransferExportArtifact> CreateGachaMarkdownAsync(
        bool includeDetails,
        CancellationToken cancellationToken = default)
    {
        PlayerArchive archive = RequireSelectedArchive();
        IReadOnlyList<GameAccount> accounts =
            await accountRepository.GetByArchiveIdAsync(
                archive.Id,
                cancellationToken);
        if (accounts.Count == 0)
        {
            throw new InvalidOperationException(
                AppLanguage.Text("The selected archive has no game accounts to export."));
        }

        string path = CreateTemporaryPath(".md");
        try
        {
            GachaExportResult result;
            await using (var destination = new FileStream(
                path,
                FileMode.CreateNew,
                FileAccess.ReadWrite,
                FileShare.None,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                result = await exportGachaMarkdown.ExecuteAsync(
                    destination,
                    archive.Id,
                    accounts.Select(item => item.Id).ToArray(),
                    new GachaMarkdownExportOptions(includeDetails),
                    cancellationToken);
            }
            string suffix = includeDetails ? "details" : "summary";
            return new ArchiveTransferExportArtifact(
                $"furina-gacha-{suffix}-{timeProvider.GetLocalNow():yyyyMMdd-HHmmss}.md",
                path,
                (includeDetails ? AppLanguage.Text("Gacha Markdown details: ") : AppLanguage.Text("Gacha Markdown summary: ")) +
                AppLanguage.Format($"{result.AccountCount} accounts, {result.RecordCount} records. This report is for reading."));
        }
        catch
        {
            DeleteTemporaryFile(path);
            throw;
        }
    }

    public async Task StageRestoreAsync(
        Stream source,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        await ReleaseRestoreSessionAsync();
        stagedPackage = await restoreInputStager.StageAsync(
            source,
            cancellationToken);
        operationId = OperationId.New();
        archiveDecisions.Clear();
        accountDecisions.Clear();
        confirmations.Clear();
        replaceSelections.Clear();
        ApplyPortableSettings = false;
        CurrentPlan = null;

        ArchivePackageSummary summary = stagedPackage.Summary;
        PackageSummary =
            AppLanguage.Format($"Archive v{summary.Manifest.FormatVersion}. ") +
            AppLanguage.Format($"{summary.Catalog.Archives.Count} archives, ") +
            AppLanguage.Format($"{summary.Catalog.AccountCount} accounts. ") +
            AppLanguage.Format($"{summary.GachaCurrentFactCount + summary.DomainFactCount} current records, ") +
            AppLanguage.Format($"{summary.GachaRevisionCount + summary.DomainRevisionCount} revisions. ") +
            AppLanguage.Format($"Archive size {stagedPackage.ContainerLength} bytes, ") +
            AppLanguage.Format($"staged size {stagedPackage.StagingLength} bytes.") +
            Environment.NewLine + ArchiveDomainPresentation.DescribePackage(summary.Manifest);
        StatusMessage = AppLanguage.Text("Archive verified. Select a restore mode to generate a preview.");
    }

    public async Task PlanRestoreAsync(
        ArchiveRestoreMode mode,
        ArchiveReplaceSelection? replaceSelection = null,
        CancellationToken cancellationToken = default)
    {
        RequireStagedPackage();
        if (mode == ArchiveRestoreMode.Replace &&
            replaceSelection?.Domain == ArchiveReplaceDomain.Achievements && !IncludesAchievements)
        {
            throw new InvalidOperationException(ArchiveDomainPresentation.LegacyAchievements);
        }
        if (mode == ArchiveRestoreMode.Replace &&
            replaceSelection?.Domain == ArchiveReplaceDomain.BagSnapshots && !IncludesBags)
        {
            throw new InvalidOperationException(ArchiveDomainPresentation.LegacyBags);
        }
        if (mode == ArchiveRestoreMode.Replace &&
            replaceSelection?.Domain == ArchiveReplaceDomain.TravelersDiary && !IncludesDiary)
        {
            throw new InvalidOperationException(ArchiveDiaryPresentation.LegacyScope);
        }
        RestoreMode = mode;
        replaceSelections.Clear();
        if (mode == ArchiveRestoreMode.Replace)
        {
            replaceSelections.Add(replaceSelection ??
                throw new InvalidOperationException(
                    AppLanguage.Text("Select an archive, account, or category to replace.")));
        }
        await ReplanAsync(cancellationToken);
    }

    public async Task ResolveArchiveAsync(
        Guid sourceArchiveReference,
        Guid? targetArchiveId,
        CancellationToken cancellationToken = default)
    {
        archiveDecisions.RemoveAll(item =>
            item.SourceArchiveReference == sourceArchiveReference);
        archiveDecisions.Add(targetArchiveId is Guid target
            ? new ArchiveRestoreArchiveDecision(
                sourceArchiveReference,
                ArchiveRestoreArchiveDecisionKind.MapExisting,
                TargetArchiveId: target)
            : new ArchiveRestoreArchiveDecision(
                sourceArchiveReference,
                ArchiveRestoreArchiveDecisionKind.CreateNew));
        await ReplanAsync(cancellationToken);
    }

    public async Task ResolveAccountAsync(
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
        await ReplanAsync(cancellationToken);
    }

    public Task<IReadOnlyList<GameAccount>> GetTargetAccountsAsync(
        Guid targetArchiveId,
        CancellationToken cancellationToken = default) =>
        accountRepository.GetByArchiveIdAsync(
            targetArchiveId,
            cancellationToken);

    public async Task SetApplyPortableSettingsAsync(
        bool apply,
        CancellationToken cancellationToken = default)
    {
        ApplyPortableSettings = apply;
        await ReplanAsync(cancellationToken);
    }

    public async Task AcceptPendingConfirmationsAsync(
        CancellationToken cancellationToken = default)
    {
        ArchiveRestorePlan plan = CurrentPlan ??
            throw new InvalidOperationException(AppLanguage.Text("No restore preview yet."));
        foreach (ArchiveRestoreConfirmationRequirement requirement in
            plan.Confirmations.Where(item => !item.Satisfied))
        {
            confirmations.RemoveAll(item =>
                item.Kind == requirement.Kind &&
                item.Reference == requirement.Reference);
            confirmations.Add(new ArchiveRestoreConfirmation(
                requirement.Kind,
                requirement.Reference,
                requirement.MarkerKey,
                requirement.MarkerVersion));
        }
        await ReplanAsync(cancellationToken);
    }

    public async Task<ArchiveRestoreApplyResult> ApplyRestoreAsync(
        Guid? cleanupConfirmationId = null,
        CancellationToken cancellationToken = default)
    {
        IArchiveRestoreStagedPackage package = RequireStagedPackage();
        ArchiveRestorePlan plan = CurrentPlan ??
            throw new InvalidOperationException(AppLanguage.Text("No restore preview yet."));
        if (!plan.CanApply)
        {
            throw new InvalidOperationException(
                AppLanguage.Text("Resolve the pending mappings, conflicts, and confirmations in the restore preview."));
        }
        OperationId id = operationId ??
            throw new InvalidOperationException(AppLanguage.Text("The restore operation ID is missing."));
        DateTimeOffset startedAt = timeProvider.GetUtcNow();
        try
        {
            return await atomicRestorer.ApplyAsync(
                new ArchiveRestoreApplyRequest(
                    package,
                    plan,
                    id,
                    startedAt,
                    timeProvider.GetUtcNow(),
                    plan.Mode == ArchiveRestoreMode.Replace
                        ? "Restore Furina Archive with scoped Replace"
                        : "Restore Furina Archive with Merge",
                    cleanupConfirmationId),
                cancellationToken);
        }
        catch
        {
            ArchiveRestoreReceipt? receipt =
                await atomicRestorer.FindReceiptAsync(
                    id,
                    CancellationToken.None);
            if (receipt is not null)
            {
                return new ArchiveRestoreApplyResult(
                    ChangeExecutionStatus.AlreadyCommitted,
                    receipt);
            }
            throw;
        }
    }

    public async Task RefreshAfterRestoreAsync(
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await RefreshRecoveryPointAsync(cancellationToken);
    }

    internal async Task ReleaseInactiveSessionAsync()
    {
        try
        {
            await ReleaseRestoreSessionAsync();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ErrorMessage = AppLanguage.Format($"Could not close the restore session. {exception.Message}");
        }
    }

    public async Task ReleaseRestoreSessionAsync()
    {
        IArchiveRestoreStagedPackage? releasedPackage = stagedPackage;
        stagedPackage = null;
        operationId = null;
        CurrentPlan = null;
        archiveDecisions.Clear();
        accountDecisions.Clear();
        confirmations.Clear();
        replaceSelections.Clear();
        PackageSummary = AppLanguage.Text("No full archive selected.");
        PlanSummary = AppLanguage.Text("Select an archive file to preview the restore.");
        MappingSummary = AppLanguage.Text("No archive or account mappings yet.");
        DiagnosticSummary = AppLanguage.Text("No conflicts or confirmations yet.");
        if (releasedPackage is not null)
        {
            await releasedPackage.DisposeAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await ReleaseRestoreSessionAsync();
    }

    public static string FormatApplyResult(ArchiveRestoreApplyResult result)
    {
        ArchiveRestoreReceipt? receipt = result.Receipt;
        return result.Status switch
        {
            ChangeExecutionStatus.Applied =>
                AppLanguage.Format($"Restore applied to {receipt?.AffectedRecordCount ?? 0} records. Receipt {receipt?.ReceiptId:D}."),
            ChangeExecutionStatus.NoOp =>
                AppLanguage.Format($"The restore made no changes. Receipt {receipt?.ReceiptId:D}."),
            ChangeExecutionStatus.AlreadyCommitted =>
                AppLanguage.Format($"This restore was already applied. Saved receipt: {receipt?.ReceiptId:D}."),
            ChangeExecutionStatus.NeedsConfirmation =>
                AppLanguage.Text("Not enough space. Confirm removal of the listed older undo entries and try again."),
            ChangeExecutionStatus.Conflict =>
                AppLanguage.Format($"Restore did not complete. {result.ConflictReason ?? AppLanguage.Text("The destination changed. Preview again.")}"),
            _ => AppLanguage.Format($"Restore did not complete. Status: {result.Status}.")
        };
    }

    private async Task ReplanAsync(CancellationToken cancellationToken)
    {
        IArchiveRestoreStagedPackage package = RequireStagedPackage();
        CurrentPlan = await restorePlanner.PlanAsync(
            new ArchiveRestorePlanRequest(
                package,
                archiveDecisions,
                accountDecisions,
                confirmations,
                ApplyPortableSettings,
                RestoreMode,
                replaceSelections),
            cancellationToken);
        UpdatePlanPresentation(CurrentPlan);
    }

    private void UpdatePlanPresentation(ArchiveRestorePlan plan)
    {
        string domainRemovals = ArchiveDomainPresentation.DescribeRemovals(plan);
        string overview =
            AppLanguage.Format($"Mode: {(plan.Mode == ArchiveRestoreMode.Merge ? AppLanguage.Text("Merge") : AppLanguage.Text("Scoped replacement"))}. ") +
            AppLanguage.Format($"Archives created {plan.Preview.ArchiveCreateCount}, reused {plan.Preview.ArchiveReuseCount}. ") +
            AppLanguage.Format($"Accounts created {plan.Preview.AccountCreateCount}, reused {plan.Preview.AccountReuseCount}, removed {plan.Preview.AccountRemoveCount}. ") +
            AppLanguage.Format($"Conflicts {plan.Preview.ConflictCount}, deletion markers {plan.Preview.TombstoneCount}.");
        string storage =
            AppLanguage.Format($"Estimated database growth {plan.Resources.EstimatedAdditionalDatabaseBytes} bytes, ") +
            AppLanguage.Format($"undo {plan.Resources.EstimatedUndoBytes} bytes, ") +
            AppLanguage.Format($"restore point {plan.Resources.EstimatedRecoveryPointBytes} bytes.");
#if ANDROID
        UpdateMobilePreview(plan, overview, domainRemovals, storage);
#else
        PlanSummary = overview + Environment.NewLine +
            string.Join(
                Environment.NewLine,
                plan.Preview.Datasets.Select(item =>
                    AppLanguage.Format($"{FactKindName(item.Kind)}: added {item.AddCount}, kept {item.SkipCount}, ") +
                    AppLanguage.Format($"replaced {item.ReplaceCount}, removed {item.RemoveCount}, ") +
                    AppLanguage.Format($"conflicts {item.ConflictCount}, restored {item.TombstoneCount}."))) +
            (domainRemovals.Length == 0 ? "" : Environment.NewLine + domainRemovals) +
            Environment.NewLine + storage;

        MappingSummary = string.Join(
            Environment.NewLine,
            plan.Archives.Select(item =>
                AppLanguage.Format($"Archive “{item.SourceName}” → {ArchiveMappingName(item)}"))
            .Concat(plan.Accounts.Select(item =>
                AppLanguage.Format($"Account {SourceAccountLabel(item.SourceAccountReference)} → {AccountMappingName(item)}"))));
        if (string.IsNullOrWhiteSpace(MappingSummary))
        {
            MappingSummary = AppLanguage.Text("The selected scope has no archive or account mappings.");
        }

#endif
        var diagnostics = new List<string>();
        diagnostics.AddRange(plan.Conflicts.Select(item =>
            ArchiveDomainPresentation.DescribeConflict(item) is { } domainMessage
                ? AppLanguage.Format($"[Conflict] {domainMessage}")
                : AppLanguage.Format($"[Conflict/{item.Code}] {item.Message}")));
#if ANDROID
        AddNoticeGroup(diagnostics, AppLanguage.Text("Needs confirmation"),
            plan.Confirmations.Where(item => !item.Satisfied).Select(item => item.Message));
        AddNoticeGroup(diagnostics, AppLanguage.Text("Cannot undo"), plan.Undo.IneligibleReasons);
#else
        diagnostics.AddRange(plan.Confirmations.Where(item => !item.Satisfied)
            .Select(item => AppLanguage.Format($"[Awaiting confirmation/{item.Kind}] {item.Message}")));
        diagnostics.AddRange(plan.Undo.IneligibleReasons.Select(item =>
            AppLanguage.Format($"[Cannot undo] {item}")));
#endif
        DiagnosticSummary = diagnostics.Count == 0
            ? AppLanguage.Text("No blocking conflicts or confirmations.")
            : string.Join(Environment.NewLine, diagnostics);
        StatusMessage = plan.CanApply
            ? AppLanguage.Text("The restore preview is ready to apply.")
            : AppLanguage.Text("Review pending mappings, conflicts, and confirmations before applying.");
    }

    private async Task RefreshRecoveryPointAsync(
        CancellationToken cancellationToken)
    {
        ArchiveReplaceRecoveryPoint? point =
            await atomicRestorer.FindCurrentRecoveryPointAsync(
                cancellationToken);
        RecoveryPointSummary = point is null
            ? AppLanguage.Text("No local replacement restore points.")
            : AppLanguage.Format($"Restore point: {point.CreatedAt:yyyy-MM-dd HH:mm:ss zzz}. ") +
              AppLanguage.Format($"{point.Length} bytes, schema {point.DatabaseSchemaVersion}. ") +
              AppLanguage.Format($"Verification: {(point.IsValid ? AppLanguage.Text("Valid") : AppLanguage.Text("Invalid"))}.") +
              AppLanguage.Text(" The current version can only display restore point status.");
    }

    private ArchiveGeneratorInfo CreateGeneratorInfo() => new(
        "FurinaChronicle",
        versionInfo.Version,
        versionInfo.PhaseLabel,
        versionInfo.Commit,
        DeviceInfo.Platform.ToString());

    private PlayerArchive RequireSelectedArchive() =>
        SelectedArchive ?? throw new InvalidOperationException(
            AppLanguage.Text("Select an archive first."));

    private IArchiveRestoreStagedPackage RequireStagedPackage() =>
        stagedPackage ?? throw new InvalidOperationException(
            AppLanguage.Text("Select and verify a full archive first."));

    private string SourceAccountLabel(Guid sourceAccountReference)
    {
        ArchiveCatalogAccount? account = stagedPackage?.Catalog.Archives
            .SelectMany(item => item.Accounts)
            .FirstOrDefault(item =>
                item.AccountReference == sourceAccountReference);
        return account is null
            ? sourceAccountReference.ToString("D")
            : string.IsNullOrWhiteSpace(account.DisplayName)
                ? account.LegacyUid
                : $"{account.DisplayName} ({account.LegacyUid})";
    }

    private static string ArchiveMappingName(
        ArchiveRestoreArchiveMapping mapping) =>
        mapping.Kind switch
        {
            ArchiveRestoreArchiveMappingKind.MapExisting =>
                AppLanguage.Format($"Existing archive {mapping.ProposedName}"),
            ArchiveRestoreArchiveMappingKind.CreateNew =>
                AppLanguage.Format($"New archive {mapping.ProposedName}"),
            _ => AppLanguage.Text("Select manually")
        };

    private static string AccountMappingName(
        ArchiveRestoreAccountMapping mapping) =>
        mapping.Kind switch
        {
            ArchiveRestoreAccountMappingKind.MapExisting =>
                AppLanguage.Format($"Existing account {mapping.TargetAccountId:D}"),
            ArchiveRestoreAccountMappingKind.CreateNew =>
                AppLanguage.Format($"New account {mapping.ProposedAccountId:D}"),
            ArchiveRestoreAccountMappingKind.Collision => AppLanguage.Text("Identity conflict"),
            _ => AppLanguage.Text("Select manually")
        };

    private static string FactKindName(ArchiveRestoreFactKind kind) =>
        kind switch
        {
            ArchiveRestoreFactKind.GachaCurrent => AppLanguage.Text("Current gacha records"),
            ArchiveRestoreFactKind.GachaRevision => AppLanguage.Text("Gacha revisions"),
            ArchiveRestoreFactKind.ItemObservation => AppLanguage.Text("Item observations"),
            ArchiveRestoreFactKind.ManualAcquisition => AppLanguage.Text("Manual acquisitions"),
            ArchiveRestoreFactKind.ManualAcquisitionRevision => AppLanguage.Text("Manual acquisition revisions"),
            ArchiveRestoreFactKind.ChallengeObservation => AppLanguage.Text("Challenge observations"),
            ArchiveRestoreFactKind.DiaryMonth => AppLanguage.Text("Traveler’s Diary monthly summaries"),
            ArchiveRestoreFactKind.BagSnapshot => AppLanguage.Text("Bag snapshots"),
            ArchiveRestoreFactKind.Achievement => AppLanguage.Text("Achievements"),
            _ => kind.ToString()
        };

    private static string CreateTemporaryPath(string extension)
    {
        string directory = Path.Combine(
            PlatformStoragePaths.CacheDirectory,
            "archive-product-exports");
        Directory.CreateDirectory(directory);
        return Path.Combine(
            directory,
            $"{Guid.NewGuid():N}{extension}");
    }

    private static void DeleteTemporaryFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best-effort cache cleanup; keep the original export failure.
        }
        catch (UnauthorizedAccessException)
        {
            // A provider-held temporary file can be removed by cache cleanup.
        }
    }
}
