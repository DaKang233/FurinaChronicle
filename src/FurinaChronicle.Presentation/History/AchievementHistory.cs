// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.Achievements;

using static FurinaChronicle.Presentation.Localization.AppLanguage;

namespace FurinaChronicle.Presentation.History;

/// <summary>
/// Read-only presentation of one local achievement correction. Values describe the record at the
/// time of the correction; they are not a portable history and are cleared with the record.
/// </summary>
public sealed record AchievementHistoryEntry(AchievementCorrection Correction, int? Target)
{
    public string ActionText => Correction.OperationKind switch
    {
        DataChangeOperationKind.Correction => Text("Manual correction"),
        DataChangeOperationKind.Import when Correction.Origin == DataOrigin.LocalCollector =>
            Text("Adopted local collection value"),
        DataChangeOperationKind.Import => Text("Adopted import value"),
        _ => Text("Achievement update"),
    };

    public string TimeText => Correction.CommittedAt.ToOffset(TimeSpan.FromHours(8))
        .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    public string BeforeStatusText => Status(Correction.Before);
    public string BeforeProgressText => Progress(Correction.Before);
    public string BeforeTimeText => Time(Correction.Before);
    public string BeforeSourceText => Source(Correction.Before);

    public string AfterStatusText => Status(Correction.After);
    public string AfterProgressText => Progress(Correction.After);
    public string AfterTimeText => Time(Correction.After);
    public string AfterSourceText => Source(Correction.After);

    private static string Status(AchievementRecord? record) =>
        record is null ? Text("Unrecorded") : AchievementOptions.StatusLabel(record.Status);

    private string Progress(AchievementRecord? record) => record is null
        ? "—"
        : Target is int goal
            ? $"{record.Current.ToString(CultureInfo.InvariantCulture)} / {goal.ToString(CultureInfo.InvariantCulture)}"
            : record.Current.ToString(CultureInfo.InvariantCulture);

    private static string Time(AchievementRecord? record) => record switch
    {
        null => "",
        { CompletedAt: { } time } => time.ToOffset(TimeSpan.FromHours(8))
            .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        { IsCompleted: true } => Text("Completion time unknown"),
        _ => "",
    };

    private static string Source(AchievementRecord? record) =>
        record is null ? "" : DataOriginLabels.ForAchievement(record);
}
