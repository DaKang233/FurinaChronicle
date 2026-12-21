// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.Presentation.Management;

public static class ArchiveDiaryPresentation
{
    public const string LegacyScope = "此版本备份未包含旅行者札记，恢复时保留本地札记。";

    public static bool IncludesDiary(ArchiveManifest manifest) =>
        ArchiveVersionDispatcher.IncludesTravelersDiary(manifest.FormatVersion);

    public static string DescribePackage(ArchiveManifest manifest)
    {
        if (!IncludesDiary(manifest)) return LegacyScope;
        var counts = manifest.Datasets.Single(d => d.DatasetReference == "travelers-diary").RecordCounts;
        return $"旅行者札记共 {counts["months"]:N0} 份月报、{counts["entries"]:N0} 笔收入。";
    }

    public static string? DescribeConflict(ArchiveRestoreConflict conflict) => conflict switch
    {
        { Code: ArchiveRestoreConflictCode.TravelersDiaryAccountRemoval } =>
            "此备份未包含旅行者札记。整档替换会删除保有札记的账号，请改用合并或缩小替换范围。",
        { FactKind: ArchiveRestoreFactKind.DiaryMonth, Code: ArchiveRestoreConflictCode.CurrentFactDifference } =>
            $"旅行者札记 {MonthLabel(conflict.StableReference)} 的内容与本地不同，无法合并。" +
            "如需以备份为准，请选择该账号的旅行者札记进行替换，先核对将移除的月份。",
        { FactKind: ArchiveRestoreFactKind.DiaryMonth, Code: ArchiveRestoreConflictCode.AccountMapping } =>
            $"旅行者札记 {MonthLabel(conflict.StableReference)} 无法匹配角色，请检查账号映射。",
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
            lines.Add($"将移除档案“{archive}”下账号 {account} 的旅行者札记（{months}）及全部对应明细。");
        }
        return string.Join(Environment.NewLine, lines);
    }

    private static string MonthLabel(string? reference) =>
        reference is { Length: 6 } ? reference.Insert(4, "-") : "";
}
