// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Archives.Portable;
using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.Tests.Infrastructure.Archives.Portable;

public sealed partial class ArchivePackageCodecTests
{
    private const string AchievementPath = "datasets/achievements.v1.ndjson";

    private static AchievementRecord AchievementFixture() =>
        new(84575, 17, AchievementStatus.RewardTaken,
            DateTimeOffset.Parse("2025-01-20T11:00:00+08:00"),
            DateTimeOffset.Parse("2026-01-20T11:00:00.1234567+05:45"),
            DataOrigin.LocalCollector, "5.9.3", "7.3.0");

    private static async Task<MemoryStream> WriteAchievementsAsync(params AchievementRecord[] records)
    {
        Guid archive = Guid.Parse("10000000-0000-0000-0000-000000000001");
        Guid role = Guid.Parse("10000000-0000-0000-0000-000000000003");
        GameRoleIdentity identity = GenshinGameRoleIdentity.CreateIdentity("100000001", GameServerRegion.ChinaOfficial);
        var now = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        await using var snapshot = new FakeSnapshot(
            now,
            new ArchiveCatalog(
                [new(role, identity.Id.Value, identity.NaturalIdentity)],
                [new(archive, "fixture", now, now,
                    [new(DiaryAccount, role, null, "100000001", GameServerRegion.ChinaOfficial, false, null, now, now)])]),
            new ArchivePortableSettings(true, [new(archive, 3)]),
            achievements: new Dictionary<Guid, IReadOnlyList<AchievementRecord>> { [DiaryAccount] = records });
        var stream = new MemoryStream();
        ArchiveWriteResult result = await new ArchivePackageWriter().WriteAsync(stream, snapshot, Generator());
        Assert.Equal(records.Length, result.Summary.DomainFactCount);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public async Task AchievementDatasetMatchesSchemaExampleAndEmptyDatasetIsDeclared()
    {
        using var empty = await WriteAchievementsAsync();
        var summary = await new ArchivePackageReader().ReadAndValidateAsync(empty);
        Assert.Equal("1.5", summary.Manifest.FormatVersion);
        ArchiveDatasetDescriptor descriptor = Assert.Single(summary.Manifest.Datasets,
            dataset => dataset.Format == "furina-achievements");
        Assert.True(descriptor.Required);
        Assert.Equal("1.0", descriptor.FormatVersion);
        Assert.Equal(AchievementPath, Assert.Single(descriptor.Paths));
        Assert.Equal(0, descriptor.RecordCounts["records"]);
        Assert.Equal(0, descriptor.UncompressedLength);

        using var stream = await WriteAchievementsAsync(AchievementFixture());
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, true);
        using var reader = new StreamReader(zip.GetEntry(AchievementPath)!.Open());
        string line = await reader.ReadToEndAsync();
        Assert.EndsWith("\n", line);
        string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var example = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(
            fixtures, "ArchiveDomainExamples", "archive-achievements-history-v1.json")))!;
        Assert.True(JsonNode.DeepEquals(example, JsonNode.Parse(line)));
        var schema = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(
            fixtures, "Schemas", "archive-achievements-v1.schema.json")))!;
        Assert.Equal(example.AsObject().Select(p => p.Key).Order(),
            schema["required"]!.AsArray().Select(p => p!.GetValue<string>()).Order());
    }

    [Fact]
    public async Task ManualAchievementHasOnlyCurrentValuesWithoutCollectorVersions()
    {
        var manual = AchievementFixture() with
        {
            Origin = DataOrigin.UserEntered,
            CollectorVersion = null,
            GameVersion = null,
        };
        using var stream = await WriteAchievementsAsync(manual);
        var files = ReadFixtureEntries(stream);
        var example = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,
            "Fixtures", "ArchiveDomainExamples", "archive-achievements-manual-history-v1.json")))!;
        Assert.True(JsonNode.DeepEquals(example, JsonNode.Parse(files[AchievementPath])));
        stream.Position = 0;
        var summary = await new ArchivePackageReader().ReadAndValidateAsync(stream);
        Assert.Equal(1, summary.DomainFactCount);
    }

    [Fact]
    public async Task Version11RestoresDiaryWithoutAchievementCoverage()
    {
        using var current = await WriteDiaryAsync(DiaryFixture());
        var files = ReadFixtureEntries(current);
        var manifest = JsonNode.Parse(files["manifest.json"])!;
        var datasets = manifest["datasets"]!.AsArray();
        RemoveBagDataset(files, manifest);
        manifest["format_version"] = "1.1";
        datasets.Single(d => d!["kind"]!.GetValue<string>() == "gacha-history")!["format_version"] = "1.0";
        datasets.Remove(datasets.Single(d => d!["kind"]!.GetValue<string>() == "achievements"));
        files.Remove(AchievementPath);
        using var legacy = RepackageFixture(files, manifest.ToJsonString());
        string root = Path.Combine(Path.GetTempPath(), "FurinaAchievement-" + Guid.NewGuid().ToString("N"));
        try
        {
            var stager = new SqliteArchiveRestoreInputStager(
                new ArchivePackageReader(), new ArchiveRestoreStorageOptions(root));
            await using var staged = await stager.StageAsync(legacy);
            Assert.Equal("1.1", staged.Summary.Manifest.FormatVersion);
            Assert.False(ArchiveVersionDispatcher.IncludesAchievements(staged.Summary.Manifest.FormatVersion));
            Assert.NotNull(await staged.FindDiaryMonthAsync(DiaryAccount, DiaryFixture().YearMonth));
            Assert.Null(await staged.FindAchievementAsync(DiaryAccount, AchievementFixture().Id));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task WriterRejectsDuplicateOrInvalidAchievement()
    {
        var record = AchievementFixture();
        await Assert.ThrowsAsync<ArchivePackageException>(() => WriteAchievementsAsync(record, record));
        await Assert.ThrowsAsync<ArchivePackageException>(() => WriteAchievementsAsync(record with { Origin = DataOrigin.OfficialApi }));
        await Assert.ThrowsAsync<ArchivePackageException>(() => WriteAchievementsAsync(record with { Origin = DataOrigin.UserEntered }));
    }

    [Theory]
    [InlineData("legacy")]
    [InlineData("missing")]
    [InlineData("version")]
    [InlineData("wrong-count")]
    [InlineData("optional")]
    [InlineData("duplicate-id")]
    [InlineData("duplicate-property")]
    [InlineData("unknown-property")]
    [InlineData("wrong-role")]
    [InlineData("wrong-account")]
    [InlineData("wrong-archive")]
    [InlineData("invalid-time")]
    [InlineData("invalid-progress")]
    [InlineData("invalid-status")]
    [InlineData("invalid-origin")]
    [InlineData("manual-with-versions")]
    [InlineData("manual-invalid-status")]
    [InlineData("manual-future-completion")]
    [InlineData("missing-version")]
    [InlineData("absent-nullable")]
    [InlineData("missing-lf")]
    public async Task RehashedBadAchievementDatasetIsRejected(string damage)
    {
        using var stream = await WriteAchievementsAsync(AchievementFixture());
        var files = ReadFixtureEntries(stream);
        var manifest = JsonNode.Parse(files["manifest.json"])!;
        var datasets = manifest["datasets"]!.AsArray();
        var descriptor = datasets.Single(d => d!["kind"]!.GetValue<string>() == "achievements")!;
        var record = JsonNode.Parse(files[AchievementPath])!.AsObject();
        switch (damage)
        {
            case "legacy": RemoveBagDataset(files, manifest); manifest["format_version"] = "1.1"; break;
            case "missing": datasets.Remove(descriptor); break;
            case "version": descriptor["format_version"] = "1.1"; break;
            case "wrong-count": descriptor["record_counts"]!["records"] = 2; break;
            case "optional": descriptor["required"] = false; break;
            case "duplicate-id": descriptor["record_counts"]!["records"] = 2; break;
            case "duplicate-property" or "missing-lf": break;
            case "unknown-property": record["extra"] = true; break;
            case "wrong-role": record["role_identity_reference"] = Guid.NewGuid().ToString("D"); break;
            case "wrong-account": record["account_reference"] = Guid.NewGuid().ToString("D"); break;
            case "wrong-archive": record["archive_reference"] = Guid.NewGuid().ToString("D"); break;
            case "invalid-time": record["completed_at"] = "2026-01-01T10:00:00"; break;
            case "invalid-progress": record["current"] = -1; break;
            case "invalid-status": record["status"] = 1; break;
            case "invalid-origin": record["origin"] = 1; break;
            case "manual-with-versions": record["origin"] = 6; break;
            case "manual-invalid-status" or "manual-future-completion":
                record["origin"] = 6;
                record["collector_version"] = null;
                record["game_version"] = null;
                if (damage == "manual-invalid-status")
                {
                    record["status"] = 0;
                    record["completed_at"] = null;
                }
                else record["completed_at"] = "2026-01-21T11:00:00.0000000+08:00";
                break;
            case "missing-version": record["game_version"] = null; break;
            case "absent-nullable": record.Remove("completed_at"); break;
            default: throw new ArgumentOutOfRangeException(nameof(damage));
        }
        string line = record.ToJsonString() + "\n";
        if (damage == "duplicate-property") line = line.Insert(1, "\"id\":84575,");
        if (damage == "duplicate-id") line += line;
        if (damage == "missing-lf") line = line.TrimEnd('\n');
        files[AchievementPath] = Encoding.UTF8.GetBytes(line);
        descriptor["uncompressed_length"] = files[AchievementPath].Length;
        if (damage == "missing") files.Remove(AchievementPath);
        using var invalid = RepackageFixture(files, manifest.ToJsonString());
        var error = await Assert.ThrowsAsync<ArchivePackageException>(
            () => new ArchivePackageReader().ReadAndValidateAsync(invalid));
        Assert.NotEqual(ArchivePackageErrorCode.LengthMismatch, error.Code);
    }
}
