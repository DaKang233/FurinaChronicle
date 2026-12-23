// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.Gacha.Portable;
using FurinaChronicle.Services.History;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Gacha;

// One Portable import flow: stage the ZIP to private disk, build a session-scoped index, plan
// against the frozen target, then apply only after re-validating that preview. The package is
// never expanded into UI collections.
public sealed class GachaPortableImportCoordinator(
    IGachaPortableInputStager stager,
    IGachaPortableIndexedPackageFactory packageFactory,
    IGachaPortableImportPlanner planner,
    IGachaPortableImportApplier applier,
    TimeProvider timeProvider)
{
    public async Task<GachaPortableImportPrepareResult> PrepareAsync(
        GachaImportSource source,
        GachaPortableImportTarget target,
        GachaImportMode mode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (mode is not (GachaImportMode.Incremental or GachaImportMode.Full))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        if (ValidateTarget(target) is string targetError)
        {
            return new(null, targetError);
        }

        IGachaPortableStagedInput? staged = null;
        IGachaPortableIndexedPackage? package = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using (Stream input = await source.OpenReadAsync(cancellationToken).ConfigureAwait(false))
            {
                staged = await stager.StageAsync(input, cancellationToken).ConfigureAwait(false);
            }

            package = await packageFactory.OpenAsync(staged, cancellationToken).ConfigureAwait(false);
            GachaPortableImportPlan plan = await planner.ExecuteAsync(
                BuildRequest(package, target, mode),
                cancellationToken).ConfigureAwait(false);
            var session = new GachaPortableImportSession(
                package,
                plan,
                target,
                mode,
                timeProvider.GetUtcNow(),
                staged.Sha256,
                staged.Length,
                source.FileName);
            package = null;
            staged = null;
            return new(session, null);
        }
        catch (OperationCanceledException)
        {
            await DisposeQuietlyAsync(package, staged).ConfigureAwait(false);
            throw;
        }
        catch (Exception exception)
        {
            await DisposeQuietlyAsync(package, staged).ConfigureAwait(false);
            return new(null, GachaPortableText.DescribeFailure(exception));
        }
    }

    public async Task<GachaPortableReplanResult> ReplanAsync(
        GachaPortableImportSession session,
        GachaPortableImportTarget target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(target);
        if (session.IsApplied)
        {
            return new(false, AppLanguage.Text("This Portable import already committed. Open a new session to plan another import."));
        }

        if (ValidateTarget(target) is string targetError)
        {
            return new(false, targetError);
        }

        try
        {
            GachaPortableImportPlan plan = await planner.ExecuteAsync(
                BuildRequest(session.Package, target, session.Mode),
                cancellationToken).ConfigureAwait(false);
            session.Plan = plan;
            session.Target = target;
            return new(true, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new(false, GachaPortableText.DescribeFailure(exception));
        }
    }

    public Task<GachaPortableApplyOutcome> ApplyAsync(
        GachaPortableImportSession session,
        CancellationToken cancellationToken = default) =>
        ApplyCoreAsync(session, null, null, cancellationToken);

    public Task<GachaPortableApplyOutcome> ApplyAsync(
        GachaPortableImportSession session,
        IReadOnlyList<TombstoneReintroductionConfirmation> reintroductionConfirmations,
        Guid? cleanupConfirmationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reintroductionConfirmations);
        return ApplyCoreAsync(session, reintroductionConfirmations, cleanupConfirmationId, cancellationToken);
    }

    private async Task<GachaPortableApplyOutcome> ApplyCoreAsync(
        GachaPortableImportSession session,
        IReadOnlyList<TombstoneReintroductionConfirmation>? reintroductions,
        Guid? cleanupConfirmationId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.IsApplied)
        {
            return new(
                GachaPortableApplyOutcomeKind.AlreadyCommitted,
                AppLanguage.Text("This Portable import already committed. Records were not written again."));
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Re-plan before applying: a changed target, archive state or local fact set invalidates
        // the old preview and the apply is refused instead of writing a stale plan.
        GachaPortableImportPlan fresh;
        try
        {
            fresh = await planner.ExecuteAsync(
                BuildRequest(session.Package, session.Target, session.Mode),
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new(
                GachaPortableApplyOutcomeKind.Conflict,
                AppLanguage.Text("The destination or local records changed after the preview. No data was written. Reopen the Portable file and create a new preview. ") +
                $"\n{GachaPortableText.DescribeFailure(exception)}");
        }

        if (!fresh.CanApply)
        {
            return new(
                GachaPortableApplyOutcomeKind.Conflict,
                GachaPortableText.DescribeBlockers(fresh));
        }

        if (!GachaPortableText.PlansMatch(session.Plan, fresh))
        {
            return new(
                GachaPortableApplyOutcomeKind.Conflict,
                AppLanguage.Text("The destination archive or local records changed after the preview. No data was written. ") +
                AppLanguage.Text("Create a new preview before importing."));
        }

        session.Plan = fresh;
        try
        {
            GachaPortableApplyResult result = await applier.ApplyAsync(
                new GachaPortableIndexedApplyRequest(
                    session.Package,
                    fresh,
                    session.OperationId,
                    session.ReceivedAt,
                    session.ReceiptBatchId,
                    reintroductions,
                    cleanupConfirmationId),
                cancellationToken).ConfigureAwait(false);
            if (result.Status is ChangeExecutionStatus.Applied or
                ChangeExecutionStatus.NoOp or
                ChangeExecutionStatus.AlreadyCommitted)
            {
                session.IsApplied = true;
            }

            return GachaPortableText.FromApplyResult(result);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new(
                GachaPortableApplyOutcomeKind.Failed,
                GachaPortableText.DescribeFailure(exception));
        }
    }

    private static string? ValidateTarget(GachaPortableImportTarget target) =>
        target.Mode switch
        {
            GachaPortableImportTargetMode.Automatic => null,
            GachaPortableImportTargetMode.NewArchive => null,
            GachaPortableImportTargetMode.CurrentArchive =>
                target.ArchiveId is Guid archiveId && archiveId != Guid.Empty
                    ? null
                    : AppLanguage.Text("Choose a destination archive for the Portable import."),
            _ => AppLanguage.Text("The selected Portable destination is not supported. Choose another destination.")
        };

    private static GachaPortableIndexedImportPlanRequest BuildRequest(
        IGachaPortableIndexedPackage package,
        GachaPortableImportTarget target,
        GachaImportMode mode) =>
        new(
            package,
            TargetArchiveId: target.Mode == GachaPortableImportTargetMode.CurrentArchive
                ? target.ArchiveId
                : null,
            CreateNewArchive: target.Mode == GachaPortableImportTargetMode.NewArchive,
            RequireUniqueArchiveNames: true,
            Mode: mode == GachaImportMode.Full
                ? GachaPortableApplyMode.ReplaceExisting
                : GachaPortableApplyMode.AddOnly);

    private static async ValueTask DisposeQuietlyAsync(
        IGachaPortableIndexedPackage? package,
        IGachaPortableStagedInput? staged)
    {
        try
        {
            if (package is not null)
            {
                await package.DisposeAsync().ConfigureAwait(false);
            }
            else if (staged is not null)
            {
                await staged.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // Session cleanup must never mask the user-facing failure.
        }
    }
}

// Chinese wording for Portable preview, confirmation and result surfaces. It lives in the shared
// presentation layer so both hosts render the same semantics and tests can assert on it.
internal static class GachaPortableText
{
    public static string BuildConfirmationText(GachaPortableImportSession session)
    {
        GachaPortableImportPlan plan = session.Plan;
        var lines = new List<string>
        {
            AppLanguage.Format($"File: {session.FileName}"),
            AppLanguage.Format($"Format: Furina Gacha Portable v{session.Package.FormatVersion} ({session.SourceLength} bytes)"),
            AppLanguage.Format($"Source archive: {session.Package.SourceArchive.Name}"),
            AppLanguage.Format($"Destination: {DescribeArchivePlan(plan.Archive)}"),
            AppLanguage.Format($"Mode: {AppLanguage.Text(plan.Mode == GachaPortableApplyMode.ReplaceExisting ? "Replace matching records" : "Add only")}"),
            AppLanguage.Text("Package fingerprint: ") + ShortFingerprint(session.Package.PackageFingerprint)
        };

        if (plan.Archive.Candidates.Count > 0 &&
            plan.Archive.Kind == GachaPortableArchivePlanKind.RequiresSelection)
        {
            lines.Add(AppLanguage.Text("Candidate archives"));
            lines.AddRange(plan.Archive.Candidates.Take(8).Select(candidate =>
                $"· {candidate.Name}" + (candidate.IsExactMatch ? AppLanguage.Text(" (exact name match)") : AppLanguage.Text(" (similar name)"))));
        }

        lines.Add(
            AppLanguage.Format($"Estimated new accounts: {plan.Preview.AccountCreateCount} · Reused accounts: {plan.Preview.AccountReuseCount} · ") +
            AppLanguage.Format($"New: {plan.Preview.AddCount} · Replaced: {plan.Preview.ReplaceCount} · ") +
            AppLanguage.Format($"Kept: {plan.Preview.SkipCount} · Conflicts: {plan.Preview.ConflictCount} · ") +
            AppLanguage.Format($"Identity aliases: {plan.Preview.AliasCount}."));
        lines.Add(AppLanguage.Text("Account mapping"));
        foreach (GachaPortableAccountImportPlan account in plan.Accounts)
        {
            lines.Add(DescribeAccount(account));
        }

        IReadOnlyList<GachaPortableRecordConflict> conflicts = plan.Accounts
            .SelectMany(account => account.Conflicts)
            .Take(12)
            .ToArray();
        if (conflicts.Count > 0)
        {
            lines.Add(AppLanguage.Text("Conflicts (up to 12)"));
            lines.AddRange(conflicts.Select(conflict =>
                AppLanguage.Format($"· {AppLanguage.Text(GachaSystems.IsOdeId(conflict.ExternalRecordId) ? "Ode" : "Wish")} record ") +
                AppLanguage.Format($"{GachaSystems.SourceId(conflict.ExternalRecordId)} differs in ") +
                string.Join(", ", conflict.DifferentFields)));
        }

        lines.Add(plan.Mode == GachaPortableApplyMode.ReplaceExisting
            ? AppLanguage.Text("Replace matching records from the source and keep revisions. Keep local records absent from the source.")
            : AppLanguage.Text("Add only keeps existing records and records absent from the source."));
        bool infrastructureChanges =
            plan.Archive.Kind == GachaPortableArchivePlanKind.CreateNew ||
            plan.Preview.AccountCreateCount > 0 ||
            plan.Preview.AliasCount > 0;
        lines.Add(
            infrastructureChanges
                ? AppLanguage.Text("Creating archives, accounts, or identity aliases may make this import irreversible.")
                : AppLanguage.Text("This import updates records in existing accounts. View eligible undo actions in Operation History."));
        lines.Add(
            AppLanguage.Text("This package contains gacha data only. ") +
            AppLanguage.Text("Original sources are preserved. A separate local receipt records the import."));
        lines.Add(
            AppLanguage.Text("The import commits as a single transaction. Destination changes invalidate the preview."));
        return string.Join(Environment.NewLine, lines);
    }

    public static string DescribeBlockers(GachaPortableImportPlan plan)
    {
        if (plan.Archive.Kind == GachaPortableArchivePlanKind.RequiresSelection)
        {
            return AppLanguage.Text("Multiple archives have the same name. Choose a destination archive. No data was written.");
        }

        var collisions = plan.Accounts
            .Where(account => account.Identity.Kind == GachaPortableIdentityPlanKind.Collision)
            .Select(account => account.NaturalIdentity.Uid)
            .ToArray();
        if (collisions.Length > 0)
        {
            return AppLanguage.Format($"An identity ID in the package conflicts with a local identity (UID {string.Join(", ", collisions)}). ") +
                AppLanguage.Text("Choose a different destination or resolve the identity conflict. No data was written.");
        }

        if (plan.Preview.ConflictCount > 0)
        {
            IReadOnlyList<GachaPortableRecordConflict> conflicts = plan.Accounts
                .SelectMany(account => account.Conflicts)
                .Take(8)
                .ToArray();
            return AppLanguage.Format($"Existing records differ in {plan.Preview.ConflictCount} cases. Add only keeps the existing versions. ") +
                AppLanguage.Text("Switch to Replace matching records and create a new preview. No data was written.") +
                (conflicts.Count == 0
                    ? ""
                    : Environment.NewLine + string.Join(
                        Environment.NewLine,
                        conflicts.Select(conflict =>
                            AppLanguage.Format($"· {AppLanguage.Text(GachaSystems.IsOdeId(conflict.ExternalRecordId) ? "Ode" : "Wish")} record {GachaSystems.SourceId(conflict.ExternalRecordId)}: ") +
                            string.Join(", ", conflict.DifferentFields))));
        }

        return AppLanguage.Text("The Portable preview cannot be applied. Choose the destination again and create a new preview. No data was written.");
    }

    public static bool PlansMatch(GachaPortableImportPlan left, GachaPortableImportPlan right)
    {
        // Proposed archive/account GUIDs are deliberately regenerated by every planning pass.
        // Only stable external facts and deterministic proposals (target archive, exact name)
        // decide whether the confirmed preview is still the same plan.
        if (left.PackageFingerprint != right.PackageFingerprint ||
            left.Mode != right.Mode ||
            left.Archive.Kind != right.Archive.Kind ||
            left.Archive.TargetArchiveId != right.Archive.TargetArchiveId ||
            !string.Equals(
                left.Archive.ProposedName,
                right.Archive.ProposedName,
                StringComparison.Ordinal) ||
            left.Preview != right.Preview ||
            left.Accounts.Count != right.Accounts.Count)
        {
            return false;
        }

        return left.Accounts.Zip(right.Accounts).All(pair => AccountsMatch(pair.First, pair.Second));
    }

    public static GachaPortableApplyOutcome FromApplyResult(GachaPortableApplyResult result)
    {
        switch (result.Status)
        {
            case ChangeExecutionStatus.Applied:
                return new(
                    GachaPortableApplyOutcomeKind.Applied,
                    AppLanguage.Format($"Imported: {result.InsertedRecordCount} · Revisions: {result.UpdatedRecordCount} · ") +
                    AppLanguage.Format($"Kept: {result.SkippedRecordCount}."),
                    result);
            case ChangeExecutionStatus.NoOp:
                return new(
                    GachaPortableApplyOutcomeKind.NoOp,
                    AppLanguage.Text("The destination already contains the same records."),
                    result);
            case ChangeExecutionStatus.AlreadyCommitted:
                return new(
                    GachaPortableApplyOutcomeKind.AlreadyCommitted,
                    AppLanguage.Text("This import already committed. Records were not written again."),
                    result);
            case ChangeExecutionStatus.Suppressed:
                IReadOnlyList<TombstoneReintroductionWarning> warnings =
                    result.ReintroductionWarnings ??
                    (result.ReintroductionWarning is null
                        ? []
                        : [result.ReintroductionWarning]);
                return new(
                    GachaPortableApplyOutcomeKind.RequiresReintroduction,
                    AppLanguage.Format($"The package contains {warnings.Count} permanently deleted records. Confirm to restore them. ") +
                    AppLanguage.Text("Cancel to leave the database as it is."),
                    result,
                    warnings);
            case ChangeExecutionStatus.NeedsConfirmation when result.CleanupPlan is not null:
                return new(
                    GachaPortableApplyOutcomeKind.RequiresCleanup,
                    AppLanguage.Format($"Remove {result.CleanupPlan.Candidates.Count} older undo entries ") +
                    AppLanguage.Format($"(about {result.CleanupPlan.ReclaimableBytes} bytes). This keeps revisions and game records."),
                    result,
                    CleanupPlan: result.CleanupPlan);
            case ChangeExecutionStatus.Conflict:
                return new(
                    GachaPortableApplyOutcomeKind.Conflict,
                    AppLanguage.Text("The destination changed after the preview. Reopen the Portable file and create a new preview. No data was written."),
                    result);
            default:
                return new(
                    GachaPortableApplyOutcomeKind.Failed,
                    AppLanguage.Text("Portable import did not complete. Create a new preview and try again. No data was written."),
                    result);
        }
    }

    public static string DescribeFailure(Exception exception) => exception switch
    {
        GachaPortableException portable => portable.Code switch
        {
            GachaPortableErrorCode.UnsupportedVersion =>
                AppLanguage.Text("Unsupported file version. Furina Gacha Portable 1.x and 2.x are supported. No data was written."),
            GachaPortableErrorCode.UnsupportedAccount =>
                AppLanguage.Text("The Portable file contains an unsupported account identity or server. No data was written."),
            GachaPortableErrorCode.HashMismatch or
            GachaPortableErrorCode.RecordMismatch or
            GachaPortableErrorCode.RecordCountMismatch or
            GachaPortableErrorCode.LengthMismatch =>
                AppLanguage.Text("Portable file validation failed because the hash, length, or record count does not match. No data was written."),
            GachaPortableErrorCode.ResourceLimitExceeded =>
                AppLanguage.Text("The Portable file exceeds the local size or record count limits. No data was written."),
            _ => AppLanguage.Text("The Portable file is invalid, damaged, or missing required contents. No data was written.")
        },
        UnauthorizedAccessException or IOException =>
            AppLanguage.Text("Could not read the Portable file or temporary folder. Check that the file is accessible and try again. No data was written."),
        KeyNotFoundException =>
            AppLanguage.Text("The destination archive or account no longer exists. Choose the destination again and create a new preview."),
        InvalidOperationException =>
            AppLanguage.Text("The destination or local records changed. Generate a new preview. No data was written."),
        _ => AppLanguage.Text("The Portable operation did not complete. Create a new preview and check the records.")
    };

    private static string DescribeArchivePlan(GachaPortableArchivePlan archive) =>
        archive.Kind switch
        {
            GachaPortableArchivePlanKind.MapExisting =>
                AppLanguage.Format($"Map to existing archive '{archive.ProposedName}'"),
            GachaPortableArchivePlanKind.CreateNew =>
                AppLanguage.Format($"Create archive '{archive.ProposedName}' using the source name"),
            _ => AppLanguage.Text("Choose the destination archive. Multiple archives have the same name.")
        };

    private static string DescribeAccount(GachaPortableAccountImportPlan account)
    {
        string identity = GachaImportText.RegionLabel(
            GameServerRegionResolver.Resolve(account.NaturalIdentity.Uid));
        string mapping = account.Identity.Kind switch
        {
            GachaPortableIdentityPlanKind.Reuse => AppLanguage.Text("Reuse matching identity ID"),
            GachaPortableIdentityPlanKind.PreserveSource => AppLanguage.Text("Keep the package identity ID"),
            GachaPortableIdentityPlanKind.AliasSourceToTarget => AppLanguage.Text("Map the source identity to the destination with an alias"),
            _ => AppLanguage.Text("Identity ID conflict blocks import")
        };
        string target = account.TargetAccountId is null
            ? AppLanguage.Text("Create an account copy")
            : AppLanguage.Format($"Match destination account (existing records: {account.TargetRecordCountAtPlan?.ToString() ?? AppLanguage.Text("Unknown")})");
        return AppLanguage.Format($"· UID {account.NaturalIdentity.Uid} ({identity}) · {mapping} · {target} · ") +
            AppLanguage.Format($"New: {account.AddCount} / Replaced: {account.ReplaceCount} / ") +
            AppLanguage.Format($"Kept: {account.SkipCount} / Conflicts: {account.ConflictCount}");
    }

    private static bool AccountsMatch(
        GachaPortableAccountImportPlan left,
        GachaPortableAccountImportPlan right) =>
        left.SourceAccountReference == right.SourceAccountReference &&
        left.TargetAccountId == right.TargetAccountId &&
        left.NaturalIdentity == right.NaturalIdentity &&
        left.Identity.Kind == right.Identity.Kind &&
        left.AddCount == right.AddCount &&
        left.ReplaceCount == right.ReplaceCount &&
        left.SkipCount == right.SkipCount &&
        left.ConflictCount == right.ConflictCount;

    private static string ShortFingerprint(string fingerprint) =>
        fingerprint.Length <= 12 ? fingerprint : fingerprint[..12] + "…";
}
