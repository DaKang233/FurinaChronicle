// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.Persistence;
using FurinaChronicle.Composition;
using FurinaChronicle.Infrastructure.Gacha.Exporting;
using FurinaChronicle.Infrastructure.Gacha.Importing;
using FurinaChronicle.Infrastructure.Gacha.Metadata;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Abstractions;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Remote;
using FurinaChronicle.Infrastructure.Gacha.Portable;
using FurinaChronicle.Infrastructure.Gacha.Refreshing;
using FurinaChronicle.Infrastructure.Gacha.Uigf.Compatibility;
using FurinaChronicle.Infrastructure.Gacha.Uigf.V4_2;
using FurinaChronicle.Infrastructure.Importing.Json;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Abstractions;
using FurinaChronicle.Services.Gacha.Analytics;
using FurinaChronicle.Services.Gacha.Exporting;
using FurinaChronicle.Services.Gacha.Importing;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.Gacha.Portable;
using FurinaChronicle.Services.Gacha.Refreshing;
using FurinaChronicle.Services.Gacha.Writing;

namespace FurinaChronicle.App.Composition;

internal static class GachaServiceCollectionExtensions
{
    public static IServiceCollection AddGachaFeature(
        this IServiceCollection services)
    {
        AddQueries(services);
        AddImportAndExport(services);
        AddPortable(services);
        AddMetadata(services);
        AddRefreshing(services);

        return services;
    }

    private static void AddQueries(IServiceCollection services)
    {
        services.AddTransient<GetGachaRecordPage>();
        services.AddTransient<GetRecentGachaRecords>();
        services.AddTransient<BuildGachaAnalytics>();
        services.AddTransient<ICommitGachaRecords, CommitGachaRecords>();
    }

    private static void AddImportAndExport(IServiceCollection services)
    {
        services.AddSingleton<IGachaRecordReader, JsonGachaRecordReader>();
        services.AddTransient<ImportGachaRecords>();
        services.AddTransient<ManageGachaHistory>();
        services.AddSingleton<UigfV42GachaReader>();
        services.AddSingleton<IGachaImportReader, UigfCompatibleGachaReader>();
        services.AddTransient(provider => new ImportUigfGachaRecords(
            provider.GetRequiredService<IGachaImportReader>(),
            new UigfImportItemMetadataProvider(provider.GetRequiredService<IGachaItemMetadataProvider>()),
            provider.GetRequiredService<IPlayerArchiveRepository>(),
            provider.GetRequiredService<IGameAccountRepository>(),
            provider.GetRequiredService<ICommitGachaRecords>()));
        services.AddSingleton<
            ITeyvatHelperUigfClient,
            TeyvatHelperUigfClient>();
        services.AddTransient<TeyvatHelperUigfImportSource>();

        services.AddSingleton<IUigfV42ExportWriter, UigfV42GachaWriter>();
        services.AddSingleton<IGachaTableExportWriter, GachaTableExportWriter>();
        services.AddSingleton<
            IGachaMarkdownExportWriter,
            GachaMarkdownExportWriter>();
        services.AddTransient<LoadGachaExportData>();
        services.AddTransient<ExportUigfV42GachaRecords>();
        services.AddTransient<ExportGachaTable>();
        services.AddTransient<ExportGachaMarkdown>();
    }

    private static void AddMetadata(IServiceCollection services)
    {
        services.AddSharedGachaMetadata();
        services.AddSingleton(sp => new GachaDisplayNames(
            sp.GetRequiredService<IGachaLocalizationSource>().LoadDisplayAsync));
        string metadataDatabasePath = Path.Combine(
            PlatformStoragePaths.AppDataDirectory,
            "genshin-metadata.db3");
        services.AddSingleton(new GachaMetadataOptions(metadataDatabasePath));
        services.AddSingleton<IGachaMetadataRemoteSource>(
            _ => new GenshinGachaMetadataSource());
        services.AddSingleton<SqliteGachaItemMetadataProvider>();
        services.AddSingleton<IGachaItemMetadataProvider>(
            provider => provider.GetRequiredService<SqliteGachaItemMetadataProvider>());
        services.AddSingleton<IGachaMetadataRefreshService>(
            provider => provider.GetRequiredService<SqliteGachaItemMetadataProvider>());
        services.AddSingleton(
            new YsHelperGachaEventCatalogOptions(
                Path.Combine(
                    PlatformStoragePaths.AppDataDirectory,
                    "metadata",
                    "yshelper-gacha-events.zh-Hans.json")));

        services.AddSingleton(
            new GachaItemIconCacheOptions(
                Path.Combine(PlatformStoragePaths.CacheDirectory, "gacha-item-icons")));
        services.AddSingleton<IGachaItemIconCache, FileGachaItemIconCache>();
        services.AddSingleton(
            new GachaBannerImageCacheOptions(
                Path.Combine(PlatformStoragePaths.CacheDirectory, "gacha-banner-images")));
        services.AddSingleton<IGachaBannerImageCache, FileGachaBannerImageCache>();
        services.AddTransient<PreloadGachaBannerImages>();
    }

    private static void AddPortable(IServiceCollection services)
    {
        var limits = new GachaPortableLimits();
        services.AddSingleton(limits);
        services.AddSingleton<IGachaPortableInputStager>(
            _ => new FileGachaPortableInputStager(
                Path.Combine(
                    PlatformStoragePaths.CacheDirectory,
                    "gacha-portable-staging"),
                limits));
        services.AddSingleton<
            IGachaPortablePackageWriter,
            GachaPortablePackageWriter>();
        services.AddSingleton<IGachaPortableIndexedPackageFactory>(
            _ => new GachaPortableIndexedPackageFactory(
                Path.Combine(
                    PlatformStoragePaths.CacheDirectory,
                    "gacha-portable-index"),
                limits));
        services.AddSingleton<
            IGachaPortableExportSnapshotFactory,
            SqliteGachaPortableExportSnapshotFactory>();
        services.AddSingleton<
            IGachaPortableExportFileService,
            GachaPortableExportFileService>();
        services.AddTransient<PlanGachaPortableImport>();
    }

    private static void AddRefreshing(IServiceCollection services)
    {
        services.AddSingleton<
            ISTokenGachaUrlProvider,
            MiHoYoSTokenGachaUrlProvider>();
        services.AddSingleton<
            IWindowsGachaCacheUrlProvider,
            WindowsGachaCacheUrlProvider>();
        services.AddSingleton<IGachaLogClient, MiHoYoGachaLogClient>();
        services.AddTransient<RefreshGachaRecords>();
    }
}
