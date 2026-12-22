// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Records;

namespace FurinaChronicle.Infrastructure.ThirdParty;

public sealed partial class ThirdPartyImporter
{
    internal enum TheaterMatch { Different, Covered, Equivalent }

    // Only the import preview uses this directional comparison. Both complete observations
    // are already scoped to a single destination, mode and season. Never write the projection.
    internal static TheaterMatch CompareTheater(ChallengeObservation saved, ChallengeObservation source)
    {
        if (saved.Mode != ChallengeMode.ImaginariumTheater || source.Mode != saved.Mode ||
            saved.SeasonId != source.SeasonId || saved.Provenance.Origin != DataOrigin.StandardImport ||
            source.Provenance.Origin != DataOrigin.StandardImport)
            return TheaterMatch.Different;

        bool importingStarward = source.Provenance.Source?.Provider == "starward";
        var starward = importingStarward ? source : saved;
        var other = importingStarward ? saved : source;
        if (starward.Provenance.Source?.Provider != "starward" ||
            other.Provenance.Source?.Provider is not ("hutao" or "fufulauncher"))
            return TheaterMatch.Different;

        bool old = IsLegacyOrdinarySeason(saved) && IsLegacyOrdinarySeason(source);
        // Starward's persisted effect DTO lacks the Links dictionary. If a newer version
        // ever includes it, require a full comparison of all references on both sides.
        bool missing = Effects(starward).All(e => e.Links is null);
        bool hasReferences = missing && Effects(other).Any(e => e.Links is { Count: > 0 });
        if (hasReferences && !importingStarward) return TheaterMatch.Different;
        if (!old && !missing) return TheaterMatch.Different;

        var starwardStages = starward.Stages.Select(stage => ProjectRound(stage, old, omitLinks: false));
        var otherStages = other.Stages.Select(stage => ProjectRound(stage, old, omitLinks: missing));
        if (Digest(starward, starwardStages) != Digest(other, otherStages)) return TheaterMatch.Different;
        return hasReferences ? TheaterMatch.Covered : TheaterMatch.Equivalent;
    }

    private static bool IsLegacyOrdinarySeason(ChallengeObservation item) =>
        long.TryParse(item.SeasonId, NumberStyles.None, CultureInfo.InvariantCulture, out var season) &&
        ThirdPartyTheaterCompatibility.IsBeforeLunarMode(season, item.PeriodStart?.ToUnixTimeSeconds() ?? 0,
            item.PeriodEnd?.ToUnixTimeSeconds() ?? 0) &&
        item.TheaterStatistics?.TarotFinishedCount == 0 &&
        item.Stages.All(stage => stage.TheaterRound is { IsTarot: null, TarotSerialNumber: null }
            or { IsTarot: false, TarotSerialNumber: 0 });

    private static IEnumerable<TheaterBuffEffect> Effects(ChallengeObservation item) =>
        item.Stages.SelectMany(stage => stage.TheaterRound?.BuffDetails ?? [])
            .SelectMany(buff => buff.EffectDetails ?? []);

    private static ChallengeStageResult ProjectRound(ChallengeStageResult stage, bool old, bool omitLinks)
    {
        if (stage.TheaterRound is not { } round || (!old && !omitLinks)) return stage;
        var buffs = round.BuffDetails;
        if (omitLinks && buffs is not null)
        {
            buffs = buffs.Select(buff => buff.EffectDetails is null ? buff :
                new TheaterBuff(buff.Kind, buff.Name, buff.SourceId, buff.Description, buff.IconUrl, buff.Level,
                    buff.IsEnhanced, buff.Effects, buff.EffectDetails.Select(e => e with { Links = null }).ToArray()))
                .ToArray();
        }
        var projected = new TheaterRoundDetails(old ? false : round.IsTarot, old ? 0 : round.TarotSerialNumber,
            buffs, round.BuffSummary, round.SplendourTotalLevel);
        return new ChallengeStageResult(stage.StageId, stage.Score, stage.CompletedAt, stage.Participants,
            stage.Buffs, stage.Enemies, projected, stage.StygianDetails);
    }

    // These are user-facing examples of differing facts, never rules for resolving a conflict.
    internal static string ExplainDifference(ChallengeObservation saved, ChallengeObservation source)
    {
        var reasons = new List<string>();
        static string Value(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "未知";
        void Compare(string name, int? before, int? after)
        {
            if (before != after) reasons.Add($"{name} {Value(before)} → {Value(after)}");
        }

        static int Enemies(ChallengeObservation item) =>
            item.SpiralAbyssFloors.SelectMany(f => f.Chambers).SelectMany(c => c.Battles).Sum(b => b.Enemies.Count)
            + item.Stages.Sum(s => s.Enemies.Count);
        if (saved.Mode == ChallengeMode.SpiralAbyss)
        {
            var a = saved.SpiralAbyssStatistics!;
            var b = source.SpiralAbyssStatistics!;
            Compare("星数", a.TotalStars, b.TotalStars);
            if (!a.RevealRank.SequenceEqual(b.RevealRank)) reasons.Add("出战榜不同");
            if (!a.NormalSkillRank.SequenceEqual(b.NormalSkillRank)) reasons.Add("元素战技榜不同");
        }
        else if (saved.Mode == ChallengeMode.ImaginariumTheater)
        {
            Compare("助演次数", saved.TheaterStatistics?.RentCount, source.TheaterStatistics?.RentCount);
            Compare("奖章", saved.MedalCount, source.MedalCount);
            Compare("用时（秒）", saved.TheaterStatistics?.TotalUseTime, source.TheaterStatistics?.TotalUseTime);
            if (Enemies(saved) == Enemies(source) &&
                !saved.Stages.SelectMany(s => s.Enemies).SequenceEqual(source.Stages.SelectMany(s => s.Enemies)))
                reasons.Add("敌人明细不同");
            if (Effects(saved).All(e => e.Links is null) && Effects(source).Any(e => e.Links is { Count: > 0 }))
                reasons.Add("来源另有祝福说明链接");
        }
        else
        {
            Compare("单人用时（秒）", saved.StygianStatistics?.SinglePlayer?.Seconds, source.StygianStatistics?.SinglePlayer?.Seconds);
            Compare("联机用时（秒）", saved.StygianStatistics?.Multiplayer?.Seconds, source.StygianStatistics?.Multiplayer?.Seconds);
            if (!saved.Stages.SelectMany(s => s.Participants).SequenceEqual(source.Stages.SelectMany(s => s.Participants)))
                reasons.Add("单人阵容或角色信息不同");
        }
        Compare("敌人明细条数", Enemies(saved), Enemies(source));
        return reasons.Count > 0 ? string.Join("，", reasons) : "期次信息或战绩明细不同";
    }
}
