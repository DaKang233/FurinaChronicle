// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

namespace FurinaChronicle.Infrastructure.Metadata;

internal static class EmbeddedMetadata
{
    internal const string Achievements = "achievement-catalog.json";
    internal const string BagCatalog = "genshin-bag.v1.zip";
    internal const string BagIcons = "genshin-bag-icons.v1.zip";
    internal const string DisplayNames = "genshin-display-names.v1.json";
    internal const string GachaEvents = "genshin-gacha-events.v1.json";
    internal const string GachaItems = "genshin-gacha-items.json";
    internal const string GachaLocalizations = "genshin-localizations.json";
    internal const string OdeEvents = "genshin-ode-events.v1.json";
    internal const string OdeItems = "genshin-ode-items.v1.json";

    internal static Stream Open(string fileName) =>
        typeof(EmbeddedMetadata).Assembly.GetManifestResourceStream($"FurinaChronicle.Metadata.{fileName}")
        ?? throw new InvalidDataException($"Missing embedded metadata resource '{fileName}'.");
}
