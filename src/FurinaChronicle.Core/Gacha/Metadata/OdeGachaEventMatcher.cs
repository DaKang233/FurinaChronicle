// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;

namespace FurinaChronicle.Core.Gacha.Metadata;

public static class OdeGachaEventMatcher
{
    // An Ode phase is the concurrent event slot (1 or 2), independent of the
    // selected Manekin. Neither slot nor catalog order is an API schedule_id.
    public static GachaEventPeriod? Match(
        GachaRecord record, IReadOnlyList<GachaEventPeriod> eventPeriods, GameServerRegion region)
    {
        int slot = record.GachaType switch
        {
            "20011" or "20021" => 1,
            "20012" or "20022" => 2,
            "2000" => 0,
            _ => -1
        };
        if (slot < 0) return null;

        GachaEventPeriod? match = null;
        foreach (var period in eventPeriods)
        {
            if (period.Game != GachaGame.GenshinBeyond || period.PoolGroup != GachaPoolGroup.EventOde ||
                !period.Supports(region) || !period.Contains(record.Time) ||
                slot != 0 && period.PhaseOrder != slot)
                continue;

            // The aggregate pool code alone cannot identify concurrent events.
            // Retain the raw schedule for such records and for gaps in coverage.
            if (match is not null) return null;
            match = period;
        }
        return match;
    }
}
