// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.Services.HistoryDomains.Collecting;

/// <summary>
/// A non-Abyss challenge season observation. The theater exposes round medals and
/// finish times; the Stygian onslaught exposes per-challenge seconds, so both
/// use the shared stage shape instead of forcing an Abyss floor structure.
/// </summary>
public sealed record ChallengeModeSnapshot(
    ChallengeMode Mode,
    string SeasonId,
    DateTimeOffset? PeriodStart,
    DateTimeOffset? PeriodEnd,
    DataCompleteness Completeness,
    IReadOnlyList<ChallengeStageResult> Stages,
    int? Difficulty,
    int? MedalCount,
    DateTimeOffset FetchedAt,
    TheaterStatistics? TheaterStatistics = null,
    StygianStatistics? StygianStatistics = null,
    IReadOnlyList<ChallengeStageResult>? MultiplayerStages = null);

public sealed record ChallengeModeSourceResult(
    SpiralAbyssCollectionStatus Status,
    ChallengeModeSnapshot? Snapshot = null,
    TimeSpan? RetryAfter = null,
    int? HttpStatus = null,
    int? ProviderCode = null)
{
    // The API returns at most the current and previous seasons in one response.
    public IReadOnlyList<ChallengeModeSnapshot> AdditionalSnapshots { get; init; } = [];
}

public interface IChallengeModeSource
{
    Task<ChallengeModeSourceResult> FetchAsync(
        ChallengeMode mode,
        PassportAccount passport,
        GameRoleNaturalIdentity role,
        CancellationToken cancellationToken = default,
        GameRecordVerificationPrompt? verificationPrompt = null);
}

public sealed record ChallengeModeCollectionResult(
    SpiralAbyssCollectionStatus Status,
    ArchiveOperationResult? Commit = null,
    TimeSpan? RetryAfter = null,
    int? HttpStatus = null,
    int? ProviderCode = null);

/// <summary>
/// Explicit, single-copy collection of both available seasons for theater and Stygian.
/// Role ownership is re-checked before any transport request.
/// </summary>
public sealed class CollectChallengeMode(
    IGameAccountRepository accounts,
    IMiHoYoAccountProfileClient profiles,
    IChallengeModeSource source,
    IArchiveDomainHistoryStore history,
    TimeProvider timeProvider)
{
    public async Task<ChallengeModeCollectionResult> ExecuteAsync(
        Guid archiveId,
        Guid gameAccountId,
        PassportAccount passport,
        ChallengeMode mode,
        CancellationToken cancellationToken = default,
        PreparedCollectionTarget? target = null,
        GameRecordVerificationPrompt? verificationPrompt = null)
    {
        ArgumentNullException.ThrowIfNull(passport);
        if (mode is not (
            ChallengeMode.ImaginariumTheater or
            ChallengeMode.StygianOnslaught))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }
        cancellationToken.ThrowIfCancellationRequested();
        DateTimeOffset startedAt = timeProvider.GetUtcNow();
        GameAccount? account = await PreparedCollectionTarget.ResolveAsync(
            accounts, archiveId, gameAccountId, target, cancellationToken);
        if (account?.PlayerArchiveId != archiveId ||
            account.RoleIdentity is not { } identity)
        {
            return new(SpiralAbyssCollectionStatus.TargetUnavailable);
        }

        GameRoleNaturalIdentity role = identity.NaturalIdentity;
        bool isOversea = passport.Realm == PassportRealm.Oversea;
        string gameBiz = isOversea
            ? GenshinGameRoleIdentity.GlobalGameBiz
            : GenshinGameRoleIdentity.MainlandGameBiz;
        if (role.GameBiz != gameBiz)
        {
            return new(SpiralAbyssCollectionStatus.UnsupportedRealm);
        }

        PassportAccountProfile profile = await profiles.GetAsync(
            passport, cancellationToken);
        if (profile.Roles.Count(candidate => Matches(candidate, role)) != 1)
        {
            return new(SpiralAbyssCollectionStatus.RoleNotBound);
        }

        ChallengeModeSourceResult fetched = await source.FetchAsync(
            mode, passport, role, cancellationToken, verificationPrompt);
        if (fetched.Status != SpiralAbyssCollectionStatus.Received)
        {
            return new(
                fetched.Status,
                RetryAfter: fetched.RetryAfter,
                HttpStatus: fetched.HttpStatus,
                ProviderCode: fetched.ProviderCode);
        }
        if (fetched.Snapshot is not { } first || fetched.AdditionalSnapshots is null)
            return new(SpiralAbyssCollectionStatus.InvalidResponse);
        ChallengeModeSnapshot[] snapshots = [first, .. fetched.AdditionalSnapshots];
        if (snapshots.Length > 2 || snapshots.Any(item => item is null || item.Mode != mode) ||
            snapshots.Select(item => item.SeasonId).Distinct(StringComparer.Ordinal).Count() != snapshots.Length)
            return new(SpiralAbyssCollectionStatus.InvalidResponse);

        if (snapshots.Length == 2 &&
            snapshots[0].PeriodStart < snapshots[1].PeriodEnd &&
            snapshots[1].PeriodStart < snapshots[0].PeriodEnd)
            return new(SpiralAbyssCollectionStatus.InvalidResponse);

        var observations = new List<ChallengeObservation>();
        AcquisitionBatchId batch = AcquisitionBatchId.New();
        foreach (ChallengeModeSnapshot snapshot in snapshots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (snapshot.Stages is null || string.IsNullOrWhiteSpace(snapshot.SeasonId) ||
                snapshot.SeasonId != snapshot.SeasonId.Trim() || snapshot.PeriodStart is null ||
                snapshot.PeriodEnd is null || snapshot.PeriodStart >= snapshot.PeriodEnd)
                return new(SpiralAbyssCollectionStatus.InvalidResponse);
            ChallengeObservation observation;
            try
            {
                observation = new ChallengeObservation(
                    ChallengeObservationId.New(), gameAccountId, snapshot.Mode, snapshot.SeasonId,
                    snapshot.PeriodStart, snapshot.PeriodEnd, snapshot.Completeness, spiralAbyssFloors: [],
                    new RecordProvenance(DataOrigin.OfficialApi,
                        new RecordTimestamps(ObservedAt: snapshot.FetchedAt, FetchedAt: snapshot.FetchedAt),
                        new DataSourceReference(provider: isOversea ? "hoyolab" : "miyoushe"), batch),
                    snapshot.Stages, snapshot.Difficulty, snapshot.MedalCount,
                    theaterStatistics: snapshot.TheaterStatistics,
                    stygianStatistics: snapshot.StygianStatistics, multiplayerStages: snapshot.MultiplayerStages);
            }
            catch (ArgumentException)
            {
                return new(SpiralAbyssCollectionStatus.InvalidResponse);
            }
            if (!ChallengeSeasonCoverage.IsComplete(observation))
                return new(SpiralAbyssCollectionStatus.IncompleteSeason);
            observations.Add(observation);
        }

        cancellationToken.ThrowIfCancellationRequested();
        ArchiveOperationResult committed =
            await history.CommitChallengeObservationsAsync(
                new ChallengeObservationCommitRequest(
                    OperationId.New(),
                    DataChangeOperationKind.Refresh,
                    DataOrigin.OfficialApi,
                    $"Refresh {mode} current and previous seasons",
                    startedAt,
                    timeProvider.GetUtcNow(),
                    observations,
                    expectedTarget: account,
                    createAccount: target?.CreateAccount == true),
                cancellationToken);

        return new(SpiralAbyssCollectionStatus.Received, committed);
    }

    private static bool Matches(
        PassportGameRole candidate,
        GameRoleNaturalIdentity role) =>
        string.Equals(
            candidate.GameBiz.Trim(),
            role.GameBiz,
            StringComparison.OrdinalIgnoreCase) &&
        string.Equals(
            candidate.Region.Trim(),
            role.Server,
            StringComparison.OrdinalIgnoreCase) &&
        string.Equals(candidate.Uid.Trim(), role.Uid, StringComparison.Ordinal);
}
