// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.Gacha.Metadata;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Gacha.Abstractions;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Writing;
using FurinaChronicle.Services.Gacha.Metadata;

namespace FurinaChronicle.Services.Gacha.Refreshing;

public sealed class RefreshGachaRecords(
    IGachaRecordRepository recordRepository,
    ICommitGachaRecords commitGachaRecords,
    IPassportAccountStore passportAccountStore,
    ISTokenGachaUrlProvider sTokenUrlProvider,
    IWindowsGachaCacheUrlProvider windowsCacheUrlProvider,
    IGachaLogClient gachaLogClient,
    IGachaItemMetadataProvider metadataProvider)
{
    // Request priority is independent of the order of the filters in the UI.
    private static readonly string[] PrayerTypes = CodesFor(
        GachaPoolGroup.CharacterEvent, GachaPoolGroup.WeaponEvent, GachaPoolGroup.Chronicled,
        GachaPoolGroup.Novice, GachaPoolGroup.Standard);
    private static readonly string[] OdeTypes = CodesFor(GachaPoolGroup.StandardOde, GachaPoolGroup.EventOde);

    private static string[] CodesFor(params GachaPoolGroup[] groups) =>
        groups.Select(group => GachaPoolGroupResolver.RequireDefinition(group).QueryType).ToArray();

    private static string[] QueryTypes(GachaSystem system) => system switch
    {
        GachaSystem.Prayer => PrayerTypes,
        GachaSystem.Ode => OdeTypes,
        _ => throw new ArgumentOutOfRangeException(nameof(system))
    };

    public async Task<GachaRefreshResult> ExecuteAsync(
        GachaRefreshRequest request,
        IProgress<GachaRefreshProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.GameAccount.Id == Guid.Empty)
        {
            throw new ArgumentException("Game account ID is required.", nameof(request));
        }

        if (request.Mode is not (GachaImportMode.Incremental or GachaImportMode.Full))
            throw new ArgumentOutOfRangeException(nameof(request));
        var types = QueryTypes(request.System);
        GameServerRegion expectedRegion = GameServerRegionResolver.Resolve(request.GameAccount.Uid);
        if (expectedRegion == GameServerRegion.Unknown)
            expectedRegion = request.GameAccount.ServerRegion;
        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        Uri sourceUrl = await ResolveSourceUrlAsync(request, cancellationToken);
        AcquisitionBatchId batchId = AcquisitionBatchId.New();
        var localIds = request.Mode == GachaImportMode.Incremental
            ? await LoadExistingIdsAsync(request.GameAccount.Id, request.System, cancellationToken)
            : [];
        var collected = new List<GachaRecord>();
        var seenRecordIds = new HashSet<ulong>();
        var metadataByName =
            new Dictionary<string, GachaItemMetadata?>(StringComparer.Ordinal);
        int pageCount = 0;
        int boundaryCount = 0;

        foreach (string gachaType in types)
        {
            string? endId = null;
            int page = 1;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new GachaRefreshProgress(
                    gachaType,
                    page,
                    collected.Count,
                    GachaRefreshProgressStage.RequestingPage,
                    []));
                GachaRemotePage remotePage = await gachaLogClient.GetPageAsync(
                    sourceUrl,
                    gachaType,
                    endId,
                    cancellationToken,
                    page);
                ValidatePage(remotePage, request.System, gachaType, request.GameAccount.Uid, endId,
                    expectedRegion, seenRecordIds);
                DateTimeOffset fetchedAt = DateTimeOffset.UtcNow;
                var pageProvenance = new RecordProvenance(
                    DataOrigin.OfficialApi,
                    new RecordTimestamps(FetchedAt: fetchedAt),
                    acquisitionBatchId: batchId);
                pageCount++;

                bool reachedBoundary = false;
                var pageRecords = new List<GachaRemoteRecord>();
                foreach (GachaRemoteRecord remote in remotePage.Records)
                {
                    string key = GachaSystems.RecordId(request.System, remote.ExternalRecordId);
                    if (localIds.TryGetValue(key, out string? knownPool) && knownPool is not null)
                    {
                        if (knownPool != gachaType)
                            throw new InvalidDataException("A local Gacha record belongs to a different pool.");
                        reachedBoundary = true;
                        boundaryCount++;
                        break;
                    }

                    GachaRemoteRecord completed =
                        await CompleteMetadataAsync(
                            remote,
                            metadataByName,
                            cancellationToken);
                    pageRecords.Add(completed);
                    collected.Add(completed.ToDomain(
                        request.GameAccount.Id,
                        pageProvenance));
                }

                progress?.Report(new GachaRefreshProgress(
                    gachaType,
                    page,
                    collected.Count,
                    GachaRefreshProgressStage.PageReceived,
                    pageRecords));

                if (reachedBoundary || remotePage.NextEndId is null)
                {
                    break;
                }

                endId = remotePage.NextEndId;
                page++;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new GachaRefreshProgress(types[^1], 0, collected.Count, GachaRefreshProgressStage.Saving, []));
        CommitGachaRecordsResult saveResult =
            await commitGachaRecords.ExecuteAsync(
                new CommitGachaRecordsRequest(
                    OperationId.New(),
                    DataChangeOperationKind.Refresh,
                    DataOrigin.OfficialApi,
                    request.Mode == GachaImportMode.Full
                        ? "Full Gacha refresh"
                        : "Incremental Gacha refresh",
                    startedAt,
                    DateTimeOffset.UtcNow,
                    collected,
                    request.Mode == GachaImportMode.Full
                        ? GachaRecordConflictPolicy.ReplaceExisting
                        : GachaRecordConflictPolicy.PreserveExisting,
                    SuppressTombstonesAndContinue: true,
                    CaptureUndo: request.AccountToCreate is null,
                    ArchiveToCreate: request.ArchiveToCreate,
                    AccountsToCreate: request.AccountToCreate is null
                        ? null
                        : [request.AccountToCreate],
                    ExpectedTarget: request.AccountToCreate is null && request.GameAccount.RoleIdentity is not null
                        ? request.GameAccount : null),
                cancellationToken);
        if (saveResult.Status is ChangeExecutionStatus.Conflict or
            ChangeExecutionStatus.NeedsConfirmation)
        {
            throw new InvalidOperationException(
                saveResult.ConflictReason ??
                "The Gacha refresh could not be committed safely.");
        }
        return new GachaRefreshResult(
            collected.Count,
            saveResult.InsertedCount,
            saveResult.UpdatedCount,
            saveResult.DuplicateCount,
            pageCount,
            boundaryCount,
            saveResult.SuppressedCount);
    }

    public async Task<GachaRefreshIdentity> DiscoverIdentityAsync(
        GachaRefreshDiscoveryRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var types = QueryTypes(request.System);
        Uri sourceUrl = request.Source switch
        {
            GachaRefreshSource.ManualUrl =>
                GachaRefreshUrl.Parse(request.ManualUrl ?? string.Empty),
            GachaRefreshSource.WindowsWebCache =>
                await DiscoverWindowsCacheUrlAsync(request, cancellationToken),
            GachaRefreshSource.SToken => throw new ArgumentException(
                "SToken refresh identity must come from the selected game role.",
                nameof(request)),
            _ => throw new ArgumentOutOfRangeException(
                nameof(request),
                request.Source,
                "Unsupported gacha refresh source.")
        };

        GameServerRegion reportedRegion = GameServerRegion.Unknown;
        foreach (string gachaType in types)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GachaRemotePage page = await gachaLogClient.GetPageAsync(
                sourceUrl,
                gachaType,
                endId: null,
                cancellationToken);
            ValidatePage(page, request.System, gachaType, null, null, reportedRegion);
            if (page.ReportedRegion is GameServerRegion regionInPage)
                reportedRegion = regionInPage;
            if (page.Records.Count == 0)
                continue;

            string uid = page.Records[0].Uid;
            GameServerRegion region = GameServerRegionResolver.Resolve(uid);
            if (region == GameServerRegion.Unknown)
                throw new InvalidDataException("Unable to determine the Gacha identity's server region.");
            if (reportedRegion != GameServerRegion.Unknown && region != reportedRegion)
                throw new InvalidDataException("Gacha identity does not match the reported server region.");

            return new GachaRefreshIdentity(uid, region);
        }

        throw new InvalidDataException(
            "The gacha URL returned no records, so its game UID could not be determined.");
    }

    private async Task<Uri> DiscoverWindowsCacheUrlAsync(
        GachaRefreshDiscoveryRequest request,
        CancellationToken cancellationToken)
    {
        if (!windowsCacheUrlProvider.IsSupported)
        {
            throw new PlatformNotSupportedException(
                "Web-cache gacha refresh is available only on Windows.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.GameInstallationPath);
        return await windowsCacheUrlProvider.FindAsync(
            request.GameInstallationPath,
            request.ServerRegionHint,
            cancellationToken,
            request.System);
    }

    private async Task<Uri> ResolveSourceUrlAsync(
        GachaRefreshRequest request,
        CancellationToken cancellationToken)
    {
        switch (request.Source)
        {
            case GachaRefreshSource.SToken:
                if (request.PassportAccountId is not Guid passportAccountId ||
                    passportAccountId == Guid.Empty)
                {
                    throw new ArgumentException(
                        "SToken refresh requires a passport account ID.",
                        nameof(request));
                }

                PassportAccount passportAccount =
                    await passportAccountStore.GetByIdAsync(
                        passportAccountId,
                        cancellationToken)
                    ?? throw new KeyNotFoundException(
                        "The passport account does not exist.");
                if (passportAccount.Credentials.SToken is null ||
                    passportAccount.Mid is null)
                {
                    throw new InvalidOperationException(
                        "The passport account does not contain SToken and mid.");
                }

                return await sTokenUrlProvider.CreateAsync(
                    passportAccount,
                    request.GameAccount,
                    cancellationToken);

            case GachaRefreshSource.WindowsWebCache:
                if (!windowsCacheUrlProvider.IsSupported)
                {
                    throw new PlatformNotSupportedException(
                        "Web-cache gacha refresh is available only on Windows.");
                }

                ArgumentException.ThrowIfNullOrWhiteSpace(
                    request.GameInstallationPath);
                return await windowsCacheUrlProvider.FindAsync(
                    request.GameInstallationPath,
                    request.GameAccount.ServerRegion,
                    cancellationToken,
                    request.System);

            case GachaRefreshSource.ManualUrl:
                return GachaRefreshUrl.Parse(request.ManualUrl ?? string.Empty);

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(request),
                    request.Source,
                    "Unsupported gacha refresh source.");
        }
    }

    // Validate the entire response, including the tail after a possible incremental boundary.
    // Raw API cursors are per pool. Only the local repository sees the system-qualified ID.
    private static void ValidatePage(
        GachaRemotePage page, GachaSystem system, string pool, string? targetUid, string? endId,
        GameServerRegion expectedRegion,
        HashSet<ulong>? seenRecordIds = null)
    {
        if (page.ReportedRegion is GameServerRegion region &&
            (!Enum.IsDefined(region) || region == GameServerRegion.Unknown ||
             expectedRegion != GameServerRegion.Unknown && region != expectedRegion))
            throw new InvalidDataException("Gacha response does not match the expected server region.");

        string? uid = targetUid;
        ulong? previous = endId is null ? null : ReadRecordId(endId);
        foreach (var remote in page.Records)
        {
            uid ??= remote.Uid;
            if (string.IsNullOrWhiteSpace(remote.Uid) || remote.Uid != uid)
                throw new InvalidDataException("Gacha response UID does not match the target.");
            if (remote.System != system || GachaSystems.IsOdeId(remote.ExternalRecordId))
                throw new InvalidDataException("Gacha response does not match the selected system.");
            if (GachaSystems.NormalizeType(remote.GachaType) != pool)
                throw new InvalidDataException("Gacha record does not belong to the requested pool.");
            ulong id = ReadRecordId(remote.ExternalRecordId);
            if (previous is ulong last && id >= last)
                throw new InvalidDataException("Gacha records are not in descending ID order.");
            if (seenRecordIds?.Add(id) == false)
                throw new InvalidDataException("Duplicate Gacha record in the same refresh.");
            previous = id;
        }
        if (page.NextEndId is { } cursor &&
            (page.Records.Count == 0 || cursor != page.Records[^1].ExternalRecordId || cursor == endId))
            throw new InvalidDataException("Invalid Gacha page cursor.");
    }

    private static ulong ReadRecordId(string value)
    {
        if (!GachaSystems.IsNumber(value) || !ulong.TryParse(value, out ulong id) || id == 0)
            throw new InvalidDataException("Invalid Gacha record ID.");
        return id;
    }

    private async Task<Dictionary<string, string?>> LoadExistingIdsAsync(
        Guid gameAccountId,
        GachaSystem system,
        CancellationToken cancellationToken)
    {
        int count = await recordRepository.CountAsync(
            gameAccountId,
            cancellationToken);
        if (count == 0)
        {
            return [];
        }

        IReadOnlyList<GachaRecord> records = await recordRepository.GetPageAsync(
            gameAccountId,
            offset: 0,
            count,
            cancellationToken);
        return records.Where(record => record.System == system)
            .ToDictionary(
                record => record.ExternalRecordId,
                record => GachaPoolGroupResolver.Definition(GachaPoolGroupResolver.Resolve(record))?.QueryType,
                StringComparer.Ordinal);
    }

    private async Task<GachaRemoteRecord> CompleteMetadataAsync(
        GachaRemoteRecord record,
        IDictionary<string, GachaItemMetadata?> metadataByName,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(record.ItemId) ||
            string.IsNullOrWhiteSpace(record.ItemName))
        {
            return record;
        }

        string itemName = record.ItemName.Trim();
        if (!metadataByName.TryGetValue(
            itemName,
            out GachaItemMetadata? metadata))
        {
            try
            {
                metadata = await metadataProvider.FindByNameAsync(
                    record.System.GetMetadataGame(),
                    itemName,
                    cancellationToken);
            }
            catch (GachaMetadataUnavailableException)
            {
                // Display metadata is optional: retain the official fact even while offline.
                metadata = null;
            }
            metadataByName.Add(itemName, metadata);
        }

        return metadata is null
            ? record
            : record with
            {
                ItemId = metadata.ItemId,
                ItemType = record.ItemType ?? metadata.ItemType,
                RankType = record.RankType ?? metadata.RankType
            };
    }
}
