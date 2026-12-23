// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Persistence;
using FurinaChronicle.Presentation.Chronicle;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Tests.TestDoubles;

namespace FurinaChronicle.Tests.Presentation;

public sealed class DataOriginLabelsTests
{
    [Theory]
    [InlineData(DataOrigin.Unknown, "Unknown source", "Unknown source")]
    [InlineData(DataOrigin.OfficialApi, "Official API", "Official API")]
    [InlineData(DataOrigin.StandardImport, "Standard import", "Standard import")]
    [InlineData(DataOrigin.FurinaImport, "Furina import", "Furina import")]
    [InlineData(DataOrigin.LocalObservation, "Local observation", "Local observation")]
    [InlineData(DataOrigin.LocalCollector, "Local collection", "Local collection")]
    [InlineData(DataOrigin.UserEntered, "Manual entry", "User input")]
    [InlineData(DataOrigin.Derived, "Derived result", "Derived result")]
    public async Task HistoryAndChronicleShareLabelsWhileGachaKeepsItsWording(
        DataOrigin origin, string history, string gacha)
    {
        Assert.Equal(history, HistoryLabels.Origin(origin));
        Assert.Equal(history, ChronicleDisplayText.Origin(origin));

        var archive = new InMemoryPlayerArchiveRepository();
        var accountId = Guid.NewGuid();
        var records = new InMemoryGachaRecordRepository([
            new GachaRecord(accountId, "1", "测试", 3, DateTimeOffset.UnixEpoch)
                { GachaType = "200", Provenance = new(origin) }
        ]);
        var source = new ServiceGachaReadOnlySource(new(archive), new(archive, new InMemoryGameAccountRepository()),
            new(records), _ => Task.CompletedTask, _ => null);
        var page = await source.GetPageAsync(accountId, 1, 25, default);
        Assert.Equal(gacha, Assert.Single(page.Rows).Source);
    }
}
