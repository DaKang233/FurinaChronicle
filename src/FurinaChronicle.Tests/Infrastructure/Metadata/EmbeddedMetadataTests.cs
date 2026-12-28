// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Infrastructure.Metadata;

namespace FurinaChronicle.Tests.Infrastructure.Metadata;

public sealed class EmbeddedMetadataTests
{
    [Fact]
    public void ManifestMatchesAllOfflineReaders()
    {
        string[] files =
        [
            EmbeddedMetadata.Achievements,
            EmbeddedMetadata.BagCatalog,
            EmbeddedMetadata.BagIcons,
            EmbeddedMetadata.DisplayNames,
            EmbeddedMetadata.GachaEvents,
            EmbeddedMetadata.GachaItems,
            EmbeddedMetadata.GachaLocalizations,
            EmbeddedMetadata.OdeEvents,
            EmbeddedMetadata.OdeItems,
        ];
        const string prefix = "FurinaChronicle.Metadata.";
        var resources = typeof(EmbeddedMetadata).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal));

        Assert.Equal(files.Select(file => prefix + file).Order(StringComparer.Ordinal),
            resources.Order(StringComparer.Ordinal));
        foreach (string file in files)
        {
            using Stream stream = EmbeddedMetadata.Open(file);
            Assert.True(stream.Length > 0, file);
        }
    }

    [Theory]
    [InlineData("gacha-events.v1.json")]
    [InlineData("GENSHIN-LOCALIZATIONS.json")]
    [InlineData("genshin-ode-events.v2.json")]
    public void OpenRejectsSuffixesWrongCaseAndUnknownVersions(string file)
    {
        var exception = Assert.Throws<InvalidDataException>(() => EmbeddedMetadata.Open(file));
        Assert.Contains(file, exception.Message);
    }
}
