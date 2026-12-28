// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Infrastructure.Ai;
using FurinaChronicle.Infrastructure.Gacha.Metadata;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Abstractions;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Localization;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Persistence;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Infrastructure.HistoryDomains.Portable;
using FurinaChronicle.Infrastructure.Metadata;
using FurinaChronicle.Infrastructure.Passport;
using FurinaChronicle.Services.Inventory;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Infrastructure.TravelersDiary;
using FurinaChronicle.Presentation.Ai;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Services.Ai;
using FurinaChronicle.Services.Gacha.Abstractions;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.HistoryDomains;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Services.HistoryDomains.Portable;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Services.TravelersDiary;
using Microsoft.Extensions.DependencyInjection;

namespace FurinaChronicle.Composition;

// Compiled into each host. Register descriptors only, including during isolated WinUI startup.
internal static class SharedServiceCollectionExtensions
{
    internal static IServiceCollection AddSharedServices(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<EmbeddedGachaEventCatalog>();
        services.AddSingleton<ISettingsHistoryPort, ServiceSettingsHistoryPort>();
        AddArchiveServices(services);
        AddPassportServices(services);
        AddHistoryServices(services);
        AddAiServices(services);
        return services;
    }

    // The host chooses whether a remote catalog is enabled and provides paths and HTTP options.
    internal static IServiceCollection AddSharedGachaMetadata(this IServiceCollection services)
    {
        services.AddSingleton<GachaMetadataDatabase>();
        services.AddSingleton<IGachaLocalizationSource, EmbeddedGachaLocalizationSource>();
        services.AddSingleton<CachedGachaItemMetadataProvider>();
        services.AddSingleton<IGachaEventCatalog, YsHelperGachaEventCatalog>();
        return services;
    }

    private static void AddArchiveServices(IServiceCollection services)
    {
        // The host owns the concrete store and its database. All write ports must share it.
        services.AddSingleton<IGachaAtomicChangeStore>(ResolveStore);
        services.AddSingleton<IArchiveOperationHistoryStore>(ResolveStore);
        services.AddSingleton<IArchiveDomainHistoryStore>(ResolveStore);
        services.AddSingleton<IArchiveDomainPortableApplier>(ResolveStore);
        services.AddSingleton<IArchiveDomainPortableFileService, ArchiveDomainPortableFileService>();

        static SqliteGachaAtomicChangeStore ResolveStore(IServiceProvider provider) =>
            provider.GetRequiredService<SqliteGachaAtomicChangeStore>();
    }

    private static void AddPassportServices(IServiceCollection services)
    {
        services.AddSingleton<MiHoYoPassportClient>();
        services.AddSingleton<IDeviceFingerprintProvider, MiHoYoDeviceFingerprintClient>();
        services.AddSingleton<IMainlandPassportClient, MainlandPassportClient>();
        services.AddSingleton<IHoYoLabPassportClient, HoYoLabPassportClient>();
        services.AddSingleton<IMiHoYoAccountProfileClient, MiHoYoAccountProfileClient>();
        services.AddTransient<PassportAccountWriter>();
        services.AddTransient<PassportCredentialMaintenanceService>();
        services.AddTransient<MainlandPassportLoginService>();
        services.AddTransient<HoYoLabPassportLoginService>();
    }

    private static void AddHistoryServices(IServiceCollection services)
    {
        services.AddSingleton<ISpiralAbyssSource, HoYoGameRecordSpiralAbyssSource>();
        services.AddSingleton<IChallengeModeSource, HoYoGameRecordChallengeModeSource>();
        services.AddSingleton<ICharacterWeaponSource, HoYoGameRecordCharacterWeaponSource>();
        services.AddSingleton<CollectSpiralAbyss>();
        services.AddSingleton<CollectChallengeMode>();
        services.AddSingleton<CollectCharacterWeapon>();
        services.AddSingleton<ITravelersDiarySource, HoYoTravelersDiarySource>();
        services.AddSingleton<CollectTravelersDiary>();
        services.AddTransient<TravelersDiaryState>();
        services.AddSingleton<AchievementCatalog>(_ => EmbeddedAchievementCatalog.Instance);
        services.AddTransient<AchievementState>();
        services.AddSingleton<IBagCatalog, EmbeddedBagCatalog>();
        services.AddTransient<BagHistoryState>();
    }

    private static void AddAiServices(IServiceCollection services)
    {
        services.AddTransient<AiAttachmentReader>();
        services.AddTransient<AiSettingsState>();
        services.AddSingleton<IAiChatClient>(_ => new HttpAiChatClient());
        services.AddTransient<ReadAiEvidence>();
        services.AddTransient<IAiReadOnlyToolRunner, AiArchiveToolRunner>();
        services.AddTransient<AiAnalysisSession>();
        services.AddTransient<AiWorkspaceState>();
    }
}
