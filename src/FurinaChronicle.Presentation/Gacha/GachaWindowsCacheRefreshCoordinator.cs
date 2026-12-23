// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Refreshing;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Gacha;

// Windows web-cache refresh seam. The provider discovers a temporary gacha URL from the local
// game cache; the URL is never surfaced by the presentation layer or written anywhere.
public interface IGachaWindowsCacheRefreshGateway
{
    bool IsSupported { get; }

    Task<GachaRefreshIdentity> DiscoverIdentityAsync(
        string gameInstallationPath,
        GameServerRegion regionHint,
        CancellationToken cancellationToken = default, GachaSystem system = GachaSystem.Prayer);

    Task<GachaRefreshResult> RefreshAsync(
        GameAccount targetAccount,
        GachaImportMode mode,
        string gameInstallationPath,
        CancellationToken cancellationToken = default,
        IProgress<GachaRefreshProgress>? progress = null, GachaSystem system = GachaSystem.Prayer);
}

public sealed record GachaWindowsCacheRefreshPlan(
    Guid ArchiveId,
    string ArchiveName,
    GameAccount TargetAccount,
    GachaImportMode Mode,
    string GameInstallationPath,
    string ConfirmationText);

public sealed record GachaWindowsCacheRefreshPlanResult(
    GachaWindowsCacheRefreshPlan? Plan,
    string? FailureMessage)
{
    public bool Succeeded => Plan is not null;
}

public sealed record GachaWindowsCacheRefreshOutcome(
    bool Succeeded,
    GachaRefreshResult? Result,
    string Message);

// Plans and performs a Windows web-cache refresh against the frozen archive/account target and
// the shared full-import mode. Missing cache, missing URL, invalid URL and stale targets are all
// rejected before any persistence happens.
public sealed class GachaWindowsCacheRefreshCoordinator(
    IGachaImportPlanningSource planningSource,
    IGachaWindowsCacheRefreshGateway gateway)
{
    public async Task<GachaWindowsCacheRefreshPlanResult> PlanAsync(
        string? gameInstallationPath,
        Guid archiveId,
        Guid gameAccountId,
        GachaImportMode mode,
        CancellationToken cancellationToken = default)
    {
        if (mode is not (GachaImportMode.Incremental or GachaImportMode.Full))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        if (!gateway.IsSupported)
        {
            return new(null, AppLanguage.Text("Web-cache refresh is available on Windows."));
        }

        if (string.IsNullOrWhiteSpace(gameInstallationPath))
        {
            return new(null, AppLanguage.Text("Select the Genshin Impact installation folder."));
        }

        if (archiveId == Guid.Empty || gameAccountId == Guid.Empty)
        {
            return new(null, AppLanguage.Text("Select an archive and account to refresh."));
        }

        try
        {
            IReadOnlyList<PlayerArchive> archives =
                await planningSource.GetArchivesAsync(cancellationToken).ConfigureAwait(false);
            PlayerArchive? archive = archives.FirstOrDefault(item => item.Id == archiveId);
            if (archive is null)
            {
                return new(null, AppLanguage.Text("The target archive no longer exists. Select one again."));
            }

            IReadOnlyList<GameAccount> accounts = await planningSource
                .GetAccountsAsync(archiveId, cancellationToken)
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
                AppLanguage.Format($"Source: local Windows game web cache") + Environment.NewLine +
                AppLanguage.Format($"Target: {archive.Name} · {AccountLabel(account)}") + Environment.NewLine +
                AppLanguage.Format($"Mode: {modeLabel}") + Environment.NewLine +
                (mode == GachaImportMode.Full
                    ? AppLanguage.Text("Only matching records from the source are updated. Revisions and local records absent from the source are kept.")
                    : AppLanguage.Text("Add-only mode retains existing records, including records absent from the source.")) +
                Environment.NewLine +
                AppLanguage.Text("This uses a temporary gacha link from the local game cache. The link stays out of the interface, storage, and logs.") +
                Environment.NewLine +
                AppLanguage.Text("The refresh contacts the gacha API, skips previously deleted records, and reloads the current view on success.");
            return new(
                new GachaWindowsCacheRefreshPlan(
                    archive.Id,
                    archive.Name,
                    account,
                    mode,
                    gameInstallationPath.Trim(),
                    text),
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

    public async Task<GachaWindowsCacheRefreshOutcome> ExecuteAsync(
        GachaWindowsCacheRefreshPlan plan,
        CancellationToken cancellationToken = default,
        IProgress<GachaRefreshProgress>? progress = null, GachaSystem system = GachaSystem.Prayer)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (string.IsNullOrWhiteSpace(plan.GameInstallationPath))
        {
            return new(false, null, AppLanguage.Text("Select the Genshin Impact installation folder."));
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
            GameAccount? account = accounts.FirstOrDefault(
                item => item.Id == plan.TargetAccount.Id);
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
                plan.GameInstallationPath,
                account.ServerRegion,
                cancellationToken, system).ConfigureAwait(false);
            if (!string.Equals(identity.Uid, account.Uid, StringComparison.Ordinal))
            {
                return new(
                    false,
                    null,
                    AppLanguage.Format($"The cache returned UID {identity.Uid}, but the selected account has UID {account.Uid}.") +
                    AppLanguage.Text("No records were saved. Verify that the game account matches the selected archive account."));
            }

            GachaRefreshResult result = await gateway.RefreshAsync(
                account,
                plan.Mode,
                plan.GameInstallationPath,
                cancellationToken, progress, system).ConfigureAwait(false);
            string message =
                AppLanguage.Format($"Web-cache refresh completed: fetched {result.FetchedCount}, added {result.InsertedCount}, corrected {result.UpdatedCount}, kept {result.DuplicateCount} duplicates, skipped {result.SuppressedCount} previously deleted records, and requested {result.PageCount} pages.");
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

    private static string DescribeFailure(Exception exception) => exception switch
    {
        PlatformNotSupportedException =>
            AppLanguage.Text("Web-cache refresh is available on Windows."),
        FileNotFoundException or DirectoryNotFoundException =>
            AppLanguage.Text("The Genshin Impact web cache (data_2) was not found. Select the installation folder containing YuanShen_Data or GenshinImpact_Data, or open gacha history in the game and retry. No records were saved."),
        GachaCacheLinkNotFoundException =>
            AppLanguage.Text("No usable gacha link is in the web cache. Open gacha history in the game and retry. No records were saved."),
        InvalidDataException =>
            AppLanguage.Text("The gacha response failed validation. Verify the role and server or try again later. No records were saved."),
        FormatException =>
            AppLanguage.Text("The cached gacha link is invalid or missing its authkey. Reopen gacha history in the game and retry."),
        UnauthorizedAccessException or IOException =>
            AppLanguage.Text("Couldn't read the game web cache. Close the game or verify access to the cache and retry."),
        _ => AppLanguage.Text("The web-cache refresh did not complete. Try again.")
    };

    private static string AccountLabel(GameAccount account) =>
        Management.ManagementTexts.AccountLabel(account);
}
