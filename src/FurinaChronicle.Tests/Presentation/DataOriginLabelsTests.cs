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
    [InlineData(DataOrigin.Unknown, "未知来源", "来源未知")]
    [InlineData(DataOrigin.OfficialApi, "官方 API", "官方接口")]
    [InlineData(DataOrigin.StandardImport, "标准导入", "标准导入")]
    [InlineData(DataOrigin.FurinaImport, "Furina 导入", "Furina 导入")]
    [InlineData(DataOrigin.LocalObservation, "本地观察", "本地观察")]
    [InlineData(DataOrigin.LocalCollector, "本地采集", "本地采集")]
    [InlineData(DataOrigin.UserEntered, "用户录入", "用户输入")]
    [InlineData(DataOrigin.Derived, "派生结果", "派生结果")]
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
