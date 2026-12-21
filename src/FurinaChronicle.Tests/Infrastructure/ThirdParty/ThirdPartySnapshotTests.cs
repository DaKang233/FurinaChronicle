// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Infrastructure.ThirdParty;

namespace FurinaChronicle.Tests.Infrastructure.ThirdParty;

public sealed class ThirdPartySnapshotTests
{
    [Fact]
    public void CleanerPreservesActiveAndUnrelatedFilesAndRemovesAbandonedSnapshot()
    {
        string directory = Directory.CreateTempSubdirectory("Furina-ScanTest-").FullName;
        try
        {
            string stale = Path.Combine(directory, Guid.NewGuid().ToString("N"));
            string unrelated = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".db");
            using (var running = new ThirdPartySnapshot(directory))
            {
                File.WriteAllText(running.DatabasePath, "active");
                File.WriteAllText(unrelated, "unrelated");
                foreach (string suffix in new[] { ".lease", ".db", ".db-wal", ".db-shm", ".db-journal" })
                    File.WriteAllBytes(stale + suffix, []);
                ThirdPartySnapshot.CleanAbandoned(directory);
                Assert.Equal("active", File.ReadAllText(running.DatabasePath));
                Assert.Equal("unrelated", File.ReadAllText(unrelated));
                Assert.Empty(Directory.GetFiles(directory, Path.GetFileName(stale) + "*"));
            }
            Assert.Equal(unrelated, Assert.Single(Directory.GetFiles(directory)));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task ScanRejectsRollbackJournalAndNeverModifiesSource()
    {
        string directory = Directory.CreateTempSubdirectory("Furina-ScanTest-").FullName;
        try
        {
            string file = Path.Combine(directory, "source.db");
            File.WriteAllText(file, "fixture");
            File.WriteAllText(file + "-journal", "test");
            var source = new ThirdPartyFile(ThirdPartySource.Hutao, file);
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => ThirdPartyDatabase.ScanAsync(source));
            Assert.Contains("正在变化", error.Message);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                ThirdPartyDatabase.ScanAsync(source, new CancellationToken(true)));
            Assert.Equal("fixture", File.ReadAllText(file));
            Assert.Equal("test", File.ReadAllText(file + "-journal"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
