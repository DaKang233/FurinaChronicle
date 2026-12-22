// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Infrastructure.Achievements;
using FurinaChronicle.Infrastructure.Archives.Portable;
using FurinaChronicle.Infrastructure.Chronicle;
using FurinaChronicle.Infrastructure.Diagnostics;
using FurinaChronicle.Infrastructure.Gacha.Metadata;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Abstractions;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Localization;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Persistence;
using FurinaChronicle.Infrastructure.Gacha.Metadata.Remote;
using FurinaChronicle.Infrastructure.HistoryDomains.Portable;
using FurinaChronicle.Infrastructure.HistoryDomains.Collecting;
using FurinaChronicle.Infrastructure.Metadata;
using FurinaChronicle.Infrastructure.Passport;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Infrastructure.TravelersDiary;
using FurinaChronicle.Presentation.Diagnostics;
using FurinaChronicle.Presentation.Gacha;
using FurinaChronicle.Presentation.History;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Achievements;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Services.Chronicle;
using FurinaChronicle.Services.Gacha;
using FurinaChronicle.Services.Gacha.Abstractions;
using FurinaChronicle.Services.Gacha.Analytics;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.Gacha.Portable;
using FurinaChronicle.Services.Gacha.Writing;
using FurinaChronicle.Services.Gacha.Refreshing;
using FurinaChronicle.Services.Gacha.Importing;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.HistoryDomains;
using FurinaChronicle.Services.HistoryDomains.Portable;
using FurinaChronicle.Services.HistoryDomains.Collecting;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Services.TravelersDiary;
using FurinaChronicle.Windows.Diagnostics;
using FurinaChronicle.Windows.Pages;
using FurinaChronicle.Windows.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;

namespace FurinaChronicle.Windows.Composition;

// The single composition root for the isolated WinUI host. Registrations are intentionally local
// to FurinaChronicle.Windows for now; the platform-agnostic subset can be extracted into a shared
// composition project once the MAUI composition no longer carries platform dependencies.
//
// Important: constructing this composition must not create the isolated database or touch the
// configured data directory. The environment is created lazily only after the startup guard has
// proven the root writable, so an invalid FURINA_UI1_DIRECTORY shows the startup failure page
// instead of throwing out of Application.OnLaunched.
public sealed class WindowsComposition : IAsyncDisposable
{
    private readonly ServiceProvider provider;

    private WindowsComposition(
        ServiceProvider provider,
        WindowsPaths paths,
        EnvironmentHolder environmentHolder,
        WindowsVersionInfo version)
    {
        this.provider = provider;
        Paths = paths;
        EnvironmentHolder = environmentHolder;
        Version = version;
    }

    public WindowsPaths Paths { get; }

    public EnvironmentHolder EnvironmentHolder { get; }

    public WindowsVersionInfo Version { get; }

    public IServiceProvider Services => provider;

    public static WindowsComposition Create()
    {
        var paths = new WindowsPaths();
        var databaseSession = new SqliteDatabaseSession(new SqliteDatabaseOptions(paths.DatabasePath));
        var conversations = new FurinaChronicle.Infrastructure.Ai.JsonAiConversationStore(Path.Combine(paths.SettingsDirectory, "ai", "conversations"));
        var environmentHolder = new EnvironmentHolder(paths, databaseSession, conversations);
        var version = WindowsVersionInfo.FromAssembly(typeof(WindowsComposition).Assembly);
        var dispatcherQueue = DispatcherQueue.GetForCurrentThread()
            ?? throw new InvalidOperationException("The WinUI composition root must run on the UI thread.");
        var dispatcher = new WinUiDispatcher(dispatcherQueue);
        var filePicker = new WindowsFilePickerService();
        var selectionStore = new JsonFileArchiveSelectionStore(paths.SelectionFilePath);

        var services = new ServiceCollection();
        services.AddSingleton(paths);
        services.AddSingleton(_ => databaseSession);
        services.AddSingleton(environmentHolder);
        services.AddSingleton(version);
        services.AddSingleton<IUiDispatcher>(dispatcher);
        services.AddSingleton<IFilePickerService>(filePicker);
        services.AddSingleton<INotificationCenter>(sp => new NotificationCenter(
            sp.GetRequiredService<IUiDispatcher>()));
        services.AddSingleton<IDiagnosticLog>(sp => new FileDiagnosticLog(
            Path.Combine(
                sp.GetRequiredService<WindowsPaths>().DataRoot,
                "Logs")));
        services.AddSingleton<IDiagnosticService>(sp => new DiagnosticService(
            sp.GetRequiredService<IDiagnosticLog>(),
            sp.GetRequiredService<INotificationCenter>()));
        services.AddSingleton<IDiagnosticReportExporter>(sp =>
            new WindowsDiagnosticReportExporter(
                sp.GetRequiredService<IDiagnosticService>(),
                sp.GetRequiredService<WindowsPaths>(),
                sp.GetRequiredService<IFilePickerService>()));
        services.AddSingleton<IArchiveSelectionStore>(selectionStore);

        // Environment and repositories are resolved lazily; nothing below is constructed until a
        // page or the startup probe asks for it after the path guard passed.
        services.AddSingleton(sp => sp.GetRequiredService<EnvironmentHolder>().GetRequired());
        services.AddSingleton(sp => sp.GetRequiredService<WindowsHostEnvironment>().Archives);
        services.AddSingleton(sp => sp.GetRequiredService<WindowsHostEnvironment>().Accounts);
        services.AddSingleton(sp => sp.GetRequiredService<WindowsHostEnvironment>().Records);
        services.AddSingleton(sp => sp.GetRequiredService<WindowsHostEnvironment>().Changes);
        services.AddSingleton<IPlayerArchiveRepository>(
            sp => sp.GetRequiredService<SqlitePlayerArchiveRepository>());
        services.AddSingleton<IGameAccountRepository>(
            sp => sp.GetRequiredService<SqliteGameAccountRepository>());
        services.AddSingleton<IGachaRecordRepository>(
            sp => sp.GetRequiredService<SqliteGachaRecordRepository>());
        services.AddSingleton<IGachaAtomicChangeStore>(
            sp => sp.GetRequiredService<SqliteGachaAtomicChangeStore>());
        services.AddSingleton<IArchiveOperationHistoryStore>(
            sp => sp.GetRequiredService<SqliteGachaAtomicChangeStore>());
        services.AddSingleton<IArchiveDomainHistoryStore>(
            sp => sp.GetRequiredService<SqliteGachaAtomicChangeStore>());
        services.AddSingleton<IArchiveDomainPortableApplier>(
            sp => sp.GetRequiredService<SqliteGachaAtomicChangeStore>());
        services.AddSingleton<IArchiveDomainPortableFileService, ArchiveDomainPortableFileService>();
        services.AddSingleton(sp => new SnapMetadataClient(new SnapMetadataOptions(
            Path.Combine(paths.MetadataDirectory, "SnapMetadata"))));
        services.AddSingleton<EmbeddedGachaEventCatalog>();
        if (paths.IsProduction)
        {
            services.AddSingleton(new GachaMetadataOptions(Path.Combine(paths.MetadataDirectory, "genshin-metadata.db3")));
            services.AddSingleton<GachaMetadataDatabase>();
            services.AddSingleton<IGachaMetadataRemoteSource, GenshinCalculatorMetadataSource>();
            services.AddSingleton<IGachaLocalizationSource, EmbeddedGachaLocalizationSource>();
            services.AddSingleton<IGachaItemMetadataProvider, SqliteGachaItemMetadataProvider>();
            services.AddSingleton<CachedGachaItemMetadataProvider>();
            services.AddSingleton<IDomainMetadataService, CompositeDomainMetadataService>();
            services.AddSingleton(new YsHelperGachaEventCatalogOptions(
                Path.Combine(paths.MetadataDirectory, "yshelper-gacha-events.zh-Hans.json")));
            services.AddSingleton<IGachaEventCatalog, YsHelperGachaEventCatalog>();
        }

        else
        {
            services.AddSingleton<IGachaEventCatalog>(sp => sp.GetRequiredService<EmbeddedGachaEventCatalog>());
        }

        services.AddSingleton<GetPlayerArchives>();
        services.AddSingleton<GetGameAccounts>();
        services.AddSingleton<GetUnresolvedGameAccounts>();
        services.AddSingleton<GetGachaRecordPage>();
        services.AddSingleton<GetRecentGachaRecords>();
        services.AddSingleton(sp => new CreatePlayerArchive(sp.GetRequiredService<IPlayerArchiveRepository>()));
        services.AddSingleton(sp => new RenamePlayerArchive(sp.GetRequiredService<IPlayerArchiveRepository>()));
        services.AddSingleton<DeletePlayerArchive>();
        services.AddSingleton<AddGameAccount>();
        services.AddSingleton<UpdateGameAccount>();
        services.AddSingleton<DeleteGameAccount>();
        services.AddSingleton<ArchiveSelectionService>();
        services.AddSingleton<ManageGachaHistory>();

        services.AddSingleton<IArchiveManagementSource, ServiceArchiveManagementSource>();
        services.AddTransient<ArchiveManagementState>();
        services.AddSingleton<IOverviewSource, ServiceOverviewSource>();
        services.AddTransient<OverviewState>();
        services.AddSingleton<IArchiveHistorySource, ServiceArchiveHistorySource>();
        services.AddTransient<ArchiveHistoryState>();
        services.AddSingleton<ISettingsAppearanceStore, JsonAppearanceSettingsStore>();
        services.AddSingleton<IDeveloperModeSettings, WindowsDeveloperModeSettings>();
        services.AddSingleton<WindowsTraySettings>();
        services.AddSingleton(new WindowsGamePaths(paths.SettingsDirectory));
        services.AddSingleton<IChallengeArtworkCache>(sp => new FileChallengeArtworkCache(
            Path.Combine(paths.ImageCacheDirectory, "challenge-artwork"),
            sp.GetRequiredService<TimeProvider>(), allowDownloads: paths.IsProduction));
        services.AddSingleton<ISettingsStoragePort, WindowsSettingsStoragePort>();
        services.AddSingleton<ISettingsHistoryPort, ServiceSettingsHistoryPort>();
        services.AddSingleton<ISettingsApplicationPort, WindowsSettingsApplicationPort>();
        services.AddTransient<SettingsState>();
        services.AddSingleton(sp => BuildArchiveTransferServiceSet(
            sp.GetRequiredService<WindowsHostEnvironment>()));
        services.AddSingleton<IArchiveTransferWorkspace>(
            sp => sp.GetRequiredService<ArchiveTransferServiceSet>().Workspace);
        services.AddSingleton<IArchiveTransferSource, ServiceArchiveTransferSource>();
        services.AddTransient<ArchiveTransferState>();

        // Isolated credential vault (DPAPI CurrentUser) and the explicit SToken refresh path.
        // Nothing here opens production credentials; migration stays behind the UI-6 review.
        services.AddSingleton(sp => new DpapiPassportCredentialStore(
            sp.GetRequiredService<WindowsPaths>()));
        services.AddSingleton<IIsolatedCredentialStore>(
            sp => sp.GetRequiredService<DpapiPassportCredentialStore>());
        services.AddSingleton<IPassportAccountStore>(
            sp => sp.GetRequiredService<DpapiPassportCredentialStore>());
        services.AddSingleton<MiHoYoPassportClient>();
        services.AddSingleton<IDeviceFingerprintProvider, MiHoYoDeviceFingerprintClient>();
        services.AddSingleton<IMainlandPassportClient, MainlandPassportClient>();
        services.AddSingleton<IHoYoLabPassportClient, HoYoLabPassportClient>();
        services.AddSingleton<IMiHoYoAccountProfileClient, MiHoYoAccountProfileClient>();
        services.AddTransient<PassportAccountWriter>();
        services.AddTransient<PassportCredentialMaintenanceService>();
        services.AddTransient<MainlandPassportLoginService>();
        services.AddTransient<HoYoLabPassportLoginService>();
        services.AddSingleton<ISpiralAbyssSource, HoYoGameRecordSpiralAbyssSource>();
        services.AddSingleton<IChallengeModeSource, HoYoGameRecordChallengeModeSource>();
        services.AddSingleton<ICharacterWeaponSource, HoYoGameRecordCharacterWeaponSource>();
        services.AddSingleton<CollectSpiralAbyss>();
        services.AddSingleton<CollectChallengeMode>();
        services.AddSingleton<CollectCharacterWeapon>();
        services.AddSingleton(sp => new WindowsPassportSelection(paths.SettingsDirectory,
            message => sp.GetRequiredService<INotificationCenter>().Publish(new(
                NotificationSeverity.Warning, NotificationCategory.Passport, "通行证选择", message))));
        services.AddSingleton<PrepareCollectionTarget>();
        services.AddSingleton<WindowsCollectionPassport>();
        services.AddTransient<WindowsHistoryCollection>();
        services.AddSingleton<ITravelersDiarySource, HoYoTravelersDiarySource>();
        services.AddSingleton<ITravelersDiaryStore>(sp =>
            new SqliteTravelersDiaryStore(sp.GetRequiredService<WindowsHostEnvironment>().Database));
        services.AddSingleton<CollectTravelersDiary>();
        services.AddTransient<TravelersDiaryState>();
        services.AddTransient<TravelersDiaryPage>();
        services.AddSingleton<IAchievementStore>(sp =>
            new SqliteAchievementStore(sp.GetRequiredService<WindowsHostEnvironment>().Database));
        services.AddSingleton(_ => EmbeddedAchievementCatalog.Instance);
        services.AddSingleton(new WindowsYaeCollector(Path.Combine(paths.TemporaryDirectory, "Yae")));
        services.AddTransient<AchievementState>();
        services.AddTransient<AchievementPage>();
        services.AddTransient<PassportCredentialState>();
        services.AddSingleton(sp => new STokenRefreshComposition(
            sp.GetRequiredService<WindowsHostEnvironment>(),
            sp.GetRequiredService<IPassportAccountStore>(),
            sp.GetService<IGachaItemMetadataProvider>()));
        services.AddSingleton(sp =>
            sp.GetRequiredService<STokenRefreshComposition>().Refresher);
        services.AddSingleton<IGachaSTokenRefreshExecutor, ServiceGachaSTokenRefreshExecutor>();
        services.AddSingleton<PrepareGachaRefreshTarget>();
        services.AddSingleton<GachaSTokenRefreshCoordinator>();

        // UI-5 pages: formal isolated Chronicle query service and page-local state machines.
        services.AddSingleton<IChronicleQueryService>(sp =>
        {
            WindowsHostEnvironment environment =
                sp.GetRequiredService<WindowsHostEnvironment>();
            return new SqliteChronicleQueryService(
                environment.Database,
                sp.GetRequiredService<IGachaRecordRepository>(),
                sp.GetRequiredService<IGameAccountRepository>(),
                sp.GetRequiredService<IArchiveDomainHistoryStore>());
        });
        services.AddTransient(sp => new ChronicleWorkspaceState(
            sp.GetRequiredService<IChronicleQueryService>(),
            new GetPlayerArchives(sp.GetRequiredService<IPlayerArchiveRepository>()),
            new GetGameAccounts(
                sp.GetRequiredService<IPlayerArchiveRepository>(),
                sp.GetRequiredService<IGameAccountRepository>())));
        services.AddTransient<CharacterWeaponHistoryState>();
        services.AddTransient<ChallengeHistoryState>();
        services.AddAiAnalysis(paths, conversations);
        services.AddSingleton<IStartupProbe, WindowsStartupProbe>();
        services.AddTransient<StartupState>();
        services.AddSingleton<IProcessIdentityPort, WindowsProcessIdentityPort>();
        services.AddSingleton(sp => new SessionLockManager(
            sp.GetRequiredService<IProcessIdentityPort>()));
        services.AddSingleton(new HostAdoptionPaths(
            paths.IsProduction,
            paths.DataRoot,
            paths.DatabasePath,
            paths.BackupsDirectory,
            paths.AdoptionMarkerPath));
        services.AddSingleton<IHostAdoptionPort, WindowsHostAdoptionPort>();
        services.AddTransient(sp => new HostAdoptionState(
            sp.GetRequiredService<IHostAdoptionPort>(),
            sp.GetRequiredService<HostAdoptionPaths>(),
            version.UserVisibleName,
            sp.GetRequiredService<TimeProvider>()));

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(sp => BuildGachaPageServices(
            sp.GetRequiredService<WindowsHostEnvironment>(),
            dispatcher,
            filePicker,
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<GachaSTokenRefreshCoordinator>(),
            sp.GetRequiredService<RefreshGachaRecords>(),
            sp.GetRequiredService<STokenRefreshComposition>().TeyvatImport,
            sp.GetRequiredService<IIsolatedCredentialStore>(),
            sp.GetRequiredService<IGachaEventCatalog>(),
            sp.GetService<IGachaItemMetadataProvider>(),
            sp.GetService<CachedGachaItemMetadataProvider>(),
            sp.GetRequiredService<INotificationCenter>(),
            sp.GetRequiredService<IDiagnosticService>(),
            sp.GetRequiredService<WindowsCollectionPassport>(),
            new GachaSelectionPreferences(new JsonFileArchiveSelectionStore(
                Path.Combine(Path.GetDirectoryName(paths.SelectionFilePath)!, "gacha-selection.json")))));

        return new WindowsComposition(
            services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateOnBuild = false,
                ValidateScopes = false
            }),
            paths,
            environmentHolder,
            version);
    }

    public async ValueTask DisposeAsync()
    {
        // The container owns the factory-created WindowsHostEnvironment and disposes it here.
        await provider.DisposeAsync();
    }

    private static ArchiveTransferServiceSet BuildArchiveTransferServiceSet(
        WindowsHostEnvironment environment)
    {
        var limits = new ArchivePortableLimits();
        var reader = new ArchivePackageReader(limits);
        var writer = new ArchivePackageWriter(limits);
        var snapshots = new SqliteArchiveExportSnapshotFactory(
            environment.Database,
            TimeProvider.System,
            new ArchiveSnapshotStorageOptions(
                Path.Combine(environment.TemporaryDirectory, "archive-export-snapshots")));
        var stager = new SqliteArchiveRestoreInputStager(
            reader,
            new ArchiveRestoreStorageOptions(
                Path.Combine(environment.TemporaryDirectory, "archive-restore-sessions")),
            limits);
        var targetSnapshots = new SqliteArchiveRestoreTargetSnapshotFactory(snapshots);
        var planner = new PlanArchiveRestore(targetSnapshots, TimeProvider.System);
        return new ArchiveTransferServiceSet(
            new ArchiveLogicalExporter(snapshots, writer, reader),
            stager,
            planner,
            environment.Changes,
            new WindowsArchiveTransferWorkspace(environment.TemporaryDirectory));
    }

    private static GachaPageServices BuildGachaPageServices(
        WindowsHostEnvironment environment,
        IUiDispatcher dispatcher,
        IFilePickerService filePicker,
        TimeProvider timeProvider,
        GachaSTokenRefreshCoordinator sTokenRefresh,
        RefreshGachaRecords refresher,
        TeyvatHelperUigfImportSource teyvatSource,
        IIsolatedCredentialStore credentialStore,
        IGachaEventCatalog eventCatalog,
        IGachaItemMetadataProvider? itemMetadata,
        IGachaItemMetadataProvider? exportMetadata,
        INotificationCenter notifications,
        IDiagnosticService diagnostics,
        WindowsCollectionPassport passports,
        GachaSelectionPreferences selectionPreferences)
    {
        var planning = new ServiceGachaImportPlanningSource(
            new GetPlayerArchives(environment.Archives),
            new GetGameAccounts(environment.Archives, environment.Accounts));
        var readOnlySource = new ServiceGachaReadOnlySource(
            new GetPlayerArchives(environment.Archives),
            new GetGameAccounts(environment.Archives, environment.Accounts),
            new GetGachaRecordPage(environment.Records),
            environment.InitializeAsync,
            environment.GetCachedIconPath,
            new BuildGachaAnalytics(
                environment.Records,
                exportMetadata ?? new EmptyGachaItemMetadataProvider(),
                eventCatalog),
            environment.Changes.GetRecordRevisionsAsync,
            eventCatalog);
        return new GachaPageServices(
            environment,
            readOnlySource,
            dispatcher,
            filePicker,
            new GachaImportCoordinator(
                environment.GachaImportReader,
                new ServiceGachaUigfImporter(environment.GachaImporter),
                planning),
            new GachaPortableImportCoordinator(
                environment.PortableInputStager,
                environment.PortableIndexFactory,
                new ServiceGachaPortableImportPlanner(environment.PortablePlanner),
                environment.PortableApplier,
                timeProvider),
            new GachaPortableExportPlanner(planning),
            new GachaRecordOperationCoordinator(environment.GachaHistory, environment.Changes),
            new GachaManualRefreshCoordinator(
                planning,
                new ServiceGachaManualRefreshGateway(refresher)),
            new GachaWindowsCacheRefreshCoordinator(
                planning,
                new ServiceGachaWindowsCacheRefreshGateway(
                    refresher,
                    environment.WindowsCacheUrlProvider)),
            new GachaTeyvatHelperImportCoordinator(
                planning,
                new ServiceGachaTeyvatHelperImportGateway(teyvatSource), credentialStore),
            sTokenRefresh,
            new RefreshUnselectedGachaRecords(
                new PrepareGachaRefreshTarget(environment.Archives, environment.Accounts, timeProvider),
                refresher),
            itemMetadata,
            new PreloadGachaBannerImages(eventCatalog, environment.GachaBannerCache),
            notifications,
            diagnostics,
            passports,
            exportMetadata,
            selectionPreferences);
    }
}
