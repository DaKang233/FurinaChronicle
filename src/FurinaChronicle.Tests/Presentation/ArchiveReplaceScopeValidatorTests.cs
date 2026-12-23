// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.Tests.Presentation;

public sealed class ArchiveReplaceScopeValidatorTests
{
    private static readonly Guid ArchiveA = Guid.NewGuid();
    private static readonly Guid ArchiveB = Guid.NewGuid();
    private static readonly Guid AccountA = Guid.NewGuid();
    private static readonly Guid AccountB = Guid.NewGuid();

    [Fact]
    public void AchievementScopeRequiresDeclaredCoverageAndLabelsConflicts()
    {
        var scope = new ArchiveReplaceSelection(ArchiveA, ArchiveReplaceScopeKind.Domain,
            AccountA, ArchiveReplaceDomain.Achievements);
        Assert.Null(ArchiveReplaceScopeValidator.Validate(Catalog(), [scope]));
        Assert.Contains("Achievements", ArchiveReplaceScopeValidator.Describe(Catalog(), scope));
        Assert.Equal(ArchiveDomainPresentation.LegacyAchievements,
            ArchiveReplaceScopeValidator.Validate(Catalog(), [scope], includesAchievements: false));
        var conflict = new ArchiveRestoreConflict(ArchiveRestoreConflictCode.CurrentFactDifference,
            "different", ArchiveA, AccountA, ArchiveRestoreFactKind.Achievement, "84575");
        Assert.Contains("84575", ArchiveDomainPresentation.DescribeConflict(conflict));
        Assert.Contains("narrow the replacement scope", ArchiveDomainPresentation.DescribeConflict(
            new(ArchiveRestoreConflictCode.AchievementAccountRemoval, "blocked")));
    }

    [Fact]
    public void DiarySelectionRequiresCoverageAndDoesNotOverlapAccount()
    {
        var catalog = Catalog();
        var diary = new ArchiveReplaceSelection(ArchiveA, ArchiveReplaceScopeKind.Domain,
            AccountA, ArchiveReplaceDomain.TravelersDiary);
        var account = new ArchiveReplaceSelection(ArchiveA, ArchiveReplaceScopeKind.Account, AccountA);
        Assert.Null(ArchiveReplaceScopeValidator.Validate(catalog, [diary], includesDiary: true));
        Assert.Contains("Traveler's Diary", ArchiveReplaceScopeValidator.Describe(catalog, diary));
        Assert.Contains("overlap", ArchiveReplaceScopeValidator.Validate(catalog, [account, diary]));
        Assert.Equal(ArchiveDiaryPresentation.LegacyScope,
            ArchiveReplaceScopeValidator.Validate(catalog, [diary], includesDiary: false));
        Assert.Null(ArchiveReplaceScopeValidator.Validate(catalog, [account], includesDiary: false));
    }

    [Fact]
    public void OldPackageIsDescribedAsExcludedAndDiaryConflictIncludesMonth()
    {
        var legacy = new ArchiveManifest("furina-archive", "1.0", DateTimeOffset.UnixEpoch,
            new("FurinaChronicle", "0.10", "10", "tests", "windows"),
            new(ArchiveExportScopeKind.AllArchives, [], "supported_logical_scope"), [],
            "settings/portable.v1.json", "checksums.sha256");
        Assert.False(ArchiveDiaryPresentation.IncludesDiary(legacy));
        Assert.Equal(ArchiveDiaryPresentation.LegacyScope, ArchiveDiaryPresentation.DescribePackage(legacy));
        Assert.Contains("keep local Ode records and their revisions", ArchiveDomainPresentation.DescribePackage(legacy));
        Assert.Contains("narrow the replacement scope", ArchiveDomainPresentation.DescribeConflict(
            new(ArchiveRestoreConflictCode.OdeAccountRemoval, "blocked")));
        var conflict = new ArchiveRestoreConflict(ArchiveRestoreConflictCode.CurrentFactDifference,
            "different", ArchiveA, AccountA, ArchiveRestoreFactKind.DiaryMonth, "202601");
        Assert.Contains("2026-01", ArchiveDiaryPresentation.DescribeConflict(conflict));
        Assert.Contains("narrow the replacement scope", ArchiveDiaryPresentation.DescribeConflict(
            new(ArchiveRestoreConflictCode.TravelersDiaryAccountRemoval, "blocked")));
    }

    [Fact]
    public void ValidScopesPassAndAreDescribed()
    {
        ArchiveCatalog catalog = Catalog();
        var selections = new List<ArchiveReplaceSelection>
        {
            new(ArchiveA, ArchiveReplaceScopeKind.Account, AccountA),
            new(ArchiveA, ArchiveReplaceScopeKind.Domain, AccountB,
                ArchiveReplaceDomain.ChallengeObservation),
            new(ArchiveB, ArchiveReplaceScopeKind.Archive)
        };

        Assert.Null(ArchiveReplaceScopeValidator.Validate(catalog, selections));
        Assert.Contains(
            "Account",
            ArchiveReplaceScopeValidator.Describe(catalog, selections[0]));
        Assert.Contains(
            "Challenge observations",
            ArchiveReplaceScopeValidator.Describe(catalog, selections[1]));
    }

    [Fact]
    public void ArchiveScopeOverlappingAccountScopeIsRejected()
    {
        ArchiveCatalog catalog = Catalog();
        var selections = new List<ArchiveReplaceSelection>
        {
            new(ArchiveA, ArchiveReplaceScopeKind.Archive),
            new(ArchiveA, ArchiveReplaceScopeKind.Account, AccountA)
        };

        string? error = ArchiveReplaceScopeValidator.Validate(catalog, selections);

        Assert.NotNull(error);
        Assert.Contains("overlap", error);
        Assert.Contains("No data was written", error);
    }

    [Fact]
    public void DomainOverlapAndDuplicateScopesAreRejected()
    {
        ArchiveCatalog catalog = Catalog();
        var duplicate = new List<ArchiveReplaceSelection>
        {
            new(ArchiveA, ArchiveReplaceScopeKind.Domain, AccountA,
                ArchiveReplaceDomain.Gacha),
            new(ArchiveA, ArchiveReplaceScopeKind.Domain, AccountA,
                ArchiveReplaceDomain.Gacha)
        };
        var overlap = new List<ArchiveReplaceSelection>
        {
            new(ArchiveA, ArchiveReplaceScopeKind.Account, AccountA),
            new(ArchiveA, ArchiveReplaceScopeKind.Domain, AccountA,
                ArchiveReplaceDomain.ItemObservation)
        };

        Assert.Contains("duplicates", ArchiveReplaceScopeValidator.Validate(catalog, duplicate));
        Assert.Contains("overlap", ArchiveReplaceScopeValidator.Validate(catalog, overlap));
    }

    [Fact]
    public void EmptyUnknownAndMalformedScopesAreRejected()
    {
        ArchiveCatalog catalog = Catalog();
        Assert.Contains(
            "at least one",
            ArchiveReplaceScopeValidator.Validate(catalog, []));
        Assert.Contains(
            "does not exist",
            ArchiveReplaceScopeValidator.Validate(
                catalog,
                [new ArchiveReplaceSelection(
                    Guid.NewGuid(), ArchiveReplaceScopeKind.Archive)]));
        Assert.Contains(
            "invalid",
            ArchiveReplaceScopeValidator.Validate(
                catalog,
                [new ArchiveReplaceSelection(
                    ArchiveA,
                    ArchiveReplaceScopeKind.Archive,
                    AccountA)]));
        Assert.Contains(
            "missing",
            ArchiveReplaceScopeValidator.Validate(
                catalog,
                [new ArchiveReplaceSelection(
                    ArchiveA,
                    ArchiveReplaceScopeKind.Account,
                    Guid.NewGuid())]));
    }

    private static ArchiveCatalog Catalog() => new(
        [],
        [
            new ArchiveCatalogArchive(
                ArchiveA,
                "档案 A",
                DateTimeOffset.Now.AddDays(-1),
                DateTimeOffset.Now,
                [
                    new ArchiveCatalogAccount(
                        AccountA,
                        null,
                        "账号 A",
                        "100000001",
                        GameServerRegion.ChinaOfficial,
                        false,
                        null,
                        DateTimeOffset.Now,
                        DateTimeOffset.Now),
                    new ArchiveCatalogAccount(
                        AccountB,
                        null,
                        "账号 B",
                        "100000002",
                        GameServerRegion.ChinaOfficial,
                        false,
                        null,
                        DateTimeOffset.Now,
                        DateTimeOffset.Now)
                ]),
            new ArchiveCatalogArchive(
                ArchiveB,
                "档案 B",
                DateTimeOffset.Now.AddDays(-1),
                DateTimeOffset.Now,
                [])
        ]);
}
