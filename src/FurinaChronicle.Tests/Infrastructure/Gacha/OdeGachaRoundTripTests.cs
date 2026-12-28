// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Gacha.Metadata;
using FurinaChronicle.Infrastructure.Gacha.Uigf.V4_2;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Analytics;
using FurinaChronicle.Services.Gacha.Exporting;
using FurinaChronicle.Services.Gacha.Importing;
using FurinaChronicle.Services.Gacha.Writing;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Infrastructure.Gacha;

public sealed class OdeGachaRoundTripTests
{
    private const string Sample = """
        {
          "info":{"version":"v4.2","export_timestamp":1787589041,"export_app":"test","export_app_version":"1"},
          "hk4e":[{"uid":"800000001","timezone":8,"list":[
            {"id":"9","item_id":"10001","name":"剑","item_type":"武器","rank_type":"3","gacha_type":"200","uigf_gacha_type":"200","time":"2026-03-16 13:15:00"}
          ]}],
          "hk4e_ugc":[{"uid":"800000001","timezone":8,"list":[
            {"id":"9","schedule_id":"1","op_gacha_type":"1000","item_id":"10001","item_name":"饰品","item_type":"装扮部件","rank_type":"2","time":"2026-03-16 13:15:00"},
            {"id":"10","schedule_id":"1","op_gacha_type":"1000","item_id":"10002","item_name":"手套","item_type":"装扮部件","rank_type":"4","time":"2026-03-16 13:15:00","is_up":0},
            {"id":"11","schedule_id":"65","op_gacha_type":"20022","item_id":"10003","item_name":"礼服","item_type":"装扮套装","rank_type":"5","time":"2026-03-17 01:45:00","is_up":"1"}
          ]}]
        }
        """;

    [Fact]
    public async Task SameUidAndRecordId_RoundTripAcrossDatabaseReopenAndBothUigfSections()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var archive = SqliteRepositoryTestContext.CreateArchive();
        await db.Archives.AddAsync(archive);
        using var sample = new MemoryStream(Encoding.UTF8.GetBytes(Sample));
        var result = await Importer(db).ExecuteAsync(sample, archive.Id);
        Assert.Equal(4, result.ImportedCount);
        Assert.Equal(1, result.CreatedAccountCount);
        var account = Assert.Single(await db.Accounts.GetByArchiveIdAsync(archive.Id));
        await db.Database.DisposeAsync();

        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        var records = new SqliteGachaRecordRepository(reopened);
        var query = new GachaRecordQuery([account.Id], System: GachaSystem.Ode);
        Assert.Equal(3, await records.CountAsync(query));
        Assert.Equal("剑", Assert.Single(await records.QueryAsync(query with { System = GachaSystem.Prayer })).ItemName);
        var two = Assert.Single(await records.QueryAsync(query with { RankTypes = new HashSet<int> { 2 } }));
        Assert.Equal("ugc:9", two.ExternalRecordId);
        Assert.Equal("饰品", two.ItemName);
        var activity = Assert.Single(await records.QueryAsync(query with { PoolGroups = new HashSet<GachaPoolGroup> { GachaPoolGroup.EventOde } }));
        Assert.Equal(("65", "20022", "2000", 1), (activity.ScheduleId, activity.GachaType, activity.UigfGachaType, activity.IsUp));

        var all = await records.QueryAsync(query with { System = null });
        using var output = new MemoryStream();
        await new UigfV42GachaWriter(new EmptyGachaItemMetadataProvider()).WriteAsync(
            output, new(DateTimeOffset.UtcNow, [new(account, 8, all)]), UigfV42ExportOptions.Compatible);
        using var json = JsonDocument.Parse(output.ToArray());
        var root = json.RootElement;
        Assert.Equal("9", root.GetProperty("hk4e")[0].GetProperty("list")[0].GetProperty("id").GetString());
        var odes = root.GetProperty("hk4e_ugc")[0].GetProperty("list");
        Assert.Equal(3, odes.GetArrayLength());
        Assert.DoesNotContain("ugc:", odes.GetRawText());
        await using var target = SqliteRepositoryTestContext.Create();
        await target.Archives.AddAsync(archive);
        output.Position = 0;
        var importer = Importer(target);
        Assert.Equal(4, (await importer.ExecuteAsync(output, archive.Id)).ImportedCount);
        output.Position = 0;
        Assert.Equal(4, (await importer.ExecuteAsync(output, archive.Id)).DuplicateCount);
        var copy = Assert.Single(await target.Accounts.GetByArchiveIdAsync(archive.Id));
        var imported = await target.Gacha.QueryAsync(new([copy.Id]));
        Assert.Equal(all.Select(r => r with { GameAccountId = copy.Id, Provenance = RecordProvenance.Unknown }),
            imported.Select(r => r with { Provenance = RecordProvenance.Unknown }));
    }

    [Fact]
    public async Task UpgradeFrom14_PreservesExistingPrayerRecords()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var archive = SqliteRepositoryTestContext.CreateArchive();
        await db.Archives.AddAsync(archive);
        var legacy = JsonNode.Parse(Sample)!.AsObject();
        legacy.Remove("hk4e_ugc");
        using var sample = new MemoryStream(Encoding.UTF8.GetBytes(legacy.ToJsonString()));
        Assert.Equal(1, (await Importer(db).ExecuteAsync(sample, archive.Id)).ImportedCount);
        var account = Assert.Single(await db.Accounts.GetByArchiveIdAsync(archive.Id));
        var query = new GachaRecordQuery([account.Id], System: GachaSystem.Prayer);
        var original = Assert.Single(await db.Gacha.QueryAsync(query));
        await db.Database.DisposeAsync();
        using (var raw = db.OpenRawConnection())
        {
            raw.Execute("DROP TABLE BagSnapshots");
            raw.Execute("ALTER TABLE GachaRecords DROP COLUMN ScheduleId");
            raw.Execute("ALTER TABLE GachaRecords DROP COLUMN IsUp");
            raw.Execute("PRAGMA user_version=14");
        }
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        var repo = new SqliteGachaRecordRepository(reopened);
        Assert.Equal(original, Assert.Single(await repo.QueryAsync(query)));
        Assert.Empty(await repo.QueryAsync(query with { System = GachaSystem.Ode }));
    }

    [Fact]
    public async Task AllFiveViewsAndCalendarDrillDown_StayWithinSelectedSystem()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var archive = SqliteRepositoryTestContext.CreateArchive();
        await db.Archives.AddAsync(archive);
        using var sample = new MemoryStream(Encoding.UTF8.GetBytes(Sample));
        await Importer(db).ExecuteAsync(sample, archive.Id);
        var source = new ServiceGachaReadOnlySource(new(db.Archives), new(db.Archives, db.Accounts),
            new(db.Gacha), _ => Task.CompletedTask, _ => "prayer-only",
            new BuildGachaAnalytics(db.Gacha, new EmptyGachaItemMetadataProvider()));
        var state = new GachaReadOnlyState(source, new Dispatcher());
        await state.EnterAsync();
        Assert.Equal("剑", Assert.Single(state.Snapshot.Rows).Name);
        string label = Assert.Single(state.Snapshot.Accounts).Label;
        Assert.Contains("UID 800000001 · Genshin Impact · Asia", label);
        Assert.Equal(1, label.Split("800000001").Length - 1);
        await state.SelectSystemAsync(GachaSystem.Ode);
        Assert.Equal(3, state.Snapshot.TotalCount);
        Assert.All(state.Snapshot.Rows, row => Assert.Equal(GachaGame.GenshinBeyond, row.Image.Game));
        await state.ApplyFilterAsync(GachaReadOnlyFilter.FromIndices(1, 1, 0, GachaSystem.Ode));
        var accessory = Assert.Single(state.Snapshot.Rows);
        Assert.Equal(("9", "ugc:9"), (accessory.ExternalRecordId, accessory.Reference!.Value.ExternalRecordId));
        await state.SelectViewAsync(GachaReadOnlyView.Overview);
        var standard = Assert.Single(state.Snapshot.Rows, r => r.Name == "Standard Ode").Overview!;
        Assert.Contains("2-star 1", standard.Statistics);
        Assert.Equal("4-star history", standard.HistoryLabel);
        Assert.Equal("2 pulls", Assert.Single(standard.VisibleItems).Subtitle);
        await state.SelectViewAsync(GachaReadOnlyView.History);
        Assert.Equal(2, state.Snapshot.TotalCount);
        Assert.Contains(state.Snapshot.Rows, row => row.History!.Version == "Schedule 65");
        await state.SelectViewAsync(GachaReadOnlyView.Items);
        Assert.Equal(3, state.Snapshot.TotalCount);
        Assert.All(state.Snapshot.Rows, row => Assert.Null(row.Image.CachedPath));
        await state.SelectViewAsync(GachaReadOnlyView.Calendar);
        Assert.Equal(2, state.Snapshot.TotalCount);
        await state.OpenCalendarDayAsync(new(2026, 3, 16));
        Assert.Equal(2, state.Snapshot.TotalCount);
        await state.SelectSystemAsync(GachaSystem.Prayer);
        Assert.Null(state.Snapshot.Filter.Day);
        Assert.Equal("剑", Assert.Single(state.Snapshot.Rows).Name);
    }

    private static ImportUigfGachaRecords Importer(SqliteRepositoryTestContext db) =>
        new(new UigfV42GachaReader(), new EmptyGachaItemMetadataProvider(), db.Archives,
            db.Accounts, new CommitGachaRecords(db.AtomicGacha));

    private sealed class Dispatcher : IUiDispatcher
    {
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
    }
}
