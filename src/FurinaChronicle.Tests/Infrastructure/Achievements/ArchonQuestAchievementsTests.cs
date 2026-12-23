// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Services.Achievements;

namespace FurinaChronicle.Tests.Infrastructure.Achievements;

public sealed class ArchonQuestAchievementsTests
{
    [Fact]
    public void ReviewedSnapshot_ResolvesChapterAndActCompletionsInEmbeddedCatalog()
    {
        AchievementDefinition[] entries = EmbeddedAchievementCatalog.Instance.Entries
            .Where(entry => ArchonQuestAchievements.Contains(entry.Id))
            .ToArray();

        Assert.Equal("archon-quests-7.3-v1", ArchonQuestAchievements.Version);
        Assert.Equal(54, entries.Length);
        Assert.All(entries, entry =>
        {
            Assert.Equal(0, entry.SeriesId);
            Assert.Equal(1, entry.Target);
            Assert.False(entry.IsDailyQuest);
            Assert.StartsWith("完成", entry.Description, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData(84000, "漫长旅途的开端")]
    [InlineData(84024, "迫近的客星")]
    [InlineData(84063, "愿荣光同在")]
    [InlineData(84066, "以魂证心")]
    [InlineData(84336, "万火归一")]
    [InlineData(84344, "悖理")]
    [InlineData(84350, "归途")]
    [InlineData(84381, "真实之月")]
    [InlineData(84390, "虚空劫灰往世书")]
    [InlineData(84415, "寄自彼岸的昨日")]
    [InlineData(84425, "致无垢的黎明")]
    public void Contains_IncludesCompletionsEvenWithDifferentQuestAndAchievementNames(int id, string name)
    {
        Assert.Equal(name, EmbeddedAchievementCatalog.Instance.Resolve(id).Name);
        Assert.True(ArchonQuestAchievements.Contains(id));
    }

    [Theory]
    [InlineData(81242)] // 世界任务「吉祥具书」
    [InlineData(84025)] // 「拾枝者·戴因斯雷布」的任务类型为 7
    [InlineData(84026)] // 邀约「美妙旅程」
    [InlineData(84041)] // 第二章第一幕中的「三个小心愿」
    [InlineData(84064)] // 「危途疑踪」中的剧情步骤
    [InlineData(84374)] // 与魔神任务同名，在该幕第二节即可达成
    [InlineData(84377)] // 「真实之月」中的剧情步骤
    [InlineData(0)]
    [InlineData(int.MaxValue)]
    public void Contains_ExcludesUnrelatedQuestsStoryStepsAndUnknownIds(int id)
    {
        Assert.False(ArchonQuestAchievements.Contains(id));
    }
}
