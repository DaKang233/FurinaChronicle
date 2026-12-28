// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Inventory;
using static FurinaChronicle.Presentation.Localization.AppLanguage;

namespace FurinaChronicle.Presentation.History;

public sealed record BagSnapshotChoice(BagSnapshotHeader Header, int Number)
{
    public Guid Id => Header.SnapshotId;
    public string Time => Header.ObservedAt.ToString("yyyy-MM-dd HH:mm:ss");
    public string Scope => Header.Category == BagItemCategory.Pack
        ? Format($"{Header.EntryCount:N0} entries") : Format($"{Header.EntryCount}/9 materials");
    public string Label => $"#{Number} · {Scope}";
    public string Caption => $"{Time} · {Label}";
}

public sealed record BagInterval(BagSnapshotChoice Earlier, BagSnapshotChoice Later)
{
    public string Label => $"#{Earlier.Number} → #{Later.Number}";
}

public sealed class BagHistoryState(GetPlayerArchives archives, GetGameAccounts accounts,
    IBagSnapshotStore store, IBagCatalog catalog)
{
    private int generation;
    private BagSnapshot? earlier;
    private BagSnapshot? current;

    public IReadOnlyList<HistoryChoice> Archives { get; private set; } = [];
    public IReadOnlyList<HistoryChoice> Accounts { get; private set; } = [];
    public IReadOnlyList<BagSnapshotChoice> Observations { get; private set; } = [];
    public IReadOnlyList<BagSnapshotChoice> Selection { get; private set; } = [];
    public IReadOnlyList<BagInterval> Intervals { get; private set; } = [];
    public int IntervalIndex { get; private set; }
    public Guid? SelectedArchiveId { get; private set; }
    public Guid? SelectedAccountId => Target?.Account.Id;
    public Guid? SelectedObservationId => current?.SnapshotId;
    public Guid? EarlierObservationId => earlier?.SnapshotId;
    public BagCollectionTarget? Target { get; private set; }
    public bool HasRecords => Observations.Count > 0;
    public bool Comparing => earlier is not null;
    public IReadOnlyList<BagItemCard> Rows { get; private set; } = [];
    public IReadOnlyList<BagTab> Tabs { get; private set; } = [];
    public string Summary { get; private set; } = "";
    public string ComparisonNote { get; private set; } = "";
    public string DifferenceHeader { get; private set; } = "";

    public static string ScopeDescription => Text("Weapons, artifacts and inventory items");
    public static string SourceDescription => Text("Local Yae observation. The player selected the game account. Times show when FurinaChronicle read each result.");
    public static string AccountLabel(GameAccount account) =>
        string.IsNullOrWhiteSpace(account.DisplayName) ? HistoryLabels.AccountLabel(account)
            : $"{account.DisplayName} · {HistoryLabels.AccountLabel(account)}";

    public Task EnterAsync(CancellationToken token = default) => LoadAsync(SelectedArchiveId, SelectedAccountId, token);
    public Task SelectArchiveAsync(Guid id, CancellationToken token = default) => LoadAsync(id, null, token);
    public Task SelectAccountAsync(Guid id, CancellationToken token = default) => LoadAsync(SelectedArchiveId, id, token);

    private async Task LoadAsync(Guid? archiveId, Guid? accountId, CancellationToken token)
    {
        int request = ++generation;
        var list = await archives.ExecuteAsync(token);
        var archive = list.FirstOrDefault(a => a.Id == archiveId) ?? list.FirstOrDefault();
        var targets = archive is null ? [] : (await accounts.ExecuteAsync(archive.Id, token))
            .Select(copy => new BagCollectionTarget(archive, copy)).Where(t => t.IsValid).ToArray();
        var selected = targets.FirstOrDefault(t => t.Archive.Id == archiveId && t.Account.Id == accountId);
        if (selected is not null && Target is { } previous && previous.Account.Id == accountId &&
            previous.Account.RoleIdentity != selected.Account.RoleIdentity) selected = null;
        IReadOnlyList<BagSnapshotHeader> loaded = selected is null ? [] : await store.ListAsync(selected.Account.Id, token);
        token.ThrowIfCancellationRequested();
        if (generation != request) return;
        if (loaded.Any(item => item.GameAccountId != selected?.Account.Id ||
            item.RoleId != selected.Account.RoleIdentity!.Id.Value || !Enum.IsDefined(item.Category) ||
            item.EntryCount <= 0 || item.ObservedAt <= DateTimeOffset.UnixEpoch))
            throw new InvalidDataException("Bag history does not match the selected account.");

        Archives = list.Select(a => new HistoryChoice(a.Id, HistoryLabels.ArchiveChoice(a))).ToArray();
        Accounts = targets.Select(t => new HistoryChoice(t.Account.Id, AccountLabel(t.Account))).ToArray();
        SelectedArchiveId = archive?.Id;
        Target = selected;
        Observations = loaded.OrderByDescending(item => item.ObservedAt).ThenBy(item => item.SnapshotId)
            .Select((item, index) => new BagSnapshotChoice(item, loaded.Count - index)).ToArray();
        earlier = current = null;
        await SelectAsync(Observations.Take(1).Select(item => item.Id), token);
    }

    public Task SelectAsync(IEnumerable<Guid> ids, CancellationToken token = default) =>
        SelectAsync(ids, 0, token);

    public Task SelectIntervalAsync(int index, CancellationToken token = default) =>
        SelectAsync(Selection.Select(item => item.Id), index, token);

    private async Task SelectAsync(IEnumerable<Guid> ids, int index, CancellationToken token)
    {
        int request = ++generation;
        var wanted = ids.ToHashSet();
        var selected = Observations.Where(o => wanted.Contains(o.Id)).Reverse().ToArray();
        if (selected.Length != wanted.Count) throw new ArgumentException("Unknown inventory snapshot.", nameof(ids));
        List<BagInterval> intervals = [];
        if (selected.Length >= 2 && selected[0].Header.ObservedAt < selected[^1].Header.ObservedAt)
        {
            intervals.Add(new(selected[0], selected[^1]));
            if (selected.Length > 2)
                for (int i = 1; i < selected.Length; ++i)
                    if (selected[i - 1].Header.ObservedAt < selected[i].Header.ObservedAt)
                        intervals.Add(new(selected[i - 1], selected[i]));
        }
        if (index < 0 || index >= Math.Max(intervals.Count, 1)) throw new ArgumentOutOfRangeException(nameof(index));
        var range = intervals.Count == 0 ? null : intervals[index];
        var owner = Target;
        var now = await ResolveAsync(range?.Later ?? selected.LastOrDefault());
        var then = await ResolveAsync(range?.Earlier);
        if (request != generation) return;
        BagItemCard[] cards = now is null ? [] : await Task.Run(() => BagInventoryComparer.Build(now, then)
            .Select(row => new BagItemCard(catalog, row)).ToArray(), token);
        token.ThrowIfCancellationRequested();
        if (request != generation) return;
        current = now;
        earlier = then;
        Selection = selected;
        Intervals = intervals;
        IntervalIndex = index;
        Rows = cards;
        var counts = cards.CountBy(item => item.Category).ToDictionary();
        Tabs = cards.Length == 0 ? [] : [new(BagCategory.All, BagItemCard.CategoryName(BagCategory.All), cards.Length),
            .. counts.OrderBy(pair => pair.Key).Select(pair => new BagTab(pair.Key, BagItemCard.CategoryName(pair.Key), pair.Value))];
        Describe();

        async Task<BagSnapshot?> ResolveAsync(BagSnapshotChoice? choice)
        {
            if (choice is null || owner is null) return null;
            if (current?.SnapshotId == choice.Id) return current;
            if (earlier?.SnapshotId == choice.Id) return earlier;
            var value = await store.FindAsync(owner.Account.Id, choice.Id, token);
            if (value is null || !BagObservations.IsValidObservation(value) ||
                BagSnapshotHeader.From(value) != choice.Header || !value.ObservedAt!.Value.EqualsExact(choice.Header.ObservedAt))
                throw new InvalidDataException("Inventory snapshot changed. Reload history.");
            return value;
        }
    }

    private void Describe()
    {
        DifferenceHeader = Text("Item difference");
        ComparisonNote = "";
        if (current is null)
        {
            Summary = Archives.Count == 0 ? Text("Create an archive to view bag history.")
                : Accounts.Count == 0 ? Text("This archive has no linked Genshin Impact game accounts.")
                : Target is null ? Text("Select a game account to view its bag history.")
                : HasRecords ? Text("Select a snapshot to view its items.")
                : Text("There are no bag snapshots for this account.");
            return;
        }

        if (current.Inventory is { } inventory)
        {
            int uncertain = inventory.Entries.Count(item => BagInventory.ResolveInstance(item).Quantity is null ||
                (item.Kind is BagEntryKind.Weapon or BagEntryKind.Artifact && item.InstanceId is null));
            Summary = Format($"{inventory.Entries.Count:N0} entries · {HistoryLabels.Timestamp(current.ObservedAt)}");
            if (uncertain != 0) Summary += " · " + Format($"{uncertain:N0} with unknown quantities or instances");
        }
        else
        {
            int missing = BagMaterials.Ids.Count - current.Items.Count;
            Summary = missing == 0 ? Text("All 9 materials have recorded quantities.")
                : Format($"{current.Items.Count}/9 materials recorded. {missing} missing quantities remain unknown.");
        }

        if (earlier is null)
            ComparisonNote = Selection.Count > 1 ? Text("These observations share a timestamp. No chronological difference is available.")
                : Text("Select more snapshots to compare their items.");
        else if (current.Inventory is null && earlier.Inventory is null && BagSnapshotComparer.Compare(earlier, current).IsReliable)
        {
            DifferenceHeader = Text("Net change");
            ComparisonNote = Text("Both snapshots cover all 9 materials. Net changes apply only to these materials.");
        }
        else
            ComparisonNote = Text("Only shared amounts and matching equipment are compared. One-sided entries do not prove a gain or loss.");
    }

    public IReadOnlyList<BagItemCard> Items(BagCategory category, string? query, BagSort order, bool changedOnly = false)
    {
        string filter = query?.Trim() ?? "";
        var matching = Rows.Where(row => (category == BagCategory.All || row.Category == category) &&
            (!Comparing || !changedOnly || row.HasDifference) && row.Matches(filter));
        var sorted = order switch
        {
            BagSort.Name => matching.OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase),
            BagSort.Quantity => matching.OrderByDescending(row => row.Quantity),
            BagSort.Level => matching.OrderByDescending(row => row.Level),
            BagSort.Locked => matching.OrderByDescending(row => row.Locked),
            BagSort.Marked => matching.OrderByDescending(row => row.Marked),
            BagSort.Refinement => matching.OrderByDescending(row => row.Refinement),
            BagSort.Type => matching.OrderBy(row => row.TypeName),
            BagSort.Change => matching.OrderByDescending(row => row.HasDifference)
                .ThenByDescending(row => Math.Abs(row.Row.Difference ?? 0)),
            _ => matching.OrderByDescending(row => row.Rarity),
        };
        return sorted.ThenByDescending(row => row.Rarity).ThenByDescending(row => row.Level)
            .ThenByDescending(row => row.Refinement).ThenBy(row => row.Row.Item.ItemId)
            .ThenBy(row => row.Row.Item.InstanceId, StringComparer.Ordinal).ToArray();
    }

    public BagDetails Details(BagItemCard card)
    {
        if (current is null || !Rows.Contains(card)) throw new InvalidOperationException();
        return BagDetails.Create(catalog, card, current, earlier, ComparisonNote);
    }

    public Task<string> ExportMarkdownAsync(CancellationToken token = default)
    {
        if (Target is null || current is null) throw new InvalidOperationException("No selected bag observation.");
        return BagHistoryReport.BuildAsync(Target, store, catalog, Observations, earlier, current, Rows,
            ComparisonNote, DifferenceHeader, token);
    }
}
