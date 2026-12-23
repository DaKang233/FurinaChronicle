// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Chronicle;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Infrastructure.Chronicle;
using FurinaChronicle.Presentation.Chronicle;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Services.Chronicle;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;

namespace FurinaChronicle.Tests.Infrastructure.Achievements;

public sealed class SqliteAchievementChronicleTests
{
    [Theory]
    [InlineData(ChronicleScopeKind.Account)]
    [InlineData(ChronicleScopeKind.Archive)]
    public async Task ImportPreservesOpenPagesAndManualRegressionInvalidatesOnlyAffectedScopes(ChronicleScopeKind kind)
    {
        await using var db = SqliteRepositoryTestContext.Create();
        GameAccount account = await AddAccountAsync("A");
        GameAccount independentCopy = await AddAccountAsync("B");
        var store = new SqliteAchievementStore(db.Database);
        var chronicle = new SqliteChronicleQueryService(db.Database, db.Gacha, db.Accounts, db.AtomicGacha);
        ChronicleQuery query = Query(account);
        ChronicleQuery other = Query(independentCopy);
        var now = DateTimeOffset.Parse("2026-12-01T10:00:00+08:00");
        byte[] uiaf = """
            {"info":{"export_app":"fixture","uiaf_version":"v1.1"},"list":[
                {"id":84001,"current":1,"status":3,"timestamp":1700000000},
                {"id":84415,"current":1,"status":2,"timestamp":1700000001}]}
            """u8.ToArray();

        ChroniclePage empty = await chronicle.QueryAsync(query);
        await store.ApplyAsync(await AchievementPlan.PrepareAsync(store, independentCopy, "B", uiaf, now));
        ChroniclePage independent = await chronicle.QueryAsync(other);
        Assert.NotNull(independent.NextCursor);
        await store.ApplyAsync(await AchievementPlan.PrepareAsync(store, account, "A", uiaf, now));
        ChroniclePage first = await chronicle.QueryAsync(query);
        Assert.NotEqual(empty.GenerationId, first.GenerationId);
        Assert.NotNull(first.NextCursor);
        Assert.Equal(ChronicleEntryKind.AchievementUnlocked, Assert.Single(first.Entries).Kind);
        var card = ChronicleEntryDisplay.FromEntry(first.Entries[0]);
        Assert.Equal("Achievement unlocked: 寄自彼岸的昨日", card.Title);
        Assert.Equal(ChronicleDomain.Achievement, card.Card.Domain);
        Assert.False(string.IsNullOrWhiteSpace(card.Card.AchievementSeriesIcon));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000001), card.SortAtUtc);

        await store.ApplyAsync(await AchievementPlan.PrepareAsync(store, account, "A", uiaf, now.AddMinutes(1)));
        Assert.Equal(first.GenerationId, (await chronicle.QueryAsync(query)).GenerationId);
        var added = new AchievementRecord(84002, 1, AchievementStatus.RewardTaken,
            DateTimeOffset.FromUnixTimeSeconds(1700000002), now, DataOrigin.StandardImport);
        await store.ApplyAsync(await AchievementPlan.PrepareExternalAsync(store, account, "胡桃", [added], default));
        ChroniclePage second = await chronicle.QueryAsync(query with { Cursor = first.NextCursor });
        Assert.Equal(ChronicleQueryError.None, second.Error);
        Assert.Equal(first.GenerationId, second.GenerationId);
        Assert.Single(second.Entries);
        Assert.Null(second.NextCursor);
        ChroniclePage refreshed = await chronicle.QueryAsync(query);
        Assert.NotEqual(first.GenerationId, refreshed.GenerationId);
        Assert.NotNull(refreshed.NextCursor);

        var unfinished = new AchievementRecord(84415, 0, AchievementStatus.Unfinished, null, now, DataOrigin.UserEntered);
        await store.ApplyAsync(AchievementPlan.PrepareEdit(account, "A", await store.ReadAsync(account.Id), unfinished));
        using var raw = db.OpenRawConnection();
        foreach (ChroniclePage stale in new[] { first, refreshed })
        {
            ChroniclePage invalid = await chronicle.QueryAsync(query with { Cursor = stale.NextCursor });
            Assert.Equal(ChronicleQueryError.CursorInvalidated, invalid.Error);
            Assert.Equal(0, raw.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM ChronicleEntries WHERE GenerationId = ?", stale.GenerationId));
        }
        ChroniclePage current = await chronicle.QueryAsync(query with { PageSize = 10 });
        Assert.Equal(2, current.Entries.Count);
        Assert.DoesNotContain(current.Entries, entry => entry.EntryId == first.Entries[0].EntryId);
        ChroniclePage unaffected = await chronicle.QueryAsync(other with { PageSize = 10 });
        Assert.Equal(independent.GenerationId, unaffected.GenerationId);
        Assert.Equal(2, unaffected.Entries.Count);

        ChronicleQuery Query(GameAccount target) => new(
            new(kind, kind == ChronicleScopeKind.Account ? target.Id : target.PlayerArchiveId),
            new(ChronicleTimeline.Main), new(IncludeUndated: true), PageSize: 1);

        async Task<GameAccount> AddAccountAsync(string name)
        {
            PlayerArchive archive = SqliteRepositoryTestContext.CreateArchive(name);
            await db.Archives.AddAsync(archive);
            GameAccount copy = SqliteRepositoryTestContext.CreateAccount(archive.Id);
            await db.Accounts.AddAsync(copy);
            return copy;
        }
    }
}
