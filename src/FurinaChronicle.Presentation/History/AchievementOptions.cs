// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Records;

using static FurinaChronicle.Presentation.Localization.AppLanguage;

namespace FurinaChronicle.Presentation.History;

public static class AchievementOptions
{
    private static readonly (string Label, Func<AchievementRow, bool> Matches)[] Filters =
    [
        (Text("All statuses"), static _ => true),
        (Text("Completed (including claimed)"), static row => row.IsCompleted),
        (Text("Completed (reward not marked as claimed)"), static row => row.Record?.Status == AchievementStatus.Finished),
        (StatusLabel(AchievementStatus.RewardTaken), static row => row.IsRewardTaken),
        (StatusLabel(AchievementStatus.Unfinished), static row => row.Record?.Status == AchievementStatus.Unfinished),
        (StatusLabel(null), static row => !row.IsRecorded),
        (Text("Recorded"), static row => row.IsRecorded),
        (Text("Hidden achievements"), static row => row.IsHidden == true),
        (Text("Daily commissions"), static row => row.IsDailyQuest == true),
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
        AchievementStatus.Invalid => Text("Invalid status"),
        AchievementStatus.Unfinished => Text("Incomplete"),
        AchievementStatus.Finished => Text("Completed"),
        AchievementStatus.RewardTaken => Text("Claimed"),
        _ => Text("Unrecorded"),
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
