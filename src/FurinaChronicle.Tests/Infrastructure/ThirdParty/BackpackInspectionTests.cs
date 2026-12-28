// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Phase12Probe;
using SQLite;
using System.Security.Cryptography;
using System.Text.Json;

namespace FurinaChronicle.Tests.Infrastructure.ThirdParty;

public sealed class BackpackInspectionTests : IDisposable
{
    private const string Archive = "11111111-1111-1111-1111-111111111111";
    private const string Other = "22222222-2222-2222-2222-222222222222";
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("Furina-Backpack-");
    private string Database => Path.Combine(folder.FullName, "Userdata.db");

    public BackpackInspectionTests()
    {
        using var db = new SQLiteConnection(Database);
        db.Execute("CREATE TABLE backpack_archives (InnerId TEXT)");
        db.Execute("INSERT INTO backpack_archives VALUES (?)", Archive);
        db.Execute("CREATE TABLE backpack_items (ArchiveId TEXT, ItemId, Count, Guid, Level, MainPropId)");
    }

    public void Dispose() => folder.Delete(recursive: true);

    [Fact]
    public async Task CountsInstancesIndependentlyAndKeepsZeroDistinctFromMissing()
    {
        using (var db = new SQLiteConnection(Database))
        {
            db.Execute("INSERT INTO backpack_items VALUES (?, 104001, 0, 0, 0, NULL)", Archive);
            db.Execute("INSERT INTO backpack_items VALUES (?, 104003, 4294967295, 0, 0, NULL)", Archive);
            db.Execute("INSERT INTO backpack_items VALUES (?, 11001, 1, 71, 12, NULL)", Archive);
            db.Execute("INSERT INTO backpack_items VALUES (?, 11001, 1, 72, 12, NULL)", Archive);
            db.Execute("INSERT INTO backpack_items VALUES (?, 51001, 1, 73, 8, 123)", Archive);
        }

        var original = File.ReadAllBytes(Database);
        var report = await BackpackInspection.InspectAsync(Database);
        Assert.Equal((5, 4, 2, 2, 1), (report.Rows, report.DistinctIds, report.NonInstanceRows,
            report.WeaponRows, report.ReliquaryRows));
        Assert.Null(report.StoredAssignments);
        Assert.Equal(QuantityCheck.Missing, report.Samples[104002]);
        Assert.Equal(QuantityCheck.StoredZero, report.Samples[104001]);
        Assert.Equal(QuantityCheck.Present, report.Samples[104003]);
        Assert.Equal(QuantityCheck.Missing, report.Samples[BackpackInspection.Control]);
        Assert.False(report.HasAllSamples);
        Assert.False(report.AllMaterialsMatch);
        var checkedReport = await BackpackInspection.InspectAsync(Database,
            new Dictionary<uint, uint> { [104001] = 1, [104002] = 0, [104003] = uint.MaxValue });
        Assert.Equal(QuantityCheck.Mismatch, checkedReport.Samples[104001]);
        Assert.Equal(QuantityCheck.Missing, checkedReport.Samples[104002]);
        Assert.Equal(QuantityCheck.Match, checkedReport.Samples[104003]);
        Assert.Equal(original, File.ReadAllBytes(Database));
        Assert.Single(folder.GetFiles());
    }

    [Fact]
    public async Task ItemCountsCanMatchWhenNoEquipmentAssignmentsWereReturned()
    {
        var gameCounts = BackpackInspection.Materials.ToDictionary(id => id, id => 1 + id % 4000);
        using (var db = new SQLiteConnection(Database))
        {
            db.Execute("ALTER TABLE backpack_items ADD COLUMN EquippedAvatarId INTEGER");
            foreach (var (id, count) in gameCounts)
                db.Execute("INSERT INTO backpack_items VALUES (?, ?, ?, 0, 0, NULL, NULL)", Archive, id, count);
            db.Execute("INSERT INTO backpack_items VALUES (?, 11001, 1, 71, 12, NULL, NULL)", Archive);
            db.Execute("INSERT INTO backpack_items VALUES (?, 51001, 1, 72, 8, 123, NULL)", Archive);
        }

        var report = await BackpackInspection.InspectAsync(Database, gameCounts);
        Assert.Equal(new EquipmentAssignments(0, 0, 2), report.StoredAssignments);
        Assert.True(report.AllMaterialsMatch);
        Assert.Equal(9, report.MatchedMaterials);
        Assert.Equal(QuantityCheck.Missing, report.Samples[BackpackInspection.Control]);

        using (var db = new SQLiteConnection(Database))
        {
            db.Execute("UPDATE backpack_items SET EquippedAvatarId = 123 WHERE Guid = 71");
            db.Execute("UPDATE backpack_items SET EquippedAvatarId = 0 WHERE Guid = 72");
            db.Execute("INSERT INTO backpack_items VALUES (?, 11001, 1, 73, 1, NULL, NULL)", Archive);
        }
        gameCounts.Remove(104001);
        gameCounts.Add(BackpackInspection.Control, 0);
        var reopened = await BackpackInspection.InspectAsync(Database, gameCounts);
        Assert.Equal(new EquipmentAssignments(1, 1, 1), reopened.StoredAssignments);
        Assert.Equal(8, reopened.MatchedMaterials);
        Assert.False(reopened.AllMaterialsMatch);
        Assert.Equal(QuantityCheck.Missing, reopened.Samples[BackpackInspection.Control]);
    }

    [Theory]
    [InlineData("11001, 1, 71, 12, NULL, -1")]
    [InlineData("11001, 1, 71, 12, NULL, 4294967296")]
    [InlineData("51001, 1, 72, 8, 123, 1.5")]
    [InlineData("51001, 1, 72, 8, 123, '0'")]
    [InlineData("104001, 1, 0, 0, NULL, 123")]
    public async Task RejectsInvalidEquipmentAssignments(string invalidRow)
    {
        using (var db = new SQLiteConnection(Database))
        {
            db.Execute("ALTER TABLE backpack_items ADD COLUMN EquippedAvatarId");
            db.Execute($"INSERT INTO backpack_items VALUES (?, {invalidRow})", Archive);
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => BackpackInspection.InspectAsync(Database));
    }

    [Fact]
    public async Task SeparatesPresenceFromGameComparisonAndRetainsUncheckpointedRows()
    {
        using var db = new SQLiteConnection(Database);
        Assert.Equal("wal", db.ExecuteScalar<string>("PRAGMA journal_mode=WAL"));
        db.ExecuteScalar<int>("PRAGMA wal_autocheckpoint=0");
        var expected = new Dictionary<uint, uint>();
        foreach (uint id in BackpackInspection.Materials)
        {
            expected.Add(id, id % 3);
            db.Execute("INSERT INTO backpack_items VALUES (?, ?, ?, 0, 0, NULL)", Archive, id, expected[id]);
        }
        Assert.True(File.Exists(Database + "-wal"));
        string[] paths = [Database, Database + "-wal", Database + "-shm"];
        var before = paths.Select(HashOpenFile).ToArray();
        var report = await BackpackInspection.InspectAsync(Database);
        Assert.Equal(9, report.Rows);
        Assert.True(report.HasAllSamples);
        Assert.False(report.AllMaterialsMatch);
        Assert.True((await BackpackInspection.InspectAsync(Database, expected)).AllMaterialsMatch);
        expected[104303]++;
        Assert.False((await BackpackInspection.InspectAsync(Database, expected)).AllMaterialsMatch);
        Assert.Equal(before, paths.Select(HashOpenFile).ToArray());

        static string HashOpenFile(string path)
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
    }

    [Theory]
    [InlineData("104002, NULL, 0, 0, NULL")]
    [InlineData("104002, '3', 0, 0, NULL")]
    [InlineData("104002, 1.5, 0, 0, NULL")]
    [InlineData("104002, -1, 0, 0, NULL")]
    [InlineData("104002, 4294967296, 0, 0, NULL")]
    [InlineData("0, 2, 0, 0, NULL")]
    [InlineData("4294967296, 1, 0, 0, NULL")]
    [InlineData("104001, 2, 0, 0, NULL")]
    [InlineData("104002, 1, 72, 1, NULL")]
    [InlineData("11001, 2, 73, 1, NULL")]
    [InlineData("51001, 1, 71, 1, 123")]
    [InlineData("51001, 1, 0, 1, 123")]
    public async Task RejectsMalformedOrAmbiguousRowsWithoutReturningPartialResults(string invalidRow)
    {
        using (var db = new SQLiteConnection(Database))
        {
            db.Execute("INSERT INTO backpack_items VALUES (?, 104001, 3, 0, 0, NULL)", Archive);
            db.Execute("INSERT INTO backpack_items VALUES (?, 11001, 1, 71, 12, NULL)", Archive);
            db.Execute($"INSERT INTO backpack_items VALUES (?, {invalidRow})", Archive);
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => BackpackInspection.InspectAsync(Database));
    }

    [Fact]
    public async Task RejectsEmptyOrMixedArchivesAndHonorsCancellation()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => BackpackInspection.InspectAsync(Database));
        using (var db = new SQLiteConnection(Database))
            db.Execute("INSERT INTO backpack_items VALUES (?, 104001, 1, 0, 0, NULL)", Other);
        await Assert.ThrowsAsync<InvalidDataException>(() => BackpackInspection.InspectAsync(Database));
        using (var db = new SQLiteConnection(Database))
            db.Execute("INSERT INTO backpack_archives VALUES (?)", Other);
        await Assert.ThrowsAsync<InvalidDataException>(() => BackpackInspection.InspectAsync(Database));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            BackpackInspection.InspectAsync(Database, token: new CancellationToken(true)));
    }

    [Fact]
    public async Task ClassifiesCatalogIdsAndAllReliquaryVariantsWithoutUsingNames()
    {
        WriteCatalog();
        using (var db = new SQLiteConnection(Database))
        {
            db.Execute("INSERT INTO backpack_items VALUES (?, 104001, 2, 0, 0, NULL)", Archive);
            db.Execute("INSERT INTO backpack_items VALUES (?, 360001, 1, 0, 0, NULL)", Archive);
            db.Execute("INSERT INTO backpack_items VALUES (?, 250001, 1, 0, 0, NULL)", Archive);
            db.Execute("INSERT INTO backpack_items VALUES (?, 11001, 1, 71, 10, NULL)", Archive);
            db.Execute("INSERT INTO backpack_items VALUES (?, 51001, 1, 72, 2, 10)", Archive);
            db.Execute("INSERT INTO backpack_items VALUES (?, 51002, 1, 73, 3, 12)", Archive);
            db.Execute("INSERT INTO backpack_items VALUES (?, 51003, 1, 74, 10, NULL)", Archive);
            db.Execute("INSERT INTO backpack_items VALUES (?, 999, 1, 0, 0, NULL)", Archive);
        }
        var report = await BackpackInspection.InspectAsync(Database, catalogDirectory: folder.FullName);
        var totals = report.CatalogRows;
        Assert.NotNull(totals);
        Assert.Equal(1, totals[CatalogKind.Material]);
        Assert.Equal(1, totals[CatalogKind.Furniture]);
        Assert.Equal(1, totals[CatalogKind.BeyondItem]);
        Assert.Equal(1, totals[CatalogKind.Weapon]);
        Assert.Equal(2, totals[CatalogKind.Reliquary]);
        Assert.Equal(1, totals[CatalogKind.Unknown]);
        Assert.Equal(1, totals[CatalogKind.Conflict]);
        Assert.Equal(report.Rows, totals.Values.Sum());
    }

    [Theory]
    [InlineData("Weapon", "[{\"Id\":104001}]")]
    [InlineData("Reliquary", "[{\"Ids\":[51001,51001]}]")]
    [InlineData("Material", "[{\"Id\":104003}]")]
    [InlineData("Furniture", "[{\"Id\":0}]")]
    [InlineData("Reliquary", "[{\"Id\":51001}]")]
    [InlineData("BeyondItem", "[{")]
    public async Task RejectsCatalogAmbiguityOrMissingSampleIds(string name, string json)
    {
        WriteCatalog();
        using (var db = new SQLiteConnection(Database))
            db.Execute("INSERT INTO backpack_items VALUES (?, 104001, 3, 0, 0, NULL)", Archive);
        File.WriteAllText(Path.Combine(folder.FullName, name + ".json"), json);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            BackpackInspection.InspectAsync(Database, catalogDirectory: folder.FullName));
        Assert.Contains("目录", error.Message);
    }

    [Fact]
    public async Task RejectsWrongTablesAndUnstableOrTruncatedFiles()
    {
        using (var db = new SQLiteConnection(Database))
            db.Execute("DROP TABLE backpack_items");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => BackpackInspection.InspectAsync(Database));
        Assert.Contains("背包表", error.Message);
        File.WriteAllText(Database + "-journal", "fixture");
        error = await Assert.ThrowsAsync<InvalidDataException>(() => BackpackInspection.InspectAsync(Database));
        Assert.Contains("正在变化", error.Message);
        File.Delete(Database + "-journal");
        File.WriteAllBytes(Database, "SQLite"u8.ToArray());
        await Assert.ThrowsAsync<EndOfStreamException>(() => BackpackInspection.InspectAsync(Database));
        Assert.Equal("SQLite", File.ReadAllText(Database));
    }

    private void WriteCatalog()
    {
        var ids = BackpackInspection.Materials.Append(BackpackInspection.Control);
        Write("Material", ids.Select(id => new { Id = id, Name = "same" }));
        Write("Weapon", new[] { new { Id = 11001, Name = "same" } });
        Write("Reliquary", new[] { new { Ids = new[] { 51001, 51002, 51003 } } });
        Write("Furniture", new[] { new { Id = 360001 } });
        Write("BeyondItem", new[] { new { Id = 250001 } });

        void Write(string name, object data) =>
            File.WriteAllText(Path.Combine(folder.FullName, name + ".json"), JsonSerializer.Serialize(data));
    }
}
