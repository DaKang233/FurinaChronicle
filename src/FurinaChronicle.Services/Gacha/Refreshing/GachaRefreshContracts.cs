// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Services.Gacha.Refreshing;

public enum GachaRefreshSource
{
    SToken = 1,
    WindowsWebCache = 2,
    ManualUrl = 3
}

public sealed record GachaRefreshRequest(
    GameAccount GameAccount,
    GachaRefreshSource Source,
    GachaImportMode Mode = GachaImportMode.Incremental,
    Guid? PassportAccountId = null,
    string? ManualUrl = null,
    string? GameInstallationPath = null,
    PlayerArchive? ArchiveToCreate = null,
    GameAccount? AccountToCreate = null,
    GachaSystem System = GachaSystem.Prayer);

public sealed record GachaRefreshDiscoveryRequest(
    GachaRefreshSource Source,
    string? ManualUrl = null,
    string? GameInstallationPath = null,
    GameServerRegion ServerRegionHint = GameServerRegion.Unknown,
    GachaSystem System = GachaSystem.Prayer);

public sealed record GachaRefreshIdentity(
    string Uid,
    GameServerRegion ServerRegion);

public sealed record GachaRefreshResult(
    int FetchedCount,
    int InsertedCount,
    int UpdatedCount,
    int DuplicateCount,
    int PageCount,
    int ReachedLocalBoundaryCount,
    int SuppressedCount = 0);

public sealed record GachaRemoteRecord(
    string Uid,
    string ExternalRecordId,
    string? ItemName,
    string? ItemId,
    string? ItemType,
    int? RankType,
    string GachaType,
    DateTimeOffset Time,
    int Count = 1,
    string? ScheduleId = null,
    int? IsUp = null,
    string? ReportedLanguage = null)
{
    public GachaSystem System => GachaSystems.SystemFor(GachaType);

    public GachaRecord ToDomain(
        Guid gameAccountId,
        RecordProvenance? provenance = null)
    {
        return new GachaRecord(
            gameAccountId,
            GachaSystems.RecordId(System, ExternalRecordId),
            ItemName,
            RankType,
            Time)
        {
            ItemId = ItemId,
            ItemType = ItemType,
            GachaType = GachaType,
            UigfGachaType = GachaSystems.NormalizeType(GachaType),
            ScheduleId = ScheduleId,
            IsUp = IsUp,
            Count = Count,
            Provenance = provenance ?? RecordProvenance.Unknown
        };
    }
}

public sealed record GachaRemotePage(
    IReadOnlyList<GachaRemoteRecord> Records,
    string? NextEndId,
    GameServerRegion? ReportedRegion = null);

public enum GachaRefreshProgressStage
{
    RequestingPage = 0,
    PageReceived = 1,
    Saving = 2
}

public sealed record GachaRefreshProgress(
    string GachaType,
    int Page,
    int FetchedCount,
    GachaRefreshProgressStage Stage,
    IReadOnlyList<GachaRemoteRecord> Records);
