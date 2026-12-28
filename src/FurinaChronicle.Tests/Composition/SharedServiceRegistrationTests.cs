// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Composition;
using FurinaChronicle.Core.Gacha;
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
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Infrastructure.TravelersDiary;
using FurinaChronicle.Presentation.Ai;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Services.Ai;
using FurinaChronicle.Services.Gacha.Abstractions;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.HistoryDomains;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Services.HistoryDomains.Portable;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Services.Inventory;
using FurinaChronicle.Services.TravelersDiary;
using FurinaChronicle.Tests.Infrastructure.Persistence.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace FurinaChronicle.Tests.Composition;

public sealed class SharedServiceRegistrationTests
{
    private static readonly Type[] StoreAliases =
    [
        typeof(IGachaAtomicChangeStore),
        typeof(IArchiveOperationHistoryStore),
        typeof(IArchiveDomainHistoryStore),
        typeof(IArchiveDomainPortableApplier)
    ];

    [Fact]
    public void SharedBindingsPreserveServiceTypesLifetimesAndLazyFactories()
    {
        var services = new ServiceCollection();
        services.AddSharedServices();
        AssertUnique(services, 37);

        // Database ownership and the choice of credential store belong to the host.
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(SqliteGachaAtomicChangeStore) ||
            descriptor.ServiceType == typeof(FurinaDatabase) || descriptor.ServiceType == typeof(IPassportAccountStore));
        foreach (Type alias in StoreAliases) AssertFactory(services, alias);
        AssertFactory(services, typeof(AchievementCatalog));
        AssertFactory(services, typeof(IAiChatClient));
        var clock = Assert.Single(services, d => d.ImplementationInstance is not null);
        Assert.Equal(typeof(TimeProvider), clock.ServiceType);
        Assert.Equal(ServiceLifetime.Singleton, clock.Lifetime);
        Assert.Same(TimeProvider.System, clock.ImplementationInstance);

        AssertBindings(services, ServiceLifetime.Singleton,
            (typeof(IBagCatalog), typeof(EmbeddedBagCatalog)),
            (typeof(IArchiveDomainPortableFileService), typeof(ArchiveDomainPortableFileService)),
            (typeof(ISettingsHistoryPort), typeof(ServiceSettingsHistoryPort)),
            (typeof(EmbeddedGachaEventCatalog), typeof(EmbeddedGachaEventCatalog)),
            (typeof(MiHoYoPassportClient), typeof(MiHoYoPassportClient)),
            (typeof(IDeviceFingerprintProvider), typeof(MiHoYoDeviceFingerprintClient)),
            (typeof(IMainlandPassportClient), typeof(MainlandPassportClient)),
            (typeof(IHoYoLabPassportClient), typeof(HoYoLabPassportClient)),
            (typeof(IMiHoYoAccountProfileClient), typeof(MiHoYoAccountProfileClient)),
            (typeof(ISpiralAbyssSource), typeof(HoYoGameRecordSpiralAbyssSource)),
            (typeof(IChallengeModeSource), typeof(HoYoGameRecordChallengeModeSource)),
            (typeof(ICharacterWeaponSource), typeof(HoYoGameRecordCharacterWeaponSource)),
            (typeof(ITravelersDiarySource), typeof(HoYoTravelersDiarySource)),
            (typeof(CollectSpiralAbyss), typeof(CollectSpiralAbyss)),
            (typeof(CollectChallengeMode), typeof(CollectChallengeMode)),
            (typeof(CollectCharacterWeapon), typeof(CollectCharacterWeapon)),
            (typeof(CollectTravelersDiary), typeof(CollectTravelersDiary)));
        AssertBindings(services, ServiceLifetime.Transient,
            (typeof(PassportAccountWriter), typeof(PassportAccountWriter)),
            (typeof(PassportCredentialMaintenanceService), typeof(PassportCredentialMaintenanceService)),
            (typeof(MainlandPassportLoginService), typeof(MainlandPassportLoginService)),
            (typeof(HoYoLabPassportLoginService), typeof(HoYoLabPassportLoginService)),
            (typeof(TravelersDiaryState), typeof(TravelersDiaryState)),
            (typeof(AchievementState), typeof(AchievementState)),
            (typeof(BagHistoryState), typeof(BagHistoryState)),
            (typeof(AiAttachmentReader), typeof(AiAttachmentReader)),
            (typeof(AiSettingsState), typeof(AiSettingsState)),
            (typeof(IAiReadOnlyToolRunner), typeof(AiArchiveToolRunner)),
            (typeof(AiAnalysisSession), typeof(AiAnalysisSession)),
            (typeof(ReadAiEvidence), typeof(ReadAiEvidence)),
            (typeof(AiWorkspaceState), typeof(AiWorkspaceState)));
    }

    [Fact]
    public void OnlineMetadataAddsOnlyItsFourSingletons()
    {
        var services = new ServiceCollection();
        services.AddSharedServices();
        services.AddSharedGachaMetadata();
        AssertUnique(services, 41);
        AssertBindings(services, ServiceLifetime.Singleton,
            (typeof(GachaMetadataDatabase), typeof(GachaMetadataDatabase)),
            (typeof(IGachaLocalizationSource), typeof(EmbeddedGachaLocalizationSource)),
            (typeof(CachedGachaItemMetadataProvider), typeof(CachedGachaItemMetadataProvider)),
            (typeof(IGachaEventCatalog), typeof(YsHelperGachaEventCatalog)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StoreAliasesResolveTheSameHostInstanceOnlyWhenRequested(bool hostRegisteredFirst)
    {
        await using var db = SqliteRepositoryTestContext.Create();
        var services = new ServiceCollection();
        int calls = 0;
        void RegisterHostStore() => services.AddSingleton(_ =>
        {
            calls++;
            return db.AtomicGacha;
        });

        if (hostRegisteredFirst) RegisterHostStore();
        services.AddSharedServices();
        if (!hostRegisteredFirst) RegisterHostStore();
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        Assert.Equal(0, calls);
        Assert.Same(EmbeddedAchievementCatalog.Instance, provider.GetRequiredService<AchievementCatalog>());
        var client = Assert.IsType<HttpAiChatClient>(provider.GetRequiredService<IAiChatClient>());
        Assert.Same(client, provider.GetRequiredService<IAiChatClient>());
        Assert.Equal(0, calls);
        foreach (Type alias in StoreAliases)
            Assert.Same(db.AtomicGacha, provider.GetRequiredService(alias));
        Assert.Same(db.AtomicGacha, provider.GetRequiredService<SqliteGachaAtomicChangeStore>());
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task IsolatedWindowsCanUseTheEmbeddedCatalogWithoutProductionMetadataOrDatabase()
    {
        var services = new ServiceCollection();
        services.AddSharedServices();
        // Mirrors the Windows synthetic branch. A duplicate online binding would
        // otherwise be hidden by last-registration-wins resolution.
        services.AddSingleton<IGachaEventCatalog>(sp => sp.GetRequiredService<EmbeddedGachaEventCatalog>());
        services.AddSingleton<IDomainMetadataService, EmbeddedDisplayNames>();
        AssertUnique(services, 39);
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        Assert.Null(provider.GetService<GachaMetadataDatabase>());
        Assert.Null(provider.GetService<IGachaLocalizationSource>());
        Assert.Null(provider.GetService<CachedGachaItemMetadataProvider>());
        Assert.Null(provider.GetService<IGachaMetadataRemoteSource>());
        Assert.Null(provider.GetService<IGachaItemMetadataProvider>());
        Assert.IsType<EmbeddedDisplayNames>(provider.GetRequiredService<IDomainMetadataService>());
        var catalog = Assert.Single(provider.GetServices<IGachaEventCatalog>());
        Assert.Same(provider.GetRequiredService<EmbeddedGachaEventCatalog>(), catalog);
        Assert.NotEmpty(await catalog.GetAllAsync(GachaGame.GenshinImpact));
        Assert.NotEmpty(await catalog.GetAllAsync(GachaGame.GenshinBeyond));
    }

    private static void AssertUnique(IServiceCollection services, int count)
    {
        Assert.Equal(count, services.Count);
        Assert.All(services.GroupBy(d => d.ServiceType), group => Assert.Single(group));
    }

    private static void AssertFactory(IServiceCollection services, Type service)
    {
        var descriptor = Assert.Single(services, d => d.ServiceType == service);
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
        Assert.NotNull(descriptor.ImplementationFactory);
    }

    private static void AssertBindings(IServiceCollection services, ServiceLifetime lifetime,
        params (Type Service, Type Implementation)[] bindings)
    {
        foreach (var binding in bindings)
        {
            var descriptor = Assert.Single(services, d => d.ServiceType == binding.Service);
            Assert.Equal(lifetime, descriptor.Lifetime);
            Assert.Equal(binding.Implementation, descriptor.ImplementationType);
        }
    }
}
