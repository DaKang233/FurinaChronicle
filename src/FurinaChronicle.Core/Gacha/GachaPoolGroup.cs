// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.Core.Gacha;

[AttributeUsage(AttributeTargets.Field)]
internal sealed class GachaPoolAttribute : Attribute
{
    // Constructor arguments are read by the compiler, never by runtime reflection.
    public GachaPoolAttribute(GachaSystem system, string queryType, params string[] aliases) { }
    public bool HasEventPeriods { get; set; }
}

public enum GachaPoolGroup
{
    [GachaPool(GachaSystem.Prayer, "301", "400", HasEventPeriods = true)]
    CharacterEvent,
    [GachaPool(GachaSystem.Prayer, "302", HasEventPeriods = true)]
    WeaponEvent,
    [GachaPool(GachaSystem.Prayer, "200", HasEventPeriods = false)]
    Standard,
    [GachaPool(GachaSystem.Prayer, "100", HasEventPeriods = false)]
    Novice,
    [GachaPool(GachaSystem.Prayer, "500", HasEventPeriods = true)]
    Chronicled,
    Unknown,
    [GachaPool(GachaSystem.Ode, "1000", HasEventPeriods = false)]
    StandardOde,
    [GachaPool(GachaSystem.Ode, "2000", "20011", "20012", "20021", "20022", HasEventPeriods = true)]
    EventOde
}

public sealed class GachaPoolDefinition
{
    internal GachaPoolDefinition(GachaSystem system, bool hasEventPeriods, params string[] types)
    {
        System = system;
        HasEventPeriods = hasEventPeriods;
        Types = Array.AsReadOnly(types);
    }

    public GachaSystem System { get; }
    public bool HasEventPeriods { get; }
    public string QueryType => Types[0];
    public IReadOnlyList<string> Types { get; }
}

public static partial class GachaPoolGroupResolver
{
    public static bool HasEventPeriods(GachaPoolGroup group, GachaGame game) =>
        Definition(group) is { HasEventPeriods: true } pool && pool.System.GetMetadataGame() == game;

    public static GachaPoolDefinition RequireDefinition(GachaPoolGroup group) =>
        Definition(group) ?? throw new ArgumentOutOfRangeException(nameof(group));

    public static GachaPoolGroup Resolve(GachaRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return Resolve(record.UigfGachaType, record.GachaType);
    }

    public static GachaPoolGroup Resolve(
        string? uigfGachaType,
        string? gachaType)
    {
        string? type = string.IsNullOrWhiteSpace(uigfGachaType)
            ? gachaType?.Trim()
            : uigfGachaType.Trim();

        return FromType(type);
    }

    public static string GetDisplayName(GachaPoolGroup group)
    {
        return group switch
        {
            GachaPoolGroup.CharacterEvent => "角色活动祈愿",
            GachaPoolGroup.WeaponEvent => "武器活动祈愿",
            GachaPoolGroup.Standard => "常驻祈愿",
            GachaPoolGroup.Novice => "新手祈愿",
            GachaPoolGroup.Chronicled => "集录祈愿",
            GachaPoolGroup.StandardOde => "常驻颂愿",
            GachaPoolGroup.EventOde => "活动颂愿",
            _ => "未知卡池"
        };
    }
}
