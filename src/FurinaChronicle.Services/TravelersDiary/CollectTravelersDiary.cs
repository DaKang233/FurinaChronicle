// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.Services.TravelersDiary;

public sealed class CollectTravelersDiary(
    IGameAccountRepository accounts,
    IMiHoYoAccountProfileClient profiles,
    ITravelersDiarySource source,
    ITravelersDiaryStore store,
    IMainlandPassportClient mainland,
    IHoYoLabPassportClient overseas,
    TimeProvider clock)
{
    public async Task<DiaryFetchResult> ExecuteAsync(
        Guid archiveId, Guid accountId, PassportAccount passport, CancellationToken cancellationToken = default,
        PreparedCollectionTarget? target = null)
    {
        ArgumentNullException.ThrowIfNull(passport);
        GameAccount? account = await PreparedCollectionTarget.ResolveAsync(
            accounts, archiveId, accountId, target, cancellationToken);
        if (account?.PlayerArchiveId != archiveId || account.RoleIdentity is not { NaturalIdentity: var role })
            return new(DiaryStatus.TargetUnavailable);

        bool global = passport.Realm == PassportRealm.Oversea;
        if (role.GameBiz != (global ? GenshinGameRoleIdentity.GlobalGameBiz : GenshinGameRoleIdentity.MainlandGameBiz))
            return new(DiaryStatus.UnsupportedRealm);

        DiaryFetchResult result;
        try
        {
            var roles = await profiles.GetGameRolesAsync(passport, cancellationToken);
            if (roles.Count(r => string.Equals(r.GameBiz.Trim(), role.GameBiz, StringComparison.OrdinalIgnoreCase)
                && string.Equals(r.Region.Trim(), role.Server, StringComparison.OrdinalIgnoreCase)
                && r.Uid.Trim() == role.Uid) != 1)
                return new(DiaryStatus.RoleNotBound);

            result = await source.FetchAsync(passport, role, cancellationToken);
            // The profile can still be valid when the web session used by the diary has expired.
            // Retry the entire window once, without updating the saved login.
            if (result.Status == DiaryStatus.AuthenticationRequired &&
                passport.Credentials.SToken is not null && passport.Mid is not null)
            {
                var tokens = global ? await overseas.GetDerivedTokensAsync(passport, cancellationToken)
                    : await mainland.GetDerivedTokensAsync(passport, cancellationToken);
                if (tokens.LToken is null && tokens.CookieToken is null)
                    return result with { Months = null };
                var now = clock.GetUtcNow();
                // Only try the newly issued credentials. An old LToken would otherwise
                // take precedence if the provider renewed only the web cookie.
                var renewed = passport.WithCredentials(new PassportCredentials(
                    null, tokens.LToken, tokens.CookieToken, null, now, now, null), now);
                result = await source.FetchAsync(renewed, role, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(DiaryStatus.NetworkError);
        }
        catch (HttpRequestException)
        {
            return new(DiaryStatus.NetworkError);
        }
        catch (InvalidOperationException)
        {
            return new(DiaryStatus.AuthenticationRequired);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (result.Status != DiaryStatus.Received)
            return result with { Months = null };
        if (result.Months is not { Count: > 0 } months ||
            months.Any(m => m is null || !m.IsComplete() || m.AsOf != months[0].AsOf) ||
            months.DistinctBy(m => m.YearMonth).Count() != months.Count)
            return new(DiaryStatus.Incomplete);

        await store.SaveAsync(archiveId, accountId, months, cancellationToken, role, target);
        return new(DiaryStatus.Saved, months);
    }
}
