// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Presentation;

public sealed class AchievementStateTests
{
    private static byte[] Sample => """
        {"info":{"export_app":"YaeAchievement","export_app_version":"2.1.0","uiaf_version":"v1.1"},
         "list":[{"id":801,"status":3,"current":1,"timestamp":1700000000},
                 {"id":802,"status":1,"current":7,"timestamp":0},
                 {"id":803,"status":2,"current":0,"timestamp":253402271999},
                 {"id":990,"status":0,"current":0,"timestamp":0}]}
        """u8.ToArray();

    private static AchievementState CreateState(SqliteRepositoryTestContext db, IAchievementStore? store = null)
    {
        var first = new AchievementSeries(0, "巡游|一", 1, "", null, null);
        var second = new AchievementSeries(7, "巡游二", 2, "", null, null);
        var catalog = new AchievementCatalog([first, second],
        [
            new(801, @"星|光\月", "<标记>\r\n[下一行](说明)", first, 1, 5, true, null, 1, "1.0", false),
            new(802, "每日挑战", "完成 Test 委托", first, 10, 10, false, null, 2, "1.0", true),
            new(803, "同名", "第一阶段", second, 2, 5, false, null, 1, "2.0", false),
            new(804, "同名", "第二阶段", second, 4, 10, false, 803, 2, "2.0", false),
        ]);
        return new(new(db.Archives), new(db.Archives, db.Accounts),
            store ?? new SqliteAchievementStore(db.Database), catalog);
    }

    private static async Task<GameAccount> AddArchiveAsync(SqliteRepositoryTestContext db, string name)
    {
        var archive = SqliteRepositoryTestContext.CreateArchive(name);
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id);
        await db.Archives.AddAsync(archive);
        await db.Accounts.AddAsync(account);
        return account;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangingArchiveOrAccountRejectsOutstandingPreviewWithoutWritingEitherCopy(bool changeArchive)
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount original = await AddArchiveAsync(db, "档案一");
        GameAccount other;
        if (changeArchive)
        {
            other = await AddArchiveAsync(db, "相同角色的独立副本");
            Assert.Equal(original.GameRoleIdentityId, other.GameRoleIdentityId);
        }
        else
        {
            other = SqliteRepositoryTestContext.CreateAccount(original.PlayerArchiveId, "800000002");
            await db.Accounts.AddAsync(other);
        }

        var store = new SqliteAchievementStore(db.Database);
        var state = CreateState(db, store);
        await state.SelectArchiveAsync(original.PlayerArchiveId);
        await state.SelectAccountAsync(original.Id);
        var plan = await state.PreviewAsync(Sample);
        Assert.Equal(original.Id, plan.AccountId);
        Assert.Contains("档案一", plan.Confirmation);
        Assert.Contains(original.Uid, plan.Confirmation);
        if (changeArchive)
            await state.SelectArchiveAsync(other.PlayerArchiveId);
        else
            await state.SelectAccountAsync(other.Id);

        Assert.Equal(other.Id, state.SelectedAccountId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.ApplyAsync(plan));
        Assert.Empty(await store.ReadAsync(original.Id));
        Assert.Empty(await store.ReadAsync(other.Id));
        await state.ApplyAsync(await state.PreviewAsync(Sample));
        Assert.Equal(4, state.RecordedCount);
        await state.SelectArchiveAsync(original.PlayerArchiveId);
        await state.SelectAccountAsync(original.Id);
        Assert.False(state.HasRecords);
        Assert.All(state.Rows, row => Assert.Equal("Unrecorded", row.StatusText));
        Assert.Empty(UiafCodec.Read(state.ExportUiaf("1.0.0"), original.Uid, DateTimeOffset.UtcNow));
        Assert.DoesNotContain("| 801 |", state.ExportMarkdown());
    }

    [Fact]
    public async Task BilingualSearchAndMarkdownUseLocalizedCatalogTextAndEditingKeepsStableIds()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddArchiveAsync(db, "本地化");
        var state = new AchievementState(new(db.Archives), new(db.Archives, db.Accounts),
            new SqliteAchievementStore(db.Database), EmbeddedAchievementCatalog.Instance);
        await state.EnterAsync();
        Assert.Equal("Wonders of the World", state.Groups.Single(group => group.Id == 0).Name);
        foreach (string search in new[] { "survival expert", "生存专家" })
        {
            state.Filter(2, search, 0);
            Assert.Equal([80008, 80009, 80010], state.Rows.Select(row => row.Id));
        }
        foreach (string search in new[] { "Mortal Travails", "尘世巡游", "Dandelion", "蒲公英" })
        {
            state.Filter(1, search, 0);
            Assert.Contains(state.Rows, row => row.Id == 80001);
        }
        AchievementRow row = state.Rows.Single(item => item.Id == 80001);
        Assert.Equal("The Wind and The Star Traveler", row.Name);
        Assert.Equal("Blow seeds off a Dandelion using Anemo.", row.Description);
        Assert.Equal("Mortal Travails: Series I", row.SeriesName);
        await state.ApplyAsync(state.PreviewEdit(row, AchievementStatus.Finished, "1", ""));

        string report = state.ExportMarkdown();
        Assert.Contains("## Mortal Travails: Series I", report);
        Assert.Contains("| 80001 | The Wind and The Star Traveler | Blow seeds off a Dandelion using Anemo. |", report);
        Assert.Equal(80001, Assert.Single(UiafCodec.Read(state.ExportUiaf("1.0.0"), account.Uid, DateTimeOffset.UtcNow)).Id);
    }

    [Fact]
    public async Task SeriesSearchAndStatusFiltersKeepUnrecordedRowsSeparateFromUnfinishedAndInvalid()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        await AddArchiveAsync(db, "测试");
        var state = CreateState(db);
        await state.EnterAsync();
        await state.ApplyAsync(await state.PreviewAsync(Sample));
        Assert.Equal(4, state.RecordedCount);
        Assert.Equal(2, state.CompletedCount);
        Assert.Equal(1, state.RewardTakenCount);
        var summary = state.Groups.Single(group => group.Id is null);
        Assert.Equal(5, summary.Total);
        Assert.Equal(2, summary.Completed);
        Assert.Equal(0.5, state.Groups.Single(group => group.Id == 0).Progress);
        Assert.Equal("Invalid status", state.Rows.Single(row => row.Id == 990).StatusText);
        Assert.Equal("External import", state.Rows.Single(row => row.Id == 990).SourceText);
        Assert.Empty(state.Rows.Single(row => row.Id == 804).SourceText);
        Assert.Equal("0 / 2", state.Rows.Single(row => row.Id == 803).ProgressText);
        Assert.Equal("— / 4", state.Rows.Single(row => row.Id == 804).ProgressText);
        Assert.Contains("Unrecorded achievements have unknown status", state.StatusText);

        void Check(int? series, string search, int filter, params int[] expected)
        {
            state.Filter(series, search, filter);
            Assert.Equal(expected, state.Rows.Select(row => row.Id));
        }
        Assert.Equal(new[] { "All statuses", "Completed (including claimed)", "Completed (reward not marked as claimed)", "Claimed", "Incomplete",
            "Unrecorded", "Recorded", "Hidden achievements", "Daily commissions", "Manual entry" }, AchievementOptions.FilterLabels);
        Check(null, "", 0, 801, 802, 803, 804, 990);
        Check(null, "", 1, 801, 803);
        Check(null, "", 2, 803);
        Check(null, "", 3, 801);
        Check(null, "", 4, 802);
        Check(null, "", 5, 804);
        Check(null, "", 6, 801, 802, 803, 990);
        Check(null, "", 7, 801);
        Check(null, "", 8, 802);
        Check(null, "", 9);
        Check(null, "", -1, 801, 802, 803, 804, 990);
        Check(null, "", AchievementOptions.FilterLabels.Count, 801, 802, 803, 804, 990);
        Check(0, "  test ", 4, 802);
        Check(7, "test", 0);
        Check(7, "同名", 0, 803, 804);
        Check(7, "同名", 5, 804);
        Check(state.Groups.Single(group => group.Name == "Unknown series").Id, "990", 0, 990);
        Assert.Equal("Unknown achievement #990", Assert.Single(state.Rows).Name);
        Assert.Equal(4, state.RecordedCount);
        Assert.Equal(summary, state.Groups.First());
    }

    [Fact]
    public async Task BothEditorsOfferOnlyValidStatusesAndUseTheSameCompletionTimeRule()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        await AddArchiveAsync(db, "编辑选项");
        var state = CreateState(db);
        await state.EnterAsync();
        await state.ApplyAsync(await state.PreviewAsync(Sample));

        Assert.Equal(new[] { "Incomplete", "Completed", "Claimed" }, AchievementOptions.EditLabels);
        foreach (var row in state.Rows)
        {
            int expected = row.Id switch { 801 => 2, 803 => 1, _ => 0 };
            Assert.Equal(expected, row.EditIndex);
            Assert.Equal((AchievementStatus)(expected + 1), AchievementOptions.EditStatusAt(row.EditIndex));
            Assert.Equal(row.IsCompleted, AchievementOptions.CanEditTime(row.EditIndex));
            if (row.Record is { Status: not AchievementStatus.Invalid })
                Assert.Equal(row.StatusText, AchievementOptions.EditLabels[row.EditIndex]);
        }

        foreach (int missing in new[] { -1, AchievementOptions.EditLabels.Count })
        {
            Assert.False(AchievementOptions.CanEditTime(missing));
            var status = AchievementOptions.EditStatusAt(missing);
            Assert.Throws<InvalidDataException>(() => state.PreviewEdit(state.Rows[0], status, "0", ""));
        }
    }

    [Fact]
    public async Task ExportsIgnoreFiltersEscapeMarkdownAndOnlyIncludeTheSelectedAccountsRecords()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddArchiveAsync(db, "档案|<测试>[本机]&副本");
        var state = CreateState(db);
        await state.EnterAsync();
        await state.ApplyAsync(await state.PreviewCaptureAsync(new(Sample, "2.1.0", "7.3.0")));
        state.Filter(0, "802", 4);
        Assert.Equal(802, Assert.Single(state.Rows).Id);

        string report = state.ExportMarkdown();
        Assert.Contains(@"档案\|&lt;测试&gt;\[本机\]&amp;副本", report);
        Assert.Contains(@"## 巡游\|一", report);
        Assert.Contains(@"| 801 | 星\|光\\月 | &lt;标记&gt; \[下一行\](说明) | Claimed | 1 / 1 | 5 | 2023-11-15 06:13:20 |", report);
        Assert.Contains("| 802 | 每日挑战 | 完成 Test 委托 | Incomplete | 7 / 10 |", report);
        Assert.Contains("| 803 | 同名 | 第一阶段 | Completed | 0 / 2 | 5 | Completion time unknown |", report);
        Assert.Contains("## Unknown series", report);
        Assert.Contains("| 990 | Unknown achievement #990 |", report);
        Assert.Contains("Yae 2.1.0 · Genshin Impact 7.3.0", report);
        Assert.DoesNotContain("| 804 |", report);
        Assert.DoesNotContain("<标记>", report);

        byte[] export = state.ExportUiaf("1.0.0");
        var rows = UiafCodec.Read(export, account.Uid, DateTimeOffset.UtcNow);
        Assert.Equal([801, 802, 803, 990], rows.Select(row => row.Id));
        Assert.Equal([1L, 7L, 0L, 0L], rows.Select(row => row.Current));
        Assert.All(rows, row => Assert.Equal(DataOrigin.StandardImport, row.Origin));
        Assert.Null(rows[2].CompletedAt);
        Assert.Equal(802, Assert.Single(state.Rows).Id);
    }

    [Fact]
    public async Task ManualEntryPreservesExplicitZeroAndUtcPlusEightTimeAndExportsTheCurrentValue()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddArchiveAsync(db, "手动录入");
        var state = CreateState(db);
        await state.EnterAsync();
        var original = state.Rows.Single(row => row.Id == 802);
        Assert.False(original.IsRecorded);
        Assert.Equal(1, original.EditStatus);
        Assert.Equal("0", original.EditCurrent);
        Assert.Empty(original.EditTime);
        var plan = state.PreviewEdit(original, 2, "0", "2023-11-15 06:13:20");
        Assert.Equal(1, plan.Added);
        Assert.Contains(account.Uid, plan.Confirmation);
        Assert.Contains("802", plan.Confirmation);
        Assert.False(state.HasRecords);
        await state.ApplyAsync(plan);
        var saved = Assert.Single(state.Rows, row => row.IsRecorded);
        Assert.Equal(2, saved.EditStatus);
        Assert.Equal("0 / 10", saved.ProgressText);
        Assert.Equal("2023-11-15 06:13:20", saved.EditTime);
        Assert.Equal(TimeSpan.FromHours(8), saved.Record!.CompletedAt!.Value.Offset);
        Assert.Equal(DataOrigin.UserEntered, saved.Record.Origin);
        Assert.Equal(1, state.CompletedCount);
        Assert.Equal(0, state.RewardTakenCount);
        Assert.Contains("2023-11-15 06:13:20 | Manual entry |", state.ExportMarkdown());
        var exported = Assert.Single(UiafCodec.Read(state.ExportUiaf("1.0"), account.Uid, DateTimeOffset.UtcNow));
        Assert.Equal(1700000000L, exported.CompletedAt!.Value.ToUnixTimeSeconds());
        Assert.Equal(0, exported.Current);
        Assert.Equal(DataOrigin.StandardImport, exported.Origin);

        var clearTime = state.PreviewEdit(saved, saved.EditStatus, saved.EditCurrent, "");
        await state.ApplyAsync(clearTime);
        await state.EnterAsync();
        state.Filter(null, "", 9);
        var cleared = Assert.Single(state.Rows);
        Assert.Equal(802, cleared.Id);
        Assert.Null(cleared.Record!.CompletedAt);
        Assert.True(cleared.IsCompleted);
        Assert.Empty(cleared.EditTime);
        Assert.Equal("Completion time unknown", cleared.TimeText);
        Assert.False(state.PreviewEdit(cleared, cleared.EditStatus, cleared.EditCurrent, cleared.EditTime).CanApply);
        Assert.Null(Assert.Single(UiafCodec.Read(state.ExportUiaf("1.0"), account.Uid, DateTimeOffset.UtcNow)).CompletedAt);
    }

    [Fact]
    public async Task RevertingToUnfinishedDropsTimeAndCollectorAttributionUntilOriginalFileIsExplicitlyChosen()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        await AddArchiveAsync(db, "修订");
        var state = CreateState(db);
        await state.EnterAsync();
        await state.ApplyAsync(await state.PreviewCaptureAsync(new(Sample, "2.1.0", "7.3.0")));
        var row = state.Rows.Single(item => item.Id == 801);
        Assert.Equal(3, row.EditStatus);
        Assert.Equal("2023-11-15 06:13:20", row.EditTime);
        var unchanged = state.PreviewEdit(row, row.EditStatus, row.EditCurrent, row.EditTime);
        Assert.False(unchanged.CanApply);
        await state.ApplyAsync(unchanged);
        Assert.Equal(DataOrigin.LocalCollector, state.Rows.Single(item => item.Id == 801).Record!.Origin);

        await state.ApplyAsync(state.PreviewEdit(row, 1, "0", row.EditTime));
        state.Filter(null, "", 9);
        var edited = Assert.Single(state.Rows);
        Assert.Equal(1, edited.EditStatus);
        Assert.Null(edited.Record!.CompletedAt);
        Assert.Null(edited.Record.CollectorVersion);
        Assert.Null(edited.Record.GameVersion);
        Assert.Equal("Manual entry", edited.SourceText);
        Assert.Equal(0, state.RewardTakenCount);
        Assert.Throws<InvalidDataException>(() => state.PreviewEdit(row, 2, "1", ""));

        var incoming = await state.PreviewAsync(Sample);
        Assert.Equal(801, Assert.Single(incoming.ManualConflicts));
        Assert.Equal(3, incoming.Unchanged);
        Assert.False(incoming.CanApply);
        await state.ApplyAsync(incoming);
        Assert.Equal(1, Assert.Single(state.Rows).EditStatus);
        var accepted = incoming.ReplaceManualConflicts();
        Assert.Empty(accepted.ManualConflicts);
        Assert.Equal(801, Assert.Single(incoming.ManualConflicts));
        await state.ApplyAsync(accepted);
        Assert.Empty(state.Rows);
        state.Filter(null, "801", 0);
        var restored = Assert.Single(state.Rows);
        Assert.Equal(3, restored.EditStatus);
        Assert.Equal("2023-11-15 06:13:20", restored.EditTime);
        Assert.Equal(DataOrigin.StandardImport, restored.Record!.Origin);
        Assert.False((await state.PreviewAsync(Sample)).CanApply);
    }

    [Fact]
    public async Task EditingAnOldRowOrSavingItsPreviewAfterSelectingSameUidInAnotherArchiveIsRejected()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount a = await AddArchiveAsync(db, "副本一");
        GameAccount b = await AddArchiveAsync(db, "副本二");
        var store = new SqliteAchievementStore(db.Database);
        var state = CreateState(db, store);
        await state.SelectArchiveAsync(a.PlayerArchiveId);
        var row = state.Rows.Single(item => item.Id == 802);
        var edit = state.PreviewEdit(row, 1, "7", "");
        await state.SelectArchiveAsync(b.PlayerArchiveId);
        Assert.Equal(a.Uid, b.Uid);
        Assert.Equal(b.Id, state.SelectedAccountId);
        Assert.Throws<InvalidDataException>(() => state.PreviewEdit(row, 1, "7", ""));
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.ApplyAsync(edit));
        Assert.Empty(await store.ReadAsync(a.Id));
        Assert.Empty(await store.ReadAsync(b.Id));
    }

    [Fact]
    public async Task InvalidStatusProgressOrCompletionTimeCannotProduceAChange()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddArchiveAsync(db, "输入验证");
        var store = new SqliteAchievementStore(db.Database);
        var state = CreateState(db, store);
        await state.EnterAsync();
        var row = state.Rows.First();
        foreach (int status in new[] { 0, 4, -1 })
            Assert.Throws<InvalidDataException>(() => state.PreviewEdit(row, status, "0", ""));
        foreach (string current in new[] { "", "-1", "1.5", "4294967296", "NaN" })
            Assert.Throws<InvalidDataException>(() => state.PreviewEdit(row, 2, current, ""));
        foreach (string date in new[]
        {
            "1970-01-01 08:00:00", "2023-02-29 12:00:00", "2023-11-15", "9999-12-31 23:59:59",
        })
            Assert.Throws<InvalidDataException>(() => state.PreviewEdit(row, 3, "1", date));
        Assert.Empty(await store.ReadAsync(account.Id));
        Assert.False(state.HasRecords);
    }

    [Fact]
    public async Task LatePreviewCannotReplaceTheSelectionAndEmptyArchivesClearPreviousRows()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddArchiveAsync(db, "档案一");
        var empty = SqliteRepositoryTestContext.CreateArchive("空档案");
        await db.Archives.AddAsync(empty);
        var store = new ControlledReadStore(new SqliteAchievementStore(db.Database));
        var state = CreateState(db, store);
        await state.SelectArchiveAsync(account.PlayerArchiveId);
        var pending = new TaskCompletionSource<IReadOnlyList<AchievementRecord>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        store.NextRead = pending.Task;
        Task<AchievementPlan> preview = state.PreviewAsync(Sample);
        await state.SelectArchiveAsync(empty.Id);
        pending.SetResult([]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => preview);
        Assert.Equal(empty.Id, state.SelectedArchiveId);
        Assert.Null(state.SelectedAccountId);
        Assert.False(state.HasAccount);
        Assert.Empty(state.Rows);
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.PreviewAsync(Sample));
        Assert.Throws<InvalidOperationException>(state.ExportMarkdown);
    }

    [Fact]
    public async Task CommittedSnapshotSupportsCompleteExportsEvenWhenSubsequentReadsFail()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddArchiveAsync(db, "档案一");
        var store = new ControlledReadStore(new SqliteAchievementStore(db.Database));
        var state = CreateState(db, store);
        await state.EnterAsync();
        await state.ApplyAsync(await state.PreviewAsync(Sample));
        var plan = await state.PreviewAsync("""
            {"info":{"export_app":"Fixture","uiaf_version":"v1.1"},
             "list":[{"id":801,"status":1,"current":0,"timestamp":0},
                     {"id":802,"status":2,"current":10,"timestamp":1700000010},
                     {"id":804,"status":1,"current":3,"timestamp":0}]}
            """u8.ToArray());
        Assert.Equal(801, Assert.Single(plan.Conflicts));
        Assert.Equal(1, plan.Updated);
        Assert.Equal(1, plan.Added);
        store.BlockReads = true;
        await state.ApplyAsync(plan);
        Assert.Equal(5, state.RecordedCount);
        Assert.Equal(3, state.CompletedCount);
        var exported = UiafCodec.Read(state.ExportUiaf("1.0.0"), account.Uid, DateTimeOffset.UtcNow);
        Assert.Equal([801, 802, 803, 804, 990], exported.Select(row => row.Id));
        Assert.Equal([1L, 10L, 0L, 3L, 0L], exported.Select(row => row.Current));
        Assert.Equal(AchievementStatus.RewardTaken, exported[0].Status);
        Assert.Equal(AchievementStatus.Finished, exported[1].Status);
        string report = state.ExportMarkdown();
        Assert.Contains("| 802 | 每日挑战 | 完成 Test 委托 | Completed | 10 / 10 |", report);
        Assert.Contains("| 804 | 同名 | 第二阶段 | Incomplete | 3 / 4 |", report);
        Assert.Contains("| 990 | Unknown achievement #990 |", report);
        store.BlockReads = false;
        await state.EnterAsync();
        Assert.Equal(report, state.ExportMarkdown());
    }

    private sealed class ControlledReadStore(IAchievementStore inner) : IAchievementStore
    {
        public Task<IReadOnlyList<AchievementRecord>>? NextRead { get; set; }
        public bool BlockReads { get; set; }

        public Task<IReadOnlyList<AchievementRecord>> ReadAsync(Guid accountId, CancellationToken cancellationToken = default)
        {
            if (BlockReads) throw new IOException("Synthetic read failure.");
            var next = NextRead;
            NextRead = null;
            return next ?? inner.ReadAsync(accountId, cancellationToken);
        }

        public Task<IReadOnlyList<AchievementCorrection>> ReadCorrectionsAsync(Guid accountId, int achievementId,
            CancellationToken cancellationToken = default) =>
            inner.ReadCorrectionsAsync(accountId, achievementId, cancellationToken);

        public Task ApplyAsync(AchievementPlan plan, CancellationToken cancellationToken = default) =>
            inner.ApplyAsync(plan, cancellationToken);
    }
}
