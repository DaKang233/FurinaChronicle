// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.History;

namespace FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

internal static class FirstCollectionFixture
{
    private static readonly GameRoleNaturalIdentity Identity = new("hk4e_cn", "cn_gf01", "100000001");

    public static async Task<PreparedCollectionTarget> PrepareAsync(SqliteRepositoryTestContext context)
    {
        var archive = SqliteRepositoryTestContext.CreateArchive("首次采集");
        await context.Archives.AddAsync(archive);
        var target = await new PrepareCollectionTarget(context.Archives, context.Accounts)
            .ExecuteAsync(archive.Id, Identity);
        Assert.True(target.CreateAccount);
        Assert.Equal(archive.Id, target.Account.PlayerArchiveId);
        Assert.Equal(Identity, target.Account.RoleIdentity?.NaturalIdentity);
        await AssertEmptyAsync(context, target);
        return target;
    }

    public static async Task AssertEmptyAsync(SqliteRepositoryTestContext context, PreparedCollectionTarget target)
    {
        Assert.Empty(await context.Accounts.GetByArchiveIdAsync(target.Account.PlayerArchiveId));
        Assert.Empty(await context.AtomicGacha.GetChallengeObservationsAsync(target.Account.Id));
        Assert.Empty(await context.AtomicGacha.GetItemObservationsAsync(target.Account.Id));
    }

    public static async Task<PreparedCollectionTarget> AssertCreatedAsync(
        SqliteRepositoryTestContext context, PreparedCollectionTarget target, ArchiveOperationResult? commit)
    {
        Assert.Equal(ChangeExecutionStatus.Applied, commit?.Status);
        Assert.NotNull(commit!.ChangeSetId);
        var archiveId = target.Account.PlayerArchiveId;
        var history = await ((IArchiveOperationHistoryStore)context.AtomicGacha).GetHistoryAsync(archiveId, 10);
        Assert.False(Assert.Single(history, item => item.ChangeSetId == commit.ChangeSetId).IsUndoEligible);
        var next = await new PrepareCollectionTarget(context.Archives, context.Accounts).ExecuteAsync(archiveId, Identity);
        Assert.False(next.CreateAccount);
        Assert.Equal(target.Account.Id, next.Account.Id);
        return next;
    }

    public static async Task AssertAccountAsync(FurinaDatabase database, PreparedCollectionTarget target)
    {
        var accounts = new SqliteGameAccountRepository(database);
        var account = Assert.Single(await accounts.GetByArchiveIdAsync(target.Account.PlayerArchiveId));
        Assert.Equal(target.Account.Id, account.Id);
        Assert.Equal(target.Account.RoleIdentity, account.RoleIdentity);
        Assert.False(account.IsPlaceholder);
    }

    public static async Task AssertSeasonsAfterReopenAsync(
        SqliteRepositoryTestContext context, PreparedCollectionTarget target, ChallengeMode mode,
        Guid otherId, params string[] seasons)
    {
        await context.Database.Connection.CloseAsync();
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
        await AssertAccountAsync(reopened, target);
        var store = new SqliteGachaAtomicChangeStore(reopened);
        Assert.Empty(await store.GetChallengeObservationsAsync(otherId));
        var rows = await store.GetChallengeObservationsAsync(target.Account.Id);
        Assert.Equal(seasons.Order(StringComparer.Ordinal), rows.Select(item => item.SeasonId).Order(StringComparer.Ordinal));
        Assert.Single(rows.Select(item => item.Provenance.AcquisitionBatchId).Distinct());
        Assert.All(rows, item =>
        {
            Assert.Equal(target.Account.Id, item.GameAccountId);
            Assert.Equal(mode, item.Mode);
            Assert.Equal(DataCompleteness.Complete, item.Completeness);
            Assert.True(ChallengeSeasonCoverage.IsComplete(item));
        });
    }
}
