// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.HistoryDomains.Collecting;

namespace FurinaChronicle.Infrastructure.HistoryDomains.Collecting;

/// <summary>
/// Maps the Imaginarium Theater schedule into one mode observation. Rounds
/// carry their own finish time and medal flag; the schedule supplies the
/// season, difficulty and medal total.
/// </summary>
public sealed class MiYouSheRoleCombatResponseReader(TimeProvider timeProvider)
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
                MapHttpStatus(response.StatusCode),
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

    internal static SpiralAbyssCollectionStatus MapHttpStatus(
        HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => SpiralAbyssCollectionStatus.AuthenticationRequired,
        HttpStatusCode.Forbidden => SpiralAbyssCollectionStatus.AccessDenied,
        HttpStatusCode.TooManyRequests => SpiralAbyssCollectionStatus.RateLimited,
        HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError =>
            SpiralAbyssCollectionStatus.Unavailable,
        _ => SpiralAbyssCollectionStatus.SourceRejected,
    };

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
                MapBusinessCode(retcode),
                ProviderCode: retcode);
        }
        if (envelope.Data.ValueKind != JsonValueKind.Object ||
            envelope.Data.Deserialize<Root>(ChallengeResponseJson.Options) is not { IsUnlock: bool unlocked } root)
        {
            return new(SpiralAbyssCollectionStatus.InvalidResponse);
        }
        if (root.TarotCardState is { } cards && (cards.TotalNum is < 0 || cards.CurrNum is < 0 ||
            cards.CurrNum > cards.TotalNum || cards.List?.Any(card => card is null || card.UnlockNum < 0) == true))
            return new(SpiralAbyssCollectionStatus.InvalidResponse);
        if (!unlocked && root.Data is null) return new(SpiralAbyssCollectionStatus.NotUnlocked);
        if (root.Data is null) return new(SpiralAbyssCollectionStatus.InvalidResponse);
        var periods = new ChallengeSeasonWindow(requireBothSeasons && unlocked);
        var snapshots = new List<ChallengeModeSnapshot>();
        foreach (Entry? candidate in root.Data)
        {
            if (candidate?.Schedule is not { } schedule || candidate.HasData is not bool hasData ||
                !periods.TryAdd(schedule.ScheduleId, schedule.StartTime, schedule.EndTime))
                return new(SpiralAbyssCollectionStatus.InvalidResponse);
            schedule.StartDateTime?.Validate(schedule.StartTime);
            schedule.EndDateTime?.Validate(schedule.EndTime);
            if (!hasData)
            {
                if (candidate.HasDetailData == true || candidate.Detail?.RoundsData is { Length: > 0 } ||
                    candidate.Stat is { MaxRoundId: > 0 } or { MedalNum: > 0 } or { TarotFinishedCnt: > 0 })
                    return new(SpiralAbyssCollectionStatus.InvalidResponse);
                continue;
            }
            if (!unlocked) return new(SpiralAbyssCollectionStatus.InvalidResponse);
            if (candidate.HasDetailData != true || candidate.Detail?.RoundsData is not { Length: > 0 } ||
                candidate.Stat is null)
                return new(SpiralAbyssCollectionStatus.IncompleteSeason);
            ChallengeModeSourceResult result = MapEntry(candidate, fetchedAt);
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
        {
            return new(SpiralAbyssCollectionStatus.InvalidResponse);
        }

        var stages = new List<ChallengeStageResult>();
        foreach (Round? round in entry.Detail?.RoundsData ?? [])
        {
            if (round is not { RoundId: > 0 } || round.FinishTime < 0 ||
                round.FinishTime > 0 && (schedule.StartTime > round.FinishTime ||
                    schedule.EndTime > 0 && schedule.EndTime < round.FinishTime))
            {
                return new(SpiralAbyssCollectionStatus.InvalidResponse);
            }

            round.FinishDateTime?.Validate(round.FinishTime);
            var participants = (round.Avatars ?? []).Select(ReadAvatar).ToArray();

            var buffs = new List<string>();
            var buffDetails = new List<TheaterBuff>();
            foreach (var (buff, kind) in (round.ChoiceCards ?? []).Select(buff => (buff, TheaterBuffKind.ChoiceCard))
                .Concat((round.Buffs ?? []).Select(buff => (buff, TheaterBuffKind.Buff))))
            {
                if (string.IsNullOrWhiteSpace(buff?.Name))
                    return new(SpiralAbyssCollectionStatus.InvalidResponse);
                buffs.Add(DescribeBuff(buff.Name, buff.Description));
                buffDetails.Add(new TheaterBuff(kind, buff.Name, buff.Id, buff.Description, buff.Icon,
                    isEnhanced: buff.IsEnhanced));
            }

            if (round.SplendourBuff?.Summary?.Description is { } summary &&
                !string.IsNullOrWhiteSpace(summary))
            {
                buffs.Add(DescribeBuff("祝福总览", summary));
            }
            foreach (SplendourEntry? blessing in round.SplendourBuff?.Buffs ?? [])
            {
                if (string.IsNullOrWhiteSpace(blessing?.Name))
                {
                    return new(SpiralAbyssCollectionStatus.InvalidResponse);
                }

                string name = blessing.Level is int level && level >= 0
                    ? $"{blessing.Name} Lv.{level.ToString(CultureInfo.InvariantCulture)}"
                    : blessing.Name;
                TheaterBuffEffect[] effects = (blessing.LevelEffect ?? []).Select(ReadEffect).ToArray();
                string[] descriptions = effects.Select(effect => effect.Description)
                    .OfType<string>().Where(description => !string.IsNullOrWhiteSpace(description)).ToArray();
                buffs.Add(DescribeBuff(name, string.Join("\n", descriptions)));
                buffDetails.Add(new TheaterBuff(TheaterBuffKind.Splendour, blessing.Name!,
                    iconUrl: blessing.Icon, level: blessing.Level,
                    effects: descriptions,
                    effectDetails: effects.Any(effect => effect.Name is not null || effect.IconUrl is not null ||
                        effect.Links is not null) ? effects : null));
            }

            var enemies = new List<ChallengeEnemy>();
            foreach (Enemy? enemy in round.Enemies ?? [])
            {
                if (enemy is null || enemy.Level is < 0)
                {
                    return new(SpiralAbyssCollectionStatus.InvalidResponse);
                }
                enemies.Add(new ChallengeEnemy(
                    enemy.Name, enemy.Level, enemy.Icon));
            }

            stages.Add(new ChallengeStageResult(
                // Tarot challenges can share the source round number with ordinary rounds.
                // Qualify every Tarot key consistently; never rename existing stored stages.
                round.IsTarot == true
                    ? $"tarot:{round.RoundId.Value.ToString(CultureInfo.InvariantCulture)}:{round.TarotSerialNo?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}"
                    : round.RoundId.Value.ToString(CultureInfo.InvariantCulture),
                round.IsGetMedal is null ? null : round.IsGetMedal.Value ? 1 : 0,
                round.FinishTime is > 0
                    ? OccurrenceTime.At(
                        DateTimeOffset.FromUnixTimeSeconds(round.FinishTime.Value),
                        TimePrecision.Second)
                    : OccurrenceTime.Unknown,
                participants,
                buffs,
                enemies,
                round.IsTarot.HasValue || round.TarotSerialNo.HasValue || buffDetails.Count > 0 ||
                    round.SplendourBuff?.Summary is not null
                    // The official API uses -1 for ordinary (non-Tarot) rounds. It means
                    // not applicable, not an invalid negative Tarot challenge ordinal.
                    ? new TheaterRoundDetails(round.IsTarot,
                        round.IsTarot != true && round.TarotSerialNo == -1 ? null : round.TarotSerialNo, buffDetails,
                        round.SplendourBuff?.Summary?.Description?.Replace("\\n", "\n", StringComparison.Ordinal),
                        round.SplendourBuff?.Summary?.TotalLevel) : null));
        }

        if (stages.Select(stage => stage.StageId).Distinct(StringComparer.Ordinal).Count() != stages.Count)
            return new(SpiralAbyssCollectionStatus.InvalidResponse);
        if (entry.Stat is not { MaxRoundId: int maxRoundId, TarotFinishedCnt: int tarotCount } ||
            stages.Count != (long)maxRoundId + tarotCount)
            return new(SpiralAbyssCollectionStatus.IncompleteSeason);
        TheaterStatistics? statistics = ReadStatistics(entry);
        if (!TheaterCoverage.IsComplete(stages, statistics, entry.Stat?.DifficultyId, entry.Stat?.MedalNum))
            return new(SpiralAbyssCollectionStatus.IncompleteSeason);
        return new(
            SpiralAbyssCollectionStatus.Received,
            new ChallengeModeSnapshot(
                ChallengeMode.ImaginariumTheater,
                schedule.ScheduleId.Value.ToString(CultureInfo.InvariantCulture),
                ReadUnixTime(schedule.StartTime),
                ReadUnixTime(schedule.EndTime),
                DataCompleteness.Complete,
                stages,
                entry.Stat?.DifficultyId,
                entry.Stat?.MedalNum,
                fetchedAt,
                statistics));
    }

    private static TheaterBuffEffect ReadEffect(SplendourEffect? effect)
    {
        if (effect is null) throw new ArgumentException("A blessing effect is missing.");
        var links = effect.Links?.OrderBy(pair => pair.Key).Select(pair =>
            pair.Key < 0 || pair.Value?.Id != pair.Key
                ? throw new ArgumentException("A blessing reference is invalid.")
                : new TheaterBuffLink(pair.Key, pair.Value.Name, pair.Value.Description)).ToArray();
        return new TheaterBuffEffect(effect.Name, effect.Icon, effect.Description, links);
    }

    private static ChallengeParticipant ReadAvatar(Avatar? avatar)
    {
        if (avatar is not { AvatarId: > 0 } || avatar.Level is < 0 || avatar.Rarity is < 0)
            throw new ArgumentException("The Theater roster contains an invalid avatar.");
        return new ChallengeParticipant(
            avatar.AvatarId.Value.ToString(CultureInfo.InvariantCulture),
            avatar.Name, avatar.Image, avatar.Level, avatar.Rarity,
            avatar.AvatarType is int type ? (ChallengeParticipantOrigin)type : null, element: avatar.Element);
    }

    private static TheaterStatistics? ReadStatistics(Entry entry)
    {
        FightStatistics? fight = entry.Detail?.FightStatisic;
        Stat? stat = entry.Stat;
        TheaterDetailCounters? detailCounters = null;
        if (stat is not null && entry.Detail?.DetailStat is { } detail)
        {
            stat = CombineProgress(stat, detail);
            detailCounters = new(detail.MedalNum, detail.CoinNum, detail.AvatarBonusNum, detail.RentCnt);
        }
        bool hasTotals = stat is not null && (stat.MaxRoundId.HasValue || stat.Heraldry.HasValue ||
            stat.CoinNum.HasValue || stat.AvatarBonusNum.HasValue || stat.RentCnt.HasValue ||
            stat.TarotFinishedCnt.HasValue || stat.GetMedalRoundList is not null);
        if (!hasTotals && fight is null && entry.Detail?.BackupAvatars is null) return null;
        return new TheaterStatistics(
            stat?.MaxRoundId, stat?.Heraldry, stat?.CoinNum, stat?.AvatarBonusNum,
            stat?.RentCnt, stat?.TarotFinishedCnt, fight?.TotalUseTime, fight?.IsShowBattleStats,
            ReadMedals(stat, entry.Detail?.RoundsData ?? []),
            entry.Detail?.BackupAvatars?.Select(ReadAvatar).ToArray(),
            ReadAvatarStatistic(fight?.MaxDefeatAvatar), ReadAvatarStatistic(fight?.MaxDamageAvatar),
            ReadAvatarStatistic(fight?.MaxTakeDamageAvatar), ReadTotalCoins(fight?.TotalCoinConsumed),
            (fight?.ShortestAvatarList ?? []).Select(value => ReadAvatarStatistic(value)
                ?? throw new ArgumentException("A shortest-time avatar is missing its identity.")).ToArray(),
            detailCounters);
    }

    private static Stat CombineProgress(Stat stat, Stat detail)
    {
        static int? Check(int? summary, int? duplicate) =>
            summary is not null && duplicate is not null && summary != duplicate
                ? throw new ArgumentException("Theater statistics disagree.")
                : summary ?? duplicate;
        if (stat.GetMedalRoundList is { } flags && detail.GetMedalRoundList is { } other &&
            !flags.SequenceEqual(other))
            throw new ArgumentException("Theater medal flags disagree.");
        return stat with
        {
            DifficultyId = Check(stat.DifficultyId, detail.DifficultyId),
            MaxRoundId = Check(stat.MaxRoundId, detail.MaxRoundId),
            Heraldry = Check(stat.Heraldry, detail.Heraldry),
            TarotFinishedCnt = Check(stat.TarotFinishedCnt, detail.TarotFinishedCnt),
            GetMedalRoundList = stat.GetMedalRoundList ?? detail.GetMedalRoundList,
        };
    }

    private static int[]? ReadMedals(Stat? stat, IReadOnlyList<Round?> rounds)
    {
        if (stat?.GetMedalRoundList is not { } values) return null;
        // The vector includes Tarot challenges, while medal_num and the saved
        // act numbers count only ordinary rounds. Keep the Tarot flag on its stage.
        if (values.Length != rounds.Count)
            throw new ArgumentException("Theater medal flags do not cover the performance.");
        var medals = new List<int>();
        for (int index = 0; index < values.Length; index++)
        {
            Round round = rounds[index]!;
            if (values[index] is not (0 or 1) || round.IsGetMedal != (values[index] == 1))
                throw new ArgumentException("Theater round and medal flag disagree.");
            if (round.IsTarot != true && values[index] == 1) medals.Add(round.RoundId!.Value);
        }
        return medals.ToArray();
    }

    private static TheaterAvatarStatistic? ReadAvatarStatistic(AvatarStatistic? value)
    {
        if (value is null) return null;
        if (value.AvatarId is null or 0)
        {
            if (ReadValue(value.Value) is not (null or "0") || value.Rarity is not (null or 0) ||
                !string.IsNullOrEmpty(value.AvatarIcon))
                throw new ArgumentException("A Theater metric has no participant identity.");
            return null;
        }
        if (value.AvatarId < 0) throw new ArgumentException("A Theater statistic avatar is invalid.");
        return new TheaterAvatarStatistic(
            new ChallengeParticipant(value.AvatarId.Value.ToString(CultureInfo.InvariantCulture),
                null, value.AvatarIcon, null, value.Rarity), ReadValue(value.Value));
    }

    private static string? ReadTotalCoins(AvatarStatistic? value)
    {
        // The provider reuses the avatar metric shape for this team-wide total.
        // Reject an attributed value rather than silently dropping the participant.
        if (value is null) return null;
        if (value.AvatarId is not (null or 0) || value.Rarity is not (null or 0) ||
            !string.IsNullOrEmpty(value.AvatarIcon))
            throw new ArgumentException("A Theater coin total cannot identify a participant.");
        return ReadValue(value.Value);
    }

    private static string? ReadValue(JsonElement value)
    {
        string? text = value.ValueKind switch
        {
            JsonValueKind.Undefined or JsonValueKind.Null => null,
            JsonValueKind.String => value.GetString()?.Trim(),
            JsonValueKind.Number => value.GetRawText(),
            _ => throw new ArgumentException("A Theater statistic value is invalid."),
        };
        if (text is null) return null;
        if (text.Length == 0) return "0";
        return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number)
            ? number.ToString("G29", CultureInfo.InvariantCulture) : text;
    }

    private static string DescribeBuff(string name, string? description) =>
        string.IsNullOrWhiteSpace(description)
            ? name
            : $"{name}：{description.Replace("\\n", "\n", StringComparison.Ordinal).Trim()}";

    internal static SpiralAbyssCollectionStatus MapBusinessCode(int retcode) =>
        retcode switch
        {
            -100 or 1004 or 10001 => SpiralAbyssCollectionStatus.AuthenticationRequired,
            1034 => SpiralAbyssCollectionStatus.VerificationRequired,
            -110 or 10101 => SpiralAbyssCollectionStatus.RateLimited,
            5003 or 10102 => SpiralAbyssCollectionStatus.AccessDenied,
            _ => SpiralAbyssCollectionStatus.SourceRejected,
        };

    private static DateTimeOffset? ReadUnixTime(long? seconds) =>
        seconds is > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds.Value) : null;

    private sealed record Envelope(int? Retcode, JsonElement Data, string? Message);

    // Links drive navigation and card state belongs to the account-wide
    // collection. Neither is evidence about an individual performance.
    private sealed record Root(Entry?[]? Data, bool? IsUnlock, NavigationLinks? Links, TarotState? TarotCardState);
    private sealed record NavigationLinks(string? LineupLink, string? LineupLinkPc, string? StrategyLink,
        string? LineupPublishLink, string? LineupPublishLinkPc);
    private sealed record TarotState(int? TotalNum, int? CurrNum, TarotCard?[]? List);
    private sealed record TarotCard(string? Icon, string? Name, bool? IsUnlock, int? UnlockNum);

    private sealed record Entry(
        Schedule? Schedule,
        Stat? Stat,
        Detail? Detail,
        bool? HasData, bool? HasDetailData);

    private sealed record Schedule(int? ScheduleId, long? StartTime, long? EndTime, int? ScheduleType,
        ChallengeWallClock? StartDateTime, ChallengeWallClock? EndDateTime);

    private sealed record Stat(int? DifficultyId, int? MedalNum, int? MaxRoundId, int? Heraldry,
        int? CoinNum, int? AvatarBonusNum, int? RentCnt, int? TarotFinishedCnt, int[]? GetMedalRoundList);

    private sealed record Detail(Round?[]? RoundsData, Avatar?[]? BackupAvatars, FightStatistics? FightStatisic,
        Stat? DetailStat, string? LineupLink);
    private sealed record FightStatistics(AvatarStatistic? MaxDefeatAvatar, AvatarStatistic? MaxDamageAvatar,
        AvatarStatistic? MaxTakeDamageAvatar, AvatarStatistic? TotalCoinConsumed,
        AvatarStatistic?[]? ShortestAvatarList, int? TotalUseTime, bool? IsShowBattleStats);
    private sealed record AvatarStatistic(long? AvatarId, string? AvatarIcon, JsonElement Value, int? Rarity);

    private sealed record Round(
        int? RoundId,
        bool? IsGetMedal,
        long? FinishTime,
        ChallengeWallClock? FinishDateTime,
        Avatar?[]? Avatars,
        Buff?[]? Buffs,
        Buff?[]? ChoiceCards,
        Enemy?[]? Enemies,
        SplendourGroup? SplendourBuff,
        bool? IsTarot,
        int? TarotSerialNo);

    private sealed record Avatar(
        int? AvatarId,
        string? Name,
        string? Element,
        string? Image,
        int? Level,
        int? Rarity,
        int? AvatarType);

    private sealed record Buff(string? Name, [property: JsonPropertyName("desc")] string? Description,
        long? Id, string? Icon, bool? IsEnhanced);

    private sealed record SplendourGroup(SplendourSummary? Summary, SplendourEntry?[]? Buffs);
    private sealed record SplendourEntry(string? Name, int? Level, SplendourEffect?[]? LevelEffect, string? Icon);
    private sealed record SplendourSummary([property: JsonPropertyName("desc")] string? Description, int? TotalLevel);
    private sealed record SplendourEffect(string? Name, string? Icon,
        [property: JsonPropertyName("desc")] string? Description, Dictionary<long, Reference?>? Links);
    private sealed record Reference(long? Id, string? Name, [property: JsonPropertyName("desc")] string? Description);

    private sealed record Enemy(string? Name, string? Icon, int? Level);
}
