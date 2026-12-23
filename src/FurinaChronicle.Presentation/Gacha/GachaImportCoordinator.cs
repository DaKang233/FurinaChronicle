// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Importing;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Gacha;

// Plans a UIGF file import without materializing its records for the UI, then commits through
// the production use case only after re-validating the frozen target. Expected failures never
// reach a write: the flow returns a message and keeps the existing database untouched.
public sealed class GachaImportCoordinator(
    IGachaImportReader reader,
    IGachaUigfImporter importer,
    IGachaImportPlanningSource planningSource)
{
    private static readonly HashSet<string> SupportedVersions =
        new(StringComparer.Ordinal)
        {
            "v2.2", "v2.3", "v2.4", "v3.0", "v4.0", "v4.1", "v4.2"
        };

    public async Task<GachaImportSourceReadResult> ReadSourceAsync(
        GachaImportSource source,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();

        string version;
        try
        {
            await using Stream headerStream = await OpenAsync(source, cancellationToken).ConfigureAwait(false);
            version = await DetectVersionAsync(headerStream, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (GachaImportSourceException exception)
        {
            return new(null, exception.Message);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(null, AppLanguage.Text("Could not read the file. Check that the file is accessible and try again. No data was written."));
        }
        catch (Exception)
        {
            return new(null, AppLanguage.Text("Could not read the file. No data was written."));
        }

        GachaReadResult readResult;
        try
        {
            await using Stream stream = await OpenAsync(source, cancellationToken).ConfigureAwait(false);
            readResult = await reader.ReadAsync(stream, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (GachaImportFormatException exception)
        {
            return new(null, GachaImportText.DescribeReaderFailure(exception.Message, version));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(null, AppLanguage.Text("Could not read the file. Check that the file is accessible and try again. No data was written."));
        }
        catch (Exception)
        {
            return new(null, AppLanguage.Text("UIGF validation failed. Check the file version and contents. No data was written."));
        }

        return new(BuildSummary(source, version, readResult), null);
    }

    public async Task<GachaImportPlanResult> PlanAsync(
        GachaImportSourceSummary source,
        GachaImportTargetRequest target,
        GachaImportMode mode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (mode is not (GachaImportMode.Incremental or GachaImportMode.Full))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<PlayerArchive> archives;
        try
        {
            archives = await planningSource.GetArchivesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return FailedPlan(AppLanguage.Text("Could not load local archives. Try again."));
        }

        PlayerArchive? archive = archives.FirstOrDefault(item => item.Id == target.ArchiveId);
        if (archive is null)
        {
            return FailedPlan(AppLanguage.Text("The destination archive no longer exists. Choose a different archive. No data was written."));
        }

        IReadOnlyList<GameAccount> accounts;
        try
        {
            accounts = await planningSource.GetAccountsAsync(archive.Id, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return FailedPlan(AppLanguage.Text("Could not load account copies in the destination archive. Try again."));
        }

        if (target.ExpectedNewRole is { } expected &&
            (target.Scope != GachaImportTargetScope.ArchiveAccounts || target.GameAccountId is not null ||
             source.Accounts is not [var single] ||
             !GenshinGameRoleIdentity.TryCreate(single.Uid, single.Region, out var actual) ||
             actual != expected || accounts.Any(account => account.Uid == expected.Uid)))
            return FailedPlan(AppLanguage.Text("The source or destination character changed. Start the import again."));

        return target.Scope == GachaImportTargetScope.CurrentAccount
            ? PlanCurrentAccount(source, target, mode, archive, accounts)
            : PlanArchiveAccounts(source, target, mode, archive, accounts);
    }

    public async Task<GachaImportExecution> ExecuteAsync(
        GachaImportPlan plan,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.CanExecute)
        {
            return new(GachaImportExecutionStatus.Rejected, null,
                plan.BlockMessage ?? AppLanguage.Text("The import preview cannot be applied. No data was written."));
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Re-plan from the captured target. Any target or account-copy change invalidates the
        // preview and prevents the commit, even if the page's selection changed meanwhile.
        GachaImportPlanResult revalidated = await PlanAsync(
            plan.Source,
            plan.Request,
            plan.Mode,
            cancellationToken).ConfigureAwait(false);
        if (!revalidated.Succeeded || revalidated.Plan is null)
        {
            return new(GachaImportExecutionStatus.Rejected, null,
                AppLanguage.Text("Destination validation failed. Choose the destination again and create a new preview. No data was written.") +
                (revalidated.FailureMessage is null ? "" : $"\n{revalidated.FailureMessage}"));
        }

        GachaImportPlan current = revalidated.Plan;
        if (current.Target.Scope != plan.Target.Scope ||
            current.Target.ArchiveId != plan.Target.ArchiveId ||
            current.Target.GameAccountId != plan.Target.GameAccountId ||
            !string.Equals(current.Target.Uid, plan.Target.Uid, StringComparison.Ordinal))
        {
            return new(GachaImportExecutionStatus.Rejected, null,
                AppLanguage.Text("The destination scope changed. Choose the destination again and create a new preview. No data was written."));
        }

        if (!current.CanExecute)
        {
            return new(GachaImportExecutionStatus.Rejected, null,
                current.BlockMessage ?? AppLanguage.Text("Destination validation failed. No data was written."));
        }

        try
        {
            await using Stream stream = await OpenAsync(plan.Source.Source, cancellationToken).ConfigureAwait(false);
            GachaImportResult result = await importer.ExecuteAsync(
                stream,
                plan.Request,
                plan.Mode,
                cancellationToken).ConfigureAwait(false);
            return new(GachaImportExecutionStatus.Succeeded, result, GachaImportText.BuildSavedFacts(plan, result));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (GachaImportFormatException exception)
        {
            return new(GachaImportExecutionStatus.Failed, null,
                GachaImportText.DescribeImportFailure(exception.Message));
        }
        catch (KeyNotFoundException)
        {
            return new(GachaImportExecutionStatus.Rejected, null,
                AppLanguage.Text("The destination account or archive no longer exists. Choose the destination again and create a new preview."));
        }
        catch (InvalidOperationException)
        {
            return new(GachaImportExecutionStatus.Rejected, null,
                AppLanguage.Text("The destination account or archive changed. Choose the destination again and create a new preview."));
        }
        catch (IOException exception) when (exception.Message.Contains("history cleanup", StringComparison.OrdinalIgnoreCase))
        {
            return new(GachaImportExecutionStatus.Failed, null,
                AppLanguage.Text("Import requires approval to remove older undo history. This entry point does not offer that approval. No data was written."));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(GachaImportExecutionStatus.Failed, null,
                AppLanguage.Text("Could not read the selected file or destination database. No data was written. Try again."));
        }
        catch (Exception)
        {
            return new(GachaImportExecutionStatus.Failed, null,
                AppLanguage.Text("Import did not complete. Reload the records before trying again."));
        }
    }

    private static GachaImportPlanResult PlanCurrentAccount(
        GachaImportSourceSummary source,
        GachaImportTargetRequest target,
        GachaImportMode mode,
        PlayerArchive archive,
        IReadOnlyList<GameAccount> accounts)
    {
        if (target.GameAccountId is not Guid accountId || accountId == Guid.Empty)
        {
            return FailedPlan(AppLanguage.Text("Choose the destination account before importing."));
        }

        GameAccount? account = accounts.FirstOrDefault(item => item.Id == accountId);
        if (account is null)
        {
            return FailedPlan(AppLanguage.Text("The destination account no longer exists. Select an archive and account again."));
        }

        if (account.PlayerArchiveId != archive.Id)
        {
            return FailedPlan(AppLanguage.Text("The destination account belongs to another archive. Select an archive and account that match."));
        }

        GachaImportSourceAccountSummary? match = source.Accounts.FirstOrDefault(
            item => string.Equals(item.Uid, account.Uid, StringComparison.Ordinal));

        string? block = null;
        if (match is null)
        {
            string fileUids = source.Accounts.Count == 0
                ? AppLanguage.Text("the file has no account records")
                : AppLanguage.Format($"the file contains UID {string.Join(", ", source.Accounts.Select(item => item.Uid))}");
            block = AppLanguage.Format($"The file has no records for destination UID {account.Uid} ({fileUids}). No data was written. ") +
                AppLanguage.Text("Choose a UIGF file for this account or import to all accounts in this archive.");
        }
        else if (match.ErrorCount > 0)
        {
            block = AppLanguage.Format($"The file has {match.ErrorCount} parse errors for account UID {account.Uid}. ") +
                AppLanguage.Text("Import for this account was blocked. No data was written.");
        }
        else if (match.ParsedRecordCount == 0)
        {
            block = AppLanguage.Format($"The file has no importable records for UID {account.Uid}. No data was written.");
        }
        else if (match.Region == GameServerRegion.Unknown)
        {
            block = AppLanguage.Format($"Could not infer a server for UID {account.Uid}. Import for this account was blocked. No data was written.");
        }
        else if (!MatchesTargetIdentity(account, match))
        {
            block = AppLanguage.Format($"The file's UID does not match the destination identity. File UID {match.Uid}") +
                AppLanguage.Format($" ({GachaImportText.RegionLabel(match.Region)}), ") +
                AppLanguage.Format($"destination UID {account.Uid} ({GachaImportText.RegionLabel(account.ServerRegion)}). ") +
                AppLanguage.Text("No data was written.");
        }

        var previews = source.Accounts.Select(item =>
        {
            bool isTarget = string.Equals(item.Uid, account.Uid, StringComparison.Ordinal);
            return new GachaImportSourceAccountPreview(
                item.Uid,
                item.Region,
                item.ParsedRecordCount,
                item.ErrorCount)
            {
                ExistingAccount = isTarget,
                ExistingAccountLabel = isTarget ? AccountIdentity(account) : null,
                MatchesTarget = isTarget,
                Ignored = !isTarget
            };
        }).ToArray();

        var plan = new GachaImportPlan
        {
            Source = source,
            Request = target,
            Target = new(
                GachaImportTargetScope.CurrentAccount,
                archive.Id,
                archive.Name,
                account.Id,
                account.DisplayName,
                account.Uid,
                account.ServerRegion),
            Mode = mode,
            Accounts = previews,
            ImportableRecordCount = match?.ParsedRecordCount ?? 0,
            IgnoredRecordCount = previews.Where(item => item.Ignored).Sum(item => item.ParsedRecordCount),
            BlockMessage = block
        };
        return new(plan, null);
    }

    private static GachaImportPlanResult PlanArchiveAccounts(
        GachaImportSourceSummary source,
        GachaImportTargetRequest target,
        GachaImportMode mode,
        PlayerArchive archive,
        IReadOnlyList<GameAccount> accounts)
    {
        if (source.ParsedRecordCount == 0)
        {
            string message = source.ErrorCount > 0
                ? AppLanguage.Format($"No records could be parsed. Parse errors: {source.ErrorCount}. No data was written.")
                : AppLanguage.Text("The file has no importable records. No data was written.");
            return FailedPlan(message);
        }

        var previews = new List<GachaImportSourceAccountPreview>(source.Accounts.Count);
        foreach (GachaImportSourceAccountSummary item in source.Accounts)
        {
            bool regionKnown = item.Region != GameServerRegion.Unknown;
            bool skipped = item.ErrorCount > 0 || !regionKnown;
            GameAccount? existing = null;
            if (!skipped && GenshinGameRoleIdentity.TryCreate(item.Uid, item.Region, out GameRoleNaturalIdentity? identity))
            {
                existing = accounts.FirstOrDefault(
                    account => account.RoleIdentity?.NaturalIdentity == identity);
            }
            else if (!skipped)
            {
                // The production service rejects a UID whose region cannot be resolved; never
                // promise a copy that the service cannot create.
                skipped = true;
            }

            previews.Add(new(item.Uid, item.Region, item.ParsedRecordCount, item.ErrorCount)
            {
                ExistingAccount = existing is not null,
                ExistingAccountLabel = existing is null ? null : AccountIdentity(existing),
                WillCreateAccount = !skipped && existing is null,
                Skipped = skipped
            });
        }

        GachaImportSourceAccountPreview[] accountPreviews = previews.ToArray();
        int importable = accountPreviews.Where(item => !item.Skipped).Sum(item => item.ParsedRecordCount);
        int skippedRecords = accountPreviews.Where(item => item.Skipped).Sum(item => item.ParsedRecordCount);
        if (importable == 0)
        {
            return FailedPlan(source.ErrorCount > 0
                ? AppLanguage.Format($"No records could be imported. Parse errors or unknown servers: {source.ErrorCount}. No data was written.")
                : AppLanguage.Text("The file has no importable records. No data was written."));
        }

        var plan = new GachaImportPlan
        {
            Source = source,
            Request = target,
            Target = new(GachaImportTargetScope.ArchiveAccounts, archive.Id, archive.Name, null, null, null, null),
            Mode = mode,
            Accounts = accountPreviews,
            ImportableRecordCount = importable,
            IgnoredRecordCount = 0,
            SkippedRecordCount = skippedRecords
        };
        return new(plan, null);
    }

    private static bool MatchesTargetIdentity(GameAccount account, GachaImportSourceAccountSummary sourceAccount)
    {
        GameRoleNaturalIdentity? targetIdentity = account.RoleIdentity?.NaturalIdentity;
        if (targetIdentity is null &&
            !GenshinGameRoleIdentity.TryCreate(account.Uid, account.ServerRegion, out targetIdentity))
        {
            return false;
        }

        if (!GenshinGameRoleIdentity.TryCreate(sourceAccount.Uid, sourceAccount.Region, out GameRoleNaturalIdentity? fileIdentity))
        {
            return false;
        }

        return targetIdentity == fileIdentity;
    }

    private static string AccountIdentity(GameAccount account) =>
        Management.ManagementTexts.AccountLabel(account);

    private static GachaImportPlanResult FailedPlan(string message) => new(null, message);

    private static Task<Stream> OpenAsync(GachaImportSource source, CancellationToken cancellationToken) =>
        source.OpenReadAsync(cancellationToken);

    private static async Task<string> DetectVersionAsync(Stream stream, CancellationToken cancellationToken)
    {
        JsonDocument document;
        try
        {
            document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            throw new GachaImportSourceException(
                AppLanguage.Text("The file is invalid JSON. Select a UIGF JSON file. No data was written."));
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new GachaImportSourceException(
                    AppLanguage.Text("The JSON root is not an object. Select a UIGF file. No data was written."));
            }

            if (!root.TryGetProperty("info", out JsonElement info) ||
                info.ValueKind != JsonValueKind.Object)
            {
                throw new GachaImportSourceException(
                    AppLanguage.Text("The JSON file is missing the required UIGF info object. No data was written."));
            }

            string? version = ReadVersion(info, "uigf_version") ?? ReadVersion(info, "version");
            if (version is null && info.TryGetProperty("srgf_version", out _))
            {
                throw new GachaImportSourceException(
                    AppLanguage.Text("This SRGF file is for Honkai: Star Rail. Select a Genshin Impact UIGF file. No data was written."));
            }

            if (version is null)
            {
                throw new GachaImportSourceException(
                    AppLanguage.Text("Unknown UIGF version. Select UIGF v2.2, v2.3, v2.4, v3.0, v4.0, v4.1, or v4.2. No data was written."));
            }

            if (!SupportedVersions.Contains(version))
            {
                throw new GachaImportSourceException(
                    AppLanguage.Format($"Unsupported UIGF version {version}. Supported versions are v2.2, v2.3, v2.4, v3.0, v4.0, v4.1, and v4.2. No data was written."));
            }

            return version;
        }
    }

    private static string? ReadVersion(JsonElement info, string name)
    {
        if (!info.TryGetProperty(name, out JsonElement value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => string.IsNullOrWhiteSpace(value.GetString())
                ? null
                : value.GetString()!.Trim(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
    }

    private static GachaImportSourceSummary BuildSummary(
        GachaImportSource source,
        string version,
        GachaReadResult readResult)
    {
        var parsedByUid = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (GachaSourceAccount account in readResult.Accounts)
        {
            parsedByUid[account.Uid] = parsedByUid.GetValueOrDefault(account.Uid) + account.Records.Count;
        }

        var errorsByUid = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (GachaReadError error in readResult.Errors)
        {
            if (!string.IsNullOrWhiteSpace(error.Uid))
            {
                errorsByUid[error.Uid!] = errorsByUid.GetValueOrDefault(error.Uid!) + 1;
            }
        }

        GachaImportSourceAccountSummary[] accounts = parsedByUid.Keys
            .Union(errorsByUid.Keys, StringComparer.Ordinal)
            .OrderBy(uid => uid, StringComparer.Ordinal)
            .Select(uid => new GachaImportSourceAccountSummary(
                uid,
                parsedByUid.GetValueOrDefault(uid),
                errorsByUid.GetValueOrDefault(uid))
            {
                Region = GameServerRegionResolver.Resolve(uid)
            })
            .ToArray();

        return new GachaImportSourceSummary
        {
            Source = source,
            FormatVersion = version,
            TotalRecordCount = readResult.TotalRecordCount,
            Accounts = accounts,
            ErrorCount = readResult.Errors.Count
        };
    }

    private sealed class GachaImportSourceException(string message) : Exception(message);
}

// Chinese user-facing wording for planning, confirmation and result surfaces. Keeping it here
// means both hosts render identical semantics and tests can assert on it without a UI.
internal static class GachaImportText
{
    public static string RegionLabel(GameServerRegion region) => region switch
    {
        GameServerRegion.ChinaOfficial => AppLanguage.Text("Official mainland China server"),
        GameServerRegion.ChinaBilibili => AppLanguage.Text("Bilibili server"),
        GameServerRegion.America => AppLanguage.Text("America"),
        GameServerRegion.Europe => AppLanguage.Text("Europe"),
        GameServerRegion.Asia => AppLanguage.Text("Asia"),
        GameServerRegion.TaiwanHongKongMacao => AppLanguage.Text("TW, HK, MO"),
        _ => AppLanguage.Text("Unknown server")
    };

    public static string FormatLabel(string version)
    {
        string normalized = version.Trim();
        return normalized switch
        {
            "v4.2" => "UIGF 4.2",
            "v4.0" or "v4.1" => AppLanguage.Format($"UIGF {normalized.TrimStart('v')} (backward-compatible import)"),
            "v2.2" or "v2.3" or "v2.4" or "v3.0" =>
                AppLanguage.Format($"UIGF {normalized.TrimStart('v')} (backward-compatible import)"),
            _ => $"UIGF {normalized}"
        };
    }

    public static string BuildConfirmationText(GachaImportPlan plan)
    {
        var lines = new List<string>
        {
            AppLanguage.Format($"File: {plan.Source.FileName}"),
            AppLanguage.Format($"Format: {plan.Source.FormatLabel} (source version {plan.Source.FormatVersion})"),
            AppLanguage.Format($"Destination: {plan.Target.ScopeLabel} · {plan.Target.ArchiveName}")
        };

        if (plan.Target.AccountIdentity is string identity)
        {
            lines.Add(AppLanguage.Format($"Account: {identity}"));
        }

        lines.Add(AppLanguage.Format($"Mode: {plan.ModeOption.Label}"));
        lines.Add(AppLanguage.Format($"Mode details: {plan.ModeOption.Description}"));
        lines.Add(AppLanguage.Format($"Source records: {plan.Source.TotalRecordCount}. Ready to import: {plan.ImportableRecordCount}."));

        if (plan.IgnoredRecordCount > 0)
        {
            lines.Add(AppLanguage.Format($"Skipping {plan.IgnoredRecordCount} records for other UIDs because only the selected account is in scope."));
        }

        if (plan.SkippedRecordCount > 0)
        {
            lines.Add(AppLanguage.Format($"Skipping {plan.SkippedRecordCount} source records because of parse errors or unknown servers."));
        }

        if (plan.Source.ErrorCount > 0)
        {
            lines.Add(AppLanguage.Format($"Parse errors in the file: {plan.Source.ErrorCount}. The final import reports the number of invalid records."));
        }

        lines.Add(AppLanguage.Text("Source accounts"));
        foreach (GachaImportSourceAccountPreview account in plan.Accounts)
        {
            lines.Add(DescribeSourceAccount(account));
        }

        lines.Add(plan.Mode == GachaImportMode.Full
            ? AppLanguage.Text("Replace matching records from the source and keep their revisions. Keep local records absent from the source.")
            : AppLanguage.Text("Add only keeps existing records and records absent from the source."));
        lines.Add(AppLanguage.Text("The import result reports new, duplicate, and replaced records. Item metadata is resolved at import."));
        lines.Add(AppLanguage.Text("Import uses an atomic change set and keeps revisions. View eligible undo actions in Operation History."));
        return string.Join(Environment.NewLine, lines);
    }

    public static string BuildSavedFacts(GachaImportPlan plan, GachaImportResult result)
    {
        string target = plan.Target.AccountIdentity is string identity
            ? $"{plan.Target.ArchiveName} · {identity}"
            : AppLanguage.Format($"{plan.Target.ArchiveName} (all accounts)");
        return AppLanguage.Text("Import result") + Environment.NewLine +
            AppLanguage.Format($"File: {plan.Source.FileName} · {plan.Source.FormatLabel}") + Environment.NewLine +
            AppLanguage.Format($"Destination: {plan.Target.ScopeLabel} · {target}") + Environment.NewLine +
            AppLanguage.Format($"Mode: {plan.ModeOption.Label}") + Environment.NewLine +
            AppLanguage.Format($"Total: {result.TotalCount} · New: {result.ImportedCount} · ") +
            AppLanguage.Format($"Duplicate: {result.DuplicateCount} · Invalid: {result.InvalidCount} · ") +
            AppLanguage.Format($"Skipped: {result.IgnoredCount} · New accounts: {result.CreatedAccountCount} · ") +
            AppLanguage.Format($"Revisions: {result.UpdatedCount}");
    }

    public static string DescribeReaderFailure(string message, string version)
    {
        if (message.Contains("not valid UIGF JSON", StringComparison.Ordinal))
        {
            return AppLanguage.Format($"The JSON structure is invalid for {FormatLabel(version)}. No data was written.");
        }

        if (message.Contains("Unsupported UIGF version", StringComparison.Ordinal) ||
            message.Contains("Only UIGF", StringComparison.Ordinal))
        {
            return AppLanguage.Format($"Unsupported UIGF version {version}. Supported versions are v2.2, v2.3, v2.4, v3.0, v4.0, v4.1, and v4.2. No data was written.");
        }

        if (message.Contains("missing info", StringComparison.Ordinal) ||
            message.Contains("export_timestamp", StringComparison.Ordinal) ||
            message.Contains("exporter details", StringComparison.Ordinal))
        {
            return AppLanguage.Text("The UIGF file is missing required info fields, such as export_timestamp or export_app. No data was written.");
        }

        if (message.Contains("SRGF", StringComparison.Ordinal))
        {
            return AppLanguage.Text("This SRGF file is for Honkai: Star Rail. Select a Genshin Impact UIGF file. No data was written.");
        }

        if (message.Contains("list", StringComparison.OrdinalIgnoreCase))
        {
            return AppLanguage.Text("The UIGF file is missing a required record list or account structure. No data was written.");
        }

        return AppLanguage.Text("UIGF validation failed. Check the file version and contents. No data was written.");
    }

    public static string DescribeImportFailure(string message)
    {
        if (message.Contains("irreversibly deleted", StringComparison.OrdinalIgnoreCase))
        {
            return AppLanguage.Text("The file includes records you permanently deleted. Restoring them requires separate confirmation. No data was written.");
        }

        if (message.Contains("conflicts with existing", StringComparison.OrdinalIgnoreCase))
        {
            return AppLanguage.Text("Records in the file conflict with local records. Reload the records and try again. No data was written.");
        }

        const string marker = "Cannot import UID ";
        int start = message.IndexOf(marker, StringComparison.Ordinal);
        if (start >= 0)
        {
            int uidStart = start + marker.Length;
            int uidEnd = message.IndexOf(':', uidStart);
            string uid = uidEnd > uidStart
                ? message[uidStart..uidEnd].Trim()
                : message[uidStart..].Split('.')[0].Trim();
            string reason = message.Contains("same resolved natural identity", StringComparison.Ordinal)
                ? AppLanguage.Text("the UID does not match the destination identity")
                : message.Contains("metadata that cannot be completed", StringComparison.Ordinal)
                    ? AppLanguage.Text("the item name, type, or rarity is missing and could not be looked up")
                    : message.Contains("server region cannot be inferred", StringComparison.Ordinal)
                        ? AppLanguage.Text("the UID does not identify a server")
                        : AppLanguage.Text("the record is invalid or the account identity does not match");
            return AppLanguage.Format($"Could not import records for UID {uid} because {reason}. No data was written.");
        }

        return AppLanguage.Text("File validation failed. Check the file version and contents. No data was written.");
    }

    private static string DescribeSourceAccount(GachaImportSourceAccountPreview account)
    {
        string region = RegionLabel(account.Region);
        string status;
        if (account.Ignored)
        {
            status = AppLanguage.Format($"Skipping {account.ParsedRecordCount} records for accounts outside the selection");
        }
        else if (account.Skipped)
        {
            status = account.ErrorCount > 0
                ? AppLanguage.Format($"Skipping {account.ParsedRecordCount} records because this account has {account.ErrorCount} parse errors")
                : AppLanguage.Format($"Skipping {account.ParsedRecordCount} records because the server is unknown");
        }
        else
        {
            status = AppLanguage.Format($"Ready to import: {account.ParsedRecordCount}");
            if (account.MatchesTarget)
            {
                status += AppLanguage.Text(" (matches the destination identity)");
            }
            else if (account.WillCreateAccount)
            {
                status += AppLanguage.Text(" (the import will create an account copy)");
            }
            else if (account.ExistingAccount && account.ExistingAccountLabel is string label)
            {
                status += AppLanguage.Format($" (matches existing copy {label})");
            }
        }

        if (account.ErrorCount > 0 && !account.Ignored && !account.Skipped)
        {
            status += AppLanguage.Format($" · Parse errors: {account.ErrorCount}");
        }

        return AppLanguage.Format($"· UID {account.Uid} ({region}): {status}");
    }
}
