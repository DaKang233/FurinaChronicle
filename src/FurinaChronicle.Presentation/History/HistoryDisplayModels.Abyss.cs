// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Challenges;
using FurinaChronicle.Core.Metadata;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Services.Abstractions;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.History;

public sealed partial record ChallengeObservationCard
{
    private static async Task<ChallengeDetailSection> BuildAbyssFloorAsync(
        SpiralAbyssFloorResult floor, AbyssFloorMetadata? layout, IReadOnlyList<string> effects,
        IDomainMetadataService metadata, Dictionary<string, DomainItemMetadata?> names,
        CancellationToken cancellationToken)
    {
        int battleCount = SpiralAbyssCoverage.RequiredBattles(floor.Floor);
        if (floor.Details?.LeyLineDisorder is { Count: > 0 } savedEffects) effects = savedEffects;
        var upper = floor.Details?.LeyLineDisorderUpper is { Count: > 0 } savedUpper
            ? savedUpper : layout?.UpperEffects ?? [];
        var lower = floor.Details?.LeyLineDisorderLower is { Count: > 0 } savedLower
            ? savedLower : layout?.LowerEffects ?? [];
        if (battleCount == 1)
        {
            effects = effects.Concat(upper).ToArray();
            upper = lower = [];
        }
        var lines = effects.Select(HoYoDescriptionText.Plain).ToList();
        if (layout is null) lines.Add(AppLanguage.Text("Enemy configuration for this floor is unavailable for this season."));
        else
        {
            lines.Add(AppLanguage.Text("Season configuration only. Enemies, disorders, and devices do not show battles fought or enemies defeated."));
        }
        lines.AddRange(upper.Select(effect => AppLanguage.Text("First-half disorder: ") + HoYoDescriptionText.Plain(effect)));
        lines.AddRange(lower.Select(effect => AppLanguage.Text("Second-half disorder: ") + HoYoDescriptionText.Plain(effect)));
        var rounds = new List<ChallengeCombatDetail>();
        var chamberDetails = new List<AbyssChamberDetail>();
        int[] chambers = floor.Chambers.Select(chamber => chamber.Chamber)
            .Concat(layout?.Chambers.Select(chamber => chamber.Chamber) ?? [])
            .Distinct().Order().ToArray();
        foreach (int index in chambers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SpiralAbyssChamberResult? chamber = floor.Chambers.FirstOrDefault(item => item.Chamber == index);
            AbyssChamberMetadata? chamberLayout = layout?.Chambers.FirstOrDefault(item => item.Chamber == index);
            string title = chamber is null ? AppLanguage.Format($"Chamber {index} · No battle record saved")
                : WithCompletion(AppLanguage.Format($"Chamber {index} · {chamber.Stars} stars"), chamber.CompletedAt);
            if (chamber?.Battles.Count is not > 0 && chamberLayout is null)
            {
                rounds.Add(new(title, [], []));
                chamberDetails.Add(new(title, [], []));
                continue;
            }
            var halfDetails = new List<ChallengeCombatDetail>[] { [], [] };
            for (int half = 1; half <= battleCount; half++)
            {
                SpiralAbyssBattleResult? battle = chamber?.Battles.FirstOrDefault(item => item.Half == half);
                AbyssHalfMetadata? halfLayout = half == 1 ? chamberLayout?.Upper : chamberLayout?.Lower;
                if (battle is null && halfLayout is null) continue;
                string halfName = battleCount == 1 ? AppLanguage.Text("Battle details") :
                    half == 1 ? AppLanguage.Text("First half") : AppLanguage.Text("Second half");
                var battleLines = new List<string>();
                var richBattleLines = new List<string>();
                if (half == 1) { battleLines.Add(title); richBattleLines.Add(title); }
                if (battle?.SettleDateTime is { } localTime && battle.CompletedAt.Kind == OccurrenceTimeKind.Unknown)
                {
                    battleLines.Add(AppLanguage.Format($"Result time (local) {localTime}"));
                    richBattleLines.Add(battleLines[^1]);
                }
                if (battle is null && battleCount > 1) { battleLines.Add(AppLanguage.Text("No battle record saved for this half.")); richBattleLines.Add(AppLanguage.Text("No battle record saved for this half.")); }
                if (halfLayout?.Gadget is { } gadget)
                {
                    richBattleLines.Add(AppLanguage.Text("Device (season configuration): ") + (gadget.Name ?? AppLanguage.Text("Unknown name")));
                    if (gadget.Description is { } rawDescription) richBattleLines.Add(rawDescription);
                    battleLines.Add(AppLanguage.Text("Device (season configuration): ") + HoYoDescriptionText.Plain(gadget.Name ?? AppLanguage.Text("Unknown name")));
                    if (gadget.Description is { } description) battleLines.Add(HoYoDescriptionText.Plain(description));
                }
                if (halfLayout is { Waves.Count: 0 } or { HasEnemyData: false })
                {
                    string message = battleCount == 1
                        ? AppLanguage.Text("Enemy configuration for this floor is unavailable for this season.")
                        : halfLayout.HasEnemyData
                            ? AppLanguage.Text("This season configuration does not list enemies for this half.")
                            : AppLanguage.Text("Enemy configuration unavailable for this half.");
                    battleLines.Add(message);
                    richBattleLines.Add(message);
                }
                IReadOnlyList<ChallengePortraitGroup> groups = battle is null ? []
                    : await BuildPortraitGroupsAsync(battle.Participants, battle.Enemies, metadata, names, cancellationToken);
                var halfBattle = new ChallengeCombatDetail(
                    battle is null ? AppLanguage.Format($"Chamber {index} · {halfName} (season configuration)")
                        : WithCompletion(AppLanguage.Format($"Chamber {index} · {halfName}"), battle.CompletedAt),
                    battleLines, groups) { RichLines = richBattleLines };
                rounds.Add(halfBattle);
                halfDetails[half - 1].Add(halfBattle);
                foreach (AbyssWaveMetadata wave in halfLayout?.Waves ?? [])
                {
                    var details = new List<string>();
                    var richDetails = new List<string>();
                    if (wave.Description is { } description) { details.Add(HoYoDescriptionText.Plain(description)); richDetails.Add(description); }
                    var portraits = new List<ChallengePortrait>();
                    foreach (AbyssMonsterMetadata monster in wave.Monsters)
                    {
                        string name = HoYoDescriptionText.Plain(monster.Name ?? AppLanguage.Format($"Enemy #{monster.DescribeId}"));
                        string label = DescribeCombatant(name, chamberLayout?.MonsterLevel) +
                            (monster.Count is long count ? $" ×{count}" : AppLanguage.Text(" · Unknown count"));
                        if (monster.AttackMonolith == true) { details.Add(name + AppLanguage.Text(" · Attacks the Ley Line Monolith")); richDetails.Add(name + AppLanguage.Text(" · Attacks the Ley Line Monolith")); }
                        foreach (ChallengeDescriptionMetadata affix in monster.Affixes)
                        {
                            richDetails.Add(name + AppLanguage.Text(" · Affix: ") + string.Join(" · ", new[] { affix.Name, affix.Description }.OfType<string>()));
                            details.Add(name + AppLanguage.Text(" · Affix: ") + string.Join(" · ",
                                new[] { affix.Name, affix.Description }.OfType<string>().Select(HoYoDescriptionText.Plain)));
                        }
                        portraits.Add(new(label, ReadArtworkUri(monster.IconUrl)));
                    }
                    var waveBattle = new ChallengeCombatDetail(AppLanguage.Format($"Chamber {index} · {halfName} · {WaveName(wave)} (season configuration)"),
                        details, [new(AppLanguage.Text("Enemies (season configuration)"), portraits)]) { RichLines = richDetails };
                    rounds.Add(waveBattle);
                    halfDetails[half - 1].Add(waveBattle);
                }
            }
            chamberDetails.Add(new(title, halfDetails[0], halfDetails[1]));
        }
        return new(AppLanguage.Format($"Floor {floor.Floor} · {floor.Stars} stars"), lines, rounds)
        {
            Kind = ChallengeSectionKind.AbyssFloor, Number = floor.Floor, Chambers = chamberDetails,
            IsSingleBattleFloor = battleCount == 1, UpperEffects = upper, LowerEffects = lower,
            RichLines = effects.Concat([layout is null ? AppLanguage.Text("Enemy configuration for this floor is unavailable for this season.") : AppLanguage.Text("Season configuration only. Enemies, disorders, and devices do not show battles fought or enemies defeated.")]).ToArray(),
        };
    }

    private static string WaveName(AbyssWaveMetadata wave)
    {
        if (wave.IsLegacy) return AppLanguage.Text("Enemies (legacy data, unknown wave)");
        int? type = wave.Type;
        if (type is 0 or 114514) return AppLanguage.Text("Independent spawn");
        if (type is >= 1 and <= 4) return AppLanguage.Format($"Wave {type}");
        if (type == 99) return AppLanguage.Text("Wave information unavailable");
        if (type == 999) return AppLanguage.Text("Reinforcement enemies");
        if (type == 1999) return AppLanguage.Text("Reinforcement wave 1");
        if (type == 99999) return AppLanguage.Text("Four Treasure Hoarders are active at once. Defeated enemies are replaced until all 12 have spawned.");
        if (type is >= 10 and <= 43 && type % 10 is >= 0 and <= 3)
        {
            char group = (char)('A' + type.Value / 10 - 1);
            return type % 10 == 0 ? AppLanguage.Format($"Group {group}") : AppLanguage.Format($"Group {group}, wave {type % 10}");
        }
        return type.HasValue ? AppLanguage.Format($"Other spawn rule (type {type})") : AppLanguage.Text("Unknown wave");
    }
}
