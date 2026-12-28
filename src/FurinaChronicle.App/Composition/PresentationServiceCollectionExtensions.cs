// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.Diagnostics;
using FurinaChronicle.App.Startup;
using FurinaChronicle.App.UI.Gacha;
using FurinaChronicle.App.UI.Pages;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Infrastructure.Inventory;
using FurinaChronicle.Infrastructure.Gacha.Metadata;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Infrastructure.Metadata;
using FurinaChronicle.Infrastructure.TravelersDiary;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Services.Inventory;
using FurinaChronicle.Services.TravelersDiary;

namespace FurinaChronicle.App.Composition;

internal static class PresentationServiceCollectionExtensions
{
    public static IServiceCollection AddPresentation(
        this IServiceCollection services)
    {
        services.AddSingleton(_ =>
            ApplicationVersionInfo.FromAssembly(typeof(MauiProgram).Assembly));

        services.AddTransient<GachaPageViewModel>();
        services.AddTransient<GachaAnalysisViewModel>();
        services.AddTransient<ArchiveHistoryPageViewModel>();
        services.AddTransient<ChroniclePageViewModel>();
        services.AddSingleton<ArchivePageViewModel>();
        services.AddSingleton<ArchiveTransferPageViewModel>();
        services.AddSingleton<UserPageViewModel>();
        services.AddSingleton<StartupPageViewModel>();
        services.AddSingleton<OverviewPageViewModel>();
#if PHASE8B_VALIDATION
        services.AddSingleton<Phase8BValidationPageViewModel>();
#endif

        // UI-4/UI-5 Android destinations and the shared settings state (UI-4 §12.4).
        services.AddSingleton<OverviewPage>();
        services.AddSingleton<DataHubPage>();
        services.AddSingleton<MauiSettingsAppearanceStore>();
        services.AddSingleton<IDeveloperModeSettings, MauiDeveloperModeSettings>();
        services.AddSingleton<ISettingsAppearanceStore>(
            provider => provider.GetRequiredService<MauiSettingsAppearanceStore>());
        services.AddSingleton<ISettingsStoragePort, MauiSettingsStoragePort>();
        services.AddSingleton<ISettingsApplicationPort, MauiSettingsApplicationPort>();
        services.AddSingleton<SettingsState>();

        services.AddTransient<GachaPage>();
        services.AddTransient<ArchiveHistoryPage>();
        services.AddSingleton<HomePage>();
        services.AddTransient<ChroniclePage>();
        services.AddTransient<ChallengeHistoryPage>();
        services.AddTransient<CharacterHistoryPage>();
        services.AddTransient<AchievementPage>();
        services.AddTransient<BagHistoryPage>();
        services.AddSingleton<IBagSnapshotStore, SqliteBagSnapshotStore>();
        services.AddSingleton<IAchievementStore, SqliteAchievementStore>();
        services.AddTransient<TravelersDiaryPage>();
        services.AddSingleton<ITravelersDiaryStore, SqliteTravelersDiaryStore>();
        services.AddSingleton<ValidateSpiralAbyssCollection>();
        services.AddSingleton<ValidateChallengeModeCollection>();
        services.AddSingleton<ValidateCharacterWeaponCollection>();
        services.AddSingleton(new SnapMetadataOptions(
            Path.Combine(
                FileSystem.Current.AppDataDirectory,
                "Metadata",
                "SnapMetadata"),
            language: AppLanguage.Culture.Name));
        services.AddSingleton(serviceProvider => new SnapMetadataClient(
            serviceProvider.GetRequiredService<SnapMetadataOptions>()));
        // Avoid retrying a failed catalog download for each member of a saved team.
        services.AddSingleton<IDomainMetadataService>(provider => new CompositeDomainMetadataService(
            provider.GetRequiredService<SnapMetadataClient>(),
            provider.GetRequiredService<CachedGachaItemMetadataProvider>()));
        services.AddSingleton<Ui1GachaPage>();
        services.AddSingleton<GachaAppearanceSettings>();
        services.AddTransient<SettingsPage>();
        services.AddSingleton<UserPage>();
        services.AddSingleton<ArchivePage>();
        services.AddSingleton<ArchiveTransferPage>();
        services.AddTransient<MainlandLoginMethodPage>();
        services.AddTransient<HoYoLabPasswordLoginPage>();
        services.AddTransient<QrLoginPage>();
        services.AddTransient<MobileCaptchaLoginPage>();
        services.AddTransient<ManualCookieLoginPage>();
        services.AddSingleton<StartupPage>();
#if PHASE8B_VALIDATION
        services.AddSingleton<Phase8BValidationPage>();
#endif

        services.AddAiAnalysis();
        services.AddSingleton<AppShell>();
        services.AddSingleton<ApplicationStartupService>();

        return services;
    }
}
