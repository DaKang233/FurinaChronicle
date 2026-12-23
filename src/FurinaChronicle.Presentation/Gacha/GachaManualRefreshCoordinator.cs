// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Refreshing;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Gacha;

// The two network steps needed by a manual-URL refresh. The URL itself is passed through and is
// never stored, logged or echoed by the presentation layer.
public interface IGachaManualRefreshGateway
{
    Task<GachaRefreshIdentity> DiscoverIdentityAsync(
        string manualUrl,
        CancellationToken cancellationToken = default, GachaSystem system = GachaSystem.Prayer);

    Task<GachaRefreshResult> RefreshAsync(
        GameAccount targetAccount,
        GachaImportMode mode,
        string manualUrl,
        CancellationToken cancellationToken = default,
        IProgress<GachaRefreshProgress>? progress = null, GachaSystem system = GachaSystem.Prayer);
}

public sealed record GachaManualRefreshPlan(
    Guid ArchiveId,
    string ArchiveName,
    GameAccount TargetAccount,
    GachaImportMode Mode,
    string ConfirmationText);

public sealed record GachaManualRefreshPlanResult(GachaManualRefreshPlan? Plan, string? FailureMessage)
{
    public bool Succeeded => Plan is not null;
}

public sealed record GachaManualRefreshOutcome(
    bool Succeeded,
    GachaRefreshResult? Result,
    string Message);

// Plans a manual-URL refresh against the frozen archive/account selection, re-validates the
// target before the network write path and never touches SToken or web-cache credentials.
public sealed class GachaManualRefreshCoordinator(
    IGachaImportPlanningSource planningSource,
    IGachaManualRefreshGateway gateway)
{
    public static string UrlInputHelp =>
        AppLanguage.Text("The link is only used for this request. It stays out of the interface, storage, logs, and error messages.");

    public async Task<GachaManualRefreshPlanResult> PlanAsync(
        string manualUrl,
        Guid archiveId,
        Guid gameAccountId,
        GachaImportMode mode,
        CancellationToken cancellationToken = default)
    {
        if (mode is not (GachaImportMode.Incremental or GachaImportMode.Full))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        if (ValidateUrl(manualUrl) is string urlError)
        {
            return new(null, urlError);
        }

        if (archiveId == Guid.Empty || gameAccountId == Guid.Empty)
        {
            return new(null, AppLanguage.Text("Select an archive and account to refresh."));
        }

        IReadOnlyList<PlayerArchive> archives;
        IReadOnlyList<GameAccount> accounts;
        try
        {
            archives = await planningSource.GetArchivesAsync(cancellationToken).ConfigureAwait(false);
            PlayerArchive? archive = archives.FirstOrDefault(item => item.Id == archiveId);
            if (archive is null)
            {
                return new(null, AppLanguage.Text("The target archive no longer exists. Select one again."));
            }

            accounts = await planningSource.GetAccountsAsync(archiveId, cancellationToken)
                .ConfigureAwait(false);
            GameAccount? account = accounts.FirstOrDefault(item => item.Id == gameAccountId);
            if (account is null)
            {
                return new(null, AppLanguage.Text("The target account no longer exists. Select an archive and account again."));
            }

            string modeLabel = mode == GachaImportMode.Full
                ? AppLanguage.Text("Full import (overwrite matching records)")
                : AppLanguage.Text("Add only");
            string text =
                AppLanguage.Format($"Target: {archive.Name} · {AccountLabel(account)}") + Environment.NewLine +
                AppLanguage.Format($"Mode: {modeLabel}") + Environment.NewLine +
                (mode == GachaImportMode.Full
                    ? AppLanguage.Text("Only matching records from the source are updated. Revisions and local records absent from the source are kept.")
                    : AppLanguage.Text("Add-only mode retains existing records, including records absent from the source.")) +
                Environment.NewLine +
                AppLanguage.Text("Scope: character, weapon, chronicled, beginner, and standard banners. Changes commit together.") +
                Environment.NewLine +
                AppLanguage.Text("Security: ") + UrlInputHelp + Environment.NewLine +
                AppLanguage.Text("Previously deleted records are skipped. The current view reloads after a successful refresh.");
            return new(
                new GachaManualRefreshPlan(archive.Id, archive.Name, account, mode, text),
                null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return new(null, AppLanguage.Text("Couldn't read the archive and account. Try refreshing again later."));
        }
    }

    public async Task<GachaManualRefreshOutcome> ExecuteAsync(
        GachaManualRefreshPlan plan,
        string manualUrl,
        CancellationToken cancellationToken = default,
        IProgress<GachaRefreshProgress>? progress = null, GachaSystem system = GachaSystem.Prayer)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (ValidateUrl(manualUrl) is string urlError)
        {
            return new(false, null, urlError);
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            IReadOnlyList<PlayerArchive> archives =
                await planningSource.GetArchivesAsync(cancellationToken).ConfigureAwait(false);
            PlayerArchive? archive = archives.FirstOrDefault(item => item.Id == plan.ArchiveId);
            IReadOnlyList<GameAccount> accounts = archive is null
                ? []
                : await planningSource.GetAccountsAsync(plan.ArchiveId, cancellationToken)
                    .ConfigureAwait(false);
            GameAccount? account = accounts.FirstOrDefault(item => item.Id == plan.TargetAccount.Id);
            if (archive is null || account is null ||
                account.PlayerArchiveId != plan.ArchiveId ||
                !string.Equals(account.Uid, plan.TargetAccount.Uid, StringComparison.Ordinal))
            {
                return new(
                    false,
                    null,
                    AppLanguage.Text("The target account or archive changed after preview. Select the target again and retry. No records were saved."));
            }

            GachaRefreshIdentity identity = await gateway.DiscoverIdentityAsync(
                manualUrl,
                cancellationToken, system).ConfigureAwait(false);
            if (!string.Equals(identity.Uid, account.Uid, StringComparison.Ordinal))
            {
                return new(
                    false,
                    null,
                    AppLanguage.Format($"The link returned UID {identity.Uid}, but the selected account has UID {account.Uid}. ") +
                    AppLanguage.Text("No records were saved. Verify that the link belongs to this account."));
            }

            GachaRefreshResult result = await gateway.RefreshAsync(
                account,
                plan.Mode,
                manualUrl,
                cancellationToken, progress, system).ConfigureAwait(false);
            string message =
                AppLanguage.Format($"Refresh completed: fetched {result.FetchedCount}, added {result.InsertedCount}, corrected {result.UpdatedCount}, kept {result.DuplicateCount} duplicates, skipped {result.SuppressedCount} previously deleted records, and requested {result.PageCount} pages.");
            return new(true, result, message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new(false, null, DescribeFailure(exception));
        }
    }

    public static string? ValidateUrl(string? manualUrl)
    {
        if (string.IsNullOrWhiteSpace(manualUrl))
        {
            return AppLanguage.Text("Enter the complete gacha link. No records were saved.");
        }

        try
        {
            GachaRefreshUrl.Parse(manualUrl);
            return null;
        }
        catch (FormatException exception)
        {
            return exception.Message switch
            {
                var message when message.Contains("HTTPS", StringComparison.Ordinal) =>
                    AppLanguage.Text("A complete gacha link must begin with https://. No records were saved."),
                var message when message.Contains("host", StringComparison.Ordinal) =>
                    AppLanguage.Text("Unsupported host. Use a gacha history link from miHoYo or HoYoverse. No records were saved."),
                var message when message.Contains("authkey", StringComparison.Ordinal) =>
                    AppLanguage.Text("The gacha link is missing its authkey parameter. No records were saved."),
                _ => AppLanguage.Text("Invalid gacha link. No records were saved.")
            };
        }
    }

    private static string DescribeFailure(Exception exception) => exception switch
    {
        HttpRequestException =>
            AppLanguage.Text("Couldn't reach the gacha API. Check the connection and whether the link expired. No records were saved."),
        TaskCanceledException =>
            AppLanguage.Text("The gacha API request timed out. Check the connection and try again."),
        InvalidDataException =>
            AppLanguage.Text("The response format is unrecognized. Use a Genshin Impact gacha history link."),
        _ => AppLanguage.Text("The link refresh did not complete. Try again.")
    };

    private static string AccountLabel(GameAccount account) =>
        Management.ManagementTexts.AccountLabel(account);
}
