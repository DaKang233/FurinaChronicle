// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.UI.Pages;
using FurinaChronicle.App.Ai;
using FurinaChronicle.App.UI.Controls;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.App;

public partial class AppShell : Shell
{
    private const string StartupRoute = "startup";
    private const string OverviewRoute = "home";
    private const string ChronicleRoute = "chronicle-page";
    private const string GachaPageRoute = "gacha-page";
    private const string ArchiveHistoryPageRoute = "archive-history-page";
    private const string UserPageRoute = "user-page";
    private const string SettingsPageRoute = "settings-page";
    private const string Ui0PreviewRoute = "ui0-preview";
    private const string Ui1PreviewRoute = "ui1-preview";
    private readonly OverviewPage overviewPage;
    private readonly DataHubPage dataHubPage;
    private readonly HomePage homePage;
    private readonly ChroniclePage chroniclePage;
    private readonly GachaPage gachaPage;
    private readonly ArchiveHistoryPage archiveHistoryPage;
    private readonly UserPage userPage;
    private readonly UserPageViewModel userPageViewModel;
    private readonly ArchivePage archivePage;
    private readonly ArchivePageViewModel archivePageViewModel;
    private readonly ArchiveTransferPage archiveTransferPage;
    private readonly SettingsPage settingsPage;
    private readonly AiAnalysisPage aiPage;
#if PHASE8B_VALIDATION
    private readonly Phase8BValidationPage phase8BValidationPage;
#endif
#if !PHASE8B_VALIDATION
    private PassportFlyoutHeader? passportFlyoutHeader;
#endif
    private bool mainNavigationConfigured;

    public AppShell(
        StartupPage startupPage,
        OverviewPage overviewPage,
        DataHubPage dataHubPage,
        HomePage homePage,
        ChroniclePage chroniclePage,
        GachaPage gachaPage,
        ArchiveHistoryPage archiveHistoryPage,
        ArchivePage archivePage,
        ArchivePageViewModel archivePageViewModel,
        ArchiveTransferPage archiveTransferPage,
        SettingsPage settingsPage,
        AiAnalysisPage aiPage,
#if PHASE8B_VALIDATION
        Phase8BValidationPage phase8BValidationPage,
#endif
        UserPage userPage,
        UserPageViewModel userPageViewModel)
    {
        InitializeComponent();
        this.overviewPage = overviewPage;
        this.dataHubPage = dataHubPage;
        this.homePage = homePage;
        this.chroniclePage = chroniclePage;
        this.gachaPage = gachaPage;
        this.archiveHistoryPage = archiveHistoryPage;
        this.archivePage = archivePage;
        this.archivePageViewModel = archivePageViewModel;
        this.archiveTransferPage = archiveTransferPage;
        this.settingsPage = settingsPage;
        this.aiPage = aiPage;
#if PHASE8B_VALIDATION
        this.phase8BValidationPage = phase8BValidationPage;
#endif
        this.userPage = userPage;
        this.userPageViewModel = userPageViewModel;
        Routing.RegisterRoute(
            "backup-restore-detail",
            typeof(ArchiveTransferPage));
        Routing.RegisterRoute(ChronicleRoute, typeof(ChroniclePage));
        Routing.RegisterRoute("challenge-history", typeof(ChallengeHistoryPage));
        Routing.RegisterRoute("achievements", typeof(AchievementPage));
        Routing.RegisterRoute("travelers-diary", typeof(TravelersDiaryPage));
        Routing.RegisterRoute("character-history", typeof(CharacterHistoryPage));
        // Android pushes the shared MAUI pages from the overview / data / archive
        // destinations; the names differ from the Windows flyout routes on purpose.
        Routing.RegisterRoute(GachaPageRoute, typeof(GachaPage));
        Routing.RegisterRoute(
            ArchiveHistoryPageRoute,
            typeof(ArchiveHistoryPage));
        Routing.RegisterRoute(UserPageRoute, typeof(UserPage));
        Routing.RegisterRoute(SettingsPageRoute, typeof(SettingsPage));
        Routing.RegisterRoute(Ui0PreviewRoute, typeof(HomePage));
        Routing.RegisterRoute(Ui1PreviewRoute, typeof(Ui1GachaPage));
        Items.Add(CreateContent(AppLanguage.Text("Starting…"), StartupRoute, startupPage));
    }

    public async Task ShowMainPageAsync()
    {
        if (!mainNavigationConfigured)
        {
            Items.Clear();
            ConfigureMainNavigation();
            mainNavigationConfigured = true;
        }

        await GoToAsync(HomeRoute, animate: false);
#if !PHASE8B_VALIDATION
        _ = userPageViewModel.InitializeAsync();
#endif
    }

    public Task ShowUserPageAsync()
    {
        return GoToAsync(
            OperatingSystem.IsAndroid() ? UserPageRoute : "//user",
            animate: true);
    }

    public Task ShowGachaPageAsync()
    {
        return GoToAsync(
            OperatingSystem.IsAndroid() ? GachaPageRoute : "//gacha",
            animate: true);
    }

    public Task ShowArchiveHistoryPageAsync()
    {
        return GoToAsync(
            OperatingSystem.IsAndroid()
                ? ArchiveHistoryPageRoute
                : "//archive-history",
            animate: true);
    }

    public Task ShowSettingsPageAsync()
    {
        return GoToAsync(
            OperatingSystem.IsAndroid() ? SettingsPageRoute : "//settings",
            animate: true);
    }

    public Task ShowBackupRestorePageAsync()
    {
        return GoToAsync(
            OperatingSystem.IsAndroid()
                ? "backup-restore-detail"
                : "//backup-restore",
            animate: true);
    }

    public void ToggleWindowsSidebar()
    {
        if (OperatingSystem.IsAndroid())
        {
            return;
        }

        bool collapse = FlyoutBehavior == FlyoutBehavior.Locked;
        FlyoutBehavior = collapse
            ? FlyoutBehavior.Flyout
            : FlyoutBehavior.Locked;
#if !PHASE8B_VALIDATION
        passportFlyoutHeader?.SetSidebarCollapsed(collapse);
#endif
        FlyoutIsPresented = false;
    }

    protected override void OnNavigating(ShellNavigatingEventArgs args)
    {
        base.OnNavigating(args);
        if (args.CanCancel && IsArchiveDeletionInProgress)
        {
            args.Cancel();
        }
    }

    protected override bool OnBackButtonPressed() =>
        IsArchiveDeletionInProgress || base.OnBackButtonPressed();

    private bool IsArchiveDeletionInProgress =>
        OperatingSystem.IsAndroid() && archivePageViewModel.IsDeletionInProgress;

    private string HomeRoute => OperatingSystem.IsAndroid()
#if PHASE8B_VALIDATION
        ? "//main/phase8b7-validation"
        : "//phase8b7-validation";
#else
        ? $"//main/{OverviewRoute}"
        : "//home";
#endif

    private void ConfigureMainNavigation()
    {
#if PHASE8B_VALIDATION
        if (OperatingSystem.IsAndroid())
        {
            FlyoutBehavior = FlyoutBehavior.Disabled;
            var tabs = new TabBar { Route = "main" };
            tabs.Items.Add(CreateContent(
                AppLanguage.Text("8B.7 validation"),
                "phase8b7-validation",
                phase8BValidationPage));
            Items.Add(tabs);
            return;
        }

        FlyoutBehavior = FlyoutBehavior.Locked;
        Items.Add(CreateFlyoutItem(
            AppLanguage.Text("8B.7 isolated validation"),
            "phase8b7-validation",
            phase8BValidationPage));
        return;
#else
        if (OperatingSystem.IsAndroid())
        {
            // AI is an explicitly requested fifth optional destination.
            // History, user/login and settings are reachable from the archive page.
            FlyoutBehavior = FlyoutBehavior.Disabled;
            var tabs = new TabBar { Route = "main" };
            tabs.Items.Add(CreateContent(AppLanguage.Text("Overview"), OverviewRoute, overviewPage));
            tabs.Items.Add(CreateContent(AppLanguage.Text("Chronicle"), "chronicle", chroniclePage));
            tabs.Items.Add(CreateContent(AppLanguage.Text("AI Chat"), "ai", aiPage));
            tabs.Items.Add(CreateContent(AppLanguage.Text("Data"), "data", dataHubPage));
            foreach (ShellSection tab in tabs.Items)
            {
                tab.SetBinding(
                    BaseShellItem.IsEnabledProperty,
                    static (ArchivePageViewModel model) => model.IsNavigationAvailable,
                    source: archivePageViewModel);
            }

            tabs.Items.Add(CreateContent(AppLanguage.Text("Archives"), "archive", archivePage));
            Items.Add(tabs);
            return;
        }

        FlyoutBehavior = FlyoutBehavior.Locked;
        passportFlyoutHeader = new PassportFlyoutHeader(userPageViewModel);
        FlyoutHeader = passportFlyoutHeader;
        Items.Add(CreateFlyoutItem(AppLanguage.Text("Home"), "home", homePage));
        Items.Add(CreateFlyoutItem(AppLanguage.Text("Chronicle"), "chronicle", chroniclePage));
        Items.Add(CreateFlyoutItem(AppLanguage.Text("AI Chat"), "ai", aiPage));
        Items.Add(CreateFlyoutItem(AppLanguage.Text("Gacha records"), "gacha", gachaPage));
        Items.Add(CreateFlyoutItem(AppLanguage.Text("Archive change history"), "archive-history", archiveHistoryPage));
        Items.Add(CreateFlyoutItem(AppLanguage.Text("Archives and accounts"), "archive", archivePage));
        Items.Add(CreateFlyoutItem(
            AppLanguage.Text("Backup and restore"),
            "backup-restore",
            archiveTransferPage));
        Items.Add(CreateFlyoutItem(AppLanguage.Text("Accounts"), "user", userPage));
        Items.Add(CreateFlyoutItem(AppLanguage.Text("Settings"), "settings", settingsPage));
#endif
    }

    private static FlyoutItem CreateFlyoutItem(
        string title,
        string route,
        Page page)
    {
        var item = new FlyoutItem
        {
            Title = title,
            Route = route
        };
        item.Items.Add(CreateContent(title, $"{route}-content", page));
        return item;
    }

    private static ShellContent CreateContent(
        string title,
        string route,
        Page page)
    {
        return new ShellContent
        {
            Title = title,
            Route = route,
            Content = page
        };
    }
}
