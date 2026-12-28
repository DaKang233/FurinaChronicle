// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using System.Text.Json.Nodes;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Infrastructure.Archives.Portable;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Infrastructure.Archives.Portable;

public sealed partial class ArchivePackageCodecTests
{
    private const string BagPath = "datasets/bag-snapshots.v1.ndjson";

    private static void RemoveBagDataset(SortedDictionary<string, byte[]> files, JsonNode manifest)
    {
        var datasets = manifest["datasets"]!.AsArray();
        datasets.Remove(datasets.Single(d => d!["kind"]!.GetValue<string>() == "bag-snapshots"));
        Assert.True(files.Remove(BagPath));
    }

    private static async Task<MemoryStream> WriteBagsAsync(params ArchiveBagSnapshot[] records)
    {
        Guid archive = Guid.Parse("10000000-0000-0000-0000-000000000001");
        Guid role = Guid.Parse("10000000-0000-0000-0000-000000000003");
        GameRoleIdentity identity = GenshinGameRoleIdentity.CreateIdentity("100000001", GameServerRegion.ChinaOfficial);
        var now = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        await using var snapshot = new FakeSnapshot(now, new ArchiveCatalog(
            [new(role, identity.Id.Value, identity.NaturalIdentity)],
            [new(archive, "fixture", now, now,
                [new(DiaryAccount, role, null, "100000001", GameServerRegion.ChinaOfficial, false, null, now, now)])]),
            new ArchivePortableSettings(true, [new(archive, 3)]),
            bags: new Dictionary<Guid, IReadOnlyList<ArchiveBagSnapshot>> { [DiaryAccount] = records });
        var stream = new MemoryStream();
        var result = await new ArchivePackageWriter().WriteAsync(stream, snapshot, Generator());
        Assert.Equal(records.Length, result.Summary.DomainFactCount);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public async Task CanonicalBagLineMatchesExampleAndRequiredDatasetDistinguishesEmptyFromLegacy()
    {
        using var stream = await WriteBagsAsync(BagArchiveSample.Create());
        var files = ReadFixtureEntries(stream);
        var fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var example = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(
            fixtures, "ArchiveDomainExamples", "archive-bag-snapshots-history-v1.json")))!;
        var schema = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(
            fixtures, "Schemas", "archive-bag-snapshots-v1.schema.json")))!;
        Assert.True(JsonNode.DeepEquals(example, JsonNode.Parse(files[BagPath])));
        Assert.Equal(example.AsObject().Select(p => p.Key).Order(),
            schema["required"]!.AsArray().Select(p => p!.GetValue<string>()).Order());
        stream.Position = 0;
        Assert.Equal(1, (await new ArchivePackageReader().ReadAndValidateAsync(stream)).DomainFactCount);

        using var empty = await WriteBagsAsync();
        var summary = await new ArchivePackageReader().ReadAndValidateAsync(empty);
        var descriptor = Assert.Single(summary.Manifest.Datasets, d => d.Kind == "bag-snapshots");
        Assert.True(ArchiveVersionDispatcher.IncludesBagSnapshots(summary.Manifest.FormatVersion));
        Assert.True(descriptor.Required);
        Assert.Equal(0, descriptor.RecordCounts["snapshots"]);
        Assert.Equal(0, descriptor.UncompressedLength);
        var manifest = JsonNode.Parse(files["manifest.json"])!;
        RemoveBagDataset(files, manifest);
        manifest["format_version"] = "1.3";
        using var legacy = RepackageFixture(files, manifest.ToJsonString());
        summary = await new ArchivePackageReader().ReadAndValidateAsync(legacy);
        Assert.False(ArchiveVersionDispatcher.IncludesBagSnapshots(summary.Manifest.FormatVersion));
        Assert.Equal(0, summary.DomainFactCount);
    }

    [Theory]
    [InlineData("legacy")]
    [InlineData("missing")]
    [InlineData("optional")]
    [InlineData("version")]
    [InlineData("wrong-count")]
    [InlineData("duplicate")]
    [InlineData("role")]
    [InlineData("account")]
    [InlineData("archive")]
    [InlineData("snapshot")]
    [InlineData("source")]
    [InlineData("category")]
    [InlineData("coverage")]
    [InlineData("missing-time")]
    [InlineData("time-without-offset")]
    [InlineData("scope")]
    [InlineData("unknown-field")]
    [InlineData("empty")]
    [InlineData("outside")]
    [InlineData("duplicate-item")]
    [InlineData("negative")]
    [InlineData("overflow")]
    [InlineData("missing-count")]
    [InlineData("extra-count")]
    [InlineData("null")]
    [InlineData("missing-lf")]
    public async Task DamagedBagDataWithRecomputedChecksumsIsRejected(string issue)
    {
        using var stream = await WriteBagsAsync(BagArchiveSample.Create());
        var files = ReadFixtureEntries(stream);
        var manifest = JsonNode.Parse(files["manifest.json"])!;
        var descriptor = manifest["datasets"]!.AsArray()
            .Single(d => d!["kind"]!.GetValue<string>() == "bag-snapshots")!;
        var row = JsonNode.Parse(files[BagPath])!;
        var items = row["materials"]!.AsArray();
        switch (issue)
        {
            case "legacy": manifest["format_version"] = "1.3"; break;
            case "missing": RemoveBagDataset(files, manifest); break;
            case "optional": descriptor["required"] = false; break;
            case "version": descriptor["format_version"] = "1.0"; break;
            case "duplicate" or "wrong-count": descriptor["record_counts"]!["snapshots"] = 2; break;
            case "role": row["role_identity_reference"] = DiaryAccount.ToString(); break;
            case "account": row["account_reference"] = row["role_identity_reference"]!.DeepClone(); break;
            case "archive": row["archive_reference"] = DiaryAccount.ToString(); break;
            case "snapshot": row["snapshot_id"] = Guid.Empty.ToString(); break;
            case "source": row["origin"] = 1; break;
            case "category": row["category"] = 2; break;
            case "coverage": row["coverage"] = 2; break;
            case "missing-time": row.AsObject().Remove("observed_at"); break;
            case "time-without-offset": row["observed_at"] = "2026-01-01T00:00:00"; break;
            case "scope": row["declared_item_ids"]![8] = "104104"; break;
            case "unknown-field": row["label"] = "unused"; break;
            case "empty": items.Clear(); break;
            case "outside": items[0]!["item_id"] = "104104"; break;
            case "duplicate-item": items[0]!["item_id"] = "104002"; break;
            case "negative": items[1]!["quantity"] = -1; break;
            case "overflow": items[1]!["quantity"] = (long)uint.MaxValue + 1; break;
            case "missing-count": items[1]!.AsObject().Remove("quantity"); break;
            case "extra-count": items[1]!["count"] = 0; break;
            case "null": items[1] = null; break;
        }
        if (issue != "missing")
        {
            string json = row.ToJsonString() + (issue == "missing-lf" ? "" : "\n");
            files[BagPath] = Encoding.UTF8.GetBytes(issue == "duplicate" ? json + json : json);
            descriptor["uncompressed_length"] = files[BagPath].Length;
        }
        using var damaged = RepackageFixture(files, manifest.ToJsonString());
        await Assert.ThrowsAsync<ArchivePackageException>(() => new ArchivePackageReader().ReadAndValidateAsync(damaged));
    }
}
