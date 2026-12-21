// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.Core.Challenges;

public enum TheaterBuffKind { ChoiceCard = 1, Buff = 2, Splendour = 3 }

public sealed record TheaterBuffLink(long Id, string? Name, string? Description);

public sealed record TheaterBuffEffect(string? Name, string? IconUrl, string? Description,
    IReadOnlyList<TheaterBuffLink>? Links);

/// <summary>Source details within one round; neither name nor list position is a global fact identity.</summary>
public sealed record TheaterBuff
{
    public TheaterBuff(TheaterBuffKind kind, string name, long? sourceId = null,
        string? description = null, string? iconUrl = null, int? level = null,
        bool? isEnhanced = null, IReadOnlyList<string>? effects = null,
        IReadOnlyList<TheaterBuffEffect>? effectDetails = null)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (sourceId is < 0 || level is < 0) throw new ArgumentOutOfRangeException(nameof(sourceId));
        if (effects?.Any(effect => effect is null) == true)
            throw new ArgumentException("A buff effect cannot be null.", nameof(effects));
        Kind = kind;
        Name = name.Trim();
        SourceId = sourceId;
        Description = Clean(description);
        IconUrl = string.IsNullOrWhiteSpace(iconUrl) ? null : iconUrl.Trim();
        Level = level;
        IsEnhanced = isEnhanced;
        Effects = Array.AsReadOnly((effects ?? []).Select(effect => Clean(effect) ?? string.Empty).ToArray());
        if (effectDetails?.Any(effect => effect is null ||
            effect.Links?.Any(link => link is null || link.Id < 0) == true) == true)
            throw new ArgumentException("Theater effect or reference is invalid.", nameof(effectDetails));
        EffectDetails = effectDetails is { Count: > 0 }
            ? Array.AsReadOnly(effectDetails.Select(effect => effect with
                { Links = effect.Links is null ? null : Array.AsReadOnly(effect.Links.ToArray()) }).ToArray())
            : null;
    }
    public TheaterBuffKind Kind { get; }
    public string Name { get; }
    public long? SourceId { get; }
    public string? Description { get; }
    public string? IconUrl { get; }
    public int? Level { get; }
    public bool? IsEnhanced { get; }
    public IReadOnlyList<string> Effects { get; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TheaterBuffEffect>? EffectDetails { get; }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null :
        value.Replace("\\n", "\n", StringComparison.Ordinal).Trim();
}
