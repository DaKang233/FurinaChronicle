// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Services.Inventory;

public sealed record BagSnapshotHeader(Guid SnapshotId, Guid GameAccountId, Guid RoleId,
    DateTimeOffset ObservedAt, BagItemCategory Category, int EntryCount)
{
    public static BagSnapshotHeader From(BagSnapshot snapshot) => new(snapshot.SnapshotId, snapshot.GameAccountId,
        snapshot.GameRoleIdentityId, snapshot.ObservedAt!.Value, snapshot.Scope.Category,
        snapshot.Inventory?.Entries.Count ?? snapshot.Items.Count);
}

public interface IBagSnapshotStore
{
    Task<IReadOnlyList<BagSnapshot>> ReadAsync(Guid accountId, CancellationToken token = default);

    async Task<IReadOnlyList<BagSnapshotHeader>> ListAsync(Guid accountId, CancellationToken token = default) =>
        (await ReadAsync(accountId, token)).Select(BagSnapshotHeader.From).ToArray();

    async Task<BagSnapshot?> FindAsync(Guid accountId, Guid id, CancellationToken token = default) =>
        (await ReadAsync(accountId, token)).SingleOrDefault(item => item.SnapshotId == id);

    Task<bool> AppendAsync(GameAccount target, BagSnapshot observation, CancellationToken token = default);
}

public sealed record BagCollectionTarget(PlayerArchive Archive, GameAccount Account)
{
    public bool IsValid => Archive.Id != Guid.Empty && Account.Id != Guid.Empty &&
        Account.PlayerArchiveId == Archive.Id && !Account.IsPlaceholder &&
        Account.RoleIdentity is { } role && role.Id.Value != Guid.Empty &&
        GenshinGameRoleIdentity.TryCreate(Account.Uid, Account.ServerRegion, out var natural) &&
        natural == role.NaturalIdentity;
}

public sealed record CapturedBag(DateTimeOffset ObservedAt, IReadOnlyList<BagSnapshotItem> Items,
    GameRoleNaturalIdentity? ReportedIdentity = null, BagInventory? Inventory = null);

public interface IBagCaptureSource
{
    /// <summary>Begin only after consent. Return a new observation, never a cached snapshot.</summary>
    Task<CapturedBag> CollectAsync(BagCollectionTarget target, CancellationToken token);
}

public sealed class CollectBag(IBagSnapshotStore store, TimeProvider? clock = null)
{
    public Task<BagSnapshot?> ExecuteAsync(BagCollectionTarget target,
        Func<BagCollectionTarget, Task<bool>> confirm, IBagCaptureSource source,
        CancellationToken token = default) =>
        ExecuteAsync(target, async owner => await confirm(owner) ? source : null, token);

    public async Task<BagSnapshot?> ExecuteAsync(BagCollectionTarget target,
        Func<BagCollectionTarget, Task<IBagCaptureSource?>> confirm, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!target.IsValid) throw new InvalidOperationException("Select a resolved Genshin Impact game account.");
        var source = await confirm(target);
        if (source is null) return null;
        token.ThrowIfCancellationRequested();

        var role = target.Account.RoleIdentity!;
        var capture = await source.CollectAsync(target, token);
        token.ThrowIfCancellationRequested();
        if (capture.ReportedIdentity is not null && capture.ReportedIdentity != role.NaturalIdentity)
            throw new InvalidDataException("The game role does not match the confirmed account.");

        var observation = new BagSnapshot(Guid.NewGuid(), target.Account.Id, role.Id.Value,
            capture.Inventory is null ? BagMaterials.Scope : BagInventory.Scope,
            capture.Inventory?.Coverage ?? (capture.Items.Count == BagMaterials.Ids.Count
                ? DataCompleteness.Complete : DataCompleteness.Partial),
            DataOrigin.LocalCollector, capture.ObservedAt, (clock ?? TimeProvider.System).GetLocalNow(),
            capture.Items, capture.Inventory);
        if (!BagObservations.IsValidObservation(observation))
            throw new InvalidDataException("Invalid inventory observation.");
        await store.AppendAsync(target.Account, observation, token);
        return observation;
    }
}
