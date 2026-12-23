// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Core.Records;

using static FurinaChronicle.Presentation.Localization.AppLanguage;

namespace FurinaChronicle.Presentation;

internal static class DataOriginLabels
{
    public static string ManualAchievement => Text("Manual entry");

    public static string Format(DataOrigin origin, bool forGacha = false) => origin switch
    {
        DataOrigin.OfficialApi => forGacha ? Text("Official API") : Text("Official API"),
        DataOrigin.StandardImport => Text("Standard import"),
        DataOrigin.FurinaImport => Text("Furina import"),
        DataOrigin.LocalObservation => Text("Local observation"),
        DataOrigin.LocalCollector => Text("Local collection"),
        DataOrigin.UserEntered => forGacha ? Text("User input") : Text("Manual entry"),
        DataOrigin.Derived => Text("Derived result"),
        _ => forGacha ? Text("Unknown source") : Text("Unknown source"),
    };

    public static string ForAchievement(AchievementRecord? record) => record?.Origin switch
    {
        DataOrigin.LocalCollector => Localization.AppLanguage.Format($"Yae {record.CollectorVersion} · Genshin Impact {record.GameVersion}"),
        DataOrigin.StandardImport => Text("External import"),
        DataOrigin.UserEntered => ManualAchievement,
        _ => "",
    };
}
