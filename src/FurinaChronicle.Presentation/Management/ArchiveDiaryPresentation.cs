// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Services.Archives.Portable;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Management;

public static class ArchiveDiaryPresentation
{
    public static string LegacyScope => AppLanguage.Text("This backup version does not contain Traveler's Diary. Restore will keep local diary records.");

    public static bool IncludesDiary(ArchiveManifest manifest) =>
        ArchiveVersionDispatcher.IncludesTravelersDiary(manifest.FormatVersion);

    public static string DescribePackage(ArchiveManifest manifest)
    {
        if (!IncludesDiary(manifest)) return LegacyScope;
        var counts = manifest.Datasets.Single(d => d.DatasetReference == "travelers-diary").RecordCounts;
        return AppLanguage.Format($"Traveler's Diary contains {counts["months"]:N0} monthly summaries and {counts["entries"]:N0} income entries.");
    }

    public static string? DescribeConflict(ArchiveRestoreConflict conflict) => conflict switch
    {
        { Code: ArchiveRestoreConflictCode.TravelersDiaryAccountRemoval } =>
            AppLanguage.Text("This backup does not contain Traveler's Diary. Replacing the whole archive would remove accounts that have diary records. Merge the backup or narrow the replacement scope."),
        { FactKind: ArchiveRestoreFactKind.DiaryMonth, Code: ArchiveRestoreConflictCode.CurrentFactDifference } =>
            AppLanguage.Format($"The backup and local records differ for Traveler's Diary {MonthLabel(conflict.StableReference)}.") +
            AppLanguage.Text(" To restore from this backup, choose Traveler's Diary for the account and review which months will be removed."),
        { FactKind: ArchiveRestoreFactKind.DiaryMonth, Code: ArchiveRestoreConflictCode.AccountMapping } =>
            AppLanguage.Format($"Traveler's Diary {MonthLabel(conflict.StableReference)} could not be matched to a game character. Check the account mapping."),
        _ => null
    };

    // A package can explicitly declare zero months. Show what that means for
    // each selected local account before confirming a destructive replacement.
    public static string DescribeRemovals(ArchiveRestorePlan plan)
    {
        if (plan.Mode != ArchiveRestoreMode.Replace) return "";
        var groups = plan.Removals.Where(r => r.Kind == ArchiveRestoreFactKind.DiaryMonth)
            .GroupBy(r => (r.TargetArchiveId, r.TargetAccountId));
        var lines = new List<string>();
        foreach (var group in groups)
        {
            var (archiveId, accountId) = group.Key;
            string archive = plan.Archives.FirstOrDefault(a => a.TargetArchiveId == archiveId)?.ProposedName
                ?? archiveId.ToString("N")[..8];
            string account = plan.Accounts.FirstOrDefault(a => a.TargetAccountId == accountId)?.NaturalIdentity?.Uid
                ?? accountId.ToString("N")[..8];
            string months = string.Join("、", group.OrderBy(r => r.StableReference, StringComparer.Ordinal)
                .Select(r => MonthLabel(r.StableReference)));
            lines.Add(AppLanguage.Format($"Traveler's Diary for account {account} in archive '{archive}' will be removed for {months}, including all entries."));
        }
        return string.Join(Environment.NewLine, lines);
    }

    private static string MonthLabel(string? reference) =>
        reference is { Length: 6 } ? reference.Insert(4, "-") : "";
}
