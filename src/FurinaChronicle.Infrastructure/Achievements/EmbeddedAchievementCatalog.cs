// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.Json.Serialization;
using FurinaChronicle.Infrastructure.Metadata;
using FurinaChronicle.Services.Achievements;

namespace FurinaChronicle.Infrastructure.Achievements;

public static class EmbeddedAchievementCatalog
{
    public static AchievementCatalog Instance { get; } = Load();

    private static AchievementCatalog Load()
    {
        using Stream stream = EmbeddedMetadata.Open(EmbeddedMetadata.Achievements);
        Dataset data = JsonSerializer.Deserialize(stream, AchievementCatalogJson.Default.Dataset)
            ?? throw new InvalidDataException("Empty achievement catalog.");

        var series = data.Series.ToDictionary(row => row.Id);
        var definitions = new List<AchievementDefinition>(data.Achievements.Length);
        foreach (Entry row in data.Achievements)
        {
            if (!series.TryGetValue(row.SeriesId, out AchievementSeries? group) ||
                row.Id <= 0 || string.IsNullOrWhiteSpace(row.Name) || string.IsNullOrWhiteSpace(row.Description) ||
                string.IsNullOrWhiteSpace(group.Name) ||
                row.Target <= 0 || row.Primogems < 0)
            {
                throw new InvalidDataException($"Invalid achievement definition {row.Id}.");
            }

            definitions.Add(new AchievementDefinition(
                row.Id, row.Name, row.Description, group, row.Target, row.Primogems,
                row.IsHidden, row.PreviousId, row.Order, row.Version, row.IsDailyQuest,
                row.LocalizedNames, row.LocalizedDescriptions));
        }

        return new AchievementCatalog(series.Values, definitions);
    }

    internal sealed record Dataset(AchievementSeries[] Series, Entry[] Achievements);

    internal sealed record Entry(
        int Id,
        int SeriesId,
        int Order,
        string Name,
        string Description,
        int Target,
        int Primogems,
        bool? IsHidden,
        int? PreviousId,
        string Version,
        bool IsDailyQuest,
        IReadOnlyDictionary<string, string>? LocalizedNames = null,
        IReadOnlyDictionary<string, string>? LocalizedDescriptions = null);
}

[JsonSerializable(typeof(EmbeddedAchievementCatalog.Dataset))]
[JsonSourceGenerationOptions(RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true)]
internal partial class AchievementCatalogJson : JsonSerializerContext;
