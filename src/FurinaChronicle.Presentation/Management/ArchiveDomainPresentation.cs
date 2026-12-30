// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Services.Archives.Portable;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Management;

public static class ArchiveDomainPresentation
{
    public static string LegacyAchievements => AppLanguage.Text("This backup version does not contain achievements. Restore will keep local achievement records.");

    public static string LegacyBags => AppLanguage.Text("This backup predates bag snapshots. Restore will keep local bag snapshots.");

    public static bool IncludesBags(ArchiveManifest manifest) =>
        ArchiveVersionDispatcher.IncludesBagSnapshots(manifest.FormatVersion);

    public static bool IncludesAchievements(ArchiveManifest manifest) =>
        ArchiveVersionDispatcher.IncludesAchievements(manifest.FormatVersion);

    public static string DescribePackage(ArchiveManifest manifest)
    {
        string diary = ArchiveDiaryPresentation.DescribePackage(manifest);
        if (!ArchiveVersionDispatcher.IncludesOdes(manifest.FormatVersion))
            diary += Environment.NewLine + AppLanguage.Text("This backup version does not contain Odes. Restore will keep local Ode records and their revisions.");
        if (IncludesBags(manifest))
        {
            long snapshots = manifest.Datasets.Single(d => d.DatasetReference == "bag-snapshots").RecordCounts["snapshots"];
            diary += Environment.NewLine + AppLanguage.Format($"This backup contains {snapshots:N0} bag snapshots.");
        }
        else diary += Environment.NewLine + LegacyBags;
        if (!IncludesAchievements(manifest)) return diary + Environment.NewLine + LegacyAchievements;
        long count = manifest.Datasets.Single(d => d.DatasetReference == "achievements").RecordCounts["records"];
        return diary + Environment.NewLine + AppLanguage.Format($"Achievement records: {count:N0}.");
    }

    public static string? DescribeConflict(ArchiveRestoreConflict conflict) => conflict switch
    {
        { Code: ArchiveRestoreConflictCode.BagAccountRemoval } =>
            AppLanguage.Text("Replacing the entire archive would delete an account with bag snapshots that this backup cannot restore. Merge or narrow the selection."),
        { FactKind: ArchiveRestoreFactKind.BagSnapshot, Code: ArchiveRestoreConflictCode.CurrentFactDifference } =>
            AppLanguage.Format($"Bag snapshot {conflict.StableReference} has different data under the same ID. Review the target account before replacing its bag history."),
        { FactKind: ArchiveRestoreFactKind.BagSnapshot, Code: ArchiveRestoreConflictCode.AccountMapping } =>
            AppLanguage.Text("The bag snapshot requires a game account linked to a character. Check the account mapping."),
        { Code: ArchiveRestoreConflictCode.OdeAccountRemoval } =>
            AppLanguage.Text("This backup does not contain Odes. Replacing the whole archive would remove accounts that have Ode records or revisions. Merge the backup or narrow the replacement scope."),
        { Code: ArchiveRestoreConflictCode.AchievementAccountRemoval } =>
            AppLanguage.Text("This backup does not contain achievements. Replacing the whole archive would remove accounts that have achievement records. Merge the backup or narrow the replacement scope."),
        { FactKind: ArchiveRestoreFactKind.Achievement, Code: ArchiveRestoreConflictCode.CurrentFactDifference } =>
            AppLanguage.Format($"Achievement {conflict.StableReference} differs in progress, status, time, or source and cannot be merged. Review the differences and decide whether to replace achievement records for this account."),
        { FactKind: ArchiveRestoreFactKind.Achievement, Code: ArchiveRestoreConflictCode.AccountMapping } =>
            AppLanguage.Format($"Achievement {conflict.StableReference} could not be matched to a game character. Check the account mapping."),
        _ => ArchiveDiaryPresentation.DescribeConflict(conflict),
    };

    public static string DescribeSettingChange(ArchiveRestoreSettingDifference difference)
    {
        static string DisplayValue(string? value) => bool.TryParse(value, out bool enabled)
            ? AppLanguage.Text(enabled ? "Enabled" : "Disabled")
            : value ?? AppLanguage.Text("None");

        string source = DisplayValue(difference.SourceValue);
        if (difference.TargetValue is null && difference.WillApply && difference.SourceArchiveReference.HasValue)
            return AppLanguage.Format($"Use backup value {source} for this new archive");

        string local = DisplayValue(difference.TargetValue);
        return difference.WillApply
            ? AppLanguage.Format($"Change local value {local} to {source}")
            : AppLanguage.Format($"Keep local value {local} · Backup value {source}");
    }

    public static string DescribeDatasetChanges(ArchiveRestoreDatasetPreview dataset)
    {
        var changes = new List<string>(6);
        if (dataset.AddCount != 0) changes.Add(AppLanguage.Format($"Added {dataset.AddCount}"));
        if (dataset.SkipCount != 0) changes.Add(AppLanguage.Format($"Kept {dataset.SkipCount}"));
        if (dataset.ReplaceCount != 0) changes.Add(AppLanguage.Format($"Replaced {dataset.ReplaceCount}"));
        if (dataset.RemoveCount != 0) changes.Add(AppLanguage.Format($"Removed {dataset.RemoveCount}"));
        if (dataset.ConflictCount != 0) changes.Add(AppLanguage.Format($"Conflicts {dataset.ConflictCount}"));
        if (dataset.TombstoneCount != 0) changes.Add(AppLanguage.Format($"Reintroduced {dataset.TombstoneCount}"));
        return changes.Count == 0 ? AppLanguage.Text("No changes") : string.Join(" · ", changes);
    }

    public static string DescribeRemovals(ArchiveRestorePlan plan)
    {
        if (plan.Mode != ArchiveRestoreMode.Replace) return "";
        var lines = new List<string>();
        string diary = ArchiveDiaryPresentation.DescribeRemovals(plan);
        if (diary.Length > 0) lines.Add(diary);
        foreach (var group in plan.Removals.Where(r => r.Kind is
                     ArchiveRestoreFactKind.Achievement or ArchiveRestoreFactKind.BagSnapshot)
                     .GroupBy(r => (r.TargetArchiveId, r.TargetAccountId, r.Kind)))
        {
            var (archiveId, accountId, kind) = group.Key;
            string archive = plan.Archives.FirstOrDefault(a => a.TargetArchiveId == archiveId)?.ProposedName
                ?? archiveId.ToString("N")[..8];
            string account = plan.Accounts.FirstOrDefault(a => a.TargetAccountId == accountId)?.NaturalIdentity?.Uid
                ?? accountId.ToString("N")[..8];
            if (kind == ArchiveRestoreFactKind.BagSnapshot)
            {
                lines.Add(AppLanguage.Format($"This will remove {group.Count():N0} bag snapshots for account {account} in archive '{archive}'."));
                continue;
            }
            string ids = string.Join("、", group.Select(r => r.StableReference).Take(20));
            if (group.Count() > 20) ids += "…";
            lines.Add(AppLanguage.Format($"The operation will remove {group.Count():N0} achievement records ({ids}) for account {account} in archive '{archive}'."));
        }
        return string.Join(Environment.NewLine, lines);
    }
}
