// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.Core.Gacha;

public enum GachaSystem { Prayer, Ode }

public static class GachaSystems
{
    private const string OdePrefix = "ugc:";

    // Ode and Prayer share a role, but item IDs and artwork belong to separate catalogs.
    public static GachaGame GetMetadataGame(this GachaSystem system) => system switch
    {
        GachaSystem.Prayer => GachaGame.GenshinImpact,
        GachaSystem.Ode => GachaGame.GenshinBeyond,
        _ => throw new ArgumentOutOfRangeException(nameof(system))
    };

    // Preserve the legacy fallback for unrecognized Prayer records.
    public static GachaSystem SystemFor(string? type) =>
        GachaPoolGroupResolver.Definition(GachaPoolGroupResolver.FromType(type))?.System ?? GachaSystem.Prayer;

    public static string NormalizeType(string type) =>
        GachaPoolGroupResolver.Definition(GachaPoolGroupResolver.FromType(type))?.QueryType ?? type;

    public static string RecordId(GachaSystem system, string rawId)
    {
        if (system == GachaSystem.Prayer) return rawId;
        if (system != GachaSystem.Ode || !IsNumber(rawId))
            throw new ArgumentException("Expected a decimal Ode record ID.", nameof(rawId));
        return OdePrefix + rawId;
    }

    public static bool IsOdeId(string id) => id.StartsWith(OdePrefix, StringComparison.Ordinal);

    public static string SourceId(string id) => IsOdeId(id) ? id[OdePrefix.Length..] : id;

    public static bool IsNumber(string? value) => !string.IsNullOrEmpty(value) && value.All(char.IsAsciiDigit);

    public static bool ValidRank(string? type, int? rank) =>
        GachaPoolGroupResolver.FromType(type) == GachaPoolGroup.StandardOde
        ? rank is >= 2 and <= 4
        : rank is >= 3 and <= 5 || rank is null && SystemFor(type) == GachaSystem.Prayer;

    public static void Validate(GachaRecord record)
    {
        if (record.System == GachaSystem.Prayer)
        {
            if (IsOdeId(record.ExternalRecordId) || record.ScheduleId is not null || record.IsUp is not null ||
                SystemFor(record.UigfGachaType) == GachaSystem.Ode)
                throw new ArgumentException("Incompatible Gacha system or record ID.");
            return;
        }
        if (!IsOdeId(record.ExternalRecordId) || !IsNumber(record.SourceRecordId) ||
            !IsNumber(record.ScheduleId) || !IsNumber(record.ItemId) || record.Count != 1 ||
            !ValidRank(record.GachaType, record.RankType) || record.IsUp is not (null or 0 or 1) ||
            record.UigfGachaType != NormalizeType(record.GachaType!))
            throw new ArgumentException("Invalid Ode record identity, schedule, pool or rank.");
    }
}
