// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Services.Abstractions;

namespace FurinaChronicle.Services.Archives;

// An absent account is only a proposal until the first observations are committed.
public sealed record PreparedCollectionTarget(GameAccount Account, bool CreateAccount)
{
    public static async Task<GameAccount?> ResolveAsync(
        IGameAccountRepository accounts, Guid archiveId, Guid accountId,
        PreparedCollectionTarget? target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (target is not null && (target.Account.Id != accountId ||
            target.Account.PlayerArchiveId != archiveId || target.Account.RoleIdentity is null))
            return null;
        if (target is { CreateAccount: true }) return target.Account;
        var current = await accounts.GetByIdAsync(accountId, token);
        return target is not null && current?.RoleIdentity != target.Account.RoleIdentity ? null : current;
    }
}

public sealed class PrepareCollectionTarget(IPlayerArchiveRepository archives, IGameAccountRepository accounts)
{
    public async Task<PreparedCollectionTarget> ExecuteAsync(
        Guid archiveId, GameRoleNaturalIdentity identity, CancellationToken token = default)
    {
        var region = GameServerRegionResolver.Resolve(identity.Uid);
        if (!GenshinGameRoleIdentity.TryCreate(identity.Uid, region, out var natural) || natural != identity)
            throw new InvalidOperationException("角色身份与服区不一致。");
        var archive = await archives.GetByIdAsync(archiveId, token)
            ?? throw new InvalidOperationException("所选档案已不存在。");
        if (await accounts.GetByArchiveIdAndNaturalIdentityAsync(archiveId, identity, token) is { } existing)
        {
            if (existing.PlayerArchiveId != archiveId || existing.RoleIdentity?.NaturalIdentity != identity)
                throw new InvalidOperationException("目标账号已变化。");
            return new(existing, false);
        }
        if ((await accounts.GetByArchiveIdAsync(archiveId, token))
            .Any(account => account.RoleIdentity is null && account.Uid == identity.Uid))
            throw new InvalidOperationException("请先在「档案与账号」中补全同 UID 账号的身份。");

        var proposed = await new AddGameAccount(archives, accounts).PrepareAsync(
            archive, identity.Uid, region, identity.Uid, archiveIsProposed: false, token);
        return new(proposed, true);
    }
}
