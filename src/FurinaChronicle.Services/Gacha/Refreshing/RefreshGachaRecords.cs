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
        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        Uri sourceUrl = await ResolveSourceUrlAsync(request, cancellationToken);
        AcquisitionBatchId batchId = AcquisitionBatchId.New();
        var localIds = request.Mode == GachaImportMode.Incremental
            ? await LoadExistingIdsAsync(request.GameAccount.Id, request.System, cancellationToken)
            : [];
        var collected = new List<GachaRecord>();
        var collectedIds = new HashSet<string>(StringComparer.Ordinal);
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
                ValidatePage(remotePage, request.System, gachaType, request.GameAccount.Uid, endId);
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
                    if (localIds.TryGetValue(key, out string? knownPool))
                    {
                        if (request.System == GachaSystem.Ode && knownPool != gachaType)
                            throw new InvalidDataException("A local Ode record belongs to a different pool.");
                        reachedBoundary = true;
                        boundaryCount++;
                        break;
                    }

                    if (collectedIds.Add(key))
                    {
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
                    else if (request.System == GachaSystem.Ode)
                    {
                        throw new InvalidDataException("Duplicate Ode record in the same refresh.");
                    }
                }

                progress?.Report(new GachaRefreshProgress(
                    gachaType,
                    page,
                    collected.Count,
                    GachaRefreshProgressStage.PageReceived,
                    pageRecords));

                if (reachedBoundary || remotePage.Records.Count == 0 ||
                    string.IsNullOrWhiteSpace(remotePage.NextEndId) ||
                    string.Equals(endId, remotePage.NextEndId, StringComparison.Ordinal))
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

        foreach (string gachaType in types)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GachaRemotePage page = await gachaLogClient.GetPageAsync(
                sourceUrl,
                gachaType,
                endId: null,
                cancellationToken);
            ValidatePage(page, request.System, gachaType, null, null);
            string[] uids = page.Records
                .Select(record => record.Uid)
                .Where(uid => !string.IsNullOrWhiteSpace(uid))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (uids.Length > 1)
            {
                throw new InvalidDataException(
                    "Gacha response contains records from more than one UID.");
            }

            if (uids.Length == 1)
            {
                GameServerRegion region = GameServerRegionResolver.Resolve(uids[0]);
                if (region == GameServerRegion.Unknown)
                {
                    throw new InvalidDataException(
                        $"Unable to determine server region for UID {uids[0]}.");
                }

                return new GachaRefreshIdentity(uids[0], region);
            }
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
        GachaRemotePage page, GachaSystem system, string pool, string? targetUid, string? endId)
    {
        string? uid = targetUid;
        string? previous = endId;
        foreach (var remote in page.Records)
        {
            uid ??= remote.Uid;
            if (string.IsNullOrWhiteSpace(remote.Uid) || remote.Uid != uid)
                throw new InvalidDataException("Gacha response UID does not match the target.");
            if (remote.System != system || GachaSystems.IsOdeId(remote.ExternalRecordId))
                throw new InvalidDataException("Gacha response does not match the selected system.");
            if (system != GachaSystem.Ode) continue;

            if (GachaSystems.NormalizeType(remote.GachaType) != pool ||
                !GachaSystems.IsNumber(remote.ExternalRecordId) ||
                !ulong.TryParse(remote.ExternalRecordId, out var id) || id == 0 ||
                previous is not null && (!ulong.TryParse(previous, out var last) || id >= last))
                throw new InvalidDataException("Invalid Ode pool or record order.");
            previous = remote.ExternalRecordId;
        }
        if (page.NextEndId is { } cursor &&
            (page.Records.Count == 0 || cursor != page.Records[^1].ExternalRecordId || cursor == endId))
            throw new InvalidDataException("Invalid Gacha page cursor.");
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
            .ToDictionary(record => record.ExternalRecordId, record => record.UigfGachaType, StringComparer.Ordinal);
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
                    record.System == GachaSystem.Ode ? GachaGame.GenshinBeyond : GachaGame.GenshinImpact,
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
