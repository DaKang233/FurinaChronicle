// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Infrastructure.Archives.Portable;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Services.TravelersDiary;

namespace FurinaChronicle.Tests.Infrastructure.Archives.Portable;

public sealed partial class ArchivePackageCodecTests
{
    private const string DiaryPath = "datasets/travelers-diary.v1.ndjson";
    private static readonly Guid DiaryAccount = Guid.Parse("10000000-0000-0000-0000-000000000002");

    private static DiaryMonth DiaryFixture()
    {
        var time = new DateTime(2026, 10, 20, 18, 30, 0);
        var duplicate = new DiaryEntry(DiaryCurrency.Primogems, 1, "每日委托", 60, time);
        return new DiaryMonth(2026, 10, new DateOnly(2026, 10, 20),
            new(120, 75000), new(150, 60000), new(120, 75000), new(0, 0),
            1, -20, 25, [new(1, "每日委托", 120, 100)],
            [duplicate, duplicate, new(DiaryCurrency.Mora, 4, "地脉之花", 60000, time.AddSeconds(312)),
                new(DiaryCurrency.Mora, 4, "任务奖励", 15000, time)],
            new DateTimeOffset(2026, 10, 20, 21, 0, 0, TimeSpan.FromHours(8)).AddTicks(1234567));
    }

    private static DiaryMonth StarwardFixture()
    {
        var source = DiaryFixture();
        return DiaryMonth.FromStarward(source.Year, source.Month, source.Total, source.Previous,
            source.PrimogemsLevel, source.PrimogemsRate, source.MoraRate, source.Sources, source.Entries,
            new DateTimeOffset(2026, 11, 2, 10, 11, 12, TimeSpan.FromMinutes(345)).AddTicks(1234567));
    }

    private static async Task<MemoryStream> WriteDiaryAsync(params DiaryMonth[] months)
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
            diary: new Dictionary<Guid, IReadOnlyList<DiaryMonth>> { [DiaryAccount] = months });
        var stream = new MemoryStream();
        ArchiveWriteResult result = await new ArchivePackageWriter().WriteAsync(stream, snapshot, Generator());
        Assert.Equal(months.Length, result.Summary.DomainFactCount);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public async Task DiaryWireExampleMatchesWriterAndIncludesEveryField()
    {
        Assert.Equal("4e505fbdf23d21ccbb65bfa9b53db6c49e4d5a5ea79ad87dc59ef10bbb75ae6d",
            ArchiveRestoreSemanticDigest.ForDiaryMonth(DiaryFixture()));
        using var stream = await WriteDiaryAsync(DiaryFixture());
        ArchivePackageSummary summary = await new ArchivePackageReader().ReadAndValidateAsync(stream);
        Assert.Equal("1.5", summary.Manifest.FormatVersion);
        ArchiveDatasetDescriptor descriptor = Assert.Single(summary.Manifest.Datasets,
            dataset => dataset.Format == "furina-travelers-diary");
        Assert.True(descriptor.Required);
        Assert.Equal("1.0", descriptor.FormatVersion);
        Assert.Equal(DiaryPath, Assert.Single(descriptor.Paths));
        Assert.Equal(1, descriptor.RecordCounts["months"]);
        Assert.Equal(4, descriptor.RecordCounts["entries"]);
        Assert.Equal(1, summary.DomainFactCount);

        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, true);
        using var reader = new StreamReader(zip.GetEntry(DiaryPath)!.Open());
        string line = await reader.ReadToEndAsync();
        Assert.EndsWith("\n", line);
        string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var example = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(
            fixtures, "ArchiveDomainExamples", "archive-travelers-diary-history-v1.json")))!;
        Assert.True(JsonNode.DeepEquals(example, JsonNode.Parse(line)));
        var schema = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(
            fixtures, "Schemas", "archive-travelers-diary-v1.schema.json")))!;
        Assert.Equal("https://json-schema.org/draft/2020-12/schema", schema["$schema"]!.GetValue<string>());
        Assert.Equal(example.AsObject().Select(p => p.Key).Order(),
            schema["required"]!.AsArray().Select(p => p!.GetValue<string>()).Order());
    }

    [Fact]
    public async Task StarwardDiaryRequiresDataset11AndPreservesImportTime()
    {
        var month = StarwardFixture();
        using var stream = await WriteDiaryAsync(month);
        ArchivePackageSummary summary = await new ArchivePackageReader().ReadAndValidateAsync(stream);
        Assert.Equal("1.5", summary.Manifest.FormatVersion);
        var descriptor = Assert.Single(summary.Manifest.Datasets, d => d.Kind == "travelers-diary");
        Assert.True(descriptor.Required);
        Assert.Equal("1.1", descriptor.FormatVersion);
        Assert.Equal(1, descriptor.RecordCounts["months"]);
        Assert.Equal(4, descriptor.RecordCounts["entries"]);
        var expected = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,
            "Fixtures", "ArchiveDomainExamples", "archive-travelers-diary-starward-history-v1.1.json")));
        var actual = JsonNode.Parse(ReadFixtureEntries(stream)[DiaryPath]);
        Assert.True(JsonNode.DeepEquals(expected, actual));
        Assert.NotEqual(ArchiveRestoreSemanticDigest.ForDiaryMonth(month),
            ArchiveRestoreSemanticDigest.ForDiaryMonth(month with
            {
                StarwardImportedAt = month.StarwardImportedAt!.Value.AddTicks(1),
            }));
    }

    [Fact]
    public async Task MultiBufferDiaryLinesPreserveOrderMultiplicityWallTimeAndSourceGrouping()
    {
        DiaryMonth sample = DiaryFixture();
        const int copies = 1000;
        DiaryMonth large = sample with
        {
            Total = new(120 * copies, 75000 * copies),
            Entries = Enumerable.Repeat(sample.Entries, copies).SelectMany(entries => entries).ToArray(),
            Sources = [sample.Sources[0] with { Amount = 120 * copies }],
            FetchedAt = sample.FetchedAt.ToOffset(TimeSpan.FromHours(-3.5)),
        };
        DiaryMonth empty = sample with
        {
            Month = 9, Total = new(0, 0), Entries = [], Sources = [],
        };
        using var package = await WriteDiaryAsync(large, empty);
        string root = Path.Combine(Path.GetTempPath(), "FurinaDiary-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using var staged = await new SqliteArchiveRestoreInputStager(
                new ArchivePackageReader(), new ArchiveRestoreStorageOptions(root)).StageAsync(package);
            Assert.Equal(2, staged.Summary.DomainFactCount);
            var months = new List<DiaryMonth>();
            await foreach (DiaryMonth month in staged.ReadDiaryMonthsAsync(DiaryAccount)) months.Add(month);
            Assert.Equal([202609, 202610], months.Select(m => m.YearMonth));
            var first = months[1];
            Assert.Equal(large.Entries, first.Entries);
            Assert.Equal(large.Sources, first.Sources);
            Assert.Equal(large.FetchedAt.Offset, first.FetchedAt.Offset);
            Assert.Equal(large.FetchedAt.Ticks, first.FetchedAt.Ticks);
            Assert.All(first.Entries, e => Assert.Equal(DateTimeKind.Unspecified, e.Time.Kind));
            Assert.Equal(DiaryReport.GetMoraSources(large), DiaryReport.GetMoraSources(first));
            Assert.Equal(2, DiaryReport.GetMoraSources(first).Count);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }

    [Fact]
    public async Task EmptyDiaryIsCoveredOnlyByTheNewFormat()
    {
        using var current = await WriteDiaryAsync();
        ArchivePackageSummary summary = await new ArchivePackageReader().ReadAndValidateAsync(current);
        var dataset = Assert.Single(summary.Manifest.Datasets, d => d.Kind == "travelers-diary");
        Assert.True(dataset.Required);
        Assert.Equal("1.0", dataset.FormatVersion);
        Assert.Equal(0, dataset.UncompressedLength);
        Assert.All(dataset.RecordCounts, count => Assert.Equal(0, count.Value));
        using var legacy = RewriteDiary(current, "legacy");
        var before = await new ArchivePackageReader().ReadAndValidateAsync(legacy);
        Assert.True(before.IsComplete);
        Assert.Equal("1.0", before.Manifest.FormatVersion);
        Assert.DoesNotContain(before.Manifest.Datasets, d => d.Kind == "travelers-diary");
        Assert.False(ArchiveVersionDispatcher.IncludesTravelersDiary(before.Manifest.FormatVersion));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("old-with-diary")]
    [InlineData("future-format")]
    [InlineData("future-dataset")]
    [InlineData("missing-starward")]
    [InlineData("null-starward-time")]
    [InlineData("null-official-today")]
    [InlineData("optional")]
    [InlineData("wrong-kind")]
    [InlineData("wrong-count")]
    [InlineData("extra-count")]
    [InlineData("duplicate-month")]
    [InlineData("account")]
    [InlineData("role")]
    [InlineData("archive")]
    [InlineData("short")]
    [InlineData("bad-summary")]
    [InlineData("bad-sources")]
    [InlineData("bad-currency")]
    [InlineData("epoch")]
    [InlineData("offset")]
    [InlineData("fraction")]
    [InlineData("no-offset")]
    [InlineData("null-source")]
    [InlineData("null-action")]
    [InlineData("null-total")]
    [InlineData("missing-rate")]
    [InlineData("extra-field")]
    [InlineData("duplicate-key")]
    [InlineData("duplicate-manifest-version")]
    [InlineData("duplicate-descriptor")]
    [InlineData("duplicate-count")]
    [InlineData("duplicate-nested")]
    [InlineData("missing-lf")]
    public async Task RehashedBadDiaryRejectedBeforeRestore(string damage)
    {
        using var stream = await WriteDiaryAsync(DiaryFixture());
        using var damaged = RewriteDiary(stream, damage);
        var error = await Assert.ThrowsAsync<ArchivePackageException>(
            () => new ArchivePackageReader().ReadAndValidateAsync(damaged));
        Assert.NotEqual(ArchivePackageErrorCode.HashMismatch, error.Code);
        Assert.NotEqual(ArchivePackageErrorCode.LengthMismatch, error.Code);
    }

    [Theory]
    [InlineData("archive-11")]
    [InlineData("downgrade-dataset")]
    [InlineData("missing-import-time")]
    [InlineData("invalid-import-time")]
    [InlineData("missing-as-of")]
    [InlineData("missing-today")]
    [InlineData("missing-yesterday")]
    [InlineData("missing-fetched-at")]
    [InlineData("invented-date")]
    [InlineData("invented-time")]
    [InlineData("invented-amount")]
    [InlineData("short")]
    [InlineData("bad-sources")]
    public async Task StarwardDiaryRejectsInconsistentVersionsAndObservationFields(string damage)
    {
        using var stream = await WriteDiaryAsync(StarwardFixture());
        using var damaged = RewriteDiary(stream, damage);
        var error = await Assert.ThrowsAsync<ArchivePackageException>(
            () => new ArchivePackageReader().ReadAndValidateAsync(damaged));
        Assert.Equal(damage == "archive-11" ? ArchivePackageErrorCode.UnsupportedVersion :
            ArchivePackageErrorCode.InvalidPackage, error.Code);
    }

    [Fact]
    public async Task WriterRejectsDuplicateOrIncompleteMonths()
    {
        DiaryMonth sample = DiaryFixture();
        await Assert.ThrowsAsync<ArchivePackageException>(() => WriteDiaryAsync(sample, sample));
        await Assert.ThrowsAsync<ArchivePackageException>(() => WriteDiaryAsync(sample with { Entries = [] }));
    }

    private static MemoryStream RewriteDiary(MemoryStream input, string damage)
    {
        var files = ReadFixtureEntries(input);
        var manifest = JsonNode.Parse(files["manifest.json"])!;
        var datasets = manifest["datasets"]!.AsArray();
        JsonNode descriptor = datasets.Single(d => d!["kind"]!.GetValue<string>() == "travelers-diary")!;
        if (damage is "legacy" or "archive-11" or "old-with-diary") RemoveBagDataset(files, manifest);
        if (damage is "legacy" or "archive-11")
            datasets.Single(d => d!["kind"]!.GetValue<string>() == "gacha-history")!["format_version"] = "1.0";
        if (damage is "legacy" or "missing")
        {
            if (damage == "legacy")
            {
                manifest["format_version"] = "1.0";
                datasets.Remove(datasets.Single(d => d!["kind"]!.GetValue<string>() == "achievements"));
                files.Remove("datasets/achievements.v1.ndjson");
            }
            datasets.Remove(descriptor);
            files.Remove(DiaryPath);
        }
        else
        {
            var month = JsonNode.Parse(files[DiaryPath])!;
            var first = month["entries"]![0]!;
            switch (damage)
            {
                case "old-with-diary": manifest["format_version"] = "1.0"; break;
                case "future-format": manifest["format_version"] = "1.6"; break;
                case "future-dataset": descriptor["format_version"] = "2.0"; break;
                case "archive-11":
                    manifest["format_version"] = "1.1";
                    datasets.Remove(datasets.Single(d => d!["kind"]!.GetValue<string>() == "achievements"));
                    files.Remove("datasets/achievements.v1.ndjson");
                    break;
                case "downgrade-dataset": descriptor["format_version"] = "1.0"; break;
                case "missing-starward": descriptor["format_version"] = "1.1"; break;
                case "null-starward-time": month["starward_imported_at"] = null; break;
                case "null-official-today": month["today"] = null; break;
                case "missing-import-time": month.AsObject().Remove("starward_imported_at"); break;
                case "invalid-import-time": month["starward_imported_at"] = "2026-11-02T10:11:12"; break;
                case "missing-as-of": month.AsObject().Remove("as_of"); break;
                case "missing-today": month.AsObject().Remove("today"); break;
                case "missing-yesterday": month.AsObject().Remove("yesterday"); break;
                case "missing-fetched-at": month.AsObject().Remove("fetched_at"); break;
                case "invented-date": month["as_of"] = "2026-10-20"; break;
                case "invented-time": month["fetched_at"] = "2026-11-02T10:11:12.1234567+05:45"; break;
                case "invented-amount": month["today"] = month["total"]!.DeepClone(); break;
                case "optional": descriptor["required"] = false; break;
                case "wrong-kind": descriptor["kind"] = "other"; break;
                case "wrong-count": descriptor["record_counts"]!["entries"] = 3; break;
                case "extra-count": descriptor["record_counts"]!["unexpected"] = 4; break;
                case "duplicate-month":
                    descriptor["record_counts"]!["months"] = 2;
                    descriptor["record_counts"]!["entries"] = 8;
                    break;
                case "account": month["account_reference"] = Guid.Empty.ToString(); break;
                case "role": month["role_identity_reference"] = DiaryAccount.ToString(); break;
                case "archive": month["archive_reference"] = DiaryAccount.ToString(); break;
                case "short": month["entries"]!.AsArray().RemoveAt(1); descriptor["record_counts"]!["entries"] = 3; break;
                case "bad-summary": month["total"]!["mora"] = 15000; break;
                case "bad-sources": month["sources"]![0]!["amount"] = 50; break;
                case "bad-currency": first["currency"] = "other"; break;
                case "epoch": first["time"] = "2024-09-10 10:00:00"; break;
                case "offset": first["time"] = "2026-10-20T18:30:00Z"; break;
                case "fraction": first["time"] = "2026-10-20 18:30:00.1"; break;
                case "no-offset": month["fetched_at"] = "2026-10-20T21:00:00.1234567"; break;
                case "null-source": month["sources"]![0] = null; break;
                case "null-action": first["action"] = null; break;
                case "null-total": month["total"] = null; break;
                case "missing-rate": month.AsObject().Remove("mora_rate"); break;
                case "extra-field": first["extra"] = true; break;
                case "duplicate-key" or "missing-lf" or "duplicate-manifest-version"
                    or "duplicate-descriptor" or "duplicate-count" or "duplicate-nested": break;
                default: throw new ArgumentOutOfRangeException(nameof(damage));
            }
            string row = month.ToJsonString() + "\n";
            if (damage == "duplicate-key") row = row.Insert(1, "\"mora_rate\":25,");
            if (damage == "duplicate-nested") row = row.Replace("\"amount\":60,", "\"amount\":0,\"amount\":60,");
            if (damage == "duplicate-month") row += row;
            if (damage == "missing-lf") row = row.TrimEnd('\n');
            files[DiaryPath] = Encoding.UTF8.GetBytes(row);
            descriptor["uncompressed_length"] = files[DiaryPath].Length;
        }
        string metadata = manifest.ToJsonString();
        if (damage == "duplicate-manifest-version") metadata = metadata.Insert(1, "\"format_version\":\"1.0\",");
        if (damage == "duplicate-descriptor")
            metadata = metadata.Replace("\"required\":true", "\"required\":false,\"required\":true");
        if (damage == "duplicate-count")
            metadata = metadata.Replace("\"entries\":4", "\"entries\":1,\"entries\":4");
        return RepackageFixture(files, metadata);
    }

    private static SortedDictionary<string, byte[]> ReadFixtureEntries(MemoryStream input)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Read, true))
        {
            foreach (var item in zip.Entries.Where(i => i.FullName != "checksums.sha256"))
            {
                using var buffer = new MemoryStream();
                using Stream content = item.Open();
                content.CopyTo(buffer);
                files.Add(item.FullName, buffer.ToArray());
            }
        }
        return files;
    }

    private static MemoryStream RepackageFixture(SortedDictionary<string, byte[]> files, string metadata)
    {
        files["manifest.json"] = Encoding.UTF8.GetBytes(metadata);
        files["checksums.sha256"] = Encoding.UTF8.GetBytes(string.Concat(files.Select(pair =>
            Convert.ToHexStringLower(SHA256.HashData(pair.Value)) + "  " + pair.Key + "\n")));
        var modified = new MemoryStream();
        using (var zip = new ZipArchive(modified, ZipArchiveMode.Create, true))
        {
            foreach (var (name, bytes) in files)
            {
                using Stream content = zip.CreateEntry(name).Open();
                content.Write(bytes);
            }
        }
        modified.Position = 0;
        return modified;
    }
}
