// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Net;
using System.Text.Json;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.HistoryDomains.Collecting;

namespace FurinaChronicle.Infrastructure.HistoryDomains.Collecting;

/// <summary>
/// Validates the requested Abyss season before exposing its battle history.
/// Request construction and authentication belong to the transport.
/// </summary>
public sealed class MiYouSheSpiralAbyssResponseReader(TimeProvider timeProvider)
{
    private const int MaxResponseBytes = 2 * 1024 * 1024;

    public async Task<SpiralAbyssSourceResult> ReadAsync(
        HttpResponseMessage response,
        GameRoleNaturalIdentity expectedRole,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!response.IsSuccessStatusCode)
        {
            SpiralAbyssSourceResult rejected = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => new(SpiralAbyssCollectionStatus.AuthenticationRequired),
                HttpStatusCode.Forbidden => new(SpiralAbyssCollectionStatus.AccessDenied),
                HttpStatusCode.TooManyRequests => new(
                    SpiralAbyssCollectionStatus.RateLimited,
                    RetryAfter: GetRetryDelay(response)),
                HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError =>
                    new(SpiralAbyssCollectionStatus.Unavailable),
                _ => new(SpiralAbyssCollectionStatus.SourceRejected),
            };
            return rejected with { HttpStatus = (int)response.StatusCode };
        }

        try
        {
            await response.Content.LoadIntoBufferAsync(
                MaxResponseBytes, cancellationToken);
            DateTimeOffset fetchedAt = timeProvider.GetUtcNow();
            await using Stream body = await response.Content.ReadAsStreamAsync(cancellationToken);
            Envelope? envelope = await JsonSerializer.DeserializeAsync<Envelope>(
                body, ChallengeResponseJson.Options, cancellationToken);
            return Map(envelope, fetchedAt, expectedRole) with { HttpStatus = (int)response.StatusCode };
        }
        catch (JsonException)
        {
            return new(SpiralAbyssCollectionStatus.InvalidResponse);
        }
        catch (ArgumentException)
        {
            return new(SpiralAbyssCollectionStatus.InvalidResponse);
        }
        catch (HttpRequestException)
        {
            return new(SpiralAbyssCollectionStatus.InvalidResponse);
        }
    }

    private TimeSpan? GetRetryDelay(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        TimeSpan? delay = retryAfter?.Delta ??
            (retryAfter?.Date - timeProvider.GetUtcNow());
        return delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
    }

    private static SpiralAbyssSourceResult Map(
        Envelope? envelope, DateTimeOffset fetchedAt, GameRoleNaturalIdentity expectedRole)
    {
        if (envelope?.Retcode is not int retcode)
        {
            return new(SpiralAbyssCollectionStatus.InvalidResponse);
        }
        if (retcode != 0)
        {
            SpiralAbyssSourceResult rejected = retcode switch
            {
                -100 or 1004 or 10001 => new(SpiralAbyssCollectionStatus.AuthenticationRequired),
                1034 => new(SpiralAbyssCollectionStatus.VerificationRequired),
                -110 or 10101 => new(SpiralAbyssCollectionStatus.RateLimited),
                5003 or 10102 => new(SpiralAbyssCollectionStatus.AccessDenied),
                _ => new(SpiralAbyssCollectionStatus.SourceRejected),
            };
            return rejected with { ProviderCode = retcode };
        }
        if (envelope.Data.ValueKind != JsonValueKind.Object ||
            envelope.Data.Deserialize<AbyssData>(ChallengeResponseJson.Options) is not { } data)
        {
            return new(SpiralAbyssCollectionStatus.InvalidResponse);
        }
        string? responseUid = ReadIdentifier(data.Uid);
        if (responseUid is not null &&
            !string.Equals(responseUid, expectedRole.Uid, StringComparison.Ordinal))
        {
            return new(SpiralAbyssCollectionStatus.ResponseRoleMismatch);
        }
        SpiralAbyssStatistics statistics = ReadStatistics(data);
        bool hasProgress = data.TotalStar > 0 || data.TotalBattleTimes > 0 || data.TotalWinTimes > 0 ||
            data.IsJustSkippedFloor == true || statistics.MaxFloor is not (null or "0" or "0-0") ||
            statistics.SkippedFloor is not (null or "" or "0" or "0-0") ||
            statistics.RevealRank.Count + statistics.DamageRank.Count + statistics.DefeatRank.Count +
            statistics.TakeDamageRank.Count + statistics.NormalSkillRank.Count + statistics.EnergySkillRank.Count > 0;
        if (data.IsUnlock is false)
            return new(hasProgress || data.Floors is { Length: > 0 }
                ? SpiralAbyssCollectionStatus.InvalidResponse : SpiralAbyssCollectionStatus.NotUnlocked);
        if (data.ScheduleId is not > 0 || data.Floors is not { } floors)
            return new(SpiralAbyssCollectionStatus.InvalidResponse);
        DateTimeOffset? periodStart = ReadUnixTime(data.StartTime);
        DateTimeOffset? periodEnd = ReadUnixTime(data.EndTime);
        if (periodStart is null || periodEnd is null || periodStart >= periodEnd)
            return new(SpiralAbyssCollectionStatus.InvalidResponse);

        var mappedFloors = new List<SpiralAbyssFloorResult>(floors.Length);
        var seenFloors = new HashSet<int>();
        foreach (Floor? floor in floors)
        {
            if (floor is not { Index: int floorIndex, Levels: { } levels } ||
                floorIndex is < 1 or > 12 || !seenFloors.Add(floorIndex) ||
                floor.Star is < 0 or > 9 || floor.MaxStar is not (null or 9))
            {
                return new(SpiralAbyssCollectionStatus.InvalidResponse);
            }

            var chambers = new List<SpiralAbyssChamberResult>(levels.Length);
            var seenChambers = new HashSet<int>();
            foreach (Level? level in levels)
            {
                if (level is not { Index: int chamberIndex, Star: int stars } ||
                    chamberIndex is < 1 or > 3 || !seenChambers.Add(chamberIndex) ||
                    stars is < 0 or > 3 || level.MaxStar is not (null or 3))
                {
                    return new(SpiralAbyssCollectionStatus.InvalidResponse);
                }

                // Empty zero-star slots represent unplayed chambers. A reported battle
                // still needs independent completion evidence, even when it earned no stars.
                if (stars == 0 && level.Battles is null or { Length: 0 })
                    continue;
                var battles = ReadBattleDetails(level);
                if (battles.Any(battle => battle.CompletedAt.UtcStart is { } time &&
                    (time < periodStart || time > periodEnd)))
                    return new(SpiralAbyssCollectionStatus.InvalidResponse);
                chambers.Add(new SpiralAbyssChamberResult(
                    chamberIndex, stars, ReadChamberCompletion(battles), battles));
            }
            if (floor.Star is int reportedStars && reportedStars != chambers.Sum(chamber => chamber.Stars))
                return new(SpiralAbyssCollectionStatus.IncompleteSeason);
            mappedFloors.Add(new SpiralAbyssFloorResult(floorIndex, DataCompleteness.Complete, chambers,
                ReadFloorDetails(floor)));
        }

        string seasonId = data.ScheduleId.Value.ToString(CultureInfo.InvariantCulture);
        if (!hasProgress && mappedFloors.All(floor => floor.Chambers.Count == 0))
        {
            if (data.TotalStar != 0 || statistics.MaxFloor is not ("0" or "0-0"))
                return new(SpiralAbyssCollectionStatus.IncompleteSeason);
            return new(SpiralAbyssCollectionStatus.Empty)
            {
                EmptySeason = new(seasonId, periodStart, periodEnd, fetchedAt),
            };
        }
        if (!SpiralAbyssCoverage.IsComplete(mappedFloors, statistics))
            return new(SpiralAbyssCollectionStatus.IncompleteSeason);
        return new(
            SpiralAbyssCollectionStatus.Received,
            new SpiralAbyssSnapshot(
                seasonId,
                periodStart,
                periodEnd,
                mappedFloors,
                fetchedAt,
                statistics));
    }

    private static SpiralAbyssStatistics ReadStatistics(AbyssData data)
    {
        return new SpiralAbyssStatistics(
            data.TotalBattleTimes, data.TotalWinTimes, ReadIdentifier(data.MaxFloor), data.TotalStar,
            ReadRank(data.RevealRank), ReadRank(data.DefeatRank), ReadRank(data.DamageRank),
            ReadRank(data.TakeDamageRank), ReadRank(data.NormalSkillRank), ReadRank(data.EnergySkillRank),
            data.IsJustSkippedFloor, ReadIdentifier(data.SkippedFloor));
    }

    private static IReadOnlyList<SpiralAbyssRankEntry> ReadRank(Rank?[]? values) =>
        (values ?? []).Select(value => value is { AvatarId: > 0, Value: >= 0 }
            ? new SpiralAbyssRankEntry(value.AvatarId.Value.ToString(CultureInfo.InvariantCulture),
                value.Value.Value, value.AvatarIcon, value.Rarity)
            : throw new ArgumentException("An Abyss ranking entry is invalid.")).ToArray();

    private static SpiralAbyssFloorDetails? ReadFloorDetails(Floor floor)
    {
        if (floor.IsUnlock is null && floor.SettleTime is null &&
            floor.SettleDateTime.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined &&
            floor.LeyLineDisorder is null && floor.LeyLineDisorderUpper is null && floor.LeyLineDisorderLower is null)
            return null;

        _ = ReadUnixTime(floor.SettleTime);
        return new(floor.IsUnlock, floor.SettleTime, ReadWallTime(floor.SettleDateTime),
            ReadDescriptions(floor.LeyLineDisorder), ReadDescriptions(floor.LeyLineDisorderUpper),
            ReadDescriptions(floor.LeyLineDisorderLower));
    }

    private static IReadOnlyList<string>? ReadDescriptions(string[]? values)
    {
        if (values is null) return null;
        if (values.Contains(null)) throw new JsonException();
        return Array.AsReadOnly(values);
    }

    private static OccurrenceTime ReadChamberCompletion(IReadOnlyList<SpiralAbyssBattleResult> battles)
    {
        if (battles.Count != 2 || battles[0].CompletedAt.UtcStart is not { } first ||
            battles[1].CompletedAt.UtcStart is not { } second || first > second)
            return OccurrenceTime.Unknown;
        return battles[1].CompletedAt;
    }

    private static IReadOnlyList<SpiralAbyssBattleResult> ReadBattleDetails(Level level)
    {
        var result = new List<SpiralAbyssBattleResult>();
        foreach (Battle? battle in level.Battles ?? [])
        {
            if (battle is not { Index: 1 or 2 })
                throw new JsonException();
            int half = battle.Index.Value;
            var participants = (battle.Avatars ?? []).Select(avatar => avatar is { Id: > 0 }
                ? new ChallengeParticipant(avatar.Id.ToString(CultureInfo.InvariantCulture),
                    avatar.Name, avatar.Icon, avatar.Level, avatar.Rarity)
                : throw new JsonException()).ToArray();
            var monsters = half == 1 ? level.TopHalfFloorMonster : level.BottomHalfFloorMonster;
            var enemies = (monsters ?? []).Select(monster => monster is not null &&
                (!string.IsNullOrWhiteSpace(monster.Name) || !string.IsNullOrWhiteSpace(monster.Icon))
                ? new ChallengeEnemy(monster.Name, monster.Level, monster.Icon)
                : throw new JsonException()).ToArray();
            OccurrenceTime completedAt = ReadUnixTime(battle.Timestamp) is { } timestamp
                ? OccurrenceTime.At(timestamp, TimePrecision.Second)
                : OccurrenceTime.Unknown;
            result.Add(new SpiralAbyssBattleResult(half, completedAt, participants, enemies,
                ReadWallTime(battle.SettleDateTime)));
        }
        return result.OrderBy(battle => battle.Half).ToArray();
    }

    private static DateTimeOffset? ReadUnixTime(long? seconds) => seconds switch
    {
        null or 0 => null,
        < 0 => throw new JsonException(),
        _ => DateTimeOffset.FromUnixTimeSeconds(seconds.Value),
    };

    // The local calendar is separate evidence. It has no offset, so it cannot
    // replace a missing battle timestamp when establishing the completion time.
    private static string? ReadWallTime(JsonElement value)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        if (value.ValueKind == JsonValueKind.String &&
            DateTime.TryParseExact(value.GetString(), ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            return value.GetString();

        if (value.ValueKind != JsonValueKind.Object ||
            value.Deserialize<CalendarTime>(ChallengeResponseJson.Options) is not
                { Year: int year, Month: int month, Day: int day, Hour: int hour, Minute: int minute, Second: int second })
            throw new JsonException();
        return new DateTime(year, month, day, hour, minute, second)
            .ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private static string? ReadIdentifier(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => null,
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number when value.TryGetInt64(out long number) => number.ToString(CultureInfo.InvariantCulture),
        _ => throw new JsonException(),
    };

    private sealed record Envelope(int? Retcode, string? Message, JsonElement Data);
    private sealed record AbyssData(
        int? ScheduleId, long? StartTime, long? EndTime, Floor?[]? Floors, JsonElement Uid, bool? IsUnlock,
        int? TotalBattleTimes, int? TotalWinTimes, JsonElement MaxFloor, int? TotalStar,
        Rank?[]? RevealRank, Rank?[]? DefeatRank, Rank?[]? DamageRank, Rank?[]? TakeDamageRank,
        Rank?[]? NormalSkillRank, Rank?[]? EnergySkillRank, bool? IsJustSkippedFloor, JsonElement SkippedFloor);
    private sealed record Rank(long? AvatarId, long? Value, string? AvatarIcon, int? Rarity);
    private sealed record Floor(
        int? Index, Level?[]? Levels, int? Star, int? MaxStar, bool? IsUnlock, string? Icon,
        long? SettleTime, JsonElement SettleDateTime, string[]? LeyLineDisorder,
        string[]? LeyLineDisorderUpper, string[]? LeyLineDisorderLower);
    private sealed record Level(
        int? Index, int? Star, int? MaxStar, Battle?[]? Battles,
        Monster?[]? TopHalfFloorMonster, Monster?[]? BottomHalfFloorMonster);
    private sealed record Battle(int? Index, long? Timestamp, Avatar?[]? Avatars, JsonElement SettleDateTime);
    private sealed record CalendarTime(int? Year, int? Month, int? Day, int? Hour, int? Minute, int? Second);
    private sealed record Avatar(int Id, string? Name, string? Icon, int? Level, int? Rarity);
    private sealed record Monster(string? Name, string? Icon, int? Level);
}
