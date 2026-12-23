// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Infrastructure.Gacha.Metadata;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Localization;
using FurinaChronicle.Infrastructure.Gacha.Uigf.Compatibility;
using FurinaChronicle.Infrastructure.Gacha.Uigf.V4_2;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Gacha.Exporting;
using FurinaChronicle.Services.Gacha.Importing;
using FurinaChronicle.Services.Gacha.Writing;

namespace FurinaChronicle.Tests.Infrastructure.Gacha.Uigf.V4_2;

public sealed class UigfV42ExternalFileSmokeTests
{
    public const string FileEnvironmentVariable =
        "FURINA_UIGF_TEST_FILE";

    [Fact]
    public Task CompactV40FileCommitsAndRoundTripsUsingEmbeddedMetadata()
    {
        const string backup = """
            {
              "info":{"version":"v4.0","export_timestamp":1743670000,"export_app":"fixture","export_app_version":"1"},
              "hk4e":[{"uid":"100000001","timezone":8,"list":[
                {"id":"1","uigf_gacha_type":"301","gacha_type":"301","item_id":"10000089","time":"2025-03-30 20:00:00"},
                {"id":"2","uigf_gacha_type":"301","gacha_type":"301","item_id":"11301","time":"2025-04-02 12:00:00"}
              ]}]
            }
            """;
        return VerifyImportAsync(() => new MemoryStream(Encoding.UTF8.GetBytes(backup)));
    }

    [Fact]
    [Trait("Category", "ExternalSmoke")]
    public async Task ExecuteAsync_ConfiguredFile_ImportsPersistsPagesAndDeduplicates()
    {
        string? sourcePath =
            Environment.GetEnvironmentVariable(
                FileEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return;
        }

        Assert.True(
            File.Exists(sourcePath),
            $"Configured UIGF file does not exist: {sourcePath}");
        await VerifyImportAsync(() => File.OpenRead(sourcePath));
    }

    private static async Task VerifyImportAsync(Func<Stream> open)
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            "FurinaChronicleExternalUigfTests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        var database = new FurinaDatabase(
            new SqliteDatabaseOptions(
                Path.Combine(directory, "uigf.db3")));

        try
        {
            var archives =
                new SqlitePlayerArchiveRepository(database);
            var accounts =
                new SqliteGameAccountRepository(database);
            var records =
                new SqliteGachaRecordRepository(database);
            var service = new ImportUigfGachaRecords(
                new UigfCompatibleGachaReader(
                    new UigfV42GachaReader(),
                    new EmbeddedGachaLocalizationSource(),
                    TimeProvider.System),
                new UigfImportItemMetadataProvider(),
                archives,
                accounts,
                new CommitGachaRecords(
                    new SqliteGachaAtomicChangeStore(database)));

            Guid archiveId = Guid.NewGuid();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            await archives.AddAsync(
                new PlayerArchive(
                    archiveId,
                    "External UIGF smoke test",
                    now,
                    now));

            await using (Stream firstStream = open())
            {
                GachaImportResult first =
                    await service.ExecuteAsync(
                        firstStream,
                        archiveId);

                Assert.True(first.TotalCount > 0);
                Assert.Equal(first.TotalCount, first.ImportedCount);
                Assert.Equal(0, first.DuplicateCount);
                Assert.Equal(0, first.InvalidCount);
                Assert.True(first.CreatedAccountCount > 0);
            }

            IReadOnlyList<GameAccount> storedAccounts =
                await accounts.GetByArchiveIdAsync(archiveId);
            Assert.NotEmpty(storedAccounts);
            int storedCount = 0;
            foreach (GameAccount account in storedAccounts)
            {
                int accountCount =
                    await records.CountAsync(account.Id);
                storedCount += accountCount;
                Assert.Equal(
                    Math.Min(50, accountCount),
                    (await records.GetPageAsync(
                        account.Id,
                        offset: 0,
                        count: 50)).Count);
            }

            await using (Stream duplicateStream = open())
            {
                GachaImportResult duplicate =
                    await service.ExecuteAsync(
                        duplicateStream,
                        archiveId);

                Assert.Equal(storedCount, duplicate.TotalCount);
                Assert.Equal(0, duplicate.ImportedCount);
                Assert.Equal(storedCount, duplicate.DuplicateCount);
                Assert.Equal(0, duplicate.InvalidCount);
                Assert.Equal(0, duplicate.CreatedAccountCount);
            }

            var loadData = new LoadGachaExportData(
                archives,
                accounts,
                records,
                TimeProvider.System);
            var exportService = new ExportUigfV42GachaRecords(
                loadData,
                new UigfV42GachaWriter(
                    new EmptyGachaItemMetadataProvider()));
            await using var exportedStream = new MemoryStream();
            GachaExportResult exported =
                await exportService.ExecuteAsync(
                    exportedStream,
                    archiveId,
                    storedAccounts.Select(account => account.Id).ToArray(),
                    UigfV42ExportOptions.Compatible);
            Assert.Equal(storedAccounts.Count, exported.AccountCount);
            Assert.Equal(storedCount, exported.RecordCount);

            exportedStream.Position = 0;
            GachaImportResult second =
                await service.ExecuteAsync(
                    exportedStream,
                    archiveId);

            Assert.Equal(0, second.ImportedCount);
            Assert.Equal(storedCount, second.TotalCount);
            Assert.Equal(storedCount, second.DuplicateCount);
            Assert.Equal(0, second.InvalidCount);
            Assert.Equal(0, second.CreatedAccountCount);
        }
        finally
        {
            await database.DisposeAsync();
            Directory.Delete(directory, recursive: true);
        }
    }
}
