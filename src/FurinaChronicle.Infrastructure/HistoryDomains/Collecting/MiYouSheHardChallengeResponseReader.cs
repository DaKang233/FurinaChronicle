// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.HistoryDomains.Collecting;

namespace FurinaChronicle.Infrastructure.HistoryDomains.Collecting;

/// <summary>
/// Maps the Stygian onslaught schedule into one mode observation. Each entry is
/// one monster challenge with its official best time; the response does not
/// expose a per-challenge completion timestamp, so it stays Unknown.
/// </summary>
public sealed class MiYouSheHardChallengeResponseReader(TimeProvider timeProvider)
{
    private const int MaxResponseBytes = 2 * 1024 * 1024;

    public Task<ChallengeModeSourceResult> ReadAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken = default) =>
        ReadCoreAsync(response, requireBothSeasons: false, cancellationToken);

    internal Task<ChallengeModeSourceResult> ReadWindowAsync(
        HttpResponseMessage response, CancellationToken cancellationToken) =>
        ReadCoreAsync(response, requireBothSeasons: true, cancellationToken);

    private async Task<ChallengeModeSourceResult> ReadCoreAsync(
        HttpResponseMessage response, bool requireBothSeasons, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!response.IsSuccessStatusCode)
        {
            return new(
                MiYouSheRoleCombatResponseReader.MapHttpStatus(response.StatusCode),
                RetryAfter: GetRetryDelay(response),
                HttpStatus: (int)response.StatusCode);
        }

        int? providerCode = null;
        try
        {
            await response.Content.LoadIntoBufferAsync(
                MaxResponseBytes, cancellationToken);
            DateTimeOffset fetchedAt = timeProvider.GetUtcNow();
            await using Stream body = await response.Content.ReadAsStreamAsync(
                cancellationToken);
            Envelope? envelope = await JsonSerializer.DeserializeAsync<Envelope>(
                body, ChallengeResponseJson.Options, cancellationToken);
            providerCode = envelope?.Retcode;
            return Map(envelope, fetchedAt, requireBothSeasons) with
            {
                HttpStatus = (int)response.StatusCode,
                ProviderCode = providerCode,
            };
        }
        catch (JsonException)
        {
            return new(SpiralAbyssCollectionStatus.InvalidResponse, HttpStatus: (int)response.StatusCode, ProviderCode: providerCode);
        }
        catch (ArgumentException)
        {
            return new(SpiralAbyssCollectionStatus.InvalidResponse, HttpStatus: (int)response.StatusCode, ProviderCode: providerCode);
        }
        catch (HttpRequestException)
        {
            return new(SpiralAbyssCollectionStatus.InvalidResponse, HttpStatus: (int)response.StatusCode, ProviderCode: providerCode);
        }
    }

    private TimeSpan? GetRetryDelay(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        TimeSpan? delay = retryAfter?.Delta ??
            (retryAfter?.Date - timeProvider.GetUtcNow());
        return delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
    }

    private static ChallengeModeSourceResult Map(
        Envelope? envelope,
        DateTimeOffset fetchedAt,
        bool requireBothSeasons)
    {
        if (envelope?.Retcode is not int retcode)
        {
            return new(SpiralAbyssCollectionStatus.InvalidResponse);
        }
        if (retcode != 0)
        {
            return new(
                MiYouSheRoleCombatResponseReader.MapBusinessCode(retcode),
                ProviderCode: retcode);
        }
        if (envelope.Data.ValueKind != JsonValueKind.Object ||
            envelope.Data.Deserialize<Root>(ChallengeResponseJson.Options) is not { IsUnlock: bool unlocked } root)
        {
            return new(SpiralAbyssCollectionStatus.InvalidResponse);
        }
        if (!unlocked && root.Data is null) return new(SpiralAbyssCollectionStatus.NotUnlocked);
        if (root.Data is null) return new(SpiralAbyssCollectionStatus.InvalidResponse);
        var periods = new ChallengeSeasonWindow(requireBothSeasons && unlocked);
        var snapshots = new List<ChallengeModeSnapshot>();
        foreach (Entry? candidate in root.Data)
        {
            if (candidate?.Schedule is not { } schedule ||
                !periods.TryAdd(schedule.ScheduleId, schedule.StartTime, schedule.EndTime))
                return new(SpiralAbyssCollectionStatus.InvalidResponse);
            schedule.StartDateTime?.Validate(schedule.StartTime);
            schedule.EndDateTime?.Validate(schedule.EndTime);
            if (candidate.Single is null || candidate.Mp is null)
                return new(SpiralAbyssCollectionStatus.IncompleteSeason);
            ChallengeModeSourceResult result = MapEntry(candidate, fetchedAt);
            if (result.Status == SpiralAbyssCollectionStatus.Empty) continue;
            if (!unlocked) return new(SpiralAbyssCollectionStatus.InvalidResponse);
            if (result.Status != SpiralAbyssCollectionStatus.Received || result.Snapshot is null) return result;
            snapshots.Add(result.Snapshot);
        }
        if (!unlocked) return new(SpiralAbyssCollectionStatus.NotUnlocked);
        if (!periods.IsCovered) return new(SpiralAbyssCollectionStatus.IncompleteSeason);
        if (snapshots.Count == 0) return new(SpiralAbyssCollectionStatus.Empty);
        return new(SpiralAbyssCollectionStatus.Received, snapshots[0])
        { AdditionalSnapshots = snapshots.Skip(1).ToArray() };
    }

    private static ChallengeModeSourceResult MapEntry(Entry entry, DateTimeOffset fetchedAt)
    {
        if (entry.Schedule is not { ScheduleId: > 0 } schedule)
            return new(SpiralAbyssCollectionStatus.InvalidResponse);

        var (single, stages) = ReadRun(entry.Single!);
        var (multiplayer, multiplayerStages) = ReadRun(entry.Mp!);
        if (stages is null || multiplayerStages is null)
            return new(SpiralAbyssCollectionStatus.IncompleteSeason);
        var blings = new List<StygianBlingAvatar>();
        foreach (BlingAvatar? avatar in entry.Blings ?? [])
        {
            if (avatar is not { AvatarId: > 0 }) throw new ArgumentException("An invalid bling avatar was returned.");
            blings.Add(new(ReadParticipant(avatar.AvatarId, avatar.Name, avatar.SideIcon ?? avatar.Image,
                null, avatar.Rarity, null), avatar.IsPlus, avatar.Element));
        }
        if (!single.HasData && !multiplayer.HasData)
            return new(SpiralAbyssCollectionStatus.Empty);
        var statistics = new StygianStatistics(single, multiplayer, blings);
        if (!StygianCoverage.IsComplete(stages, multiplayerStages, statistics))
            return new(SpiralAbyssCollectionStatus.IncompleteSeason);
        return new(SpiralAbyssCollectionStatus.Received,
            new ChallengeModeSnapshot(ChallengeMode.StygianOnslaught,
                schedule.ScheduleId.Value.ToString(CultureInfo.InvariantCulture),
                ReadUnixTime(schedule.StartTime), ReadUnixTime(schedule.EndTime),
                DataCompleteness.Complete, stages, single.Difficulty, null, fetchedAt,
                StygianStatistics: statistics, MultiplayerStages: multiplayerStages));
    }

    private static (StygianRunSummary, IReadOnlyList<ChallengeStageResult>?) ReadRun(PlayerRun run)
    {
        if (run.HasData is not bool hasData) throw new ArgumentException("A run is missing its data flag.");
        if (run.Challenge is { Length: > StygianCoverage.MaxEncountersPerBranch })
            return (new(hasData), null);
        if (!hasData)
        {
            if (run.Challenge?.Any(stage => !IsEmptySlot(stage)) == true || run.Best?.Difficulty is not (null or 0) ||
                run.Best?.Second is not (null or 0))
                throw new ArgumentException("An empty run contains results.");
            return (new(false), []);
        }
        var summary = new StygianRunSummary(true, run.Best?.Difficulty, run.Best?.Second, run.Best?.Icon);
        var stages = new List<ChallengeStageResult>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (Stage? challenge in run.Challenge ?? [])
        {
            if (IsEmptySlot(challenge)) continue;
            if (challenge is null || challenge.Second is < 0 || challenge.Monster?.MonsterId is < 0)
                throw new ArgumentException("An invalid Stygian stage was returned.");
            if (challenge.Monster is not { MonsterId: > 0 } monster)
                return (summary, null);
            string stageId = monster.MonsterId.Value.ToString(CultureInfo.InvariantCulture);
            if (!used.Add(stageId))
                throw new ArgumentException("A Stygian monster is repeated in a run.");
            var participants = new List<ChallengeParticipant>();
            foreach (TeamAvatar? avatar in challenge.Teams ?? [])
            {
                if (avatar is not { AvatarId: > 0 }) throw new ArgumentException("An invalid team avatar was returned.");
                participants.Add(ReadParticipant(avatar.AvatarId, avatar.Name, avatar.SideIcon ?? avatar.Image,
                    avatar.Level, avatar.Rarity, avatar.Rank, avatar.Element));
            }
            var performances = new List<StygianAvatarPerformance>();
            foreach (BestAvatar? avatar in challenge.BestAvatar ?? [])
            {
                // An unfilled strongest-hit or damage slot may still carry its metric type.
                if (avatar is { AvatarId: 0, Dps: null or 0, Type: null or 0 or 1 or 2 }) continue;
                if (avatar is not { AvatarId: > 0 }) throw new ArgumentException("An invalid performance avatar was returned.");
                performances.Add(new(ReadParticipant(avatar.AvatarId, null, avatar.SideIcon, null, null, null),
                    avatar.Dps, avatar.Type));
            }
            var details = new StygianStageDetails(stageId, monster.Desc,
                (monster.Tags ?? []).Select(tag => tag is null
                    ? throw new ArgumentException("An enemy tag cannot be null.")
                    : new StygianMonsterTag(tag.Type, tag.Desc)).ToArray(), performances, challenge.Name);
            stages.Add(new(stageId, challenge.Second, OccurrenceTime.Unknown, participants,
                buffs: null, enemies: [new(monster.Name, monster.Level, monster.Icon)], stygianDetails: details));
        }
        return (summary, stages);
    }

    // Only an explicitly empty slot is ignorable. A supplied monster, team or
    // performance must still pass the same validation as every other encounter.
    private static bool IsEmptySlot(Stage? stage) =>
        stage is { Second: 0, Teams.Length: 0, Monster: null, BestAvatar: null or { Length: 0 } } &&
        string.IsNullOrWhiteSpace(stage.Name);

    private static ChallengeParticipant ReadParticipant(
        long? id, string? name, string? icon, int? level, int? rarity, int? constellation, string? element = null) =>
        new(id!.Value.ToString(CultureInfo.InvariantCulture), name, icon, level, rarity,
            constellation: constellation, element: element);

    private static DateTimeOffset? ReadUnixTime(long? seconds) =>
        seconds is > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds.Value) : null;

    private sealed record Envelope(int? Retcode, JsonElement Data, string? Message);

    private sealed record Root(Entry?[]? Data, bool? IsUnlock, NavigationLinks? Links);
    private sealed record NavigationLinks(string? LineupLink, string? PlayLink);

    private sealed record Entry(Schedule? Schedule, PlayerRun? Single, PlayerRun? Mp, BlingAvatar?[]? Blings);
    private sealed record Schedule(int? ScheduleId, long? StartTime, long? EndTime,
        ChallengeWallClock? StartDateTime, ChallengeWallClock? EndDateTime, bool? IsValid, string? Name);
    private sealed record PlayerRun(Best? Best, Stage?[]? Challenge, bool? HasData);
    private sealed record Best(int? Difficulty, int? Second, string? Icon);
    private sealed record Stage(
        string? Name, int? Second, TeamAvatar?[]? Teams, StageMonster? Monster, BestAvatar?[]? BestAvatar);
    private sealed record TeamAvatar(
        long? AvatarId, string? SideIcon, string? Image, string? Name, int? Level, int? Rank, int? Rarity, string? Element);
    private sealed record BestAvatar(long? AvatarId, string? SideIcon, long? Dps, int? Type);
    private sealed record StageMonster(
        string? Name, int? Level, string? Icon, long? MonsterId, string[]? Desc, MonsterTag?[]? Tags);
    private sealed record MonsterTag(int? Type, string? Desc);
    private sealed record BlingAvatar(
        long? AvatarId, string? Name, string? Element, string? Image, int? Rarity, bool? IsPlus, string? SideIcon);
}
