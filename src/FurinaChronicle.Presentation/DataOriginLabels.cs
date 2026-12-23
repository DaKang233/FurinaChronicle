// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Presentation;

internal static class DataOriginLabels
{
    public const string ManualAchievement = "手动记录";

    public static string Format(DataOrigin origin, bool forGacha = false) => origin switch
    {
        DataOrigin.OfficialApi => forGacha ? "官方接口" : "官方 API",
        DataOrigin.StandardImport => "标准导入",
        DataOrigin.FurinaImport => "Furina 导入",
        DataOrigin.LocalObservation => "本地观察",
        DataOrigin.LocalCollector => "本地采集",
        DataOrigin.UserEntered => forGacha ? "用户输入" : "用户录入",
        DataOrigin.Derived => "派生结果",
        _ => forGacha ? "来源未知" : "未知来源",
    };

    public static string ForAchievement(AchievementRecord? record) => record?.Origin switch
    {
        DataOrigin.LocalCollector => $"Yae {record.CollectorVersion} · 原神 {record.GameVersion}",
        DataOrigin.StandardImport => "外部导入",
        DataOrigin.UserEntered => ManualAchievement,
        _ => "",
    };
}
