// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.Tests.Presentation;

public sealed class ArchiveRestorePreviewTests
{
    [Fact]
    public void SummaryPreservesAllKindsOfChangesInPreviewOrder()
    {
        var dataset = new ArchiveRestoreDatasetPreview(ArchiveRestoreFactKind.GachaCurrent,
            AddCount: 11, SkipCount: 12, ConflictCount: 15, TombstoneCount: 16, ReplaceCount: 13, RemoveCount: 14);

        Assert.Equal("Added 11 · Kept 12 · Replaced 13 · Removed 14 · Conflicts 15 · Reintroduced 16",
            ArchiveDomainPresentation.DescribeDatasetChanges(dataset));
    }

    [Fact]
    public void SummaryOnlyOmitsZeroCounts()
    {
        var empty = new ArchiveRestoreDatasetPreview(ArchiveRestoreFactKind.BagSnapshot, 0, 0, 0, 0, 0, 0);
        Assert.Equal("No changes", ArchiveDomainPresentation.DescribeDatasetChanges(empty));
        Assert.Equal("Kept 1", ArchiveDomainPresentation.DescribeDatasetChanges(empty with { SkipCount = 1 }));
        Assert.Equal("Removed 5 · Conflicts 8", ArchiveDomainPresentation.DescribeDatasetChanges(
            empty with { RemoveCount = 5, ConflictCount = 8 }));
    }

    [Fact]
    public void SettingsUseLocalToBackupDirectionAndRespectThePlan()
    {
        var existing = new ArchiveRestoreSettingDifference("UndoLimit", Guid.NewGuid(), "30", "50", false);

        Assert.Equal("Keep local value 50 · Backup value 30", ArchiveDomainPresentation.DescribeSettingChange(existing));
        Assert.Equal("Change local value 50 to 30", ArchiveDomainPresentation.DescribeSettingChange(
            existing with { WillApply = true }));
        Assert.Equal("Use backup value 30 for this new archive", ArchiveDomainPresentation.DescribeSettingChange(
            existing with { TargetValue = null, WillApply = true }));
        Assert.Equal("Change local value Disabled to Enabled", ArchiveDomainPresentation.DescribeSettingChange(
            new ArchiveRestoreSettingDifference("RequireUniqueArchiveNames", null, "True", "False", true)));
    }

    [Theory]
    [InlineData("The selected target scope will be replaced exactly and target-only data will be removed.", "移除")]
    [InlineData("This restore plan is not eligible for ordinary Undo.", "不支持普通撤销")]
    [InlineData("An Unresolved account mapping must be confirmed explicitly.", "确认")]
    [InlineData("A locally and irreversibly deleted fact would be reintroduced.", "永久删除")]
    public void ChineseConfirmationDescribesTheConsequence(string message, string expected)
    {
        Assert.Contains(expected, AppLanguage.Text(message, CultureInfo.GetCultureInfo(AppLanguage.SimplifiedChinese)));
    }
}
