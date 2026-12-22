// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.Presentation.Management;

public static class ArchiveDomainPresentation
{
    public const string LegacyAchievements = "此版本备份未包含成就，恢复时保留本地成就记录。";

    public static bool IncludesAchievements(ArchiveManifest manifest) =>
        ArchiveVersionDispatcher.IncludesAchievements(manifest.FormatVersion);

    public static string DescribePackage(ArchiveManifest manifest)
    {
        string diary = ArchiveDiaryPresentation.DescribePackage(manifest);
        if (!ArchiveVersionDispatcher.IncludesOdes(manifest.FormatVersion))
            diary += Environment.NewLine + "此版本备份未包含颂愿，恢复时保留本地颂愿记录及其修订。";
        if (!IncludesAchievements(manifest)) return diary + Environment.NewLine + LegacyAchievements;
        long count = manifest.Datasets.Single(d => d.DatasetReference == "achievements").RecordCounts["records"];
        return diary + Environment.NewLine + $"成就记录共 {count:N0} 条。";
    }

    public static string? DescribeConflict(ArchiveRestoreConflict conflict) => conflict switch
    {
        { Code: ArchiveRestoreConflictCode.OdeAccountRemoval } =>
            "此备份未包含颂愿。整档替换会删除保有颂愿记录或修订的账号，请改用合并或缩小替换范围。",
        { Code: ArchiveRestoreConflictCode.AchievementAccountRemoval } =>
            "此备份未包含成就。整档替换会删除保有成就的账号，请改用合并或缩小替换范围。",
        { FactKind: ArchiveRestoreFactKind.Achievement, Code: ArchiveRestoreConflictCode.CurrentFactDifference } =>
            $"成就 {conflict.StableReference} 的进度、状态、时间或来源与本地不同，无法合并。请核对后选择是否替换该账号的成就记录。",
        { FactKind: ArchiveRestoreFactKind.Achievement, Code: ArchiveRestoreConflictCode.AccountMapping } =>
            $"成就 {conflict.StableReference} 无法匹配角色，请检查账号映射。",
        _ => ArchiveDiaryPresentation.DescribeConflict(conflict),
    };

    public static string DescribeRemovals(ArchiveRestorePlan plan)
    {
        if (plan.Mode != ArchiveRestoreMode.Replace) return "";
        var lines = new List<string>();
        string diary = ArchiveDiaryPresentation.DescribeRemovals(plan);
        if (diary.Length > 0) lines.Add(diary);
        foreach (var group in plan.Removals.Where(r => r.Kind == ArchiveRestoreFactKind.Achievement)
                     .GroupBy(r => (r.TargetArchiveId, r.TargetAccountId)))
        {
            var (archiveId, accountId) = group.Key;
            string archive = plan.Archives.FirstOrDefault(a => a.TargetArchiveId == archiveId)?.ProposedName
                ?? archiveId.ToString("N")[..8];
            string account = plan.Accounts.FirstOrDefault(a => a.TargetAccountId == accountId)?.NaturalIdentity?.Uid
                ?? accountId.ToString("N")[..8];
            string ids = string.Join("、", group.Select(r => r.StableReference).Take(20));
            if (group.Count() > 20) ids += "…";
            lines.Add($"将移除档案“{archive}”下账号 {account} 的 {group.Count():N0} 条成就记录（{ids}）。");
        }
        return string.Join(Environment.NewLine, lines);
    }
}
