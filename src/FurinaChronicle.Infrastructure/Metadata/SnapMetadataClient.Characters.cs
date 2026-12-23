// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.RegularExpressions;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Metadata;

namespace FurinaChronicle.Infrastructure.Metadata;

public sealed partial class SnapMetadataClient
{
    private static readonly Regex SkillParameter = new(@"\{param([1-9]\d{0,2}):(F[0-3]P?|P|I)\}",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public async Task<CharacterMechanicsMetadata?> ResolveCharacterMechanicsAsync(
        string typeId, IReadOnlyList<CharacterTalent> observedTalents, CancellationToken cancellationToken)
    {
        if (!int.TryParse(typeId, NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id <= 0)
            return null;
        if (id is TravelerMaleId or TravelerFemaleId)
            return await ResolveTravelerMechanicsAsync(id, observedTalents, cancellationToken);

        var avatar = await ReadJsonAsync(
            $"Avatar/{id}.json", SnapJson.Default.MechanicsAvatar, cancellationToken);
        if (avatar?.SkillDepot is not { } depot || avatar.Id is int avatarId && avatarId != id)
            return await FallbackAsync();

        var levels = observedTalents.GroupBy(item => item.Id)
            .ToDictionary(group => group.Key, group => group.FirstOrDefault(item => item.Level is not null)?.Level);
        var combat = (depot.Skills ?? []).OfType<MechanicsSkill>().Concat(depot.EnergySkill is { } energy ? [energy] : []);
        var talents = combat.Select(item => (Skill: item, Id: item.Id, Type: (int?)CharacterTalent.CombatType))
            .Concat((depot.SpecialSkills ?? []).OfType<MechanicsSkill>().Select(item =>
                (Skill: item, Id: MatchId(item, inherent: false), Type: (int?)null)))
            .Concat((depot.Inherents ?? []).OfType<MechanicsSkill>().Select(item =>
                (Skill: item, Id: MatchId(item, inherent: true), Type: (int?)CharacterTalent.InherentType)));
        var skills = talents.Where(item => item.Id > 0).DistinctBy(item => item.Id).Select(item =>
            new CharacterTalent(item.Id, item.Type, null, NonEmpty(item.Skill.Name), IconUrl(item.Skill.Icon), null,
                NonEmpty(item.Skill.Description), ReadSkillValues(item.Skill.Proud, levels.GetValueOrDefault(item.Id)))).ToArray();
        var constellations = (depot.Talents ?? []).Select((item, index) =>
            item is { Id: > 0 }
                ? new CharacterConstellation(item.Id, index + 1, NonEmpty(item.Name), IconUrl(item.Icon), null, NonEmpty(item.Description))
                : null).OfType<CharacterConstellation>().ToArray();
        if (skills.Length == 0 && constellations.Length == 0)
            return await FallbackAsync();
        bool missingText = skills.Any(item => item.Name is null || item.Description is null) ||
            constellations.Any(item => item.Name is null || item.Description is null);
        return new(skills, constellations, options.Language)
        {
            Fallback = missingText && chinese is not null ? await FallbackAsync() : null,
        };

        static string? NonEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

        int MatchId(MechanicsSkill skill, bool inherent)
        {
            if (levels.ContainsKey(skill.Id) || skill.GroupId is not int groupId || groupId <= 0)
                return skill.Id;
            return inherent || levels.ContainsKey(groupId) ? groupId : skill.Id;
        }

        async Task<CharacterMechanicsMetadata?> FallbackAsync() => chinese is null ? null :
            await chinese.ResolveCharacterMechanicsAsync(typeId, observedTalents, cancellationToken);
    }

    private static IReadOnlyList<CharacterTalentValue>? ReadSkillValues(MechanicsProud? proud, int? level)
    {
        var values = level is null ? null : proud?.Parameters?.FirstOrDefault(item => item?.Level == level)?.Parameters;
        return ReadSkillValues(proud?.Descriptions, values);
    }

    private static IReadOnlyList<CharacterTalentValue>? ReadSkillValues(string[]? descriptions, decimal[]? values)
    {
        if (descriptions is null || values is null) return null;

        var output = new List<CharacterTalentValue>();
        foreach (var description in descriptions)
        {
            if (string.IsNullOrWhiteSpace(description)) continue;
            int split = description.IndexOf('|');
            if (split <= 0 || split == description.Length - 1) continue;
            string result = SkillParameter.Replace(description[(split + 1)..], match =>
            {
                int index = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) - 1;
                if (index >= values.Length) return match.Value;
                decimal value = values[index];
                string format = match.Groups[2].Value;
                if (format.EndsWith('P'))
                {
                    string digits = format.Length == 3 ? format[1..2] : "0";
                    return (value * 100).ToString("F" + digits, CultureInfo.InvariantCulture) + "%";
                }
                return value.ToString(format == "I" ? "F0" : format, CultureInfo.InvariantCulture);
            });
            if (!result.Contains("{param", StringComparison.Ordinal))
                output.Add(new(description[..split].TrimStart('#'), result.TrimStart('#')));
        }
        return output.Count == 0 ? null : output;
    }

    private sealed record MechanicsAvatar(int? Id, MechanicsDepot? SkillDepot);
    private sealed record MechanicsDepot(MechanicsSkill[]? Skills, MechanicsSkill? EnergySkill,
        MechanicsSkill[]? SpecialSkills, MechanicsSkill[]? Inherents, MechanicsSkill[]? Talents);
    private sealed record MechanicsSkill(int Id, string? Name, string? Icon, string? Description, MechanicsProud? Proud, int? GroupId);
    private sealed record MechanicsProud(string[]? Descriptions, MechanicsLevel[]? Parameters);
    private sealed record MechanicsLevel(int Level, decimal[]? Parameters);
}
