// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Services.Gacha.Portable;

namespace FurinaChronicle.Infrastructure.Gacha.Portable;

internal static class GachaPortableMigration
{
    // v1 only contains hk4e. Resolve its two-part key as Prayer while reading
    // either codec, without rewriting the original entries or their hashes.
    public static string RecordKey(
        GachaPortableAccountManifestDto account,
        GachaPortableSupplementDto supplement)
    {
        if (supplement.AccountReference != account.AccountReference ||
            supplement.ExternalRecordId is not { Length: > 0 and <= 19 } rawId ||
            !GachaSystems.IsNumber(rawId))
        {
            throw GachaPortableRules.Error(GachaPortableErrorCode.InvalidReference,
                "Invalid supplement reference.", account.SupplementPath, supplement.ExternalRecordId);
        }

        GachaSystem system = (account.LegacyPrayerOnly, supplement.System) switch
        {
            (true, null) or (_, GachaPortableRules.PrayerSection) => GachaSystem.Prayer,
            (false, GachaPortableRules.OdeSection) => GachaSystem.Ode,
            (_, null) => throw GachaPortableRules.Error(GachaPortableErrorCode.MissingRequiredField,
                "A supplement is missing its system.", account.SupplementPath, rawId),
            _ => throw GachaPortableRules.Error(GachaPortableErrorCode.UnsupportedEnum,
                "Unsupported supplement system for this package version.", account.SupplementPath, rawId)
        };
        return GachaSystems.RecordId(system, rawId);
    }
}
