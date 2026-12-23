// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Refreshing;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Management;

public sealed record GachaSTokenRefreshPlan(
    Guid PassportAccountId,
    GameAccount TargetAccount,
    GachaImportMode Mode,
    IsolatedCredentialSummary Credential)
{
    public PreparedGachaRefreshTarget? TargetPreparation { get; init; }
    public bool RequiresConfirmation => Mode == GachaImportMode.Full || TargetPreparation?.ArchiveToCreate is not null;
    public string ConfirmationText =>
        AppLanguage.Format($"Refresh using local WinUI credentials:\n") +
        (TargetPreparation?.ArchiveName is { } archiveName ? AppLanguage.Format($"Destination archive: {archiveName}\n") : "") +
        AppLanguage.Format($"Destination account: UID {TargetAccount.Uid} ({ManagementTexts.RegionLabel(TargetAccount.ServerRegion)})\n") +
        AppLanguage.Format($"Mode: {(Mode == GachaImportMode.Full ? AppLanguage.Text("Full refresh. Update matching records and retain records missing from the response.") : AppLanguage.Text("Incremental refresh"))}\n") +
        AppLanguage.Format($"Credentials: {Credential.Label ?? AppLanguage.Text("Unnamed")} · MID {Credential.MaskedMid} · ") +
        AppLanguage.Format($"Linked UID {TargetAccount.Uid}\n") +
        AppLanguage.Text("You cannot cancel after saving begins. Credentials and full URLs are kept private.") +
        (TargetPreparation?.AccountToCreate is not null
            ? AppLanguage.Text("\\nA new account will be created when its first records are saved") + (TargetPreparation.ArchiveToCreate is { } archive
                ? AppLanguage.Format($" along with archive '{archive.Name}'") : "") +
                AppLanguage.Text(". This operation cannot be undone as a batch.")
            : "");
}

public sealed record GachaSTokenRefreshPlanResult(
    bool Succeeded,
    GachaSTokenRefreshPlan? Plan,
    string? FailureMessage);

public sealed record GachaSTokenRefreshOutcome(
    bool Succeeded,
    string Message,
    GachaRefreshResult? Result);

public sealed record GachaSTokenRoleChoice(Guid PassportAccountId, string Uid, string Label);

public interface IGachaSTokenRefreshExecutor
{
    Task<GachaRefreshResult> ExecuteAsync(
        GachaRefreshRequest request,
        IProgress<GachaRefreshProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

public sealed class ServiceGachaSTokenRefreshExecutor(RefreshGachaRecords refresher)
    : IGachaSTokenRefreshExecutor
{
    public Task<GachaRefreshResult> ExecuteAsync(
        GachaRefreshRequest request,
        IProgress<GachaRefreshProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        refresher.ExecuteAsync(request, progress, cancellationToken);
}

// Freezes the target account and selected mode before any credential/network work. SToken never
// appears here; the refresh service reads it directly from the credential store boundary.
public sealed class GachaSTokenRefreshCoordinator(
    IIsolatedCredentialStore credentials,
    IGameAccountRepository accounts,
    IGachaSTokenRefreshExecutor refresher,
    PrepareGachaRefreshTarget? targets = null)
{
    public Task<GachaSTokenRefreshPlanResult> PlanAsync(Guid gameAccountId, CancellationToken cancellationToken = default) =>
        PlanAsync(gameAccountId, GachaImportMode.Full, cancellationToken);

    public async Task<GachaSTokenRefreshPlanResult> PlanAsync(
        Guid gameAccountId,
        GachaImportMode mode,
        CancellationToken cancellationToken = default)
    {
        if (mode is not (GachaImportMode.Incremental or GachaImportMode.Full))
            throw new ArgumentOutOfRangeException(nameof(mode));
        if (gameAccountId == Guid.Empty)
        {
            return new(false, null, AppLanguage.Text("Choose the account to refresh."));
        }

        GameAccount? account = await accounts.GetByIdAsync(gameAccountId, cancellationToken);
        if (account is null)
        {
            return new(false, null, AppLanguage.Text("The destination account no longer exists. Reload the gacha page."));
        }

        IReadOnlyList<IsolatedCredentialSummary> stored =
            await credentials.ListAsync(cancellationToken);
        if (stored.Count == 0)
        {
            return new(
                false,
                null,
                AppLanguage.Text("Save credentials on the Sign-in page first."));
        }

        IsolatedCredentialSummary[] matching = stored
            .Where(item => GachaPassportRoleChoices.Matches(item, account.Uid))
            .ToArray();
        if (matching.Length == 0)
        {
            return new(
                false,
                null,
                AppLanguage.Format($"No local credentials are linked to account UID {account.Uid}. ") +
                AppLanguage.Text("Add or update the link on the Sign-in page."));
        }

        var available = matching.Where(item => item.IsUsable).ToArray();
        if (available.Length > 1)
            return new(false, null, AppLanguage.Text("Several passports are linked to this character. Select the passport and character before continuing."));
        if (available.Length == 0)
        {
            return new(
                false,
                null,
                AppLanguage.Text("The credentials linked to this account have expired. Check or replace them on the Sign-in page."));
        }

        return new(
            true,
            new GachaSTokenRefreshPlan(
                available[0].Id,
                account,
                mode,
                available[0]),
            null);
    }

    public async Task<IReadOnlyList<GachaSTokenRoleChoice>> GetRoleChoicesAsync(
        CancellationToken cancellationToken = default) =>
        GachaPassportRoleChoices.From(await credentials.ListAsync(cancellationToken));

    public async Task<GachaSTokenRefreshPlanResult> PlanRoleAsync(
        Guid passportAccountId, string uid, Guid? archiveId, GachaImportMode mode,
        CancellationToken cancellationToken = default)
    {
        if (mode is not (GachaImportMode.Incremental or GachaImportMode.Full))
            throw new ArgumentOutOfRangeException(nameof(mode));
        if (targets is null) return new(false, null, AppLanguage.Text("This host does not support creating accounts during collection."));
        if (!GenshinGameRoleIdentity.TryCreate(uid, GameServerRegion.Unknown, out _))
            return new(false, null, AppLanguage.Text("The character's server could not be determined. Create an account on the Archives and Accounts page first."));
        if (GameServerRegionResolver.Resolve(uid) is not (GameServerRegion.ChinaOfficial or GameServerRegion.ChinaBilibili))
            return new(false, null, AppLanguage.Text("Automatic gacha URLs are available for mainland China. For other servers, paste a gacha URL."));
        IsolatedCredentialSummary? credential = (await credentials.ListAsync(cancellationToken))
            .FirstOrDefault(item => item.Id == passportAccountId && item.IsUsable &&
                GachaPassportRoleChoices.Matches(item, uid));
        if (credential is null) return new(false, null, AppLanguage.Text("The passport or character has changed. Select it again."));
        PreparedGachaRefreshTarget target;
        try
        {
            target = await targets.ExecuteAsync(
                new(uid, GameServerRegionResolver.Resolve(uid)), archiveId, cancellationToken: cancellationToken);
        }
        catch (InvalidOperationException)
        {
            return new(false, null, AppLanguage.Text("The archive changed or an account with the same UID has an unresolved identity. Review the Archives and Accounts page and try again."));
        }
        return new(true, new(passportAccountId, target.Account, mode, credential)
        {
            TargetPreparation = target,
        }, null);
    }

    public async Task<GachaSTokenRefreshOutcome> ExecuteAsync(
        GachaSTokenRefreshPlan plan,
        IProgress<GachaRefreshProgress>? progress = null, GachaSystem system = GachaSystem.Prayer)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Mode is not (GachaImportMode.Incremental or GachaImportMode.Full))
            throw new ArgumentOutOfRangeException(nameof(plan));
        // Revalidate the binding immediately before the network/commit path.
        IReadOnlyList<IsolatedCredentialSummary> stored =
            await credentials.ListAsync(CancellationToken.None);
        IsolatedCredentialSummary? current = stored.FirstOrDefault(item =>
            item.Id == plan.PassportAccountId &&
            GachaPassportRoleChoices.Matches(item, plan.TargetAccount.Uid) &&
            item.IsUsable);
        if (current is null)
        {
            return new(
                false,
                AppLanguage.Text("The credentials were removed, unlinked, or marked invalid. The refresh did not start."),
                null);
        }

        try
        {
            // Mode and target account are frozen in the plan. The commit phase must not be
            // cancelled by page navigation/window close; the shell waits for this task.
            GachaRefreshResult result = await refresher.ExecuteAsync(
                new GachaRefreshRequest(
                    plan.TargetAccount,
                    GachaRefreshSource.SToken,
                    plan.Mode,
                    plan.PassportAccountId,
                    ArchiveToCreate: plan.TargetPreparation?.ArchiveToCreate,
                    AccountToCreate: plan.TargetPreparation?.AccountToCreate, System: system),
                progress,
                CancellationToken.None);
            // The atomic refresh has committed. A credential-status write is ancillary and must
            // never turn this result into a failed refresh or suggest retrying a committed change.
            bool credentialStatusSaved = true;
            try
            {
                await credentials.MarkUsableAsync(plan.PassportAccountId, CancellationToken.None);
            }
            catch (Exception)
            {
                credentialStatusSaved = false;
            }
            string message =
                AppLanguage.Format($"Refresh completed using signed-in credentials. Fetched {result.FetchedCount} records, ") +
                AppLanguage.Format($"inserted {result.InsertedCount}, updated {result.UpdatedCount}, ") +
                AppLanguage.Format($"kept {result.DuplicateCount} duplicates, skipped {result.SuppressedCount} permanently deleted records, ") +
                AppLanguage.Format($"and requested {result.PageCount} pages.");
            if (!credentialStatusSaved)
                message += AppLanguage.Text(" Gacha records were saved. Reload the Sign-in page to check the credential status.");
            return new(true, message, result);
        }
        catch (TaskCanceledException)
        {
            return new(false, AppLanguage.Text("The request failed or timed out. Check your connection and try again."), null);
        }
        catch (OperationCanceledException)
        {
            return new(false, AppLanguage.Text("Refresh canceled."), null);
        }
        catch (Exception exception)
        {
            string message = Describe(exception, plan.TargetAccount);
            bool invalidCredential = IsCredentialFailure(exception);
            if (invalidCredential)
            {
                try
                {
                    await credentials.MarkUnusableAsync(
                        plan.PassportAccountId,
                        message,
                        CancellationToken.None);
                }
                catch (Exception)
                {
                }
            }

            return new(false, message, null);
        }
    }

    private static bool IsCredentialFailure(Exception exception) =>
        exception is KeyNotFoundException or NotSupportedException ||
        exception is InvalidOperationException operation &&
        (operation.Message.Contains("genAuthKey", StringComparison.OrdinalIgnoreCase) ||
         operation.Message.Contains("SToken", StringComparison.Ordinal) ||
         operation.Message.Contains("mid", StringComparison.OrdinalIgnoreCase));

    private static string Describe(Exception exception, GameAccount target)
    {
        return exception switch
        {
            KeyNotFoundException =>
                AppLanguage.Text("The saved credentials could not be found."),
            InvalidOperationException operation
                when operation.Message.Contains("genAuthKey", StringComparison.OrdinalIgnoreCase) =>
                AppLanguage.Text("The credentials expired or the service rejected genAuthKey. Replace the credentials and try again."),
            InvalidOperationException operation
                when operation.Message.Contains("does not contain SToken", StringComparison.Ordinal) ||
                     operation.Message.Contains("does not contain SToken and mid", StringComparison.Ordinal) =>
                AppLanguage.Text("The credentials are missing an SToken or MID. Add the credentials again."),
            InvalidDataException =>
                AppLanguage.Format($"The gacha service returned a UID that differs from destination UID {target.Uid}."),
            NotSupportedException =>
                AppLanguage.Text("These credentials can only refresh mainland China Genshin Impact accounts on the official or Bilibili server."),
            HttpRequestException or TaskCanceledException =>
                AppLanguage.Text("The request failed or timed out. Check your connection and try again."),
            _ =>
                AppLanguage.Text("Could not complete the gacha refresh. Reload the page to check the records.")
        };
    }
}
