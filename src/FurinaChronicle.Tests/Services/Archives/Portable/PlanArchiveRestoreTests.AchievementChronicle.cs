// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Core.History;
using FurinaChronicle.Infrastructure.Chronicle;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Services.Chronicle;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Services.Archives.Portable;

public sealed partial class PlanArchiveRestoreTests
{
    [Theory]
    [InlineData(EntityChangeKind.Insert)]
    [InlineData(EntityChangeKind.Update)]
    [InlineData(EntityChangeKind.Delete)]
    public async Task AchievementChronicle_OnlyCommittedRestoreChangesAffectedGenerations(EntityChangeKind change)
    {
        await using var target = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            Guid other = await CreateDiaryRestoreAccountsAsync(target);
            var first = AchievementFixture(84001) with { Current = 1 };
            var second = AchievementFixture(84415) with { Current = 1 };
            SeedAchievements(target, TargetAccountId, first, second);
            var service = new SqliteChronicleQueryService(
                target.Database, target.Gacha, target.Accounts, target.AtomicGacha);
            ChronicleQuery account = new(new(ChronicleScopeKind.Account, TargetAccountId),
                new(ChronicleTimeline.Main), new(IncludeUndated: true), PageSize: 1);
            ChronicleQuery archive = account with { Scope = new(ChronicleScopeKind.Archive, TargetArchiveId) };
            ChronicleQuery sibling = account with { Scope = new(ChronicleScopeKind.Account, other) };
            ChroniclePage before = await service.QueryAsync(account);
            ChroniclePage archiveBefore = await service.QueryAsync(archive);
            ChroniclePage untouched = await service.QueryAsync(sibling);
            Assert.NotNull(before.NextCursor);
            Assert.NotNull(archiveBefore.NextCursor);

            var source = SourceData("Main", []);
            bool replace = change != EntityChangeKind.Insert;
            source.Achievements[SourceAccountId] = change switch
            {
                EntityChangeKind.Insert => [AchievementFixture(84002) with { Current = 1 }],
                EntityChangeKind.Update => [first, second with
                {
                    Status = AchievementStatus.Unfinished, Current = 0, CompletedAt = null,
                }],
                _ => [first],
            };
            source.DeclareAchievements();
            var plan = replace
                ? await PlanReplaceForTargetAsync(target, root, source,
                    [new(SourceArchiveId, ArchiveReplaceScopeKind.Domain, SourceAccountId,
                        ArchiveReplaceDomain.Achievements)])
                : await PlanForTargetAsync(target, root, source, confirmNonUndoable: true);
            var request = Request(source, plan);
            var failing = new SqliteGachaAtomicChangeStore(target.Database, new UnlimitedCapacityProvider(),
                new ThrowingArchiveRestoreFailureInjector(ArchiveRestoreFailurePoint.AfterReceipt));
            await Assert.ThrowsAsync<InjectedArchiveRestoreException>(() => failing.ApplyAsync(request));
            Assert.Equal(before.GenerationId, (await service.QueryAsync(account)).GenerationId);
            Assert.Equal(archiveBefore.GenerationId, (await service.QueryAsync(archive)).GenerationId);
            Assert.Equal(ChangeExecutionStatus.Applied, (await target.AtomicGacha.ApplyAsync(request)).Status);

            foreach (var (query, previous) in new[] { (account, before), (archive, archiveBefore) })
            {
                var continued = await service.QueryAsync(query with { Cursor = previous.NextCursor });
                Assert.Equal(replace ? ChronicleQueryError.CursorInvalidated : ChronicleQueryError.None, continued.Error);
                var current = await service.QueryAsync(query with { PageSize = 10 });
                Assert.NotEqual(previous.GenerationId, current.GenerationId);
                Assert.Equal(replace ? 1 : 3, current.Entries.Count);
                Assert.Equal(ChangeExecutionStatus.AlreadyCommitted, (await target.AtomicGacha.ApplyAsync(request)).Status);
                Assert.Equal(current.GenerationId, (await service.QueryAsync(query)).GenerationId);
            }
            Assert.Equal(untouched.GenerationId, (await service.QueryAsync(sibling)).GenerationId);
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }
}
