// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Infrastructure.ThirdParty;
using FurinaChronicle.Infrastructure.TravelersDiary;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;
using SQLite;

namespace FurinaChronicle.Tests.Infrastructure.ThirdParty;

public sealed class StarwardDiaryImportTests
{
    private static readonly DateTimeOffset Imported = new(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(8));

    private static async Task<GameAccount> AddAccountAsync(SqliteRepositoryTestContext context)
    {
        var archive = SqliteRepositoryTestContext.CreateArchive();
        await context.Archives.AddAsync(archive);
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id);
        await context.Accounts.AddAsync(account);
        return account;
    }

    private static DiaryMonth External(int month)
    {
        var sample = DiarySample.Create();
        var entries = sample.Entries.Select(e => e with { Time = e.Time.AddMonths(month - sample.Month) }).ToArray();
        var repeated = entries.First(e => e.Currency == DiaryCurrency.Mora);
        return DiaryMonth.FromStarward(sample.Year, month,
            sample.Total with { Mora = sample.Total.Mora + repeated.Amount }, sample.Previous,
            sample.PrimogemsLevel, sample.PrimogemsRate, sample.MoraRate, sample.Sources,
            [.. entries, repeated], Imported);
    }

    private static async Task<ThirdPartyPlan> PreviewAsync(FurinaDatabase db, GameAccount target,
        params DiaryMonth[] months)
    {
        using var source = new SQLiteConnection(":memory:");
        var buffer = new ThirdPartyBuffer(source, ThirdPartySource.Starward, Imported);
        foreach (var month in months) buffer.Diary(target.Uid, month);
        Assert.Empty(buffer.Skipped);
        var scan = new ThirdPartyScan(new(ThirdPartySource.Starward, "sample.db"), buffer.Groups, buffer.Skipped);
        var importer = new ThirdPartyImporter(db, new SqliteGachaAtomicChangeStore(db));
        return Assert.Single(await importer.PreviewAsync(scan,
            [new(Assert.Single(scan.Groups), target, ThirdPartyDomain.Diary)]));
    }

    [Fact]
    public async Task ReopenPreservesSourceAndRepeatedEntriesAndRescanIgnoresOnlyImportTime()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var account = await AddAccountAsync(context);
        var otherArchive = await AddAccountAsync(context);
        var month = External(10);
        var plan = await PreviewAsync(context.Database, account, month);
        Assert.Equal((1, 0, 0), (plan.Changes, plan.Duplicates, plan.Conflicts));
        Assert.Equal(new ThirdPartyResult(1), await plan.ApplyAsync());
        await context.Database.DisposeAsync();

        await using var reopened = new FurinaDatabase(new SqliteDatabaseOptions(context.DatabasePath));
        var store = new SqliteTravelersDiaryStore(reopened);
        var saved = Assert.Single(await store.ReadAsync(account.Id));
        Assert.True(saved.IsComplete());
        Assert.Equal(Imported, saved.StarwardImportedAt);
        Assert.Equal(Imported.Offset, saved.StarwardImportedAt?.Offset);
        Assert.Equal(default, saved.AsOf);
        Assert.Equal(default, saved.FetchedAt);
        Assert.Null(saved.Today);
        Assert.Null(saved.Yesterday);
        Assert.Equal(month.Total, saved.Total);
        Assert.Equal(month.Previous, saved.Previous);
        Assert.Equal(month.Sources.ToArray(), saved.Sources.ToArray());
        Assert.Equal(month.Entries.ToArray(), saved.Entries.ToArray());
        Assert.Empty(await store.ReadAsync(otherArchive.Id));

        var rescan = month with { StarwardImportedAt = Imported.AddDays(1) };
        var retry = await PreviewAsync(reopened, account, rescan);
        Assert.Equal((0, 1, 0), (retry.Changes, retry.Duplicates, retry.Conflicts));
        Assert.Equal(new ThirdPartyResult(0), await retry.ApplyAsync());
        var changed = rescan with { Entries = [rescan.Entries[0] with { Time = rescan.Entries[0].Time.AddSeconds(1) },
            .. rescan.Entries.Skip(1)] };
        var conflict = await PreviewAsync(reopened, account, changed);
        Assert.Equal((0, 0, 1), (conflict.Changes, conflict.Duplicates, conflict.Conflicts));
        Assert.Equal(new ThirdPartyResult(0), await conflict.ApplyAsync());
        var unchanged = Assert.Single(await store.ReadAsync(account.Id));
        Assert.Equal(Imported, unchanged.StarwardImportedAt);
        Assert.Equal(month.Entries.ToArray(), unchanged.Entries.ToArray());
        using var audit = context.OpenRawConnection();
        Assert.Equal(1, audit.ExecuteScalar<int>("""
            SELECT COUNT(*) FROM EntityChanges e JOIN DataChangeSets c ON e.ChangeSetId = c.ChangeSetId
            JOIN DataChangeSetArchives a ON a.ChangeSetId = c.ChangeSetId
            WHERE e.EntityKind = 'travelers_diary' AND e.ChangeKind = ? AND c.Origin = ?
              AND c.OperationKind = ? AND a.ArchiveId = ? AND c.AffectedRecordCount = 1
            """, (int)EntityChangeKind.Insert, (int)DataOrigin.StandardImport,
            (int)DataChangeOperationKind.Import, account.PlayerArchiveId.ToString("D")));
    }

    [Fact]
    public async Task OfficialSaveReplacesExternalMonthEvenWhenImportedLaterAndSubsequentImportOnlyFillsMissingMonths()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var account = await AddAccountAsync(context);
        var plan = await PreviewAsync(context.Database, account, External(10));
        Assert.Equal(new ThirdPartyResult(1), await plan.ApplyAsync());
        var official = DiarySample.Create();
        Assert.True(official.FetchedAt < Imported);
        var store = new SqliteTravelersDiaryStore(context.Database);
        await store.SaveAsync(account.PlayerArchiveId, account.Id, [official]);
        var import = await PreviewAsync(context.Database, account, External(9), External(10));
        Assert.Equal((1, 0, 1), (import.Changes, import.Duplicates, import.Conflicts));
        Assert.Equal(new ThirdPartyResult(1), await import.ApplyAsync());
        var saved = await store.ReadAsync(account.Id);
        Assert.Equal([202610, 202609], saved.Select(m => m.YearMonth));
        Assert.Null(saved[0].StarwardImportedAt);
        Assert.Equal(official.FetchedAt, saved[0].FetchedAt);
        Assert.Equal(official.Today, saved[0].Today);
        Assert.Equal(official.Entries.ToArray(), saved[0].Entries.ToArray());
        Assert.Equal(Imported, saved[1].StarwardImportedAt);
    }

    [Fact]
    public async Task OfficialSaveAfterPreviewRollsBackEarlierInsertAndEveryAuditRowInBatch()
    {
        await using var context = SqliteRepositoryTestContext.Create();
        var account = await AddAccountAsync(context);
        var plan = await PreviewAsync(context.Database, account, External(9), External(10));
        Assert.Equal(2, plan.Changes);
        var store = new SqliteTravelersDiaryStore(context.Database);
        var official = DiarySample.Create();
        await store.SaveAsync(account.PlayerArchiveId, account.Id, [official]);
        var result = await plan.ApplyAsync();
        Assert.Equal(0, result.Written);
        Assert.NotNull(result.Error);
        var saved = Assert.Single(await store.ReadAsync(account.Id));
        Assert.Equal(official.YearMonth, saved.YearMonth);
        Assert.Equal(official.FetchedAt, saved.FetchedAt);
        Assert.Null(saved.StarwardImportedAt);
        using var audit = context.OpenRawConnection();
        Assert.Equal(0, audit.ExecuteScalar<int>("SELECT COUNT(*) FROM EntityChanges WHERE EntityKind='travelers_diary'"));
        Assert.Equal(0, audit.ExecuteScalar<int>("SELECT COUNT(*) FROM DataChangeSets WHERE Origin=?",
            (int)DataOrigin.StandardImport));
        Assert.Equal(0, audit.ExecuteScalar<int>("SELECT COUNT(*) FROM DataChangeSetArchives"));
    }
}
