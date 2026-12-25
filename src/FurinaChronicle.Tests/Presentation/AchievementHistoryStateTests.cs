// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Presentation;

public sealed class AchievementHistoryStateTests
{
    private static byte[] Document(string rows, string appVersion = "2.1.0") => Encoding.UTF8.GetBytes($$"""
        {"info":{"export_app":"YaeAchievement","export_app_version":"{{appVersion}}","uiaf_version":"v1.1"},
         "list":[{{rows}}]}
        """);

    private const string Finished = """{"id":80008,"current":10,"status":2,"timestamp":1700000000}""";
    private const string Claimed = """{"id":80008,"current":10,"status":3,"timestamp":1700000000}""";

    private static AchievementState CreateState(SqliteRepositoryTestContext db)
    {
        var series = new AchievementSeries(0, "巡游|一", 1, "", null, null);
        var catalog = new AchievementCatalog([series],
        [
            new(80008, @"星|光\月", "<标记>", series, 10, 5, false, null, 1, "1.0", false),
        ]);
        return new(new(db.Archives), new(db.Archives, db.Accounts), new SqliteAchievementStore(db.Database), catalog);
    }

    private static async Task<GameAccount> AddArchiveAsync(SqliteRepositoryTestContext db, string name)
    {
        var archive = SqliteRepositoryTestContext.CreateArchive(name);
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id, "100000001", GameServerRegion.ChinaOfficial);
        await db.Archives.AddAsync(archive);
        await db.Accounts.AddAsync(account);
        return account;
    }

    [Fact]
    public async Task ManualCorrectionShowsLocalBeforeAndAfterValues()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        await AddArchiveAsync(db, "档案一");
        var state = CreateState(db);
        await state.EnterAsync();
        await state.ApplyAsync(await state.PreviewAsync(Document(Finished)));
        AchievementRow importedRow = state.Rows.Single(row => row.Id == 80008);
        await state.ApplyAsync(state.PreviewEdit(importedRow, AchievementStatus.Unfinished, "7", ""));

        AchievementRow row = state.Rows.Single(item => item.Id == 80008);
        var entry = Assert.Single(await state.ReadHistoryAsync(row));
        Assert.Equal("Manual correction", entry.ActionText);
        Assert.Equal("Completed", entry.BeforeStatusText);
        Assert.Equal("10 / 10", entry.BeforeProgressText);
        Assert.Equal("2023-11-15 06:13:20", entry.BeforeTimeText);
        Assert.Equal("External import", entry.BeforeSourceText);
        Assert.Equal("Incomplete", entry.AfterStatusText);
        Assert.Equal("7 / 10", entry.AfterProgressText);
        Assert.Equal("", entry.AfterTimeText);
        Assert.Equal("Manual entry", entry.AfterSourceText);
        Assert.Equal(entry.Correction.CommittedAt.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm:ss"), entry.TimeText);
        Assert.True(entry.Correction.CommittedAt > DateTimeOffset.FromUnixTimeSeconds(1700000000));
        Assert.Equal(AchievementStatus.Finished, entry.Correction.Before!.Status);
        Assert.Equal(DataOrigin.StandardImport, entry.Correction.Before!.Origin);
        Assert.Equal(AchievementStatus.Unfinished, entry.Correction.After.Status);
    }

    [Fact]
    public async Task ExplicitAdoptionOfImportedAndCollectedValuesUsesDistinctActions()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        await AddArchiveAsync(db, "档案一");
        var state = CreateState(db);
        await state.EnterAsync();
        await state.ApplyAsync(await state.PreviewAsync(Document(Finished)));
        await state.ApplyAsync(state.PreviewEdit(state.Rows.Single(row => row.Id == 80008), AchievementStatus.Unfinished, "7", ""));

        var importPreview = await state.PreviewAsync(Document(Claimed));
        Assert.Equal(80008, Assert.Single(importPreview.ManualConflicts));
        await state.ApplyAsync(importPreview);
        Assert.Single(await state.ReadHistoryAsync(state.Rows.Single(row => row.Id == 80008)));
        await state.ApplyAsync(importPreview.ReplaceManualConflicts());

        var afterImport = await state.ReadHistoryAsync(state.Rows.Single(row => row.Id == 80008));
        Assert.Equal(2, afterImport.Count);
        Assert.Equal("Manual correction", afterImport[0].ActionText);
        Assert.Equal("Adopted import value", afterImport[1].ActionText);
        Assert.Equal("Manual entry", afterImport[1].BeforeSourceText);
        Assert.Equal("External import", afterImport[1].AfterSourceText);
        Assert.Equal("Claimed", afterImport[1].AfterStatusText);
        Assert.Equal("2023-11-15 06:13:20", afterImport[1].AfterTimeText);

        // Explicit adoption only replaces a manual record; bring the record back to manual first.
        await state.ApplyAsync(state.PreviewEdit(state.Rows.Single(row => row.Id == 80008),
            AchievementStatus.Unfinished, "5", ""));
        byte[] captureBytes = Document("""{"id":80008,"current":3,"status":2,"timestamp":0}""");
        var capture = new AchievementCapture(captureBytes, "2.1.0", "7.3.0");
        var capturePreview = await state.PreviewCaptureAsync(capture);
        Assert.Equal(80008, Assert.Single(capturePreview.ManualConflicts));
        await state.ApplyAsync(capturePreview.ReplaceManualConflicts());
        var afterCapture = await state.ReadHistoryAsync(state.Rows.Single(row => row.Id == 80008));
        Assert.Equal(4, afterCapture.Count);
        Assert.Equal("Manual correction", afterCapture[2].ActionText);
        Assert.Equal("Adopted local collection value", afterCapture[3].ActionText);
        Assert.Equal("Manual entry", afterCapture[3].BeforeSourceText);
        Assert.Equal("Yae 2.1.0 · Genshin Impact 7.3.0", afterCapture[3].AfterSourceText);
        Assert.Equal("Completed", afterCapture[3].AfterStatusText);
        Assert.Equal("3 / 10", afterCapture[3].AfterProgressText);
        Assert.Equal("Completion time unknown", afterCapture[3].AfterTimeText);
        Assert.Equal(DataOrigin.LocalCollector, afterCapture[3].Correction.After.Origin);
    }

    [Fact]
    public async Task ReplacedRecordRowAndAccountSwitchCannotReturnStaleHistory()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount first = await AddArchiveAsync(db, "档案一");
        GameAccount second = SqliteRepositoryTestContext.CreateAccount(first.PlayerArchiveId, "100000002",
            GameServerRegion.ChinaOfficial);
        await db.Accounts.AddAsync(second);
        var state = CreateState(db);
        await state.SelectArchiveAsync(first.PlayerArchiveId);
        await state.SelectAccountAsync(first.Id);
        await state.ApplyAsync(await state.PreviewAsync(Document(Finished)));
        AchievementRow beforeEdit = state.Rows.Single(row => row.Id == 80008);
        await state.ApplyAsync(state.PreviewEdit(beforeEdit, AchievementStatus.Unfinished, "7", ""));
        await Assert.ThrowsAsync<InvalidDataException>(() => state.ReadHistoryAsync(beforeEdit));

        AchievementRow current = state.Rows.Single(row => row.Id == 80008);
        Assert.Single(await state.ReadHistoryAsync(current));
        await state.SelectAccountAsync(second.Id);
        await Assert.ThrowsAsync<InvalidDataException>(() => state.ReadHistoryAsync(current));
        Assert.Empty(await state.ReadHistoryAsync(state.Rows.Single(row => row.Id == 80008)));
    }
}
