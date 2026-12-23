// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Services.Achievements;

namespace FurinaChronicle.Tests.Infrastructure.Achievements;

public sealed class EmbeddedAchievementCatalogTests
{
    [Fact]
    public void EmbeddedSnapshot_HasConsistentSeriesAndAchievementIds()
    {
        AchievementCatalog catalog = EmbeddedAchievementCatalog.Instance;
        Assert.Equal(75, catalog.Series.Count);
        Assert.Equal(1923, catalog.Entries.Count);
        Assert.Equal(1046, catalog.Entries.Count(entry => entry.IsHidden == true));
        Assert.Equal(70, catalog.Entries.Count(entry => entry.IsDailyQuest == true));
        Assert.Equal(14535, catalog.Entries.Sum(entry => entry.Primogems));
        Assert.Equal("7.3", catalog.Resolve(81757).Version);

        var groups = catalog.Series.ToDictionary(group => group.Id);
        Assert.All(catalog.Entries, entry =>
        {
            Assert.Same(entry, catalog.Resolve(entry.Id));
            Assert.Same(groups[entry.SeriesId!.Value], entry.Series);
            Assert.False(string.IsNullOrWhiteSpace(entry.Description));
            Assert.NotNull(entry.IsHidden);
            if (entry.PreviousId is int previousId)
            {
                AchievementDefinition previous = catalog.Resolve(previousId);
                Assert.Same(entry.Series, previous.Series);
                Assert.True(previous.Order < entry.Order);
            }
        });
    }

    [Fact]
    public void EmbeddedTranslationsCoverTheChineseCatalogWithoutReplacingItsFields()
    {
        AchievementCatalog catalog = EmbeddedAchievementCatalog.Instance;
        Assert.All(catalog.Series, series =>
        {
            Assert.False(string.IsNullOrWhiteSpace(series.Name));
            Assert.False(string.IsNullOrWhiteSpace(series.LocalizedNames?["en"]));
        });
        Assert.All(catalog.Entries, entry =>
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.Name));
            Assert.False(string.IsNullOrWhiteSpace(entry.Description));
            Assert.False(string.IsNullOrWhiteSpace(entry.LocalizedNames?["en"]));
            Assert.False(string.IsNullOrWhiteSpace(entry.LocalizedDescriptions?["en"]));
        });
        AchievementDefinition entry = catalog.Resolve(80091);
        Assert.Equal("天地万象", entry.SeriesName);
        Assert.Equal("Wonders of the World", entry.Series?.LocalizedNames?["en"]);
        Assert.Equal("妖鬼狂言百物语", entry.Name);
        Assert.Equal("Tales of Monstrous Madness", entry.LocalizedNames?["en"]);
    }

    [Fact]
    public void Resolve_PreservesDistinctStagesWithTheSameName()
    {
        AchievementCatalog catalog = EmbeddedAchievementCatalog.Instance;
        AchievementDefinition first = catalog.Resolve(80008);
        AchievementDefinition second = catalog.Resolve(80009);

        Assert.Equal("生存专家", first.Name);
        Assert.Equal(first.Name, second.Name);
        Assert.Equal(first.Id, second.PreviousId);
        Assert.Equal(10, first.Target);
        Assert.Equal(20, second.Target);
        Assert.Equal(5, first.Primogems);
        Assert.Equal(10, second.Primogems);
        Assert.False(second.IsHidden);
    }

    [Fact]
    public void Resolve_DistinguishesUnknownIdsFromSeriesZero()
    {
        AchievementCatalog catalog = EmbeddedAchievementCatalog.Instance;
        AchievementDefinition known = catalog.Resolve(80091);
        Assert.True(known.IsKnown);
        Assert.Equal(0, known.SeriesId);
        Assert.Equal("天地万象", known.SeriesName);
        Assert.True(known.IsHidden);
        Assert.True(catalog.Resolve(84583).IsDailyQuest);

        AchievementDefinition missing = catalog.Resolve(9999999);
        Assert.False(missing.IsKnown);
        Assert.Equal(9999999, missing.Id);
        Assert.Contains("9999999", missing.Name);
        Assert.Null(missing.SeriesId);
        Assert.Null(missing.Target);
        Assert.Null(missing.Primogems);
        Assert.Null(missing.IsHidden);
        Assert.Null(missing.IsDailyQuest);
        Assert.DoesNotContain(missing, catalog.Entries);
    }
}
