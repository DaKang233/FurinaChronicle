// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using System.Text.Json.Nodes;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Infrastructure.Archives.Portable;
using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.Tests.Infrastructure.Archives.Portable;

public sealed partial class ArchivePackageCodecTests
{
    private static async Task<SortedDictionary<string, byte[]>> WriteOdeEntriesAsync()
    {
        Guid archive = Guid.Parse("10000000-0000-0000-0000-000000000001");
        Guid role = Guid.Parse("10000000-0000-0000-0000-000000000003");
        var identity = GenshinGameRoleIdentity.CreateIdentity("100000001", GameServerRegion.ChinaOfficial);
        var now = DateTimeOffset.Parse("2026-01-03T19:00:00.1234567+05:45");
        var prayer = Record(DiaryAccount, "42", "10000001", now);
        var ode = prayer with
        {
            ExternalRecordId = "ugc:42", GachaType = "20022", UigfGachaType = "2000",
            ItemName = "活动物品", ItemId = "502", ItemType = "装扮", ScheduleId = "53", IsUp = 1,
        };
        var missing = ode with { ExternalRecordId = "ugc:43", ItemName = null, IsUp = 0 };
        await using var snapshot = new FakeSnapshot(
            now,
            new ArchiveCatalog(
                [new(role, identity.Id.Value, identity.NaturalIdentity)],
                [new(archive, "fixture", now, now,
                    [new(DiaryAccount, role, null, "100000001", GameServerRegion.ChinaOfficial, false, null, now, now)])]),
            new ArchivePortableSettings(true, [new(archive, 3)]),
            new Dictionary<Guid, IReadOnlyList<GachaRecord>> { [DiaryAccount] = [ode, prayer, missing] });
        using var output = new MemoryStream();
        await new ArchivePackageWriter().WriteAsync(output, snapshot, Generator());
        return ReadFixtureEntries(output);
    }

    [Fact]
    public async Task EmbeddedUigfRetainsRawIdsAndHistoryExampleUsesNamespacedReferences()
    {
        var files = await WriteOdeEntriesAsync();
        using var package = RepackageFixture(files, Encoding.UTF8.GetString(files["manifest.json"]));
        var summary = await new ArchivePackageReader().ReadAndValidateAsync(package);
        Assert.Equal(3, summary.GachaCurrentFactCount);
        Assert.Equal("1.1", summary.Manifest.Datasets.Single(d => d.Kind == "gacha-history").FormatVersion);
        var uigf = JsonNode.Parse(files[ArchivePackageWriter.GetUigfPath(DiaryAccount)])!;
        var prayer = uigf["hk4e"]![0]!["list"]![0]!;
        var ode = uigf["hk4e_ugc"]![0]!["list"]![0]!;
        Assert.Equal("42", prayer["id"]!.GetValue<string>());
        Assert.Equal("42", ode["id"]!.GetValue<string>());
        Assert.Equal("20022", ode["op_gacha_type"]!.GetValue<string>());
        Assert.Equal("53", ode["schedule_id"]!.GetValue<string>());
        Assert.Equal("1", ode["is_up"]!.GetValue<string>());
        Assert.Equal("2026-01-03 13:15:00", ode["time"]!.GetValue<string>());
        var lines = Encoding.UTF8.GetString(files[ArchivePackageWriter.GachaHistoryPath])
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("ugc:42", JsonNode.Parse(lines[0])!["external_record_id"]!.GetValue<string>());
        var example = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,
            "Fixtures", "ArchiveDomainExamples", "archive-gacha-history-v1.1.json")))!;
        Assert.True(JsonNode.DeepEquals(example, JsonNode.Parse(lines[2])));
        var schema = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,
            "Fixtures", "Schemas", "archive-gacha-history-v1.1.schema.json")))!;
        Assert.Equal(example["record"]!.AsObject().Select(p => p.Key).Order(),
            schema["$defs"]!["recordOrNull"]!["required"]!.AsArray().Select(p => p!.GetValue<string>()).Order());
    }

    [Theory]
    [InlineData("uid")]
    [InlineData("id")]
    [InlineData("schedule_id")]
    [InlineData("is_up")]
    [InlineData("rank_type")]
    [InlineData("op_gacha_type")]
    [InlineData("prayer-field")]
    [InlineData("wrong-history-version")]
    [InlineData("legacy-with-odes")]
    public async Task RefusesInvalidOdeEvenWithCorrectSizesAndChecksums(string damage)
    {
        var files = await WriteOdeEntriesAsync();
        var manifest = JsonNode.Parse(files["manifest.json"])!;
        var datasets = manifest["datasets"]!.AsArray();
        var path = ArchivePackageWriter.GetUigfPath(DiaryAccount);
        var uigf = JsonNode.Parse(files[path])!;
        var account = uigf["hk4e_ugc"]![0]!;
        var ode = account["list"]![0]!;
        switch (damage)
        {
            case "uid": account["uid"] = "100000002"; break;
            case "id": ode["id"] = "41"; break;
            case "schedule_id": ode.AsObject().Remove("schedule_id"); break;
            case "is_up": ode["is_up"] = "2"; break;
            case "rank_type": ode["rank_type"] = "2"; break;
            case "op_gacha_type": ode["op_gacha_type"] = "301"; break;
            case "prayer-field": ode["gacha_type"] = "301"; break;
            case "wrong-history-version":
            case "legacy-with-odes":
                if (damage == "legacy-with-odes")
                {
                    RemoveBagDataset(files, manifest);
                    manifest["format_version"] = "1.2";
                }
                datasets.Single(d => d!["kind"]!.GetValue<string>() == "gacha-history")!["format_version"] = "1.0";
                break;
        }
        files[path] = Encoding.UTF8.GetBytes(uigf.ToJsonString());
        datasets.Single(d => d!["kind"]!.GetValue<string>() == "gacha-current")!["uncompressed_length"] =
            files[path].Length;
        using var package = RepackageFixture(files, manifest.ToJsonString());
        var error = await Assert.ThrowsAsync<ArchivePackageException>(
            () => new ArchivePackageReader().ReadAndValidateAsync(package));
        Assert.Contains(error.Code, new[] { ArchivePackageErrorCode.InvalidPackage, ArchivePackageErrorCode.InvalidReference,
            ArchivePackageErrorCode.UnsupportedVersion, ArchivePackageErrorCode.RecordCountMismatch });
    }

    [Fact]
    public async Task Version12WithPreviousHistoryVersionHasNoOdeCoverage()
    {
        using var stream = await WriteAchievementsAsync(AchievementFixture());
        var files = ReadFixtureEntries(stream);
        var manifest = JsonNode.Parse(files["manifest.json"])!;
        RemoveBagDataset(files, manifest);
        manifest["format_version"] = "1.2";
        manifest["datasets"]!.AsArray().Single(d => d!["kind"]!.GetValue<string>() == "gacha-history")!["format_version"] = "1.0";
        using var package = RepackageFixture(files, manifest.ToJsonString());
        var summary = await new ArchivePackageReader().ReadAndValidateAsync(package);
        Assert.False(ArchiveVersionDispatcher.IncludesOdes(summary.Manifest.FormatVersion));
        Assert.Equal(1, summary.DomainFactCount);
    }
}
