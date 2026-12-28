// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Infrastructure.Archives.Portable;
using FurinaChronicle.Infrastructure.Inventory;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Tests.Infrastructure.Inventory;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Services.Archives.Portable;

public sealed partial class ArchiveSemanticComparerTests
{
    [Fact]
    public async Task BagHistoryRoundTripsTwiceWithoutMixingSameRoleOrReimportingObservations()
    {
        await using var source = SqliteRepositoryTestContext.Create();
        var archive = SqliteRepositoryTestContext.CreateArchive("Bag source");
        var other = SqliteRepositoryTestContext.CreateArchive("Same UID");
        await source.Archives.AddAsync(archive);
        await source.Archives.AddAsync(other);
        var account = SqliteRepositoryTestContext.CreateAccount(archive.Id);
        var copy = SqliteRepositoryTestContext.CreateAccount(other.Id);
        await source.Accounts.AddAsync(account);
        await source.Accounts.AddAsync(copy);
        var store = new SqliteBagSnapshotStore(source.Database);
        var first = BagCollectionTests.Sample(account, quantity: 0);
        var second = BagCollectionTests.Sample(account, quantity: 0, observedAt: first.ObservedAt!.Value.AddMinutes(5));
        var latest = BagCollectionTests.Sample(account, count: 5, quantity: uint.MaxValue,
            observedAt: first.ObservedAt.Value.AddMinutes(6).ToOffset(TimeSpan.FromMinutes(345)));
        var pack = BagArchiveSample.Pack(4361) with
        {
            ObservedAt = latest.ObservedAt!.Value.AddMinutes(1), ImportedAt = latest.ImportedAt.AddMinutes(1),
        };
        var full = pack.ToObservation(account.Id, account.RoleIdentity!.Id.Value);
        foreach (var item in new[] { first, second, latest, full }) Assert.True(await store.AppendAsync(account, item));
        Assert.True(await store.AppendAsync(copy, BagCollectionTests.Sample(copy, first.SnapshotId, quantity: 37)));
        var root = Directory.CreateTempSubdirectory("FurinaBagRoundTrip-");
        try
        {
            var snapshots = new SqliteArchiveExportSnapshotFactory(source.Database, TimeProvider.System,
                new ArchiveSnapshotStorageOptions(root.FullName));
            using var output = new MemoryStream();
            var exporter = new ArchiveLogicalExporter(snapshots, new ArchivePackageWriter(), new ArchivePackageReader());
            var result = await exporter.ExportAsync(output, ArchiveExportScope.Selected([archive.Id]),
                new ArchiveGeneratorInfo("FurinaChronicle", "0.12.0", "12.0", "fixture", "windows"));
            Assert.Equal("1.5", result.Summary.Manifest.FormatVersion);
            Assert.Equal(1, result.Summary.Catalog.AccountCount);
            Assert.Equal(4, Assert.Single(result.Summary.Manifest.Datasets, d => d.Kind == "bag-snapshots")
                .RecordCounts["snapshots"]);
            byte[] original = output.ToArray(), input = original;
            foreach (string platform in new[] { "android-like", "windows-like" })
            {
                string directory = Path.Combine(root.FullName, platform);
                var target = new RoundTripDatabase(directory);
                var imported = await target.ApplyMergeAsync(input);
                Assert.Equal(ChangeExecutionStatus.Applied, imported.Status);
                Guid id = Assert.Single(imported.Receipt!.Accounts).TargetAccountId;
                Assert.Equal(ChangeExecutionStatus.NoOp, (await target.ApplyMergeAsync(input)).Status);
                await using (var reopened = new FurinaDatabase(
                    new SqliteDatabaseOptions(Path.Combine(directory, "roundtrip.db3"))))
                {
                    var restored = await new SqliteBagSnapshotStore(reopened).ReadAsync(id);
                    Assert.Equal(4, restored.Count);
                    Assert.Equal(4370, restored[0].Inventory!.Entries.Count);
                    foreach (var (expected, actual) in new[] { full, latest, second, first }.Zip(restored))
                    {
                        Assert.Equal(id, actual.GameAccountId);
                        var rebound = ArchiveBagSnapshot.FromObservation(expected).ToObservation(id,
                            account.RoleIdentity!.Id.Value);
                        Assert.True(BagObservations.SameObservation(rebound, actual));
                    }
                }
                input = await target.ExportAfterReopenAsync(platform);
                Assert.True((await ComparePackagesAsync(root.FullName, original, input)).IsEquivalent);
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
