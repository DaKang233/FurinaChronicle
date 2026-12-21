// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.TravelersDiary;

namespace FurinaChronicle.Presentation.History;

public static class DiarySample
{
    // Synthetic UI preview only.
    public static DiaryMonth Create()
    {
        var entries = new List<DiaryEntry>();
        for (int day = 1; day <= 20; day++)
        {
            var time = new DateTime(2026, 10, day, 18, 30, 0);
            entries.Add(new(DiaryCurrency.Primogems, 1, "每日委托", 60, time));
            entries.Add(new(DiaryCurrency.Mora, 4, "地脉之花", 60000, time.AddMinutes(2)));
            entries.Add(new(DiaryCurrency.Mora, 1, "每日委托", 20000, time));
            if (day % 2 == 0) entries.Add(new(DiaryCurrency.Primogems, 2, "活动奖励", 60, time.AddHours(1)));
            if (day % 5 == 0) entries.Add(new(DiaryCurrency.Primogems, 3, "探索奖励", 50, time.AddHours(2)));
        }
        return new DiaryMonth(2026, 10, new DateOnly(2026, 10, 20),
            new(2000, 1600000), new(2500, 1280000), new(170, 80000), new(60, 80000),
            1, -20, 25, [new(1, "每日委托", 1200, 60), new(2, "活动奖励", 600, 30), new(3, "探索奖励", 200, 10)],
            entries.ToArray(), new DateTimeOffset(2026, 10, 20, 21, 0, 0, TimeSpan.FromHours(8)));
    }
}
