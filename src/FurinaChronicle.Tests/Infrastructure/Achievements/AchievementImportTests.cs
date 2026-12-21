// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using System.Text.Json;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;
using SQLite;

namespace FurinaChronicle.Tests.Infrastructure.Achievements;

public sealed class AchievementImportTests
{
    private const string Uid = "100000001";
    private const string Unfinished = """{"id":80008,"current":7,"status":1,"timestamp":0}""";
    private const string Finished = """{"id":80008,"current":10,"status":2,"timestamp":1700000000}""";
    private const string Unknown = """{"id":9999999,"current":0,"status":3,"timestamp":253402271999}""";
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 30, 0, TimeSpan.FromHours(8));

    private static byte[] Document(string rows, string version = "v1.1") =>
        Encoding.UTF8.GetBytes($$"""
            {"info":{"export_app":"YaeAchievement","export_app_version":"2.1.0",
                     "uiaf_version":"{{version}}","export_timestamp":1700000001},"list":[{{rows}}]}
            """);

    private static async Task<GameAccount> AddAccountAsync(SqliteRepositoryTestContext db, string name)
    {
        var archive = SqliteRepositoryTestContext.CreateArchive(name);
        await db.Archives.AddAsync(archive);
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id, Uid, GameServerRegion.ChinaOfficial);
        await db.Accounts.AddAsync(account);
        return account;
    }

    [Fact]
    public void Uiaf11_RoundTripKeepsAllStatusesZeroProgressUnknownTimeAndUnknownId()
    {
        var rows = UiafCodec.Read(Document(Unknown + "," + Finished + """
            ,{"id":80001,"current":0,"status":0,"timestamp":0}
            ,{"id":80002,"current":4294967295,"status":1,"timestamp":0}
            """), Uid, Now);
        Assert.Equal([80001, 80002, 80008, 9999999], rows.Select(row => row.Id));
        Assert.Equal([0, 1, 2, 3], rows.Select(row => (int)row.Status));
        Assert.Equal((long)uint.MaxValue, rows[1].Current);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000), rows[2].CompletedAt);
        Assert.True(rows[3].IsCompleted);
        Assert.Equal(0, rows[3].Current);
        Assert.Null(rows[3].CompletedAt);
        Assert.All(rows, row =>
        {
            Assert.Equal(DataOrigin.StandardImport, row.Origin);
            Assert.Null(row.CollectorVersion);
            Assert.Null(row.GameVersion);
            Assert.Equal(Now, row.RecordedAt);
        });

        byte[] exported = UiafCodec.Write(rows.Reverse(), "1.2.3", Now);
        using var json = JsonDocument.Parse(exported);
        var info = json.RootElement.GetProperty("info");
        Assert.Equal("v1.1", info.GetProperty("uiaf_version").GetString());
        Assert.Equal("FurinaChronicle", info.GetProperty("export_app").GetString());
        Assert.Equal("1.2.3", info.GetProperty("export_app_version").GetString());
        Assert.Equal(Now.ToUnixTimeSeconds(), info.GetProperty("export_timestamp").GetInt64());
        Assert.False(info.TryGetProperty("uid", out _));
        var list = json.RootElement.GetProperty("list");
        Assert.All(list.EnumerateArray(), entry =>
            Assert.Equal(["current", "id", "status", "timestamp"],
                entry.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)));
        Assert.Equal([0L, 0L, 1700000000L, 253402271999L],
            list.EnumerateArray().Select(entry => entry.GetProperty("timestamp").GetInt64()));
        Assert.Equal(rows.ToArray(), UiafCodec.Read(exported, Uid, Now).ToArray());
    }

    [Fact]
    public void LegacyWithoutStatusMeansFinishedWithRewardCollectionUnknown()
    {
        const string row = """{"id":80001,"current":0,"timestamp":0}""";
        var legacy = Assert.Single(UiafCodec.Read(Document(row, "v1.0"), Uid, Now));
        Assert.Equal(AchievementStatus.Finished, legacy.Status);
        Assert.Null(legacy.CompletedAt);
        Assert.Equal(0, legacy.Current);
        Assert.Throws<InvalidDataException>(() => UiafCodec.Read(Document(row), Uid, Now));
        Assert.Throws<InvalidDataException>(() => UiafCodec.Read(Document(row, "v1.2"), Uid, Now));
    }

    [Theory]
    [InlineData("""{"id":0,"current":1,"status":2,"timestamp":0}""")]
    [InlineData("""{"id":2147483648,"current":1,"status":2,"timestamp":0}""")]
    [InlineData("""{"id":1,"current":-1,"status":1,"timestamp":0}""")]
    [InlineData("""{"id":1,"current":4294967296,"status":1,"timestamp":0}""")]
    [InlineData("""{"id":1,"current":"1","status":2,"timestamp":0}""")]
    [InlineData("""{"id":1,"current":1,"status":-1,"timestamp":0}""")]
    [InlineData("""{"id":1,"current":1,"status":4,"timestamp":0}""")]
    [InlineData("""{"id":1,"current":1,"status":1,"timestamp":1700000000}""")]
    [InlineData("""{"id":1,"current":1,"status":3,"timestamp":-1}""")]
    [InlineData("""{"id":1,"current":1,"status":2,"timestamp":253402272000}""")]
    [InlineData("""{"id":1,"id":2,"current":1,"status":2,"timestamp":0}""")]
    [InlineData("""{"id":1,"current":1,"status":2,"timestamp":0,"uid":"100000002"}""")]
    [InlineData("null")]
    public void AnyInvalidRowRejectsWholeInput(string invalid) =>
        Assert.Throws<InvalidDataException>(() => UiafCodec.Read(Document(Finished + "," + invalid), Uid, Now));

    [Fact]
    public void ExplicitUidMustMatchAtEveryLevelAndCollectorVersionMustMatchTheCapture()
    {
        const string json = """
            {"uid":"100000001","info":{"uid":100000001,"uiaf_version":"v1.1","export_app":"YaeAchievement",
             "export_app_version":"2.1.0"},"list":[{"uid":100000001,"id":80001,"current":1,"status":3,"timestamp":0}]}
            """;
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        Assert.Single(UiafCodec.Read(bytes, Uid, Now));
        foreach (string changed in new[] { json.Replace("\"100000001\"", "\"100000002\""),
                     json.Replace("\"info\":{\"uid\":100000001", "\"info\":{\"uid\":100000002"),
                     json.Replace("\"uid\":100000001", "\"UID\":100000002"),
                     json.Replace("\"id\":80001", "\"Uid\":100000002,\"id\":80001") })
        {
            Assert.Throws<InvalidDataException>(() => UiafCodec.Read(Encoding.UTF8.GetBytes(changed), Uid, Now));
        }
        Assert.Throws<InvalidDataException>(() =>
            UiafCodec.Read(bytes, Uid, Now, new AchievementCapture(bytes, "2.2.0", "7.3.0")));
    }

    [Fact]
    public void DuplicateIdsRequireMatchingProgressAndCannotBeExportedTwice()
    {
        var row = Assert.Single(UiafCodec.Read(Document(Finished + "," + Finished), Uid, Now));
        Assert.Throws<InvalidDataException>(() => UiafCodec.Read(Document(Finished + "," + Unfinished), Uid, Now));
        Assert.Throws<InvalidDataException>(() => UiafCodec.Write([row, row], "1.2.3", Now));
    }

    [Fact]
    public async Task CaptureReimportAndReopenPreserveProvenanceAndIsolateSameUidAcrossArchives()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount a = await AddAccountAsync(db, "A");
        GameAccount b = await AddAccountAsync(db, "B");
        var store = new SqliteAchievementStore(db.Database);
        byte[] input = Document(Finished + "," + Unknown);
        var capture = new AchievementCapture(input, "2.1.0", "7.3.0");
        var plan = await AchievementPlan.PrepareAsync(store, a, "A", [], Now, capture: capture);
        Assert.Equal(2, plan.Added);
        Assert.Empty(await store.ReadAsync(a.Id));
        await store.ApplyAsync(plan);
        var replay = await AchievementPlan.PrepareAsync(store, a, "A", input, Now.AddDays(1));
        Assert.False(replay.CanApply);
        Assert.Equal(2, replay.Unchanged);
        await store.ApplyAsync(replay);
        Assert.Empty(await store.ReadAsync(b.Id));
        await store.ApplyAsync(await AchievementPlan.PrepareAsync(store, b, "B", Document(Unfinished), Now));
        await db.Database.DisposeAsync();

        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        var reader = new SqliteAchievementStore(reopened);
        var records = await reader.ReadAsync(a.Id);
        Assert.Equal(plan.Changes.Select(change => change.After), records);
        Assert.All(records, record =>
        {
            Assert.Equal(DataOrigin.LocalCollector, record.Origin);
            Assert.Equal("2.1.0", record.CollectorVersion);
            Assert.Equal("7.3.0", record.GameVersion);
            Assert.Equal(Now.Offset, record.RecordedAt.Offset);
        });
        var other = Assert.Single(await reader.ReadAsync(b.Id));
        Assert.Equal(AchievementStatus.Unfinished, other.Status);
        Assert.Equal(DataOrigin.StandardImport, other.Origin);
        using var raw = db.OpenRawConnection();
        Assert.Equal(2, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM DataChangeSets"));
        Assert.Equal(3, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM EntityChanges WHERE EntityKind='achievement'"));
        Assert.Equal(2, raw.ExecuteScalar<int>("""
            SELECT s.AffectedRecordCount FROM DataChangeSets s
            JOIN DataChangeSetArchives a ON s.ChangeSetId = a.ChangeSetId
            WHERE a.ArchiveId = ? AND s.Origin = ? AND s.OperationKind = ?
            """, a.PlayerArchiveId.ToString("D"), (int)DataOrigin.LocalCollector, (int)DataChangeOperationKind.Import));
        Assert.Equal(0, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM UndoMaterials"));
    }

    [Fact]
    public async Task AdvanceIsAtomicAndRegressionsOrConflictingTimesKeepEntireExistingRecord()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var account = await AddAccountAsync(db, "A");
        var store = new SqliteAchievementStore(db.Database);
        Task<AchievementPlan> Prepare(string rows) =>
            AchievementPlan.PrepareAsync(store, account, "A", Document(rows), Now);
        await store.ApplyAsync(await Prepare(Unfinished + "," + Unknown));
        var next = await Prepare(Finished);
        Assert.Equal(1, next.Updated);
        await store.ApplyAsync(next);
        var baseline = await store.ReadAsync(account.Id);
        Assert.Equal(2, baseline.Count);
        foreach (string conflict in new[]
        {
            Unfinished,
            Finished.Replace("1700000000", "1700000001"),
            Finished.Replace("1700000000", "0"),
            Finished.Replace("\"current\":10", "\"current\":9"),
        })
        {
            var plan = await Prepare(conflict);
            Assert.Equal(80008, Assert.Single(plan.Conflicts));
            Assert.False(plan.CanApply);
            await store.ApplyAsync(plan);
        }
        Assert.Equal(baseline.ToArray(), (await store.ReadAsync(account.Id)).ToArray());
        using var raw = db.OpenRawConnection();
        Assert.Equal(2, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM DataChangeSets"));
        Assert.Equal(1, raw.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM EntityChanges WHERE EntityKind='achievement' AND ChangeKind=?",
            (int)EntityChangeKind.Update));
    }

    [Fact]
    public async Task CancelledAndStalePreviewsLeaveNoExtraWrites()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var account = await AddAccountAsync(db, "A");
        var store = new SqliteAchievementStore(db.Database);
        byte[] input = Document(Unfinished);
        var cancelled = new CancellationToken(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AchievementPlan.PrepareAsync(store, account, "A", input, Now, cancelled));
        var stale = await AchievementPlan.PrepareAsync(store, account, "A", input, Now);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ApplyAsync(stale, cancelled));
        Assert.Empty(await store.ReadAsync(account.Id));
        await store.ApplyAsync(await AchievementPlan.PrepareAsync(store, account, "A", Document(Unknown), Now));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ApplyAsync(stale));
        Assert.Equal(9999999, Assert.Single(await store.ReadAsync(account.Id)).Id);
        using var raw = db.OpenRawConnection();
        Assert.Equal(1, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM DataChangeSets"));
    }

    [Fact]
    public async Task ManualEditRejectsBaselineWithOnlyTheOffsetChanged()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddAccountAsync(db, "A");
        var store = new SqliteAchievementStore(db.Database);
        await store.ApplyAsync(await AchievementPlan.PrepareAsync(store, account, "A", Document(Finished), Now));
        var record = Assert.Single(await store.ReadAsync(account.Id));
        var edit = record with { Origin = DataOrigin.UserEntered, Status = AchievementStatus.RewardTaken };
        foreach (var changed in new[]
        {
            record with { RecordedAt = record.RecordedAt.ToUniversalTime() },
            record with { CompletedAt = record.CompletedAt!.Value.ToOffset(Now.Offset) }
        })
        {
            var stale = AchievementPlan.PrepareEdit(account, "A", [changed], edit);
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.ApplyAsync(stale));
        }
        Assert.Equal(record, Assert.Single(await store.ReadAsync(account.Id)));
    }

    [Fact]
    public void ManualPlansRejectForgedSourcesCollectorVersionsInvalidStatusesAndFutureTimes()
    {
        GameAccount account = SqliteRepositoryTestContext.CreateAccount(Guid.NewGuid());
        var edit = new AchievementRecord(80008, 7, AchievementStatus.Finished, null, Now, DataOrigin.UserEntered);
        foreach (var invalid in new[]
        {
            edit with { Origin = DataOrigin.StandardImport },
            edit with { Origin = DataOrigin.LocalCollector, CollectorVersion = "1.0", GameVersion = "7.3" },
            edit with { CollectorVersion = "1.0", GameVersion = "7.3" },
            edit with { Status = AchievementStatus.Invalid },
            edit with { CompletedAt = Now.AddSeconds(1) },
        })
            Assert.Throws<InvalidDataException>(() => AchievementPlan.PrepareEdit(account, "A", [], invalid));
    }

    [Fact]
    public async Task ManualCorrectionIsAuditedOnceAndAnUnchangedEditKeepsCollectorProvenance()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddAccountAsync(db, "A");
        var store = new SqliteAchievementStore(db.Database);
        var capture = new AchievementCapture(Document(Finished), "2.1.0", "7.3.0");
        await store.ApplyAsync(await AchievementPlan.PrepareAsync(store, account, "A", [], Now, capture: capture));
        var baseline = await store.ReadAsync(account.Id);
        var original = Assert.Single(baseline);
        var manual = original with
        {
            Origin = DataOrigin.UserEntered, RecordedAt = Now.AddHours(1),
            CollectorVersion = null, GameVersion = null,
        };
        var noChange = AchievementPlan.PrepareEdit(account, "A", baseline, manual);
        Assert.False(noChange.CanApply);
        await store.ApplyAsync(noChange);
        Assert.Equal(original, Assert.Single(await store.ReadAsync(account.Id)));
        string before;
        using (var inspect = db.OpenRawConnection())
            before = inspect.ExecuteScalar<string>("SELECT Payload FROM AchievementRecords");
        var corrected = manual with { Current = 7, Status = AchievementStatus.Unfinished, CompletedAt = null };
        var edit = AchievementPlan.PrepareEdit(account, "A", baseline, corrected);
        Assert.Equal(original, Assert.Single(edit.Changes).Before);
        Assert.Equal(DataOrigin.UserEntered, edit.Origin);
        await store.ApplyAsync(edit);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ApplyAsync(edit));

        await db.Database.DisposeAsync();
        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(db.DatabasePath));
        var current = Assert.Single(await new SqliteAchievementStore(reopened).ReadAsync(account.Id));
        Assert.Equal(corrected, current);
        Assert.Equal(corrected.RecordedAt.Offset, current.RecordedAt.Offset);
        using var raw = db.OpenRawConnection();
        Assert.Equal(1, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM AchievementCorrections"));
        Assert.Equal(before, raw.ExecuteScalar<string>("SELECT BeforePayload FROM AchievementCorrections"));
        Assert.Equal(raw.ExecuteScalar<string>("SELECT Payload FROM AchievementRecords"),
            raw.ExecuteScalar<string>("SELECT AfterPayload FROM AchievementCorrections"));
        Assert.Equal(2, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM DataChangeSets"));
        Assert.Equal(1, raw.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM DataChangeSets WHERE OperationKind=? AND Origin=? AND AffectedRecordCount=1",
            (int)DataChangeOperationKind.Correction, (int)DataOrigin.UserEntered));
        Assert.Equal(0, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM UndoMaterials"));
        raw.Execute("PRAGMA foreign_keys=ON");
        raw.Execute("DELETE FROM AchievementRecords WHERE GameAccountId=?", account.Id.ToString("D"));
        Assert.Equal(0, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM AchievementCorrections"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplacingManualConflictsRequiresSeparateAuthorizationAndPreservesOrdinaryConflicts(bool local)
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddAccountAsync(db, "A");
        var store = new SqliteAchievementStore(db.Database);
        await store.ApplyAsync(await AchievementPlan.PrepareAsync(store, account, "A", Document(Unknown), Now));
        var edit = new AchievementRecord(80008, 7, AchievementStatus.Unfinished, null, Now, DataOrigin.UserEntered);
        await store.ApplyAsync(AchievementPlan.PrepareEdit(account, "A", await store.ReadAsync(account.Id), edit));

        // Even a normal advance must not silently replace a player correction.
        byte[] incoming = Document(Finished + "," + """{"id":9999999,"current":0,"status":1,"timestamp":0}""");
        AchievementCapture? capture = local ? new(incoming, "2.1.0", "7.3.0") : null;
        Task<AchievementPlan> Prepare() => AchievementPlan.PrepareAsync(
            store, account, "A", incoming, Now.AddDays(1), capture: capture);
        var preview = await Prepare();
        Assert.Equal(80008, Assert.Single(preview.ManualConflicts));
        Assert.Contains(9999999, preview.Conflicts);
        Assert.False(preview.CanApply);
        await store.ApplyAsync(preview);
        Assert.Equal(edit, (await store.ReadAsync(account.Id)).Single(row => row.Id == edit.Id));

        var authorized = preview.ReplaceManualConflicts();
        Assert.NotSame(preview, authorized);
        Assert.False(preview.CanApply);
        Assert.Equal(80008, Assert.Single(preview.ManualConflicts));
        Assert.Equal(80008, Assert.Single(authorized.Changes).After.Id);
        Assert.Contains(9999999, authorized.Conflicts);
        await store.ApplyAsync(authorized);
        var saved = await store.ReadAsync(account.Id);
        var replaced = saved.Single(row => row.Id == edit.Id);
        Assert.Equal(local ? DataOrigin.LocalCollector : DataOrigin.StandardImport, replaced.Origin);
        Assert.Equal(AchievementStatus.Finished, replaced.Status);
        Assert.Equal(10, replaced.Current);
        Assert.Equal(AchievementStatus.RewardTaken, saved.Single(row => row.Id == 9999999).Status);
        var repeat = await Prepare();
        Assert.Equal(1, repeat.Unchanged);
        Assert.Empty(repeat.ManualConflicts);
        Assert.False(repeat.CanApply);
        using var raw = db.OpenRawConnection();
        Assert.Equal(2, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM AchievementCorrections"));
        Assert.Equal(1, raw.ExecuteScalar<int>("""
            SELECT COUNT(*) FROM AchievementCorrections c1
            JOIN AchievementCorrections c2 ON c2.BeforePayload = c1.AfterPayload
            JOIN AchievementRecords r ON r.Payload = c2.AfterPayload
            WHERE c1.BeforePayload IS NULL AND r.AchievementId = 80008
            """));
        Assert.Equal(3, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM DataChangeSets"));
    }

    [Fact]
    public async Task IdenticalImportRetainsManualSourceAndOldAuthorizationCannotOverwriteANewerCorrection()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddAccountAsync(db, "A");
        var store = new SqliteAchievementStore(db.Database);
        var manual = new AchievementRecord(80008, 10, AchievementStatus.Finished,
            DateTimeOffset.FromUnixTimeSeconds(1700000000), Now, DataOrigin.UserEntered);
        await store.ApplyAsync(AchievementPlan.PrepareEdit(account, "A", [], manual));
        var same = await AchievementPlan.PrepareAsync(store, account, "A", Document(Finished), Now);
        Assert.Equal(1, same.Unchanged);
        Assert.Empty(same.ManualConflicts);
        await store.ApplyAsync(same);
        Assert.Equal(manual, Assert.Single(await store.ReadAsync(account.Id)));

        var preview = await AchievementPlan.PrepareAsync(store, account, "A", Document(Unfinished), Now);
        var replace = preview.ReplaceManualConflicts();
        Assert.Equal(AchievementStatus.Unfinished, Assert.Single(replace.Changes).After.Status);
        var newer = manual with { Status = AchievementStatus.RewardTaken, RecordedAt = Now.AddDays(1) };
        await store.ApplyAsync(AchievementPlan.PrepareEdit(account, "A", [manual], newer));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ApplyAsync(replace));
        Assert.Equal(newer, Assert.Single(await store.ReadAsync(account.Id)));
        using var raw = db.OpenRawConnection();
        Assert.Equal(2, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM AchievementCorrections"));
        Assert.Equal(2, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM DataChangeSets"));
    }

    [Fact]
    public async Task CorrectionLogFailureRollsBackThePlayerEditAndOperation()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddAccountAsync(db, "A");
        var store = new SqliteAchievementStore(db.Database);
        var edit = new AchievementRecord(80008, 7, AchievementStatus.Unfinished, null, Now, DataOrigin.UserEntered);
        var plan = AchievementPlan.PrepareEdit(account, "A", [], edit);
        using var raw = db.OpenRawConnection();
        raw.Execute("""
            CREATE TRIGGER RejectCorrection BEFORE INSERT ON AchievementCorrections
            BEGIN SELECT RAISE(ABORT, 'synthetic failure'); END;
            """);
        await Assert.ThrowsAsync<SQLiteException>(() => store.ApplyAsync(plan));
        Assert.Empty(await store.ReadAsync(account.Id));
        Assert.Equal(0, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM DataChangeSets"));
        Assert.Equal(0, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM AchievementCorrections"));
    }

    [Fact]
    public async Task SecondInsertFailureRollsBackFactsAndChangeSet()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var account = await AddAccountAsync(db, "A");
        var store = new SqliteAchievementStore(db.Database);
        var plan = await AchievementPlan.PrepareAsync(store, account, "A", Document(Finished + "," + Unknown), Now);
        using var raw = db.OpenRawConnection();
        raw.Execute("""
            CREATE TRIGGER RejectSecondAchievement BEFORE INSERT ON AchievementRecords
            WHEN NEW.AchievementId = 9999999 BEGIN SELECT RAISE(ABORT, 'synthetic failure'); END;
            """);
        await Assert.ThrowsAsync<SQLiteException>(() => store.ApplyAsync(plan));
        Assert.Empty(await store.ReadAsync(account.Id));
        Assert.Equal(0, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM DataChangeSets"));
        Assert.Equal(0, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM DataChangeSetArchives"));
        Assert.Equal(0, raw.ExecuteScalar<int>("SELECT COUNT(*) FROM EntityChanges"));
    }
}
