// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Presentation.History;

public static class AchievementOptions
{
    private static readonly (string Label, Func<AchievementRow, bool> Matches)[] Filters =
    [
        ("全部状态", static _ => true),
        ("已完成（含已领取）", static row => row.IsCompleted),
        ("已完成（领取未标记）", static row => row.Record?.Status == AchievementStatus.Finished),
        (StatusLabel(AchievementStatus.RewardTaken), static row => row.IsRewardTaken),
        (StatusLabel(AchievementStatus.Unfinished), static row => row.Record?.Status == AchievementStatus.Unfinished),
        (StatusLabel(null), static row => !row.IsRecorded),
        ("已记录", static row => row.IsRecorded),
        ("隐藏成就", static row => row.IsHidden == true),
        ("每日委托", static row => row.IsDailyQuest == true),
        (DataOriginLabels.ManualAchievement, static row => row.Record?.Origin == DataOrigin.UserEntered),
    ];

    private static readonly AchievementStatus[] Editable =
        [AchievementStatus.Unfinished, AchievementStatus.Finished, AchievementStatus.RewardTaken];

    public static ReadOnlyCollection<string> FilterLabels { get; } =
        Array.AsReadOnly(Array.ConvertAll(Filters, static filter => filter.Label));

    public static ReadOnlyCollection<string> EditLabels { get; } =
        Array.AsReadOnly(Array.ConvertAll(Editable, static status => StatusLabel(status)));

    internal static string StatusLabel(AchievementStatus? status) => status switch
    {
        AchievementStatus.Invalid => "无效状态",
        AchievementStatus.Unfinished => "未完成",
        AchievementStatus.Finished => "已完成",
        AchievementStatus.RewardTaken => "已领取",
        _ => "未记录",
    };

    internal static Func<AchievementRow, bool> FilterAt(int index) =>
        Filters[index >= 0 && index < Filters.Length ? index : 0].Matches;

    internal static int EditIndex(AchievementStatus? status) =>
        Array.IndexOf(Editable, status ?? AchievementStatus.Invalid);

    public static AchievementStatus EditStatusAt(int index) =>
        index >= 0 && index < Editable.Length ? Editable[index] : AchievementStatus.Invalid;

    public static bool CanEditTime(int index) =>
        AchievementRecord.IsCompletedStatus(EditStatusAt(index));
}
