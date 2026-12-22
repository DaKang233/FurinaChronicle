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

public enum SpiralAbyssCollectionStatus
{
    Received,
    Empty,
    UnsupportedRealm,
    TargetUnavailable,
    RoleNotBound,
    ResponseRoleMismatch,
    AuthenticationRequired,
    AccessDenied,
    RateLimited,
    Unavailable,
    SourceRejected,
    InvalidResponse,
    VerificationRequired,
    NotUnlocked,
    VerificationCanceled,
    VerificationFailed,
    IncompleteSeason,
}

public record SpiralAbyssSeason(
    string SeasonId,
    DateTimeOffset? PeriodStart,
    DateTimeOffset? PeriodEnd,
    DateTimeOffset FetchedAt)
{
    public bool MatchesPeriod(SpiralAbyssPeriod period) =>
        PeriodStart is { } start && PeriodEnd is { } end && start < end &&
        (period == SpiralAbyssPeriod.Current ? start <= FetchedAt && FetchedAt <= end : end < FetchedAt);
}

public sealed record SpiralAbyssSnapshot(
    string SeasonId,
    DateTimeOffset? PeriodStart,
    DateTimeOffset? PeriodEnd,
    IReadOnlyList<SpiralAbyssFloorResult> Floors,
    DateTimeOffset FetchedAt,
    SpiralAbyssStatistics? Statistics = null)
    : SpiralAbyssSeason(SeasonId, PeriodStart, PeriodEnd, FetchedAt);

public sealed record SpiralAbyssSourceResult(
    SpiralAbyssCollectionStatus Status,
    SpiralAbyssSnapshot? Snapshot = null,
    TimeSpan? RetryAfter = null,
    int? HttpStatus = null,
    int? ProviderCode = null,
    GameRecordVerificationStage? VerificationStage = null,
    bool? VerificationSessionCookieSent = null)
{
    // Keep period evidence without inventing a playable snapshot for a season with no results.
    public SpiralAbyssSeason? EmptySeason { get; init; }
}

public enum SpiralAbyssPeriod
{
    Current = 1,
    Previous = 2,
}

public enum GameRecordVerificationStage
{
    Registration,
    Submission,
    Retry,
}

public delegate Task<PassportGeetestResult?> GameRecordVerificationPrompt(
    PassportGeetestChallenge challenge, CancellationToken cancellationToken);

public interface ISpiralAbyssSource
{
    Task<SpiralAbyssSourceResult> FetchAsync(
        PassportAccount passport,
        GameRoleNaturalIdentity role,
        SpiralAbyssPeriod period,
        CancellationToken cancellationToken,
        GameRecordVerificationPrompt? verificationPrompt = null);
}

public sealed record SpiralAbyssCollectionResult(
    SpiralAbyssCollectionStatus Status,
    ArchiveOperationResult? Commit = null,
    TimeSpan? RetryAfter = null,
    int? HttpStatus = null,
    int? ProviderCode = null,
    GameRecordVerificationStage? VerificationStage = null,
    bool? VerificationSessionCookieSent = null);

/// <summary>
/// Explicit, single-copy collection. The host owns credential selection and
/// must keep this use case isolated until live transport and deletion gates pass.
/// </summary>
public sealed class CollectSpiralAbyss(
    IGameAccountRepository accounts,
    IMiHoYoAccountProfileClient profiles,
    ISpiralAbyssSource source,
    IArchiveDomainHistoryStore history,
    TimeProvider timeProvider)
{
    // Explicit single-period entry point retained for isolated diagnostics.
    public Task<SpiralAbyssCollectionResult> ExecuteAsync(
        Guid archiveId, Guid gameAccountId, PassportAccount passport,
        CancellationToken cancellationToken = default,
        SpiralAbyssPeriod period = SpiralAbyssPeriod.Current,
        GameRecordVerificationPrompt? verificationPrompt = null) =>
        ExecuteCoreAsync(archiveId, gameAccountId, passport, [period], cancellationToken, verificationPrompt);

    public Task<SpiralAbyssCollectionResult> ExecuteRecentAsync(
        Guid archiveId, Guid gameAccountId, PassportAccount passport,
        CancellationToken cancellationToken = default,
        GameRecordVerificationPrompt? verificationPrompt = null,
        PreparedCollectionTarget? target = null) =>
        ExecuteCoreAsync(archiveId, gameAccountId, passport,
            [SpiralAbyssPeriod.Current, SpiralAbyssPeriod.Previous], cancellationToken, verificationPrompt, target);

    private async Task<SpiralAbyssCollectionResult> ExecuteCoreAsync(
        Guid archiveId, Guid gameAccountId, PassportAccount passport,
        IReadOnlyList<SpiralAbyssPeriod> periods, CancellationToken cancellationToken,
        GameRecordVerificationPrompt? verificationPrompt, PreparedCollectionTarget? target = null)
    {
        ArgumentNullException.ThrowIfNull(passport);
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
        string gameBiz = isOversea ? GenshinGameRoleIdentity.GlobalGameBiz : GenshinGameRoleIdentity.MainlandGameBiz;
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

        var observations = new List<ChallengeObservation>();
        SpiralAbyssSeason? current = null;
        AcquisitionBatchId batch = AcquisitionBatchId.New();
        GameRecordVerificationStage? verificationStage = null;
        bool? sessionCookieSent = null;
        bool notUnlocked = true;
        foreach (SpiralAbyssPeriod period in periods)
        {
            SpiralAbyssSourceResult fetched = await source.FetchAsync(
                passport, role, period, cancellationToken, verificationPrompt);
            verificationStage = fetched.VerificationStage ?? verificationStage;
            sessionCookieSent = fetched.VerificationSessionCookieSent ?? sessionCookieSent;
            if (fetched.Status == SpiralAbyssCollectionStatus.NotUnlocked) continue;
            if (fetched.Status is not (SpiralAbyssCollectionStatus.Received or SpiralAbyssCollectionStatus.Empty))
                return new(fetched.Status, RetryAfter: fetched.RetryAfter,
                    HttpStatus: fetched.HttpStatus, ProviderCode: fetched.ProviderCode,
                    VerificationStage: fetched.VerificationStage,
                    VerificationSessionCookieSent: fetched.VerificationSessionCookieSent);
            notUnlocked = false;
            SpiralAbyssSeason? season = fetched.Snapshot ?? fetched.EmptySeason;
            if (season is null || string.IsNullOrWhiteSpace(season.SeasonId) ||
                season.SeasonId != season.SeasonId.Trim() || !season.MatchesPeriod(period) ||
                current is not null && (season.SeasonId == current.SeasonId || season.PeriodEnd > current.PeriodStart))
                return new(SpiralAbyssCollectionStatus.InvalidResponse);
            if (period == SpiralAbyssPeriod.Current) current = season;
            if (fetched.Status == SpiralAbyssCollectionStatus.Empty && fetched.Snapshot is null) continue;
            if (fetched.Snapshot is not { } snapshot || fetched.Status != SpiralAbyssCollectionStatus.Received)
                return new(SpiralAbyssCollectionStatus.InvalidResponse);
            if (!SpiralAbyssCoverage.IsComplete(snapshot.Floors, snapshot.Statistics))
                return new(SpiralAbyssCollectionStatus.IncompleteSeason);
            observations.Add(new ChallengeObservation(
                ChallengeObservationId.New(), gameAccountId, ChallengeMode.SpiralAbyss,
                snapshot.SeasonId, snapshot.PeriodStart, snapshot.PeriodEnd,
                DataCompleteness.Complete, snapshot.Floors,
                new RecordProvenance(DataOrigin.OfficialApi,
                    new RecordTimestamps(ObservedAt: snapshot.FetchedAt, FetchedAt: snapshot.FetchedAt),
                    new DataSourceReference(provider: isOversea ? "hoyolab" : "miyoushe"), batch),
                spiralAbyssStatistics: snapshot.Statistics));
        }
        if (observations.Count == 0)
            return new(notUnlocked ? SpiralAbyssCollectionStatus.NotUnlocked : SpiralAbyssCollectionStatus.Empty);

        cancellationToken.ThrowIfCancellationRequested();
        ArchiveOperationResult committed = await history.CommitChallengeObservationsAsync(
            new ChallengeObservationCommitRequest(
                OperationId.New(),
                DataChangeOperationKind.Refresh,
                DataOrigin.OfficialApi,
                "Refresh Spiral Abyss recent seasons",
                startedAt,
                timeProvider.GetUtcNow(),
                observations,
                expectedTarget: account,
                createAccount: target?.CreateAccount == true),
            cancellationToken);

        return new(SpiralAbyssCollectionStatus.Received, committed, VerificationStage: verificationStage,
                VerificationSessionCookieSent: sessionCookieSent);
    }

    private static bool Matches(PassportGameRole candidate, GameRoleNaturalIdentity role) =>
        string.Equals(candidate.GameBiz.Trim(), role.GameBiz, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(candidate.Region.Trim(), role.Server, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(candidate.Uid.Trim(), role.Uid, StringComparison.Ordinal);
}
