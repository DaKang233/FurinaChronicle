// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Passport;
using FurinaChronicle.Services.Passport;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Management;

// Safe, non-secret summary of a locally stored credential. SToken/MID never leave the store
// boundary; MID is already masked by the host adapter.
public sealed record IsolatedCredentialSummary(
    Guid Id,
    string? Label,
    string MaskedMid,
    string BoundRoleUid,
    DateTimeOffset UpdatedAt,
    bool IsUsable,
    string? FailureReason,
    IReadOnlyList<string>? RoleUids = null,
    bool CanRefreshGacha = true,
    PassportRealm Realm = PassportRealm.MainlandChina,
    string? Nickname = null,
    Uri? AvatarUrl = null,
    IReadOnlyList<PassportGameRole>? Roles = null,
    bool IsManualBinding = false)
{
    public bool MatchesRole(string uid) =>
        !string.IsNullOrEmpty(uid) && (Roles is not null
            ? Roles.Any(role => string.Equals(role.Uid, uid, StringComparison.Ordinal))
            : string.Equals(BoundRoleUid, uid, StringComparison.Ordinal) ||
                RoleUids?.Contains(uid, StringComparer.Ordinal) == true);

    public string RoleLabel => Roles switch
    {
        { Count: 0 } => AppLanguage.Text("No linked characters"),
        not null => string.Join("、", Roles.Select(role => role.Uid).Distinct(StringComparer.Ordinal)),
        _ when RoleUids is { Count: > 0 } => string.Join("、", RoleUids),
        _ => string.IsNullOrEmpty(BoundRoleUid) ? AppLanguage.Text("Characters have not been loaded") : BoundRoleUid
    };
}

public interface IIsolatedCredentialStore
{
    // Non-null when the encrypted file could not be loaded and the store degraded to empty.
    string? LoadWarning { get; }

    Task<IReadOnlyList<IsolatedCredentialSummary>> ListAsync(
        CancellationToken cancellationToken = default);

    Task<Guid> SaveAsync(
        string sToken,
        string mid,
        string boundRoleUid,
        string? label,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid accountId, CancellationToken cancellationToken = default);

    Task ClearAsync(CancellationToken cancellationToken = default);

    Task MarkUnusableAsync(
        Guid accountId,
        string safeReason,
        CancellationToken cancellationToken = default);

    Task MarkUsableAsync(Guid accountId, CancellationToken cancellationToken = default);
}

public static class CredentialValidation
{
    public const int MaximumSTokenLength = 2048;
    public const int MaximumMidLength = 20;
    public const int MinimumUidLength = 9;
    public const int MaximumUidLength = 10;

    public static string? ValidateSToken(string? value)
    {
        string token = value?.Trim() ?? string.Empty;
        if (token.Length == 0) return AppLanguage.Text("Enter an SToken.");
        if (token.Length > MaximumSTokenLength)
        {
            return AppLanguage.Format($"The SToken can contain at most {MaximumSTokenLength} characters.");
        }

        if (token.Any(char.IsWhiteSpace) || token.Any(char.IsControl))
        {
            return AppLanguage.Text("The SToken cannot contain spaces or control characters.");
        }

        return null;
    }

    public static string? ValidateMid(string? value)
    {
        string mid = value?.Trim() ?? string.Empty;
        if (mid.Length == 0) return AppLanguage.Text("Enter a MID.");
        if (mid.Length > MaximumMidLength || !mid.All(char.IsAsciiDigit))
        {
            return AppLanguage.Text("The MID must contain digits only.");
        }

        return null;
    }

    public static string? ValidateBoundUid(string? value)
    {
        string uid = value?.Trim() ?? string.Empty;
        if (uid.Length is < MinimumUidLength or > MaximumUidLength ||
            !uid.All(char.IsAsciiDigit))
        {
            return AppLanguage.Format($"The linked character UID must contain {MinimumUidLength} to {MaximumUidLength} digits.");
        }

        return null;
    }

    public static string MaskMid(string? mid)
    {
        string value = mid?.Trim() ?? string.Empty;
        if (value.Length == 0) return "****";
        if (value.Length <= 4) return "****";
        return value[..2] + "****" + value[^2..];
    }

    public static string MaskUid(string? uid)
    {
        string value = uid?.Trim() ?? string.Empty;
        return value.Length <= 4 ? "****" : value[..3] + "****" + value[^2..];
    }

    public static PassportCredentials CreateCredentials(string sToken, DateTimeOffset now) =>
        new(sToken, null, null, now, null, null, null);
}

public sealed record PassportCredentialSnapshot
{
    public IReadOnlyList<IsolatedCredentialSummary> Credentials { get; init; } = [];
    public Guid? SelectedCredentialId { get; init; }
    public bool IsBusy { get; init; }
    public string Status { get; init; } = AppLanguage.Text("Local credentials for this isolated installation have not loaded.");
    public string? Error { get; init; }
    public string? LoadWarning { get; init; }

    public IsolatedCredentialSummary? SelectedCredential =>
        Credentials.FirstOrDefault(item => item.Id == SelectedCredentialId);

    public bool HasCredentials => Credentials.Count > 0;
}

public sealed record PassportCredentialActionResult(bool Succeeded, string Message);

// Page-local credential management. This state never receives masked values back after save and
// never places SToken/MID into the snapshot, status or error text.
public sealed class PassportCredentialState(IIsolatedCredentialStore store)
{
    private Guid? preferredId;

    public PassportCredentialSnapshot Snapshot { get; private set; } = new();

    public Task EnterAsync(CancellationToken cancellationToken = default) =>
        ReloadAsync(AppLanguage.Text("Loaded local credentials for this isolated installation."), cancellationToken);

    public Task SelectAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        preferredId = accountId;
        Set(Snapshot with { SelectedCredentialId = accountId });
        return Task.CompletedTask;
    }

    public async Task<PassportCredentialActionResult> SaveAsync(
        string? sToken,
        string? mid,
        string? boundRoleUid,
        string? label,
        CancellationToken cancellationToken = default)
    {
        string? tokenError = CredentialValidation.ValidateSToken(sToken);
        string? midError = CredentialValidation.ValidateMid(mid);
        string? uidError = CredentialValidation.ValidateBoundUid(boundRoleUid);
        string? error = tokenError ?? midError ?? uidError;
        if (error is not null)
        {
            Set(Snapshot with { Error = error });
            return new(false, error);
        }

        if (label is { Length: > 50 })
        {
            string labelError = AppLanguage.Text("The credential label can contain at most 50 characters.");
            Set(Snapshot with { Error = labelError });
            return new(false, labelError);
        }

        try
        {
            Guid id = await store.SaveAsync(
                sToken!,
                mid!,
                boundRoleUid!,
                label,
                cancellationToken);
            preferredId = id;
            await ReloadAsync(AppLanguage.Text("Saved credentials for this isolated installation. Your SToken and MID are kept private."), cancellationToken);
            return new(true, AppLanguage.Text("Saved credentials for this isolated installation."));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            string message = Describe(exception);
            Set(Snapshot with { Error = message });
            return new(false, message);
        }
    }

    public async Task<PassportCredentialActionResult> DeleteSelectedAsync(
        CancellationToken cancellationToken = default)
    {
        if (Snapshot.SelectedCredentialId is not Guid id)
        {
            return new(false, AppLanguage.Text("Select a credential entry first."));
        }

        try
        {
            await store.DeleteAsync(id, cancellationToken);
            preferredId = null;
            await ReloadAsync(AppLanguage.Text("Removed the credentials for this isolated installation. Game records are still available."), cancellationToken);
            return new(true, AppLanguage.Text("Removed the credentials for this isolated installation. Game records are still available."));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            string message = Describe(exception);
            Set(Snapshot with { Error = message });
            return new(false, message);
        }
    }

    public async Task<PassportCredentialActionResult> ClearAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            await store.ClearAsync(cancellationToken);
            preferredId = null;
            await ReloadAsync(AppLanguage.Text("Cleared all credentials for this isolated installation. Game records are still available."), cancellationToken);
            return new(true, AppLanguage.Text("Cleared all credentials for this isolated installation. Game records are still available."));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            string message = Describe(exception);
            Set(Snapshot with { Error = message });
            return new(false, message);
        }
    }

    public async Task<PassportCredentialActionResult> RefreshAsync(
        CancellationToken cancellationToken = default) =>
        await ReloadActionAsync(cancellationToken);

    private async Task<PassportCredentialActionResult> ReloadActionAsync(
        CancellationToken cancellationToken)
    {
        await ReloadAsync(null, cancellationToken);
        return Snapshot.Error is null
            ? new(true, Snapshot.Status)
            : new(false, Snapshot.Error);
    }

    private async Task ReloadAsync(
        string? operationStatus,
        CancellationToken cancellationToken)
    {
        Set(Snapshot with { IsBusy = true, Error = null, Status = AppLanguage.Text("Loading local credentials for this isolated installation…") });
        try
        {
            IReadOnlyList<IsolatedCredentialSummary> credentials =
                await store.ListAsync(cancellationToken);
            Guid? selected = preferredId is Guid preferred &&
                credentials.Any(item => item.Id == preferred)
                ? preferred
                : credentials.FirstOrDefault()?.Id;
            preferredId = selected;
            Set(new PassportCredentialSnapshot
            {
                Credentials = credentials,
                SelectedCredentialId = selected,
                LoadWarning = store.LoadWarning,
                Status = operationStatus ??
                    (credentials.Count == 0
                        ? AppLanguage.Text("No credentials for this isolated installation. Add credentials here to refresh gacha records.")
                        : AppLanguage.Format($"Credentials in this isolated installation: {credentials.Count}."))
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
                Status = AppLanguage.Text("Could not load credentials. Game records are still available."),
                LoadWarning = store.LoadWarning,
                Error = Describe(exception)
            });
        }
    }

    private static string Describe(Exception exception) => exception switch
    {
        FormatException or InvalidDataException =>
            AppLanguage.Text("The local credentials file is damaged or invalid. The credential list is empty. Your archives are still available."),
        UnauthorizedAccessException or IOException =>
            AppLanguage.Text("Could not read or write the local credentials file. Your archives are still available."),
        _ => AppLanguage.Text("Could not complete the credential operation. Game records are still available.")
    };

    private void Set(PassportCredentialSnapshot snapshot) => Snapshot = snapshot;
}
