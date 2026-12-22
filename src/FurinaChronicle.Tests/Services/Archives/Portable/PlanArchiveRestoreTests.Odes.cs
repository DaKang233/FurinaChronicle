// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Services.Archives.Portable;

public sealed partial class PlanArchiveRestoreTests
{
    private static GachaRecord OdeFixture(Guid account) => Record(account, "ugc:10000001", "活动物品") with
    {
        ItemId = "502", ItemType = "装扮", RankType = 5, GachaType = "20022",
        UigfGachaType = "2000", ScheduleId = "53", IsUp = 1,
    };

    [Fact]
    public async Task Version12ReplaceProtectsOdeRecordsAndRevisionsDuringPlanningAndApply()
    {
        await using var target = SqliteRepositoryTestContext.Create();
        string root = CreateRestoreSnapshotRoot();
        try
        {
            Guid other = await CreateDiaryRestoreAccountsAsync(target);
            await target.Gacha.SaveBatchAsync([OdeFixture(TargetAccountId), OdeFixture(other)]);
            var source = SourceData("Main", []);
            source.DeclareDiary();
            source.DeclareAchievements();
            ArchiveReplaceSelection[] scopes = [new(SourceArchiveId, ArchiveReplaceScopeKind.Archive)];
            var factory = CreateTargetFactory(target, root);
            var planner = new PlanArchiveRestore(factory, TimeProvider.System);
            var preview = await planner.PlanAsync(new(source, Mode: ArchiveRestoreMode.Replace,
                ReplaceSelections: scopes));
            Assert.False(preview.CanApply);
            Assert.Contains(preview.Conflicts, c => c.Code == ArchiveRestoreConflictCode.OdeAccountRemoval);
            Assert.Empty(preview.AccountRemovals);
            Assert.DoesNotContain(preview.Removals,
                r => r.Kind is ArchiveRestoreFactKind.GachaCurrent or ArchiveRestoreFactKind.GachaRevision);

            await using var snapshot = await factory.OpenAsync();
            var incomplete = MemoryArchiveData.Target(snapshot.Catalog, snapshot.Settings, snapshot.StateToken);
            incomplete.SchemaVersion = snapshot.SchemaVersion;
            var unsafePlan = await PlanReplaceForTargetAsync(target, root, source, scopes,
                new QueueTargetFactory(incomplete));
            Assert.Equal(other, Assert.Single(unsafePlan.AccountRemovals).TargetAccountId);
            var blocked = await target.AtomicGacha.ApplyAsync(Request(source, unsafePlan));
            Assert.Equal(ChangeExecutionStatus.Conflict, blocked.Status);
            Assert.Contains("Odes", blocked.ConflictReason);
            Assert.NotNull(await target.Accounts.GetByIdAsync(other));
            Assert.Contains(OdeFixture(other), await target.Gacha.GetRecentAsync(other, 10));
        }
        finally
        {
            DeleteRestoreSnapshotRoot(root);
        }
    }
}
