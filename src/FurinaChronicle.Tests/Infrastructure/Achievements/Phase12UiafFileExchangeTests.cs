// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Infrastructure.Achievements;

public sealed class Phase12UiafFileExchangeTests
{
    private const string Uid = "800000001";
    private const string OtherUid = "800000002";
    private const string AppVersion = "0.11.2";
    private const int ManualId = 84000;
    private const int UnknownCompletionId = 80091;
    private const int TargetOnlyId = 9999998;
    private const long KnownCompletion = 1700000000;
    private const long UnknownCompletion = 253402271999;

    private static readonly (int Id, long Current, int Status, long Timestamp)[] Expected =
    [
        (80008, 7, 1, 0),
        (UnknownCompletionId, 1, 3, UnknownCompletion),
        (ManualId, 1, 2, KnownCompletion),
        (9999999, 0, 0, 0),
    ];

    // These are files exchanged through shared host logic, not native picker or device evidence.
    [Fact]
    public async Task Uiaf11FilesRoundTripBetweenReopenedDatabasesWithoutMovingProvenanceOrOtherCopies()
    {
        var directory = Directory.CreateTempSubdirectory("FurinaUiafExchange-");
        try
        {
            string sourcePath = Path.Combine(directory.FullName, "source.db3");
            string targetPath = Path.Combine(directory.FullName, "target.db3");
            string seedFile = Path.Combine(directory.FullName, "seed.json");
            string outboundFile = Path.Combine(directory.FullName, "outbound.json");
            string returnFile = Path.Combine(directory.FullName, "return.json");
            string mismatchedFile = Path.Combine(directory.FullName, "wrong-uid.json");
            string corruptFile = Path.Combine(directory.FullName, "truncated.json");
            string targetOnlyFile = Path.Combine(directory.FullName, "target-only.json");
            await File.WriteAllTextAsync(corruptFile, "{\"list\":[");
            await File.WriteAllTextAsync(targetOnlyFile, $$"""
                {"info":{"export_app":"SyntheticFixture","uiaf_version":"v1.1"},"list":[
                  {"id":{{TargetOnlyId}},"current":3,"status":1,"timestamp":0}
                ]}
                """);
            await File.WriteAllTextAsync(seedFile, """
                {"info":{"export_app":"SyntheticFixture","uiaf_version":"v1.1"},"list":[
                  {"id":80091,"current":1,"status":3,"timestamp":253402271999},
                  {"id":9999999,"current":0,"status":0,"timestamp":0},
                  {"id":80008,"current":7,"status":1,"timestamp":0}
                ]}
                """);
            await File.WriteAllTextAsync(mismatchedFile, $$"""
                {"info":{"export_app":"SyntheticFixture","uiaf_version":"v1.1"},"list":[
                  {"id":9999998,"current":1,"status":1,"timestamp":0},
                  {"id":80008,"current":8,"status":1,"timestamp":0,"uid":"{{OtherUid}}"}
                ]}
                """);

            GameAccount sourceAccount;
            await using (var source = OpenDatabase(sourcePath))
            {
                sourceAccount = await AddCopyAsync(source, "Synthetic source");
                var state = await OpenAchievementsAsync(source, sourceAccount);
                var plan = await state.PreviewAsync(await File.ReadAllBytesAsync(seedFile));
                Assert.True(plan.CanApply);
                await state.ApplyAsync(plan);
                var row = Assert.Single(state.Rows, row => row.Id == ManualId);
                await state.ApplyAsync(state.PreviewEdit(row, AchievementStatus.Finished, "1", "2023-11-15 06:13:20"));
            }

            await using (var source = OpenDatabase(sourcePath))
            {
                var state = await OpenAchievementsAsync(source, sourceAccount);
                Assert.Equal(DataOrigin.UserEntered, Assert.Single(state.Rows, row => row.Id == ManualId).Record!.Origin);
                await File.WriteAllBytesAsync(outboundFile, state.ExportUiaf(AppVersion));
                Assert.Equal(Expected, ReadExport(await File.ReadAllBytesAsync(outboundFile)));
            }

            GameAccount targetAccount, siblingAccount, otherAccount;
            AchievementRecord siblingRecord;
            int changeCountBeforeImport;
            await using (var target = OpenDatabase(targetPath))
            {
                siblingAccount = await AddCopyAsync(target, "Synthetic sibling");
                targetAccount = await AddCopyAsync(target, "Synthetic target");
                otherAccount = SqliteRepositoryTestContext.CreateAccount(targetAccount.PlayerArchiveId, OtherUid);
                await new SqliteGameAccountRepository(target).AddAsync(otherAccount);
                Assert.NotEqual(sourceAccount.Id, targetAccount.Id);
                Assert.NotEqual(siblingAccount.Id, targetAccount.Id);
                Assert.Equal(siblingAccount.RoleIdentity, targetAccount.RoleIdentity);

                var state = await OpenAchievementsAsync(target, siblingAccount);
                var row = Assert.Single(state.Rows, row => row.Id == ManualId);
                var edit = state.PreviewEdit(row, AchievementStatus.Unfinished, "9", "");
                siblingRecord = Assert.Single(edit.Changes).After;
                await state.ApplyAsync(edit);
                changeCountBeforeImport = await ChangeCountAsync(target);

                await state.SelectArchiveAsync(targetAccount.PlayerArchiveId);
                await state.SelectAccountAsync(otherAccount.Id);
                Assert.Equal(otherAccount.Id, state.SelectedAccountId);
                await state.SelectAccountAsync(targetAccount.Id);
                var plan = await state.PreviewAsync(await File.ReadAllBytesAsync(outboundFile));
                Assert.True(plan.CanApply);
                Assert.Equal(targetAccount.PlayerArchiveId, plan.ArchiveId);
                Assert.Equal(targetAccount.Id, plan.AccountId);
                Assert.Contains("Synthetic target", plan.Confirmation);
                Assert.Contains(Uid, plan.Confirmation);
                Assert.Equal(DataOrigin.StandardImport, plan.Origin);
                Assert.Equal(Expected.Length, plan.Added);
                Assert.False(state.HasRecords);
                Assert.Equal(changeCountBeforeImport, await ChangeCountAsync(target));
                await state.ApplyAsync(plan);
            }

            await using (var target = OpenDatabase(targetPath))
            {
                var state = await OpenAchievementsAsync(target, targetAccount);
                var store = new SqliteAchievementStore(target);
                var saved = await store.ReadAsync(targetAccount.Id);
                Assert.Equal(Expected.Length, saved.Count);
                Assert.All(saved, record =>
                {
                    Assert.Equal(DataOrigin.StandardImport, record.Origin);
                    Assert.Null(record.CollectorVersion);
                    Assert.Null(record.GameVersion);
                });
                var known = Assert.Single(saved, record => record.Id == ManualId);
                Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(KnownCompletion), known.CompletedAt);
                var unknown = Assert.Single(saved, record => record.Id == UnknownCompletionId);
                Assert.Equal(AchievementStatus.RewardTaken, unknown.Status);
                Assert.Null(unknown.CompletedAt);
                Assert.Equal(changeCountBeforeImport + 1, await ChangeCountAsync(target));

                Assert.Equal(Expected, ReadExport(state.ExportUiaf(AppVersion)));

                var duplicate = await state.PreviewAsync(await File.ReadAllBytesAsync(outboundFile));
                Assert.False(duplicate.CanApply);
                Assert.Equal(Expected.Length, duplicate.Unchanged);
                await state.ApplyAsync(duplicate);
                byte[] mismatched = await File.ReadAllBytesAsync(mismatchedFile);
                await Assert.ThrowsAsync<InvalidDataException>(() => state.PreviewAsync(mismatched));
                byte[] corrupt = await File.ReadAllBytesAsync(corruptFile);
                await Assert.ThrowsAsync<InvalidDataException>(() => state.PreviewAsync(corrupt));
                Assert.Equal(saved.ToArray(), (await store.ReadAsync(targetAccount.Id)).ToArray());
                Assert.Equal(siblingRecord, Assert.Single(await store.ReadAsync(siblingAccount.Id)));
                Assert.Empty(await store.ReadAsync(otherAccount.Id));
                Assert.Equal(changeCountBeforeImport + 1, await ChangeCountAsync(target));

                var local = await state.PreviewAsync(await File.ReadAllBytesAsync(targetOnlyFile));
                Assert.Equal(1, local.Added);
                await state.ApplyAsync(local);
            }

            await using (var target = OpenDatabase(targetPath))
            {
                var state = await OpenAchievementsAsync(target, targetAccount);
                await File.WriteAllBytesAsync(returnFile, state.ExportUiaf(AppVersion));
                var expectedReturn = Expected.Append((TargetOnlyId, 3L, 1, 0L)).OrderBy(row => row.Item1).ToArray();
                Assert.Equal(expectedReturn, ReadExport(await File.ReadAllBytesAsync(returnFile)));
            }

            await using (var source = OpenDatabase(sourcePath))
            {
                var state = await OpenAchievementsAsync(source, sourceAccount);
                var returned = await state.PreviewAsync(await File.ReadAllBytesAsync(returnFile));
                Assert.True(returned.CanApply);
                Assert.Equal(1, returned.Added);
                Assert.Equal(Expected.Length, returned.Unchanged);
                await state.ApplyAsync(returned);
            }

            await using (var source = OpenDatabase(sourcePath))
            {
                var state = await OpenAchievementsAsync(source, sourceAccount);
                var saved = await new SqliteAchievementStore(source).ReadAsync(sourceAccount.Id);
                Assert.Equal(DataOrigin.UserEntered, Assert.Single(saved, record => record.Id == ManualId).Origin);
                Assert.Equal(DataOrigin.StandardImport, Assert.Single(saved, record => record.Id == TargetOnlyId).Origin);
                var replay = await state.PreviewAsync(await File.ReadAllBytesAsync(returnFile));
                Assert.False(replay.CanApply);
                Assert.Equal(Expected.Length + 1, replay.Unchanged);
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static FurinaDatabase OpenDatabase(string path) => new(new SqliteDatabaseOptions(path));

    private static async Task<GameAccount> AddCopyAsync(FurinaDatabase database, string name)
    {
        var archive = SqliteRepositoryTestContext.CreateArchive(name);
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id, Uid);
        await new SqlitePlayerArchiveRepository(database).AddAsync(archive);
        await new SqliteGameAccountRepository(database).AddAsync(account);
        return account;
    }

    private static async Task<AchievementState> OpenAchievementsAsync(FurinaDatabase database, GameAccount account)
    {
        var archives = new SqlitePlayerArchiveRepository(database);
        var accounts = new SqliteGameAccountRepository(database);
        var state = new AchievementState(new(archives), new(archives, accounts), new SqliteAchievementStore(database),
            EmbeddedAchievementCatalog.Instance);
        await state.SelectArchiveAsync(account.PlayerArchiveId);
        await state.SelectAccountAsync(account.Id);
        Assert.Equal(account.PlayerArchiveId, state.SelectedArchiveId);
        Assert.Equal(account.Id, state.SelectedAccountId);
        return state;
    }

    private static Task<int> ChangeCountAsync(FurinaDatabase database) =>
        database.Connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM DataChangeSets");

    private static (int Id, long Current, int Status, long Timestamp)[] ReadExport(byte[] bytes)
    {
        using var json = JsonDocument.Parse(bytes);
        var info = json.RootElement.GetProperty("info");
        Assert.Equal("v1.1", info.GetProperty("uiaf_version").GetString());
        Assert.Equal("FurinaChronicle", info.GetProperty("export_app").GetString());
        Assert.False(info.TryGetProperty("uid", out _));
        Assert.False(json.RootElement.TryGetProperty("uid", out _));
        return json.RootElement.GetProperty("list").EnumerateArray().Select(row =>
        {
            Assert.Equal(["current", "id", "status", "timestamp"],
                row.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));
            return (row.GetProperty("id").GetInt32(), row.GetProperty("current").GetInt64(),
                row.GetProperty("status").GetInt32(), row.GetProperty("timestamp").GetInt64());
        }).OrderBy(row => row.Item1).ToArray();
    }
}
