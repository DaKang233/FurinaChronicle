// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Infrastructure.Achievements;

public sealed class AchievementCorrectionHistoryTests
{
    private const string Uid = "100000001";
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 30, 0, TimeSpan.FromHours(8));

    private static byte[] Document(string rows) => Encoding.UTF8.GetBytes($$"""
        {"info":{"export_app":"YaeAchievement","export_app_version":"2.1.0","uiaf_version":"v1.1"},
         "list":[{{rows}}]}
        """);

    private const string Finished = """{"id":80008,"current":10,"status":2,"timestamp":1700000000}""";
    private const string Unfinished = """{"id":80008,"current":7,"status":1,"timestamp":0}""";
    private const string Claimed = """{"id":80008,"current":10,"status":3,"timestamp":1700000000}""";

    private static async Task<GameAccount> AddAccountAsync(SqliteRepositoryTestContext db, string archiveName)
    {
        var archive = SqliteRepositoryTestContext.CreateArchive(archiveName);
        await db.Archives.AddAsync(archive);
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id, Uid, GameServerRegion.ChinaOfficial);
        await db.Accounts.AddAsync(account);
        return account;
    }

    private static AchievementRecord ManualRecord(long current, AchievementStatus status, DateTimeOffset? completedAt, DateTimeOffset recordedAt) =>
        new(80008, current, status, completedAt, recordedAt, DataOrigin.UserEntered);

    [Fact]
    public async Task ManualEditStoresBeforeAndAfterAndSurvivesReopen()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddAccountAsync(db, "档案一");
        var store = new SqliteAchievementStore(db.Database);
        await store.ApplyAsync(await AchievementPlan.PrepareAsync(store, account, "A", Document(Finished), Now));
        AchievementRecord imported = Assert.Single(await store.ReadAsync(account.Id));
        AchievementRecord manual = ManualRecord(7, AchievementStatus.Unfinished, null, Now.AddHours(1));
        await store.ApplyAsync(AchievementPlan.PrepareEdit(account, "A", [imported], manual));

        var corrections = await store.ReadCorrectionsAsync(account.Id, 80008);
        var correction = Assert.Single(corrections);
        Assert.NotEqual(Guid.Empty, correction.ChangeSetId);
        Assert.Equal(account.Id, correction.AccountId);
        Assert.Equal(80008, correction.AchievementId);
        Assert.Equal(DataChangeOperationKind.Correction, correction.OperationKind);
        Assert.Equal(DataOrigin.UserEntered, correction.Origin);
        Assert.Equal(Now, correction.Before!.RecordedAt);
        Assert.Equal(imported, correction.Before);
        Assert.Equal(manual, correction.After);
        Assert.True(correction.CommittedAt > Now.AddHours(1));
        Assert.True(correction.IsValid());
        Assert.Empty(await store.ReadCorrectionsAsync(account.Id, 80009));
        Assert.Empty(await store.ReadCorrectionsAsync(Guid.NewGuid(), 80008));
        Assert.Empty(await store.ReadCorrectionsAsync(Guid.Empty, 80008));
        Assert.Empty(await store.ReadCorrectionsAsync(account.Id, 0));

        await db.Database.DisposeAsync();
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        var persisted = Assert.Single(await new SqliteAchievementStore(reopened).ReadCorrectionsAsync(account.Id, 80008));
        Assert.Equal(correction, persisted);
        Assert.Equal(correction.Before, persisted.Before);
        Assert.Equal(correction.After, persisted.After);
        Assert.Equal(correction.CommittedAt, persisted.CommittedAt);
    }

    [Fact]
    public async Task ManualCreationFromUnrecordedStartsWithNoBeforeValue()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddAccountAsync(db, "档案一");
        var store = new SqliteAchievementStore(db.Database);
        AchievementRecord manual = ManualRecord(10, AchievementStatus.Finished,
            DateTimeOffset.FromUnixTimeSeconds(1700000000), Now);
        await store.ApplyAsync(AchievementPlan.PrepareEdit(account, "A", [], manual));

        var correction = Assert.Single(await store.ReadCorrectionsAsync(account.Id, 80008));
        Assert.Null(correction.Before);
        Assert.Equal(manual, correction.After);
        Assert.Equal(DataChangeOperationKind.Correction, correction.OperationKind);
        Assert.Equal(DataOrigin.UserEntered, correction.Origin);
        Assert.True(correction.IsValid());
    }

    [Fact]
    public async Task ConsecutiveManualEditsChainSnapshotsInCommitOrder()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddAccountAsync(db, "档案一");
        var store = new SqliteAchievementStore(db.Database);
        AchievementRecord second = ManualRecord(10, AchievementStatus.Finished,
            DateTimeOffset.FromUnixTimeSeconds(1700000000), Now.AddHours(1));
        await store.ApplyAsync(AchievementPlan.PrepareEdit(account, "A", [], second));
        AchievementRecord third = ManualRecord(10, AchievementStatus.RewardTaken,
            DateTimeOffset.FromUnixTimeSeconds(1700000000), Now.AddHours(2));
        await store.ApplyAsync(AchievementPlan.PrepareEdit(account, "A", [second], third));
        AchievementRecord fourth = ManualRecord(3, AchievementStatus.Unfinished, null, Now.AddHours(3));
        await store.ApplyAsync(AchievementPlan.PrepareEdit(account, "A", [third], fourth));

        var corrections = await store.ReadCorrectionsAsync(account.Id, 80008);
        Assert.Equal(3, corrections.Count);
        Assert.Null(corrections[0].Before);
        Assert.Equal(second, corrections[0].After);
        Assert.Equal(second, corrections[1].Before);
        Assert.Equal(third, corrections[1].After);
        Assert.Equal(third, corrections[2].Before);
        Assert.Equal(fourth, corrections[2].After);
        Assert.True(corrections[0].CommittedAt <= corrections[1].CommittedAt);
        Assert.True(corrections[1].CommittedAt <= corrections[2].CommittedAt);
        Assert.Equal(3, corrections.Select(correction => correction.ChangeSetId).Distinct().Count());
        Assert.All(corrections, correction => Assert.Equal(DataChangeOperationKind.Correction, correction.OperationKind));
    }

    [Fact]
    public async Task ExplicitlyAdoptedImportValueIsRecordedAfterTheManualCorrection()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddAccountAsync(db, "档案一");
        var store = new SqliteAchievementStore(db.Database);
        await store.ApplyAsync(await AchievementPlan.PrepareAsync(store, account, "A", Document(Finished), Now));
        AchievementRecord imported = Assert.Single(await store.ReadAsync(account.Id));
        AchievementRecord manual = ManualRecord(7, AchievementStatus.Unfinished, null, Now.AddHours(1));
        await store.ApplyAsync(AchievementPlan.PrepareEdit(account, "A", [imported], manual));
        Assert.Equal(manual, Assert.Single(await store.ReadAsync(account.Id)));

        byte[] incoming = Document(Claimed);
        var preview = await AchievementPlan.PrepareAsync(store, account, "A", incoming, Now.AddHours(2));
        Assert.Equal(80008, Assert.Single(preview.ManualConflicts));
        Assert.False(preview.CanApply);
        await store.ApplyAsync(preview);
        Assert.Equal(manual, Assert.Single(await store.ReadAsync(account.Id)));
        var authorized = preview.ReplaceManualConflicts();
        Assert.Equal(80008, Assert.Single(authorized.Changes).After.Id);
        await store.ApplyAsync(authorized);

        AchievementRecord adopted = Assert.Single(await store.ReadAsync(account.Id));
        Assert.Equal(DataOrigin.StandardImport, adopted.Origin);
        Assert.Equal(AchievementStatus.RewardTaken, adopted.Status);
        var corrections = await store.ReadCorrectionsAsync(account.Id, 80008);
        Assert.Equal(2, corrections.Count);
        Assert.Equal(DataChangeOperationKind.Correction, corrections[0].OperationKind);
        Assert.Equal(DataOrigin.UserEntered, corrections[0].Origin);
        Assert.Equal(imported, corrections[0].Before);
        Assert.Equal(manual, corrections[0].After);
        Assert.Equal(DataChangeOperationKind.Import, corrections[1].OperationKind);
        Assert.Equal(DataOrigin.StandardImport, corrections[1].Origin);
        Assert.Equal(manual, corrections[1].Before);
        Assert.Equal(adopted, corrections[1].After);
        Assert.True(corrections[0].CommittedAt <= corrections[1].CommittedAt);

        var repeat = await AchievementPlan.PrepareAsync(store, account, "A", incoming, Now.AddHours(3));
        Assert.False(repeat.CanApply);
        await store.ApplyAsync(repeat);
        Assert.Equal(2, (await store.ReadCorrectionsAsync(account.Id, 80008)).Count);
    }

    [Fact]
    public async Task ReplacingOrDeletingTheRecordRemovesItsLocalCorrectionHistory()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddAccountAsync(db, "档案一");
        var store = new SqliteAchievementStore(db.Database);
        await store.ApplyAsync(await AchievementPlan.PrepareAsync(store, account, "A", Document(Finished), Now));
        AchievementRecord manual = ManualRecord(7, AchievementStatus.Unfinished, null, Now.AddHours(1));
        await store.ApplyAsync(AchievementPlan.PrepareEdit(account, "A", await store.ReadAsync(account.Id), manual));
        Assert.Single(await store.ReadCorrectionsAsync(account.Id, 80008));

        using (var raw = db.OpenRawConnection())
        {
            // A real delete cascades to the local correction history attached to the current record.
            raw.Execute("PRAGMA foreign_keys=ON");
            raw.Execute("DELETE FROM AchievementRecords WHERE GameAccountId=?", account.Id.ToString("D"));
            Assert.Equal(0, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM AchievementCorrections"));
        }
        Assert.Empty(await store.ReadCorrectionsAsync(account.Id, 80008));
        Assert.Empty(await store.ReadAsync(account.Id));

        await db.Database.DisposeAsync();
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        var reopenedStore = new SqliteAchievementStore(reopened);
        Assert.Empty(await reopenedStore.ReadCorrectionsAsync(account.Id, 80008));
        Assert.Empty(await reopenedStore.ReadAsync(account.Id));
    }

    [Fact]
    public async Task SameUidCopiesKeepCorrectionHistoryIsolatedAcrossReopen()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount first = await AddAccountAsync(db, "档案一");
        GameAccount second = await AddAccountAsync(db, "档案二");
        Assert.Equal(first.GameRoleIdentityId, second.GameRoleIdentityId);
        var store = new SqliteAchievementStore(db.Database);
        await store.ApplyAsync(await AchievementPlan.PrepareAsync(store, first, "A", Document(Finished), Now));
        await store.ApplyAsync(await AchievementPlan.PrepareAsync(store, second, "B", Document(Finished), Now));
        AchievementRecord firstManual = ManualRecord(7, AchievementStatus.Unfinished, null, Now.AddHours(1));
        await store.ApplyAsync(AchievementPlan.PrepareEdit(first, "A", await store.ReadAsync(first.Id), firstManual));

        Assert.Single(await store.ReadCorrectionsAsync(first.Id, 80008));
        Assert.Empty(await store.ReadCorrectionsAsync(second.Id, 80008));
        Assert.Equal(firstManual, Assert.Single(await store.ReadAsync(first.Id)));
        Assert.Equal(DataOrigin.StandardImport, Assert.Single(await store.ReadAsync(second.Id)).Origin);

        AchievementRecord secondManual = ManualRecord(3, AchievementStatus.Unfinished, null, Now.AddHours(2));
        await store.ApplyAsync(AchievementPlan.PrepareEdit(second, "B", await store.ReadAsync(second.Id), secondManual));
        Assert.Single(await store.ReadCorrectionsAsync(first.Id, 80008));
        Assert.Single(await store.ReadCorrectionsAsync(second.Id, 80008));

        await db.Database.DisposeAsync();
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        var reopenedStore = new SqliteAchievementStore(reopened);
        Assert.Equal(firstManual, Assert.Single(await reopenedStore.ReadCorrectionsAsync(first.Id, 80008)).After);
        Assert.Equal(secondManual, Assert.Single(await reopenedStore.ReadCorrectionsAsync(second.Id, 80008)).After);
    }

    [Fact]
    public async Task CorruptStoredCorrectionIsRejectedInsteadOfShown()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddAccountAsync(db, "档案一");
        var store = new SqliteAchievementStore(db.Database);
        AchievementRecord manual = ManualRecord(7, AchievementStatus.Unfinished, null, Now);
        await store.ApplyAsync(AchievementPlan.PrepareEdit(account, "A", [], manual));
        using (var raw = db.OpenRawConnection())
            raw.Execute("UPDATE AchievementCorrections SET BeforePayload='not-json' WHERE AchievementId=80008");
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ReadCorrectionsAsync(account.Id, 80008));
    }
}
