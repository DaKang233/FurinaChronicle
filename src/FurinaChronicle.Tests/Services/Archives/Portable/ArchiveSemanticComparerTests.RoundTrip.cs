// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Infrastructure.Archives.Portable;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Services.Archives.Portable;

public sealed partial class ArchiveSemanticComparerTests
{
    [Theory]
    [InlineData("phase8c6_synthetic_unresolved")]
    [InlineData(null)]
    public async Task RepresentativeArchiveSurvivesTwoReopenedDatabaseRoundTrips(
        string? unresolvedReason)
    {
        await using MemoryArchiveRestoreDataSource source =
            Create(remapped: false, unresolvedReason: unresolvedReason);
        await VerifyTwoDatabaseRoundTripsAsync(source);
    }

    [Theory]
    [InlineData("windows", "android")]
    [InlineData("android", "windows")]
    public async Task MixedValidationSeedsPreserveSemanticsAcrossTwoHostFileRoundTrips(
        string origin, string peer)
    {
        await using SyntheticArchiveSnapshot source = SyntheticArchiveSnapshot.Create(origin);
        var mainArchive = Assert.Single(source.Catalog.Archives,
            archive => archive.Name.EndsWith(" 主档案", StringComparison.Ordinal));
        var mainAccount = Assert.Single(mainArchive.Accounts, account => account.DisplayName != "空账号");
        var copyAccount = Assert.Single(Assert.Single(source.Catalog.Archives,
            archive => archive.Name == "同 UID 独立副本").Accounts);
        Assert.NotNull(mainAccount.RoleIdentityReference);
        Assert.Equal(mainAccount.RoleIdentityReference, copyAccount.RoleIdentityReference);
        Assert.NotEqual(mainAccount.AccountReference, copyAccount.AccountReference);
        Guid main = mainAccount.AccountReference;
        Guid copy = copyAccount.AccountReference;
        var gacha = await source.ReadGachaRecordsAsync(main).ToArrayAsync();
        var prayer = Assert.Single(gacha, record => record.System == GachaSystem.Prayer);
        var ode = Assert.Single(gacha, record => record.System == GachaSystem.Ode);
        Assert.Equal(prayer.ExternalRecordId, ode.SourceRecordId);
        Assert.NotEqual(prayer.ExternalRecordId, ode.ExternalRecordId);
        Assert.Equal(origin == "windows" ? "53" : "72", ode.ScheduleId);
        Assert.Equal(1, ode.IsUp);
        var revisions = await source.ReadGachaRevisionsAsync(main).ToArrayAsync();
        Assert.Single(revisions, revision => revision.Reference.ExternalRecordId == prayer.ExternalRecordId);
        var odeRevision = Assert.Single(revisions, revision => revision.Reference.ExternalRecordId == ode.ExternalRecordId);
        Assert.Equal(0, odeRevision.Before?.IsUp);
        Assert.NotEqual(ode.ScheduleId, odeRevision.Before?.ScheduleId);
        Assert.Equal(ode, odeRevision.After);

        var challenges = await source.ReadChallengeObservationsAsync(main).ToArrayAsync();
        Assert.Equal(new[] { ChallengeMode.SpiralAbyss, ChallengeMode.ImaginariumTheater, ChallengeMode.StygianOnslaught },
            challenges.Where(ChallengeSeasonCoverage.IsComplete).Select(value => value.Mode).Order());
        var partial = Assert.Single(challenges, value => !ChallengeSeasonCoverage.IsComplete(value));
        Assert.Equal(DataCompleteness.Partial, partial.Completeness);
        Assert.Equal(OccurrenceTimeKind.Unknown,
            Assert.Single(Assert.Single(partial.SpiralAbyssFloors).Chambers).CompletedAt.Kind);
        Assert.Equal(3, Assert.Single(challenges, value => value.Mode == ChallengeMode.StygianOnslaught)
            .MultiplayerStages.Count);

        var months = await source.ReadDiaryMonthsAsync(main).ToArrayAsync();
        var official = Assert.Single(months, month => month.StarwardImportedAt is null);
        var imported = Assert.Single(months, month => month.StarwardImportedAt is not null);
        Assert.All(months, month => Assert.True(month.IsComplete()));
        Assert.Equal(new DiarySource(1, "每日委托", 10, 100), Assert.Single(official.Sources));
        Assert.Equal(new DiarySource(6, "探索", 30, 100), Assert.Single(imported.Sources));
        Assert.Null(imported.Today);
        var mora = official.Entries.Where(entry => entry.Currency == DiaryCurrency.Mora).ToArray();
        Assert.Equal(3, mora.Length);
        Assert.Equal(mora[0], mora[1]);
        Assert.Equal(mora[0].Time, mora[2].Time);
        Assert.Equal(mora[0].ActionId, mora[2].ActionId);
        Assert.NotEqual(mora[0].Action, mora[2].Action);
        Assert.Equal(125000, mora.Sum(entry => entry.Amount));

        var achievements = await source.ReadAchievementsAsync(main).ToArrayAsync();
        Assert.Contains(achievements, record => record is { Id: 84575, Status: AchievementStatus.RewardTaken,
            Origin: DataOrigin.StandardImport });
        Assert.Contains(achievements, record => record is { Status: AchievementStatus.Finished,
            Origin: DataOrigin.UserEntered, CompletedAt: null });
        Assert.Contains(achievements, record => record is { Origin: DataOrigin.LocalCollector,
            CollectorVersion: "0.1.0", GameVersion: "6.0.0" });
        Assert.Equal(AchievementStatus.Unfinished, Assert.Single(await source.ReadAchievementsAsync(copy).ToArrayAsync()).Status);

        var bags = await source.ReadBagSnapshotsAsync(main).ToArrayAsync();
        Assert.Equal(2, bags.Length);
        var before = bags[0].ToObservation(main, mainAccount.RoleIdentityReference.Value);
        var after = bags[1].ToObservation(main, mainAccount.RoleIdentityReference.Value);
        Assert.Equal(9, before.Items.Count);
        Assert.Equal(7, after.Items.Count);
        var comparison = BagSnapshotComparer.Compare(before, after);
        Assert.Empty(comparison.ScopeNetChanges);
        Assert.Equal(7, comparison.ObservedItemChanges.Count);
        Assert.All(comparison.ObservedItemChanges.Values, delta => Assert.Equal(7, delta));
        Assert.Empty(await source.ReadBagSnapshotsAsync(copy).ToArrayAsync());

        await VerifyTwoDatabaseRoundTripsAsync(source, origin, peer);
    }

    private static async Task VerifyTwoDatabaseRoundTripsAsync(
        IArchiveExportSnapshot source, string origin = "windows", string peer = "android")
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            "FurinaChronicleTests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string original = Path.Combine(root, $"{origin}-origin.fca");
            await using (var output = File.Create(original))
                await WritePackageAsync(output, source, $"{origin}-synthetic-origin");

            string input = original;
            foreach (string receivingPlatform in new[] { peer, origin })
            {
                // Both receiving databases start independently; the second does not reuse the seed.
                var target = new RoundTripDatabase(Path.Combine(root, $"{receivingPlatform}-like"));
                await using (var stream = File.OpenRead(input))
                {
                    var applied = await target.ApplyMergeAsync(stream);
                    Assert.True(applied.Status == ChangeExecutionStatus.Applied, applied.ConflictReason);
                    Assert.NotNull(applied.Receipt);
                }
                await using (var stream = File.OpenRead(input))
                {
                    var replayed = await target.ApplyMergeAsync(stream);
                    Assert.True(replayed.Status == ChangeExecutionStatus.NoOp, replayed.ConflictReason);
                }

                string exported = Path.Combine(root, $"{receivingPlatform}-reopened.fca");
                await using (var output = File.Create(exported))
                    await target.ExportAfterReopenAsync(output, $"{receivingPlatform}-like");

                await using var expected = File.OpenRead(original);
                await using var actual = File.OpenRead(exported);
                var comparison = await ComparePackagesAsync(root, expected, actual);
                Assert.True(comparison.IsEquivalent,
                    $"{receivingPlatform}: " + string.Join(" | ", comparison.Differences.Select(value =>
                        $"{value.Path}:{value.ExpectedCount}->{value.ActualCount}:{value.ValueDigest}")));
                input = exported;
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static Task<ArchiveWriteResult> WritePackageAsync(
        Stream stream, IArchiveExportSnapshot source, string platform) =>
        new ArchivePackageWriter().WriteAsync(stream, source, TestGenerator(platform));

    private static ArchiveGeneratorInfo TestGenerator(string platform) =>
        new("FurinaChronicle", "0.8.15.1", "8C.6", "0000000", platform);

    private static async Task<ArchiveSemanticComparison> ComparePackagesAsync(
        string root,
        byte[] expected,
        byte[] actual)
    {
        await using var expectedStream = new MemoryStream(expected);
        await using var actualStream = new MemoryStream(actual);
        return await ComparePackagesAsync(root, expectedStream, actualStream);
    }

    private static async Task<ArchiveSemanticComparison> ComparePackagesAsync(
        string root, Stream expectedStream, Stream actualStream)
    {
        var stager = new SqliteArchiveRestoreInputStager(
            new ArchivePackageReader(),
            new ArchiveRestoreStorageOptions(
                Path.Combine(root, "comparison-staging")));
        await using IArchiveRestoreStagedPackage expectedPackage =
            await stager.StageAsync(expectedStream);
        await using IArchiveRestoreStagedPackage actualPackage =
            await stager.StageAsync(actualStream);

        Assert.True(expectedPackage.ContainerLength > 0);
        Assert.True(expectedPackage.StagingLength > 0);
        Assert.True(expectedPackage.Summary.UncompressedLength > 0);
        Assert.True(actualPackage.ContainerLength > 0);
        Assert.True(actualPackage.StagingLength > 0);
        Assert.True(actualPackage.Summary.UncompressedLength > 0);
        return await new ArchiveSemanticComparer().CompareAsync(
            expectedPackage,
            actualPackage);
    }

    private sealed class RoundTripDatabase
    {
        private readonly string directory;
        private readonly string databasePath;
        private int operationIndex;
        private ArchiveRestoreReceipt? previousReceipt;

        public RoundTripDatabase(string directory)
        {
            this.directory = directory;
            Directory.CreateDirectory(directory);
            databasePath = Path.Combine(directory, "roundtrip.db3");
        }

        public async Task<ArchiveRestoreApplyResult> ApplyMergeAsync(byte[] package)
        {
            await using var stream = new MemoryStream(package);
            return await ApplyMergeAsync(stream);
        }

        public async Task<ArchiveRestoreApplyResult> ApplyMergeAsync(Stream stream)
        {
            operationIndex++;
            await using var database = new FurinaDatabase(
                new SqliteDatabaseOptions(databasePath));
            await database.InitializeAsync();
            var reader = new ArchivePackageReader();
            var stager = new SqliteArchiveRestoreInputStager(
                reader,
                new ArchiveRestoreStorageOptions(
                    Path.Combine(directory, $"staging-{operationIndex}")));
            await using IArchiveRestoreStagedPackage staged =
                await stager.StageAsync(stream);
            ArchiveCatalog catalog = staged.Catalog;
            foreach (ArchiveCatalogAccount account in catalog.Archives
                         .SelectMany(value => value.Accounts))
            {
                await foreach (GachaRevisionItem revision in staged
                                   .ReadGachaRevisionsAsync(
                                       account.AccountReference))
                {
                    Assert.False(string.IsNullOrWhiteSpace(
                        revision.Reference.ExternalRecordId));
                }
            }
            var snapshots = new SqliteArchiveExportSnapshotFactory(
                database,
                TimeProvider.System,
                new ArchiveSnapshotStorageOptions(
                    Path.Combine(directory, $"planning-{operationIndex}")));
            var planner = new PlanArchiveRestore(
                new SqliteArchiveRestoreTargetSnapshotFactory(snapshots),
                TimeProvider.System);
            ArchiveRestoreArchiveDecision[]? archiveDecisions =
                previousReceipt?.Archives
                    .Select(value => new ArchiveRestoreArchiveDecision(
                        value.SourceArchiveReference,
                        ArchiveRestoreArchiveDecisionKind.MapExisting,
                        value.TargetArchiveId))
                    .ToArray();
            ArchiveRestoreAccountDecision[]? accountDecisions =
                previousReceipt?.Accounts
                    .Select(value => new ArchiveRestoreAccountDecision(
                        value.SourceAccountReference,
                        ArchiveRestoreAccountDecisionKind.MapExisting,
                        value.TargetAccountId))
                    .ToArray();
            var request = new ArchiveRestorePlanRequest(
                staged,
                archiveDecisions,
                accountDecisions);
            ArchiveRestorePlan plan = await planner.PlanAsync(request);
            ArchiveRestoreConfirmation[] confirmations = plan.Confirmations
                .Where(value => !value.Satisfied)
                .Select(value => new ArchiveRestoreConfirmation(
                    value.Kind,
                    value.Reference,
                    value.MarkerKey,
                    value.MarkerVersion))
                .ToArray();
            if (confirmations.Length > 0)
            {
                request = request with { Confirmations = confirmations };
                plan = await planner.PlanAsync(request);
            }
            Assert.True(
                plan.CanApply,
                string.Join(
                    " | ",
                    plan.Conflicts.Select(value =>
                        $"{value.Code}:{value.SourceAccountReference}:" +
                        $"{value.StableReference}:{value.Message}")
                        .Concat(plan.Archives
                            .Where(value => value.Kind ==
                                ArchiveRestoreArchiveMappingKind
                                    .RequiresSelection)
                            .Select(value =>
                                $"archive-selection:{value.SourceName}"))
                        .Concat(plan.Accounts
                            .Where(value => value.Kind is
                                ArchiveRestoreAccountMappingKind
                                    .RequiresSelection or
                                ArchiveRestoreAccountMappingKind.Collision)
                            .Select(value =>
                                $"account:{value.SourceAccountReference}:" +
                                value.Kind))
                        .Concat(plan.Confirmations
                            .Where(value => !value.Satisfied)
                            .Select(value =>
                                $"confirmation:{value.Kind}:" +
                                value.Reference))));

            DateTimeOffset now =
                new(2026, 10, 25, 12, operationIndex, 0, TimeSpan.Zero);
            ArchiveRestoreApplyResult result =
                await new SqliteGachaAtomicChangeStore(database).ApplyAsync(
                new ArchiveRestoreApplyRequest(
                    staged,
                    plan,
                    OperationId.New(),
                    now,
                    now.AddSeconds(1),
                    "Phase 8C.6 synthetic round-trip"));
            previousReceipt = result.Receipt ?? previousReceipt;
            return result;
        }

        public async Task<byte[]> ExportAfterReopenAsync(string platform)
        {
            using var stream = new MemoryStream();
            await ExportAfterReopenAsync(stream, platform);
            return stream.ToArray();
        }

        public async Task ExportAfterReopenAsync(Stream stream, string platform)
        {
            await using var database = new FurinaDatabase(
                new SqliteDatabaseOptions(databasePath));
            await database.InitializeAsync();
            var snapshots = new SqliteArchiveExportSnapshotFactory(
                database,
                TimeProvider.System,
                new ArchiveSnapshotStorageOptions(
                    Path.Combine(directory, $"export-{operationIndex}")));
            var exporter = new ArchiveLogicalExporter(
                snapshots,
                new ArchivePackageWriter(),
                new ArchivePackageReader());
            await exporter.ExportAsync(stream, ArchiveExportScope.All(), TestGenerator(platform));
        }
    }
}
