// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Infrastructure.Inventory;
using FurinaChronicle.Infrastructure.Metadata;
using FurinaChronicle.Presentation;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Inventory;
using FurinaChronicle.Tests.Infrastructure.Inventory;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Presentation;

public sealed class BagHistoryStateTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 1, 4, 0, 0, TimeSpan.FromHours(8));

    private static BagHistoryState Open(SqliteRepositoryTestContext db, IBagSnapshotStore? store = null) =>
        new(new(db.Archives), new(db.Archives, db.Accounts), store ?? new SqliteBagSnapshotStore(db.Database), new EmbeddedBagCatalog());

    private static async Task<GameAccount> AddOwner(SqliteRepositoryTestContext db, string name)
    {
        var archive = SqliteRepositoryTestContext.CreateArchive(name);
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id, displayName: "Test | Player");
        await db.Archives.AddAsync(archive);
        await db.Accounts.AddAsync(account);
        return account;
    }

    [Fact]
    public async Task AlwaysRequiresExplicitSelectionAndKeepsDuplicateRolesSeparate()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var state = Open(db);
        await state.EnterAsync();
        Assert.Empty(state.Archives);
        var first = await AddOwner(db, "A");
        var second = await AddOwner(db, "B");
        var empty = SqliteRepositoryTestContext.CreateArchive("C");
        await db.Archives.AddAsync(empty);
        Assert.Equal(first.GameRoleIdentityId, second.GameRoleIdentityId);
        var store = new SqliteBagSnapshotStore(db.Database);
        await store.AppendAsync(first, BagCollectionTests.Sample(first));
        await state.SelectArchiveAsync(first.PlayerArchiveId);
        Assert.Null(state.Target);
        Assert.Empty(state.Rows);
        await state.SelectAccountAsync(first.Id);
        Assert.True(state.HasRecords);
        var oldCard = state.Rows[0];
        await state.EnterAsync();
        Assert.Equal(first.Id, state.SelectedAccountId);
        await state.SelectArchiveAsync(second.PlayerArchiveId);
        Assert.Null(state.Target);
        Assert.Empty(state.Observations);
        Assert.Throws<InvalidOperationException>(() => state.Details(oldCard));
        await state.SelectAccountAsync(second.Id);
        Assert.False(state.HasRecords);
        Assert.Empty(state.Rows);
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.ExportMarkdownAsync());
        await state.SelectArchiveAsync(empty.Id);
        Assert.Empty(state.Accounts);
        Assert.Null(state.Target);
    }

    [Fact]
    public async Task CardsUseCatalogOrderAndTheFilterDoesNotChangeCoverageOrReports()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var owner = await AddOwner(db, "[A] | data");
        var store = new SqliteBagSnapshotStore(db.Database);
        var first = BagCollectionTests.Sample(owner, quantity: 8, observedAt: Start);
        var second = BagCollectionTests.Sample(owner, count: 7, quantity: 15, observedAt: Start.AddHours(2));
        await store.AppendAsync(owner, second);
        await store.AppendAsync(owner, first);
        var state = Open(db);
        await state.SelectArchiveAsync(owner.PlayerArchiveId);
        await state.SelectAccountAsync(owner.Id);
        Assert.Equal(second.SnapshotId, state.SelectedObservationId);
        Assert.Null(state.EarlierObservationId);
        await state.SelectAsync([second.SnapshotId, first.SnapshotId]);
        Assert.Equal(first.SnapshotId, state.EarlierObservationId);
        Assert.Equal(AppLanguage.Text("Item difference"), state.DifferenceHeader);
        Assert.Equal(7, state.Rows.Count(row => row.Change == "+7"));
        Assert.Equal(2, state.Rows.Count(row => row.Quantity is null && row.Change == "—"));
        var cards = state.Items(BagCategory.All, null, BagSort.Rarity);
        Assert.Equal(["104003", "104303", "104002", "104013", "104302", "104001", "104012", "104301", "104011"],
            cards.Select(row => row.ItemId));
        Assert.Equal([4, 4, 3, 3, 3, 2, 2, 2, 1], cards.Select(row => row.Rarity));
        var missing = Assert.Single(state.Items(BagCategory.All, " 104303 ", BagSort.Name));
        Assert.Equal("UI_ItemIcon_104303", missing.Icon);
        Assert.Equal("item_background_4.png", missing.Background);
        Assert.Contains(state.Details(missing).Lines, line => line.Value == AppLanguage.Text("Unknown"));
        Assert.Equal(3, state.Items(BagCategory.All, "1043", BagSort.Name).Count);
        Assert.Single(state.Items(BagCategory.All, missing.Name.ToUpperInvariant(), BagSort.Rarity));
        Assert.Empty(state.Items(BagCategory.All, "no such material", BagSort.Quantity));
        Assert.All(state.Items(BagCategory.All, "", BagSort.Quantity).TakeLast(2), row => Assert.Null(row.Quantity));
        var report = await state.ExportMarkdownAsync();
        Assert.Contains(@"\[A\] \| data", report);
        Assert.Contains(@"Test \| Player", report);
        Assert.Contains(first.SnapshotId.ToString("D"), report);
        Assert.Contains(second.SnapshotId.ToString("D"), report);
        Assert.Contains("104001", report);
        Assert.Contains("104303", report);
        Assert.Contains(state.ComparisonNote, report);
        await state.SelectAsync([first.SnapshotId]);
        Assert.Empty(state.Intervals);
        Assert.All(state.Rows, row => Assert.Equal("—", row.Change));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => state.SelectIntervalAsync(1));
    }

    [Fact]
    public async Task EqualInstantsNeverCompareAndConfirmedZerosRemainVisible()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var owner = await AddOwner(db, "History");
        var first = BagCollectionTests.Sample(owner, quantity: 3, observedAt: Start);
        var firstOther = BagCollectionTests.Sample(owner, quantity: 3, observedAt: Start.ToUniversalTime());
        var last = BagCollectionTests.Sample(owner, quantity: 0, observedAt: Start.AddMinutes(1));
        var store = new SqliteBagSnapshotStore(db.Database);
        foreach (var sample in new[] { first, firstOther, last }) await store.AppendAsync(owner, sample);
        var state = Open(db);
        await state.SelectArchiveAsync(owner.PlayerArchiveId);
        await state.SelectAccountAsync(owner.Id);
        Assert.Equal(3, state.Observations.Count);
        await state.SelectAsync([first.SnapshotId, last.SnapshotId]);
        Assert.Single(state.Intervals);
        Assert.Equal(AppLanguage.Text("Net change"), state.DifferenceHeader);
        Assert.All(state.Rows, row =>
        {
            Assert.Equal(0, row.Quantity);
            Assert.Equal("0", row.Current);
            Assert.Equal("-3", row.Change);
        });
        await state.SelectAsync([first.SnapshotId]);
        Assert.Empty(state.Intervals);
        await state.SelectAsync([first.SnapshotId, firstOther.SnapshotId]);
        Assert.False(state.Comparing);
        Assert.All(state.Rows, row => Assert.Null(row.Row.Difference));
    }

    [Fact]
    public async Task UnratedItemsShareTheOneStarBackgroundWithoutReceivingAStar()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var owner = await AddOwner(db, "Inventory");
        var pack = BagArchiveSample.Pack() with
        {
            Entries =
            [
                new(BagEntryKind.Material, 100001, "1", 7),
                new(BagEntryKind.Material, 104011, "2", 8),
                new(BagEntryKind.Unknown, 990001, "3", null),
            ],
        };
        var store = new SqliteBagSnapshotStore(db.Database);
        await store.AppendAsync(owner, pack.ToObservation(owner.Id, owner.RoleIdentity!.Id.Value));
        var state = Open(db);
        await state.SelectArchiveAsync(owner.PlayerArchiveId);
        await state.SelectAccountAsync(owner.Id);

        var cards = state.Items(BagCategory.All, null, BagSort.Rarity);
        var ore = cards[0];
        Assert.Equal("104011", ore.ItemId);
        Assert.Equal("item_background_1.png", ore.Background);
        Assert.True(ore.HasStars);
        Assert.Equal("★", ore.Stars);
        Assert.Equal("★  ID 104011", ore.DetailId);
        Assert.Equal(0, cards.Single(card => card.ItemId == "100001").Definition!.Rarity);
        Assert.Null(cards.Single(card => card.ItemId == "990001").Definition);
        Assert.All(cards.Skip(1), card =>
        {
            Assert.Equal(0, card.Rarity);
            Assert.Equal(ore.Background, card.Background);
            Assert.False(card.HasStars);
            Assert.Empty(card.Stars);
            Assert.Equal($"ID {card.ItemId}", card.DetailId);
        });
    }

    [Theory]
    [InlineData(null, 1, "")]
    [InlineData(0, 1, "")]
    [InlineData(1, 1, "★")]
    [InlineData(5, 5, "★★★★★")]
    public void BothItemBackgroundStylesKeepStarsSeparateFromTheFallback(int? rarity, int background, string stars)
    {
        Assert.Equal($"item_background_{background}.png", ItemRarityPresentation.Background(rarity));
        Assert.Equal($"gacha_quality_{background}.png", ItemRarityPresentation.Background(rarity, classic: true));
        Assert.Equal(stars, ItemRarityPresentation.Stars(rarity));
    }

    [Fact]
    public async Task MultiSelectionUsesChronologyAndTheChosenIntervalAcrossEquipmentAndStacks()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var owner = await AddOwner(db, "Inventory");
        var store = new SqliteBagSnapshotStore(db.Database);
        var sample = BagArchiveSample.Pack();
        var ids = new List<Guid>();
        for (int index = 0; index < 3; ++index)
        {
            var value = sample with
            {
                ObservedAt = Start.AddDays(index),
                ImportedAt = Start.AddDays(4 - index),
                SnapshotId = Guid.NewGuid(),
                Entries = sample.Entries!.Select(entry => entry.Kind switch
                {
                    BagEntryKind.Weapon => entry with { Weapon = entry.Weapon! with { Level = (uint)(70 + index * 10) } },
                    BagEntryKind.Virtual => entry with { Quantity = 160 + index * 100 },
                    _ => entry,
                }).ToArray(),
            };
            Assert.True(await store.AppendAsync(owner, value.ToObservation(owner.Id, owner.RoleIdentity!.Id.Value)));
            ids.Add(value.SnapshotId);
        }
        var state = Open(db);
        await state.SelectArchiveAsync(owner.PlayerArchiveId);
        await state.SelectAccountAsync(owner.Id);
        Assert.Equal(ids[2], state.SelectedObservationId);
        Assert.Equal(9, state.Rows.Count);
        Assert.Equal(2, state.Items(BagCategory.Weapons, null, BagSort.Type).Count);
        Assert.Equal(2, state.Items(BagCategory.Beyond, null, BagSort.Rarity).Count);
        await state.SelectAsync([ids[1], ids[2], ids[0]]);
        Assert.Equal(["#1 → #3", "#1 → #2", "#2 → #3"], state.Intervals.Select(i => i.Label));
        var changes = state.Items(BagCategory.All, "", BagSort.Change, changedOnly: true);
        Assert.Equal(2, changes.Count);
        Assert.Equal("+200", changes[0].Change);
        var sword = Assert.Single(state.Items(BagCategory.Weapons, "18446744073709551615", BagSort.Level));
        Assert.Contains(state.Details(sword).Lines, line => line.Earlier == "70" && line.Value == "90" && line.Changed);
        var special = Assert.Single(state.Items(BagCategory.Weapons, "224001", BagSort.Name));
        Assert.Contains("118", state.Details(special).Identifiers);
        Assert.Equal("1", special.Amount);
        Assert.Empty(state.Items(BagCategory.Artifacts, "", BagSort.Marked, changedOnly: true));
        await state.SelectIntervalAsync(1);
        Assert.Equal(ids[0], state.EarlierObservationId);
        Assert.Equal(ids[1], state.SelectedObservationId);
        Assert.Throws<InvalidOperationException>(() => state.Details(sword));
        await state.SelectIntervalAsync(2);
        Assert.Equal(ids[1], state.EarlierObservationId);
        Assert.Equal(ids[2], state.SelectedObservationId);
        Assert.Equal("+100", Assert.Single(state.Rows, row => row.ItemId == "201").Change);
        var report = await state.ExportMarkdownAsync();
        Assert.Contains("224001 / 118", report);
        Assert.Contains("11510 / 18446744073709551615", report);
        Assert.Contains("+100", report);
        await state.SelectAsync([]);
        Assert.Empty(state.Rows);
        Assert.Empty(state.Tabs);
        await Assert.ThrowsAsync<ArgumentException>(() => state.SelectAsync([Guid.NewGuid()]));
    }

    [Fact]
    public async Task LateReadCannotRepopulateAChangedArchive()
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var first = await AddOwner(db, "A");
        var second = await AddOwner(db, "B");
        var store = new PausedRead();
        var state = Open(db, store);
        await state.SelectArchiveAsync(first.PlayerArchiveId);
        var pending = state.SelectAccountAsync(first.Id);
        await store.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await state.SelectArchiveAsync(second.PlayerArchiveId);
        store.Return.TrySetResult([BagCollectionTests.Sample(first)]);
        await pending;
        Assert.Equal(second.PlayerArchiveId, state.SelectedArchiveId);
        Assert.Null(state.Target);
        Assert.Empty(state.Rows);
    }

    private sealed class PausedRead : IBagSnapshotStore
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<IReadOnlyList<BagSnapshot>> Return { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IReadOnlyList<BagSnapshot>> ReadAsync(Guid accountId, CancellationToken token = default)
        {
            Started.TrySetResult();
            return Return.Task.WaitAsync(token);
        }

        public Task<bool> AppendAsync(GameAccount target, BagSnapshot observation, CancellationToken token = default) =>
            throw new NotSupportedException();
    }
}
