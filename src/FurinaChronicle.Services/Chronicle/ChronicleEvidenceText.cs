// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Chronicle;

namespace FurinaChronicle.Services.Chronicle;

public static class ChronicleEvidenceText
{
    public const string ItemIdUnknown = "chronicle.evidence.item-id-unknown";
    public const string OrderUnknown = "chronicle.evidence.order-unknown";
    public const string AcquisitionOrderAmbiguous = "chronicle.evidence.acquisition-order-ambiguous";
    public const string DeclaredCompleteOrder = "chronicle.evidence.declared-complete-order";
    public const string LocalRecordOrder = "chronicle.evidence.local-record-order";
    public const string SavedObservation = "chronicle.evidence.saved-observation";
    public const string SpiralAbyssCompletion = ChronicleVersions.SpiralAbyssCompletionRule;
    public const string CompleteAdjacentObservations = "chronicle.evidence.complete-adjacent-observations";
    public const string CoveredAdjacentFields = "chronicle.evidence.covered-adjacent-fields";
    public const string ImportantAchievementCatalog = "chronicle.evidence.important-achievement-catalog";

    private static readonly Dictionary<string, string> ReasonTexts = new(StringComparer.Ordinal)
    {
        [ItemIdUnknown] = "条目缺少稳定物品编号，无法判断获取序号。",
        [OrderUnknown] = "当前档案记录不足以确认获取序号。",
        [AcquisitionOrderAmbiguous] = "同一物品的获取顺序无法从本地记录唯一确认。",
        [DeclaredCompleteOrder] = "获取序号依据声明完整的抽卡历史计算。",
        [LocalRecordOrder] = "获取序号只依据当前档案的本地记录。",
        [SavedObservation] = "依据本地已保存的领域观察。",
        [SpiralAbyssCompletion] = "依据深境螺旋第 12 层第 3 间完成证据。",
        [CompleteAdjacentObservations] = "两次相邻观察都完整，差异按覆盖字段比较。",
        [CoveredAdjacentFields] = "仅在两次观察共同覆盖的字段中发现差异。",
        [ImportantAchievementCatalog] = "依据版本化的重要成就目录。",
    };

    public static IReadOnlyCollection<string> KnownReasonKeys => ReasonTexts.Keys;

    public static string DescribeReason(string? key)
    {
        if (string.IsNullOrEmpty(key))
            return "未提供依据说明。";

        return ReasonTexts.TryGetValue(key, out string? text)
            ? text
            : "依据说明不可用（未知依据类型）。";
    }

    public static string? DescribeScope(ChronicleEvidenceScope scope) => scope switch
    {
        ChronicleEvidenceScope.LocalArchiveRecords => "本地档案记录",
        ChronicleEvidenceScope.LocalGachaRecords => "本地抽卡记录",
        ChronicleEvidenceScope.DeclaredCompleteHistory => "声明完整的历史",
        ChronicleEvidenceScope.AccountHistory => "账号历史",
        _ => null,
    };
}
