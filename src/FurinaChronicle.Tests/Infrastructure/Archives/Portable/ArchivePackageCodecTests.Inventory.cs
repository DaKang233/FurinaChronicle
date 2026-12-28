// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using System.Text.Json.Nodes;
using FurinaChronicle.Infrastructure.Archives.Portable;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Infrastructure.Archives.Portable;

public sealed partial class ArchivePackageCodecTests
{
    [Fact]
    public async Task InventoryHeaderAndPagesMatchExampleAndCountAsOneObservation()
    {
        using var stream = await WriteBagsAsync(BagArchiveSample.Pack());
        var files = ReadFixtureEntries(stream);
        var example = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,
            "Fixtures", "ArchiveDomainExamples", "archive-bag-snapshots-history-v1.1.json")))!;
        var lines = ReadInventoryLines(files);
        Assert.Equal(2, lines.Count);
        Assert.True(JsonNode.DeepEquals(example[0], lines[0]));
        Assert.True(JsonNode.DeepEquals(example[1], lines[1]));
        stream.Position = 0;
        var summary = await new ArchivePackageReader().ReadAndValidateAsync(stream);
        Assert.Equal(1, summary.DomainFactCount);
        var dataset = Assert.Single(summary.Manifest.Datasets, d => d.Kind == "bag-snapshots");
        Assert.Equal("1.1", dataset.FormatVersion);
        Assert.Equal(1, dataset.RecordCounts["snapshots"]);
    }

    [Fact]
    public async Task Version14StillAcceptsMaterialSnapshotsWithoutInventingInventory()
    {
        using var stream = await WriteBagsAsync(BagArchiveSample.Create());
        var files = ReadFixtureEntries(stream);
        var manifest = JsonNode.Parse(files["manifest.json"])!;
        manifest["format_version"] = "1.4";
        manifest["datasets"]!.AsArray().Single(x => x!["kind"]!.GetValue<string>() == "bag-snapshots")!["format_version"] = "1.0";
        using var legacy = RepackageFixture(files, manifest.ToJsonString());
        var summary = await new ArchivePackageReader().ReadAndValidateAsync(legacy);
        Assert.Equal("1.4", summary.Manifest.FormatVersion);
        Assert.Equal(1, summary.DomainFactCount);
    }

    [Theory]
    [InlineData("version14")]
    [InlineData("wrong-format")]
    [InlineData("empty-pack")]
    [InlineData("too-many")]
    [InlineData("truncated")]
    [InlineData("duplicate-page")]
    [InlineData("out-of-order")]
    [InlineData("cross-snapshot")]
    [InlineData("offset")]
    [InlineData("null-page")]
    [InlineData("null-entries")]
    [InlineData("null-entry")]
    [InlineData("empty-page")]
    [InlineData("extra-field")]
    [InlineData("missing-count")]
    [InlineData("wrong-kind")]
    [InlineData("coverage")]
    [InlineData("mixed-scope")]
    [InlineData("duplicate-instance")]
    [InlineData("special-without-id")]
    [InlineData("missing-rolls")]
    [InlineData("missing-level")]
    [InlineData("duplicate-map-key")]
    [InlineData("null-map")]
    [InlineData("unexpected-kind")]
    [InlineData("missing-quantity")]
    [InlineData("unknown-as-zero")]
    [InlineData("invalid-expiry")]
    public async Task RejectsBrokenInventoryEvenWithUpdatedChecksums(string issue)
    {
        using var stream = await WriteBagsAsync(BagArchiveSample.Pack(74));
        var files = ReadFixtureEntries(stream);
        var manifest = JsonNode.Parse(files["manifest.json"])!;
        var descriptor = manifest["datasets"]!.AsArray().Single(d => d!["kind"]!.GetValue<string>() == "bag-snapshots")!;
        var lines = ReadInventoryLines(files);
        Assert.Equal(3, lines.Count);
        var header = lines[0];
        var page = lines[1];
        var first = page["entries"]!.AsArray();
        var last = lines[2]["entries"]!.AsArray();
        JsonNode Entry(int kind) => first.Concat(last).Single(row => row!["kind"]!.GetValue<int>() == kind)!;
        switch (issue)
        {
            case "version14": manifest["format_version"] = "1.4"; descriptor["format_version"] = "1.0"; break;
            case "wrong-format": descriptor["format_version"] = "1.0"; break;
            case "empty-pack": header["entry_count"] = 0; break;
            case "too-many": header["entry_count"] = 100001; break;
            case "truncated": lines.RemoveAt(2); break;
            case "duplicate-page": lines.Add(lines[2]); break;
            case "out-of-order": (lines[1], lines[2]) = (lines[2], lines[1]); break;
            case "cross-snapshot": lines[2]["snapshot_id"] = Guid.NewGuid().ToString(); break;
            case "offset": lines[2]["first_index"] = 65; break;
            case "null-page": lines[2] = null!; break;
            case "null-entries": page["entries"] = null; break;
            case "null-entry": first[3] = null; break;
            case "empty-page": first.Clear(); break;
            case "extra-field": first[1]!["alias"] = "unknown"; break;
            case "missing-count": header.AsObject().Remove("entry_count"); break;
            case "wrong-kind": header["snapshot"]!["category"] = 1; break;
            case "coverage": header["snapshot"]!["coverage"] = 2; break;
            case "mixed-scope": header["snapshot"]!["declared_item_ids"] = new JsonArray("104001"); break;
            case "duplicate-instance": Entry(3)["instance_id"] = Entry(2)["instance_id"]!.DeepClone(); break;
            case "special-without-id": Entry(8)["instance_id"] = null; break;
            case "missing-rolls": Entry(3)["artifact"]!.AsObject().Remove("rolls"); break;
            case "missing-level": Entry(2)["weapon"]!.AsObject().Remove("level"); break;
            case "duplicate-map-key":
                var keys = Entry(2)["weapon"]!["affixes"]!.AsArray();
                keys.Add(keys[0]!.DeepClone());
                break;
            case "null-map": Entry(2)["weapon"]!["affixes"] = null; break;
            case "unexpected-kind": first[1]!["kind"] = 36; break;
            case "missing-quantity": first[1]!.AsObject().Remove("quantity"); break;
            case "unknown-as-zero": Entry(0)["quantity"] = 0; break;
            case "invalid-expiry": Entry(5)["expiry"]!["date"] = 1; break;
        }

        files[BagPath] = Encoding.UTF8.GetBytes(string.Concat(lines.Select(line => (line?.ToJsonString() ?? "null") + "\n")));
        descriptor["uncompressed_length"] = files[BagPath].Length;
        using var broken = RepackageFixture(files, manifest.ToJsonString());
        await Assert.ThrowsAsync<ArchivePackageException>(() => new ArchivePackageReader().ReadAndValidateAsync(broken));
    }

    private static List<JsonNode> ReadInventoryLines(SortedDictionary<string, byte[]> files) =>
        Encoding.UTF8.GetString(files[BagPath]).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(row => JsonNode.Parse(row)!).ToList();
}
