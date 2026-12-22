// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Services.Gacha.History;

namespace FurinaChronicle.Tests.Services.Archives.Portable;

public sealed partial class ArchiveSemanticComparerTests
{
    [Fact]
    public async Task SameNumberPrayerAndOdesRetainBothKindsOfHistoryAcrossTwoReopenedDatabases()
    {
        await using var source = Create(remapped: false);
        Guid account = Id(0x0201);
        var records = source.GachaRecords[account];
        var prayer = Assert.Single(records);
        var permanent = prayer with
        {
            ExternalRecordId = GachaSystems.RecordId(GachaSystem.Ode, prayer.ExternalRecordId),
            ItemName = "常驻物品", ItemType = "装扮", ItemId = "501",
            RankType = 2, GachaType = "1000", UigfGachaType = "1000", ScheduleId = "11",
            Time = prayer.Time.AddTicks(17).ToOffset(TimeSpan.FromMinutes(345)),
        };
        var featured = permanent with
        {
            ExternalRecordId = "ugc:8000000000000000002", ItemName = "活动物品",
            GachaType = "20022", UigfGachaType = "2000", ScheduleId = "72", RankType = 5, IsUp = 1,
        };
        records.Insert(0, permanent);
        records.Add(featured);
        records.Add(featured with { ExternalRecordId = "ugc:8000000000000000003", ItemName = null, IsUp = 0 });
        source.GachaRevisions[account].Add(new GachaRevisionItem(
            Id(0x0311), Id(0x0312), new GachaFactReference(account, featured.ExternalRecordId),
            EntityChangeKind.Update, new FactVersion(1), new FactVersion(2),
            featured with { ScheduleId = "71", IsUp = 0 }, featured, featured.Time.AddMinutes(2)));
        Assert.NotEqual(ArchiveRestoreSemanticDigest.ForGacha(featured),
            ArchiveRestoreSemanticDigest.ForGacha(featured with { ScheduleId = "71" }));
        Assert.NotEqual(ArchiveRestoreSemanticDigest.ForGacha(featured),
            ArchiveRestoreSemanticDigest.ForGacha(featured with { IsUp = 0 }));
        await VerifyTwoDatabaseRoundTripsAsync(source);
    }
}
