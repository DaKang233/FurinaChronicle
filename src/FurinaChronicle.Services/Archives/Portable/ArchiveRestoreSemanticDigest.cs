// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.TravelersDiary;
using FurinaChronicle.Core.Achievements;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.HistoryDomains;

namespace FurinaChronicle.Services.Archives.Portable;

public static class ArchiveRestoreSemanticDigest
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public static string ForGacha(GachaRecord value) => Compute(new
    {
        value.ExternalRecordId,
        value.ItemName,
        value.RankType,
        value.Time,
        value.ItemId,
        value.ItemType,
        value.GachaType,
        value.UigfGachaType,
        value.ScheduleId,
        value.IsUp,
        value.Count,
        value.Provenance,
    });

    public static string ForGachaRevision(GachaRevisionItem value) => Compute(new
    {
        value.RevisionId,
        value.Reference.ExternalRecordId,
        value.ChangeKind,
        value.BeforeVersion,
        value.AfterVersion,
        Before = value.Before is null ? null : ForGacha(value.Before),
        After = value.After is null ? null : ForGacha(value.After),
        value.CreatedAt,
    });

    public static string ForItemObservation(ItemStateObservation value)
    {
        var observation = new
        {
            value.ObservationId,
            value.Kind,
            value.CollectionCompleteness,
            Entries = value.Entries
                .OrderBy(item => item.StableItemKey, StringComparer.Ordinal)
                .ToArray(),
            value.Provenance,
        };
        if (value.CharacterMetadata is not { } metadata)
        {
            return Compute(observation);
        }

        return Compute(new
        {
            Observation = observation,
            CharacterMetadata = metadata with
            {
                Properties = OrderByKey(metadata.Properties),
                ArtifactWiki = OrderByKey(metadata.ArtifactWiki),
                WeaponWiki = OrderByKey(metadata.WeaponWiki),
                AvatarWiki = OrderByKey(metadata.AvatarWiki),
            },
        });
    }

    private static IReadOnlyDictionary<string, T>? OrderByKey<T>(
        IReadOnlyDictionary<string, T>? values) =>
        values?.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

    public static string ForManualAcquisition(ManualAcquisitionState value) =>
        ForManualAcquisition(value.Acquisition);

    private static string ForManualAcquisition(ManualAcquisition value) => Compute(new
    {
        value.AcquisitionId,
        value.Kind,
        value.TypeId,
        value.OccurredAt,
        value.Reason,
        value.ReasonDetail,
        value.Provenance,
    });

    public static string ForManualRevision(
        ManualAcquisitionRevisionItem value) => Compute(new
    {
        value.RevisionId,
        value.ChangeKind,
        value.BeforeVersion,
        value.AfterVersion,
        Before = value.Before is null ? null : ForManualAcquisition(value.Before),
        After = value.After is null ? null : ForManualAcquisition(value.After),
        value.CreatedAt,
    });

    public static string ForChallenge(ChallengeObservation value) => Compute(new
    {
        value.ObservationId,
        value.Mode,
        value.SeasonId,
        value.PeriodStart,
        value.PeriodEnd,
        value.Completeness,
        value.SpiralAbyssFloors,
        value.Stages,
        value.Difficulty,
        value.MedalCount,
        value.SpiralAbyssStatistics,
        value.TheaterStatistics,
        value.StygianStatistics,
        value.MultiplayerStages,
        value.Provenance,
    });

    public static string ForBag(ArchiveBagSnapshot value) => Compute(value with
    {
        DeclaredItemIds = value.DeclaredItemIds.Order(StringComparer.Ordinal).ToArray(),
        Materials = value.Materials.OrderBy(item => item.ItemId, StringComparer.Ordinal).ToArray(),
    });

    public static string ForAchievement(AchievementRecord value) => Compute(new
    {
        value.Id, value.Current, value.Status, value.CompletedAt, value.RecordedAt,
        value.Origin, value.CollectorVersion, value.GameVersion,
    });

    public static string ForDiaryMonth(DiaryMonth value)
    {
        if (value.StarwardImportedAt.HasValue)
            return Compute(new
            {
                value.Year, value.Month, value.Total, value.Previous,
                value.PrimogemsLevel, value.PrimogemsRate, value.MoraRate,
                value.Sources, value.Entries, value.StarwardImportedAt,
            });

        // Keep the 1.0 digest stable for official observations in either dataset version.
        return Compute(new
        {
            value.Year, value.Month, value.AsOf,
            value.Total, value.Previous, value.Today, value.Yesterday,
            value.PrimogemsLevel, value.PrimogemsRate, value.MoraRate,
            value.Sources, value.Entries, value.FetchedAt,
        });
    }

    private static string Compute<T>(T value)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions);
        return Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
    }
}
