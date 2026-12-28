// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Presentation.Diagnostics;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.HistoryDomains.Portable;
using FurinaChronicle.Windows.Composition;
using FurinaChronicle.Windows.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class ArchiveTransferPage : UserControl
{
    private readonly IDiagnosticService diagnostics;
    private readonly ArchiveTransferState state;
    private readonly IFilePickerService filePicker;
    private readonly WindowsVersionInfo version;
    private readonly IArchiveDomainPortableFileService? portable;
    private readonly IArchiveDomainPortableApplier? portableApplier;
    private readonly INotificationCenter notifications;
    private bool rendering;
    private bool archiveActionBusy;
    private bool ArchiveOnly => portable is null;
    internal bool IsBusy => archiveActionBusy || portableBusy || state.Snapshot.IsBusy;
    internal ArchiveRestoreReceipt? LastRestoreReceipt { get; private set; }
    private static readonly string[] ModeLabels =
        [AppLanguage.Text("Merge (add or merge records)"), AppLanguage.Text("Scoped Replace (replace selected data)")];
    private static readonly string[] KindLabels =
        [AppLanguage.Text("Entire archive"), AppLanguage.Text("Single account"), AppLanguage.Text("Single domain")];
    private static readonly DomainOption[] Domains = Enum.GetValues<ArchiveReplaceDomain>()
        .Select(domain => new DomainOption(domain)).ToArray();
    private static readonly DomainOption[] Version12And13Domains = Domains
        .Where(option => option.Domain != ArchiveReplaceDomain.BagSnapshots).ToArray();
    private static readonly DomainOption[] Version11Domains = Version12And13Domains
        .Where(option => option.Domain != ArchiveReplaceDomain.Achievements).ToArray();
    private static readonly DomainOption[] LegacyDomains = Version11Domains
        .Where(option => option.Domain != ArchiveReplaceDomain.TravelersDiary).ToArray();
    private Guid? replaceArchiveId;
    private Guid? replaceAccountId;
    private int replaceKindIndex;

    public ArchiveTransferPage(
        ArchiveTransferState state,
        IFilePickerService filePicker,
        WindowsVersionInfo version,
        IArchiveDomainPortableFileService? portable,
        IArchiveDomainPortableApplier? portableApplier,
        INotificationCenter notifications,
        IDiagnosticService diagnostics)
    {
        this.state = state;
        this.filePicker = filePicker;
        this.version = version;
        this.portable = portable;
        this.portableApplier = portableApplier;
        this.notifications = notifications;
        this.diagnostics = diagnostics;
        InitializeComponent();
        if (ArchiveOnly)
        {
            BackButton.Visibility = Visibility.Collapsed;
            PortableSection.Visibility = Visibility.Collapsed;
            FormatHelpExpander.Visibility = Visibility.Collapsed;
            TransferDescription.Text = "Phase 8C-6 validation · synthetic .fca files only";
        }
        rendering = true;
        ExportAllRadio.IsChecked = true;
        RecoveryModePicker.ItemsSource = ModeLabels;
        RecoveryModePicker.SelectedIndex = 0;
        ReplaceKindPicker.ItemsSource = KindLabels;
        ReplaceKindPicker.SelectedIndex = 0;
        ReplaceDomainPicker.ItemsSource = LegacyDomains;
        ReplaceDomainPicker.SelectedIndex = 0;
        PortableKindPicker.SelectedIndex = 0;
        rendering = false;
    }

    public event EventHandler? BackRequested;

    public event EventHandler? RestoreApplied;

    public async Task EnterAsync(CancellationToken cancellationToken = default)
    {
        const string operation = "archive-page-enter";
        string title = AppLanguage.Text("Could not load backup and restore information");
        try
        {
            await state.EnterAsync(cancellationToken);
            Render();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            ReportFailure("archive.page", operation, title,
                AppLanguage.Text("Reopen the page to see the latest data."), exception);
            return;
        }
        if (!string.IsNullOrWhiteSpace(state.Snapshot.Error))
        {
            ReportFailure("archive.page", operation, title, state.Snapshot.Error);
        }
    }

    private void Render()
    {
        rendering = true;
        try
        {
            ArchiveTransferSnapshot snapshot = state.Snapshot;
            ExportAllRadio.IsChecked = snapshot.ExportAllArchives;
            ExportSelectedRadio.IsChecked = !snapshot.ExportAllArchives;
            ExportArchivePicker.ItemsSource = snapshot.Archives;
            ExportArchivePicker.SelectedItem = snapshot.Archives.FirstOrDefault(
                archive => archive.Id == snapshot.SelectedArchiveId);
            ExportArchivePicker.IsEnabled = !snapshot.ExportAllArchives && !snapshot.IsBusy;
            ExportScopeText.Text = snapshot.ExportAllArchives
                ? AppLanguage.Text("Scope: All archives")
                : snapshot.SelectedArchive is null
                    ? AppLanguage.Text("Scope: Select an archive")
                    : AppLanguage.Format($"Scope: Archive “{snapshot.SelectedArchive.Name}”");
            Guid? portableArchive = (PortableArchivePicker.SelectedItem as PlayerArchive)?.Id;
            PortableArchivePicker.ItemsSource = snapshot.Archives;
            PortableArchivePicker.SelectedItem = snapshot.Archives.FirstOrDefault(a => a.Id == portableArchive)
                ?? snapshot.Archives.FirstOrDefault();
            SetPortableButtons();
            RecoveryPointText.Text = snapshot.RecoveryPointSummary;
            ApplySettingsCheck.IsChecked = snapshot.ApplyPortableSettings;
            ApplySettingsCheck.IsEnabled = snapshot.HasPackage && !snapshot.IsBusy;
            ApplySettingsCheck.Visibility = snapshot.HasPackage
                ? Visibility.Visible
                : Visibility.Collapsed;
            RecoveryModePicker.SelectedIndex =
                snapshot.Mode == ArchiveRestoreMode.Replace ? 1 : 0;
            RecoveryModePicker.IsEnabled = snapshot.HasPackage && !snapshot.IsBusy;
            RecoveryModePicker.Visibility = snapshot.HasPackage
                ? Visibility.Visible
                : Visibility.Collapsed;
            ReplaceScopeExpander.Visibility = snapshot.IsReplaceMode
                ? Visibility.Visible
                : Visibility.Collapsed;
            if (!snapshot.IsReplaceMode) ReplaceScopeExpander.IsExpanded = false;
            ReplaceDomainPicker.ItemsSource = snapshot.IncludesBags ? Domains :
                snapshot.IncludesAchievements ? Version12And13Domains :
                snapshot.IncludesDiary ? Version11Domains : LegacyDomains;
            RenderReplaceScopeEditor(snapshot);
            ReplaceScopeList.ItemsSource = snapshot.ReplaceSelections
                .Select(selection => new ReplaceScopeRow(
                    selection,
                    state.DescribeReplaceSelection(selection)))
                .ToArray();
            ShowPreviewButton.Visibility = snapshot.HasPlan
                ? Visibility.Visible
                : Visibility.Collapsed;
            ExportButton.IsEnabled = !snapshot.IsBusy &&
                (snapshot.ExportAllArchives || snapshot.SelectedArchive is not null);
            OpenButton.IsEnabled = !snapshot.IsBusy;
            ReplanButton.IsEnabled = snapshot.HasPackage && !snapshot.IsBusy;
            ResolveMappingsButton.IsEnabled = snapshot.HasPlan && !snapshot.IsBusy &&
                HasUnresolvedMappings(snapshot.Plan);
            ApplyButton.Content = snapshot.IsReplaceMode ? AppLanguage.Text("Apply Scoped Replace") : AppLanguage.Text("Apply merge");
            ApplyButton.IsEnabled = !snapshot.IsBusy && snapshot.Plan is { } plan &&
                !HasBlockingPlanIssues(plan);
            CancelSessionButton.IsEnabled = snapshot.HasPackage && !snapshot.IsBusy;
            BackButton.IsEnabled = !snapshot.IsBusy;
        }
        finally
        {
            rendering = false;
        }
    }

    private void RenderReplaceScopeEditor(ArchiveTransferSnapshot snapshot)
    {
        IReadOnlyList<ArchiveCatalogArchive> archives = snapshot.PackageArchives;
        ReplaceArchivePicker.ItemsSource = archives;
        ArchiveCatalogArchive? archive = archives.FirstOrDefault(
            item => item.ArchiveReference == replaceArchiveId) ?? archives.FirstOrDefault();
        replaceArchiveId = archive?.ArchiveReference;
        ReplaceArchivePicker.SelectedItem = archive;
        ReplaceKindPicker.SelectedIndex = replaceKindIndex;
        ArchiveCatalogAccount[] accounts = archive?.Accounts.ToArray() ?? [];
        ReplaceAccountPicker.ItemsSource = accounts
            .Select(account => new AccountOption(account))
            .ToArray();
        ArchiveCatalogAccount? account = accounts.FirstOrDefault(
            item => item.AccountReference == replaceAccountId) ?? accounts.FirstOrDefault();
        replaceAccountId = account?.AccountReference;
        ReplaceAccountPicker.SelectedItem = ReplaceAccountPicker.ItemsSource is
            IReadOnlyList<AccountOption> options
            ? options.FirstOrDefault(item => item.Account.AccountReference == replaceAccountId)
            : null;
        if (ReplaceDomainPicker.SelectedIndex < 0) ReplaceDomainPicker.SelectedIndex = 0;
        bool isAccountScope = replaceKindIndex is 1 or 2;
        bool isDomainScope = replaceKindIndex == 2;
        ReplaceAccountPicker.Visibility = isAccountScope ? Visibility.Visible : Visibility.Collapsed;
        ReplaceDomainPicker.Visibility = isDomainScope ? Visibility.Visible : Visibility.Collapsed;
        bool canAdd = !snapshot.IsBusy && snapshot.IsReplaceMode && archive is not null &&
            (!isAccountScope || account is not null) &&
            (!isDomainScope || ReplaceDomainPicker.SelectedIndex >= 0);
        ReplaceAddScopeButton.IsEnabled = canAdd;
        ReplaceRemoveScopeButton.IsEnabled = !snapshot.IsBusy &&
            ReplaceScopeList.SelectedItem is ReplaceScopeRow;
        ReplaceClearScopesButton.IsEnabled = !snapshot.IsBusy &&
            snapshot.ReplaceSelections.Count > 0;
    }

    private void OnReplaceScopeInputChanged(object sender, SelectionChangedEventArgs e)
    {
        if (rendering) return;
        if (ReplaceArchivePicker.SelectedItem is ArchiveCatalogArchive archive)
        {
            if (archive.ArchiveReference != replaceArchiveId)
            {
                replaceAccountId = null;
            }

            replaceArchiveId = archive.ArchiveReference;
        }

        if (ReplaceAccountPicker.SelectedItem is AccountOption account)
        {
            replaceAccountId = account.Account.AccountReference;
        }

        replaceKindIndex = Math.Max(0, ReplaceKindPicker.SelectedIndex);
        rendering = true;
        try { RenderReplaceScopeEditor(state.Snapshot); }
        finally { rendering = false; }
    }

    private async void OnRecoveryModeChanged(object sender, SelectionChangedEventArgs e) =>
        await RunArchiveActionAsync(async () =>
        {
            if (rendering || RecoveryModePicker.SelectedIndex < 0) return;
            ArchiveRestoreMode mode = RecoveryModePicker.SelectedIndex == 1
                ? ArchiveRestoreMode.Replace
                : ArchiveRestoreMode.Merge;
            ArchiveTransferActionResult result = await state.SetModeAsync(mode);
            Render();
            if (!result.Succeeded && state.Snapshot.HasPackage &&
                mode == ArchiveRestoreMode.Merge)
            {
                ReportWarning(
                    NotificationTaskKeys.ArchivePlan,
                    AppLanguage.Text("Restore mode was not changed"),
                    result.Message);
            }
        });

    private async void OnAddReplaceScope(object sender, RoutedEventArgs e) =>
        await RunArchiveActionAsync(async () =>
        {
            if (ReplaceArchivePicker.SelectedItem is not ArchiveCatalogArchive archive)
            {
                ReportWarning(
                    NotificationTaskKeys.ArchiveReplaceScope,
                    AppLanguage.Text("No archive selected"),
                    AppLanguage.Text("Select a source archive first."));
                return;
            }

            ArchiveReplaceScopeKind kind = replaceKindIndex switch
            {
                1 => ArchiveReplaceScopeKind.Account,
                2 => ArchiveReplaceScopeKind.Domain,
                _ => ArchiveReplaceScopeKind.Archive
            };
            Guid? accountId = kind == ArchiveReplaceScopeKind.Archive
                ? null
                : ReplaceAccountPicker.SelectedItem is AccountOption account
                    ? account.Account.AccountReference
                    : null;
            ArchiveReplaceDomain? domain = kind == ArchiveReplaceScopeKind.Domain
                ? (ReplaceDomainPicker.SelectedItem as DomainOption)?.Domain
                : null;
            if (kind != ArchiveReplaceScopeKind.Archive && accountId is null)
            {
                ReportWarning(
                    NotificationTaskKeys.ArchiveReplaceScope,
                    AppLanguage.Text("No account selected"),
                    AppLanguage.Text("Select a source account for an account or domain scope."));
                return;
            }

            var selection = new ArchiveReplaceSelection(
                archive.ArchiveReference,
                kind,
                kind == ArchiveReplaceScopeKind.Archive ? null : accountId,
                domain);
            ArchiveTransferActionResult result = await state.AddReplaceSelectionAsync(selection);
            Render();
            if (!result.Succeeded)
            {
                ReportWarning(
                    NotificationTaskKeys.ArchiveReplaceScope,
                    AppLanguage.Text("Replace scope was not added"),
                    result.Message);
            }
        });

    private async void OnRemoveReplaceScope(object sender, RoutedEventArgs e) =>
        await RunArchiveActionAsync(async () =>
        {
            if (ReplaceScopeList.SelectedItem is not ReplaceScopeRow row) return;
            await state.RemoveReplaceSelectionAsync(row.Selection);
            Render();
        });

    private async void OnClearReplaceScopes(object sender, RoutedEventArgs e) =>
        await RunArchiveActionAsync(async () =>
        {
            await state.ClearReplaceSelectionsAsync();
            Render();
        });

    private void OnReplaceScopeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (rendering) return;
        ReplaceRemoveScopeButton.IsEnabled = !state.Snapshot.IsBusy &&
            ReplaceScopeList.SelectedItem is ReplaceScopeRow;
    }

    private static bool HasUnresolvedMappings(ArchiveRestorePlan? plan) =>
        plan is not null &&
        (plan.Archives.Any(item =>
            item.Kind == ArchiveRestoreArchiveMappingKind.RequiresSelection) ||
         plan.Accounts.Any(item =>
            item.Kind == ArchiveRestoreAccountMappingKind.RequiresSelection));

    private static bool HasBlockingPlanIssues(ArchiveRestorePlan plan) =>
        plan.Conflicts.Count > 0 ||
        plan.Archives.Any(item =>
            item.Kind == ArchiveRestoreArchiveMappingKind.RequiresSelection) ||
        plan.Accounts.Any(item =>
            item.Kind is ArchiveRestoreAccountMappingKind.RequiresSelection or
                ArchiveRestoreAccountMappingKind.Collision);

    private void OnExportScopeChanged(object sender, RoutedEventArgs e)
    {
        if (rendering) return;
        state.SetExportAll(ExportAllRadio.IsChecked == true);
        Render();
    }

    private async void OnExportArchiveSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (rendering || ExportArchivePicker.SelectedItem is not PlayerArchive archive) return;
        await state.SelectArchiveAsync(archive.Id);
        Render();
    }

    private async void OnExport(object sender, RoutedEventArgs e) =>
        await RunArchiveActionAsync(ExportFcaAsync);

    private async Task ExportFcaAsync()
    {
        string? destination;
        try
        {
            destination = await filePicker.PickSaveArchivePathAsync(
                $"FurinaChronicle_Archive_{DateTime.Now:yyyyMMdd_HHmmss}",
                AppLanguage.Text("Furina Archive (archive backup)"));
        }
        catch (Exception)
        {
            ReportFailure(NotificationTaskKeys.ArchiveExportFca, "archive.export.picker",
                AppLanguage.Text("Could not select a save location"), ArchiveOnly
                    ? "Choose a regular synthetic .fca file directly in the exchange folder shown above."
                    : AppLanguage.Text("Check folder permissions and try again."));
            return;
        }
        if (destination is null) return;

        PublishProgress(
            NotificationTaskKeys.ArchiveExportFca,
            AppLanguage.Text("Export archive backup"),
            AppLanguage.Text("Creating and validating the .fca file…"));
        var generator = new ArchiveGeneratorInfo(
            "FurinaChronicle",
            version.Version,
            version.PhaseLabel,
            version.Commit,
            "WinUI");
        ArchiveTransferActionResult result =
            await state.ExportAsync(destination, generator);
        Render();
        if (!result.Succeeded)
        {
            if (!ArchiveOnly) TryDeleteEmptyDestination(destination);
            ReportFailure(
                NotificationTaskKeys.ArchiveExportFca,
                "archive.export.fca",
                AppLanguage.Text("Could not export archive backup"),
                result.Message);
            return;
        }

        Action? openFolder = ArchiveOnly ? null : CreateOpenFolderAction(destination);
        string location = ArchiveOnly ? Path.GetFileName(destination) :
            DescribeSavedLocation(destination, Path.GetFileName(destination));
        PublishSuccess(
            NotificationTaskKeys.ArchiveExportFca,
            AppLanguage.Text("Archive backup exported"),
            AppLanguage.Format($"Saved to {location}.") +
            Environment.NewLine + result.Message,
            openFolder is null ? null : AppLanguage.Text("Open folder"),
            openFolder);
    }

    private static void TryDeleteEmptyDestination(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Exists && info.Length == 0) info.Delete();
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private async void OnOpen(object sender, RoutedEventArgs e) =>
        await RunArchiveActionAsync(OpenFcaAsync);

    private async Task OpenFcaAsync()
    {
        string? path;
        try
        {
            path = await filePicker.PickOpenArchivePathAsync();
        }
        catch (Exception)
        {
            ReportFailure(NotificationTaskKeys.ArchiveOpenPackage, "archive.open.picker",
                AppLanguage.Text("Could not select a backup"), ArchiveOnly
                    ? "Choose a regular synthetic .fca file directly in the exchange folder shown above."
                    : AppLanguage.Text("Check that the file can still be read, then try again."));
            return;
        }
        if (path is null) return;
        PublishProgress(
            NotificationTaskKeys.ArchiveOpenPackage,
            AppLanguage.Text("Open archive backup"),
            AppLanguage.Text("Reading and validating the .fca package…"));
        ArchiveTransferActionResult result = await state.OpenPackageAsync(path);
        Render();
        if (!result.Succeeded)
        {
            ReportFailure(
                NotificationTaskKeys.ArchiveOpenPackage,
                "archive.open.fca",
                AppLanguage.Text("Could not open the .fca backup"),
                result.Message);
            return;
        }

        string mappingHint = HasUnresolvedMappings(state.Snapshot.Plan)
            ? Environment.NewLine + AppLanguage.Text("Some mappings require a manual choice. Select Resolve mappings.")
            : string.Empty;
        PublishSuccess(
            NotificationTaskKeys.ArchiveOpenPackage,
            AppLanguage.Text("Archive backup opened"),
            state.Snapshot.PackageSummary + mappingHint);
    }

    private async void OnReplan(object sender, RoutedEventArgs e) =>
        await RunArchiveActionAsync(async () =>
        {
            PublishProgress(
                NotificationTaskKeys.ArchivePlan,
                AppLanguage.Text("Create restore preview"),
                AppLanguage.Text("Building a preview with the current mappings and scope…"));
            ArchiveTransferActionResult result = await state.PlanAsync();
            Render();
            if (!result.Succeeded)
            {
                ReportFailure(
                    NotificationTaskKeys.ArchivePlan,
                    "archive.plan",
                    AppLanguage.Text("Could not create the restore preview"),
                    result.Message);
                return;
            }

            PublishSuccess(
                NotificationTaskKeys.ArchivePlan,
                AppLanguage.Text("Restore preview created"),
                state.Snapshot.PlanSummary);
        });

    private async void OnShowPreview(object sender, RoutedEventArgs e) =>
        await RunArchiveActionAsync(async () =>
        {
            ArchiveTransferSnapshot snapshot = state.Snapshot;
            if (!snapshot.HasPlan)
            {
                PublishWarning(
                    NotificationTaskKeys.ArchivePlan,
                    AppLanguage.Text("No preview available"),
                    AppLanguage.Text("Open a backup and create a restore preview first."));
                return;
            }

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = AppLanguage.Text("Restore preview and impact"),
                CloseButtonText = AppLanguage.Text("Close"),
                Content = new ScrollViewer
                {
                    MaxHeight = 520,
                    Content = new TextBlock
                    {
                        Text = string.Join(
                            Environment.NewLine + Environment.NewLine,
                            new[] { snapshot.PackageSummary, snapshot.PlanSummary,
                                snapshot.MappingSummary, snapshot.DiagnosticSummary }
                                .Where(text => !string.IsNullOrWhiteSpace(text))),
                        TextWrapping = TextWrapping.Wrap,
                        IsTextSelectionEnabled = true
                    }
                }
            };
            AutomationProperties.SetAutomationId(dialog, "Ui4ArchiveTransferPreviewDialog");
            await dialog.ShowAsync();
        });

    private async void OnApplySettingsChanged(object sender, RoutedEventArgs e) =>
        await RunArchiveActionAsync(async () =>
        {
            if (rendering || !state.Snapshot.HasPackage) return;
            await state.SetApplyPortableSettingsAsync(ApplySettingsCheck.IsChecked == true);
            Render();
        });

    private async void OnResolveMappings(object sender, RoutedEventArgs e) =>
        await RunArchiveActionAsync(async () =>
        {
            try
            {
                if (!await ResolveArchiveMappingsAsync()) return;
                if (!await ResolveAccountMappingsAsync()) return;
                Render();
                if (state.Snapshot.Plan is not { } plan)
                {
                    ReportWarning(
                        NotificationTaskKeys.ArchivePlan,
                        AppLanguage.Text("No preview"),
                        AppLanguage.Text("Create a restore preview first."));
                    return;
                }

                if (HasBlockingPlanIssues(plan))
                {
                    ReportWarning(
                        NotificationTaskKeys.ArchivePlan,
                        AppLanguage.Text("Some items still need attention"),
                        AppLanguage.Text("Review mappings, conflicts and confirmations in Review preview and conflicts. The database is unchanged."));
                }
            }
            catch (Exception exception)
            {
                ReportFailure(
                    NotificationTaskKeys.ArchivePlan,
                    "archive.plan",
                    AppLanguage.Text("Mapping failed"),
                    ManagementTexts.DescribeOperationFailure(exception));
            }
        });

    private async Task<bool> ResolveArchiveMappingsAsync()
    {
        while (state.Snapshot.Plan is { } plan)
        {
            ArchiveRestoreArchiveMapping? mapping = plan.Archives.FirstOrDefault(item =>
                item.Kind == ArchiveRestoreArchiveMappingKind.RequiresSelection);
            if (mapping is null) return true;

            var choices = mapping.Candidates
                .Select(candidate => new MappingChoice(
                    AppLanguage.Format($"{AppLanguage.Text(candidate.IsExactMatch ? "Exact name" : "Similar name")}: {candidate.Name} ") +
                    $"({candidate.ArchiveId.ToString("N")[..8]})",
                    candidate.ArchiveId))
                .Append(new MappingChoice(AppLanguage.Text("Create a target archive (unique name assigned unless specified below)"), null))
                .ToArray();
            var picker = new ComboBox
            {
                ItemsSource = choices.Select(item => item.Label).ToArray(),
                SelectedIndex = 0,
                Header = AppLanguage.Text("Map to")
            };
            var nameBox = new TextBox
            {
                Header = AppLanguage.Text("New archive name (optional)"),
                MaxLength = 50
            };
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = AppLanguage.Format($"Archive mapping: {mapping.SourceName}"),
                PrimaryButtonText = AppLanguage.Text("Apply mapping"),
                CloseButtonText = AppLanguage.Text("Cancel"),
                DefaultButton = ContentDialogButton.Primary,
                Content = new StackPanel
                {
                    Spacing = 8,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = AppLanguage.Text("Choose a target when the source and target names match or are similar. ") +
                                AppLanguage.Text("Creating a new target preserves existing archives."),
                            TextWrapping = TextWrapping.Wrap
                        },
                        picker,
                        nameBox
                    }
                }
            };
            AutomationProperties.SetAutomationId(dialog, "Ui4ArchiveTransferMapArchiveDialog");
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
            int selectedIndex = picker.SelectedIndex;
            if (selectedIndex < 0 || selectedIndex >= choices.Length) return false;
            MappingChoice choice = choices[selectedIndex];
            string? newName = choice.TargetArchiveId is null &&
                !string.IsNullOrWhiteSpace(nameBox.Text)
                ? nameBox.Text
                : null;
            ArchiveTransferActionResult result = await state.ResolveArchiveAsync(
                mapping.SourceArchiveReference,
                choice.TargetArchiveId,
                newName);
            Render();
            if (!result.Succeeded)
            {
                ReportFailure(
                    NotificationTaskKeys.ArchivePlan,
                    "archive.plan",
                    AppLanguage.Text("Mapping was not applied"),
                    result.Message);
                return false;
            }
        }

        return true;
    }

    private async Task<bool> ResolveAccountMappingsAsync()
    {
        while (state.Snapshot.Plan is { } plan)
        {
            ArchiveRestoreAccountMapping? mapping = plan.Accounts.FirstOrDefault(item =>
                item.Kind == ArchiveRestoreAccountMappingKind.RequiresSelection);
            if (mapping is null) return true;
            if (mapping.TargetArchiveId is not Guid targetArchiveId)
            {
                ReportWarning(
                    NotificationTaskKeys.ArchivePlan,
                    AppLanguage.Text("Account mapping is incomplete"),
                    AppLanguage.Text("Resolve the target archive mapping first."));
                return false;
            }

            IReadOnlyList<GameAccount> targetAccounts =
                await state.GetTargetAccountsAsync(targetArchiveId);
            var choices = targetAccounts
                .Where(account => account.IdentityResolutionState ==
                    GameRoleIdentityResolutionState.Unresolved)
                .Select(account =>
                {
                    string label = string.IsNullOrWhiteSpace(account.DisplayName)
                        ? account.Uid
                        : $"{account.DisplayName} ({account.Uid})";
                    return new MappingChoice(
                        $"{label} ({account.Id.ToString("N")[..8]})",
                        account.Id);
                })
                .Append(new MappingChoice(AppLanguage.Text("Create an unresolved account copy"), null))
                .ToArray();
            var picker = new ComboBox
            {
                ItemsSource = choices.Select(item => item.Label).ToArray(),
                SelectedIndex = 0,
                Header = AppLanguage.Text("Map to")
            };
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = AppLanguage.Text("Unresolved account mapping"),
                PrimaryButtonText = AppLanguage.Text("Apply account mapping"),
                CloseButtonText = AppLanguage.Text("Cancel"),
                DefaultButton = ContentDialogButton.Primary,
                Content = new StackPanel
                {
                    Spacing = 8,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = AppLanguage.Text("The source account identity is unresolved. Select an existing unresolved copy or create a new copy. ") +
                                AppLanguage.Text("Resolved identities are excluded from automatic merging."),
                            TextWrapping = TextWrapping.Wrap
                        },
                        picker
                    }
                }
            };
            AutomationProperties.SetAutomationId(dialog, "Ui4ArchiveTransferMapAccountDialog");
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
            int selectedIndex = picker.SelectedIndex;
            if (selectedIndex < 0 || selectedIndex >= choices.Length) return false;
            ArchiveTransferActionResult result = await state.ResolveAccountAsync(
                mapping.SourceAccountReference,
                choices[selectedIndex].TargetArchiveId is Guid target ? target : null);
            Render();
            if (!result.Succeeded)
            {
                ReportFailure(
                    NotificationTaskKeys.ArchivePlan,
                    "archive.plan",
                    AppLanguage.Text("Account mapping was not applied"),
                    result.Message);
                return false;
            }
        }

        return true;
    }

    private async void OnApply(object sender, RoutedEventArgs e) =>
        await RunArchiveActionAsync(ApplyFcaAsync);

    private async Task ApplyFcaAsync()
    {
        if (state.Snapshot.Plan is not { } plan) return;
        if (HasBlockingPlanIssues(plan))
        {
            ReportWarning(
                NotificationTaskKeys.ArchiveApply,
                AppLanguage.Text("Could not commit restoration"),
                AppLanguage.Text("Resolve the remaining mappings, conflicts and confirmations in the preview. The database is unchanged."));
            return;
        }

        ArchiveRestoreConfirmationRequirement[] pending = plan.Confirmations
            .Where(item => !item.Satisfied)
            .ToArray();
        if (pending.Length > 0)
        {
            string warnings = string.Join(
                Environment.NewLine,
                pending.Select(item => $"• {item.Message}"));
            var confirm = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = AppLanguage.Text("Confirm restore requirements"),
                PrimaryButtonText = AppLanguage.Text("Accept and continue"),
                CloseButtonText = AppLanguage.Text("Cancel"),
                DefaultButton = ContentDialogButton.Close,
                Content = new TextBlock
                {
                    Text = warnings + Environment.NewLine +
                        AppLanguage.Text("Confirmation applies to this preview and target version. If the target changes, create a new preview."),
                    TextWrapping = TextWrapping.Wrap
                }
            };
            AutomationProperties.SetAutomationId(confirm, "Ui4ArchiveTransferConfirmDialog");
            if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
            await state.AcceptPendingConfirmationsAsync();
            Render();
            if (state.Snapshot.Plan is not { } next || !next.CanApply)
            {
                ReportWarning(
                    NotificationTaskKeys.ArchiveApply,
                    AppLanguage.Text("Action required"),
                    AppLanguage.Text("Resolve outstanding issues in Review preview and conflicts before committing. The database is unchanged."));
                return;
            }

            plan = next;
        }

        var finalConfirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = plan.Mode == ArchiveRestoreMode.Replace
                ? AppLanguage.Text("Confirm replacement of the selected data")
                : AppLanguage.Text("Confirm merge"),
            PrimaryButtonText = plan.Mode == ArchiveRestoreMode.Replace
                ? AppLanguage.Text("Commit replacement")
                : AppLanguage.Text("Commit merge"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock
            {
                Text = state.BuildApplyConfirmationText(),
                TextWrapping = TextWrapping.Wrap
            }
        };
        AutomationProperties.SetAutomationId(finalConfirm, "Ui4ArchiveTransferApplyDialog");
        if (await finalConfirm.ShowAsync() != ContentDialogResult.Primary) return;

        PublishProgress(
            NotificationTaskKeys.ArchiveApply,
            plan.Mode == ArchiveRestoreMode.Replace ? AppLanguage.Text("Apply Scoped Replace") : AppLanguage.Text("Apply merge"),
            AppLanguage.Text("Validating the target and restoring data…"));
        ArchiveTransferApplyOutcome outcome = await state.ApplyAsync();
        if (outcome.Result?.Status == ChangeExecutionStatus.NeedsConfirmation &&
            outcome.Result.CleanupPlan is HistoryCleanupPlan cleanup)
        {
            var cleanupDialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = AppLanguage.Text("Not enough space for undo history"),
                PrimaryButtonText = AppLanguage.Text("Allow cleanup and retry"),
                CloseButtonText = AppLanguage.Text("Cancel"),
                DefaultButton = ContentDialogButton.Close,
                Content = new TextBlock
                {
                    Text = AppLanguage.Format($"This operation needs {cleanup.RequiredBytes} bytes. Available: ") +
                        AppLanguage.Format($"{cleanup.AvailableBytes} bytes. The cleanup can reclaim ") +
                        AppLanguage.Format($"{cleanup.ReclaimableBytes} bytes by clearing the listed older undo data. ") +
                        AppLanguage.Text("Your current records are preserved."),
                    TextWrapping = TextWrapping.Wrap
                }
            };
            AutomationProperties.SetAutomationId(cleanupDialog, "Ui4ArchiveTransferCleanupDialog");
            if (await cleanupDialog.ShowAsync() == ContentDialogResult.Primary)
            {
                outcome = await state.ApplyAsync(cleanup.ConfirmationId);
            }
            else
            {
                ClearProgress(NotificationTaskKeys.ArchiveApply);
                return;
            }
        }

        if (!outcome.Succeeded)
        {
            Render();
            ReportFailure(
                NotificationTaskKeys.ArchiveApply,
                "archive.apply",
                AppLanguage.Text("Restoration was not committed"),
                outcome.Message);
            return;
        }

        LastRestoreReceipt = outcome.Receipt;
        string committedTitle = plan.Mode == ArchiveRestoreMode.Replace
            ? AppLanguage.Text("Replacement committed") : AppLanguage.Text("Merge committed");
        string? refreshError = state.Snapshot.Error;
        Exception? renderFailure = null;
        try
        {
            Render();
        }
        catch (Exception exception)
        {
            renderFailure = exception;
        }
        if (renderFailure is not null || !string.IsNullOrWhiteSpace(refreshError))
        {
            ReportWarning(
                NotificationTaskKeys.ArchiveApply,
                committedTitle,
                outcome.Message + " " + AppLanguage.Text("Reopen the page to see the latest data."),
                renderFailure);
        }
        else
        {
            PublishSuccess(
                NotificationTaskKeys.ArchiveApply,
                committedTitle,
                outcome.Message,
                AppLanguage.Text("Refresh backup list"),
                CreateReloadAction());
        }
        RestoreApplied?.Invoke(this, EventArgs.Empty);
    }

    private async void OnCancelSession(object sender, RoutedEventArgs e) =>
        await RunArchiveActionAsync(async () =>
        {
            await state.ReleaseAsync();
            Render();
        });

    private async void OnBack(object sender, RoutedEventArgs e)
    {
        await state.ReleaseAsync();
        Render();
        BackRequested?.Invoke(this, EventArgs.Empty);
    }

    private async Task RunArchiveActionAsync(Func<Task> action)
    {
        if (IsBusy) return;
        archiveActionBusy = true;
        try { await action(); }
        finally { archiveActionBusy = false; }
    }

    private void PublishProgress(string taskKey, string title, string message)
    {
        notifications.Publish(new NotificationRequest(
            NotificationSeverity.Information,
            NotificationCategory.Archive,
            title,
            message)
        {
            TaskKey = taskKey,
            IsInProgress = true
        });
    }

    private void PublishSuccess(
        string taskKey,
        string title,
        string message,
        string? actionLabel = null,
        Action? action = null)
    {
        notifications.Publish(new NotificationRequest(
            NotificationSeverity.Success,
            NotificationCategory.Archive,
            title,
            message)
        {
            TaskKey = taskKey,
            IsInProgress = false,
            ActionLabel = actionLabel,
            Action = action
        });
    }

    private void PublishWarning(
        string taskKey,
        string title,
        string message,
        string? actionLabel = null,
        Action? action = null)
    {
        notifications.Publish(new NotificationRequest(
            NotificationSeverity.Warning,
            NotificationCategory.Archive,
            title,
            message)
        {
            TaskKey = taskKey,
            IsInProgress = false,
            ActionLabel = actionLabel,
            Action = action
        });
    }

    private void ReportFailure(
        string taskKey,
        string operation,
        string title,
        string message,
        Exception? exception = null)
    {
        diagnostics.Report(new DiagnosticEvent(
            NotificationCategory.Archive,
            operation,
            title,
            message,
            DiagnosticSeverity.Error,
            exception,
            taskKey));
    }

    private void ReportWarning(
        string taskKey,
        string title,
        string message,
        Exception? exception = null)
    {
        diagnostics.Report(new DiagnosticEvent(
            NotificationCategory.Archive,
            taskKey,
            title,
            message,
            DiagnosticSeverity.Warning,
            exception,
            taskKey));
    }

    private void ClearProgress(string taskKey)
    {
        AppNotification? running = notifications.FindByTask(taskKey);
        if (running is { IsInProgress: true }) notifications.Remove(running.Id);
    }

    private Action CreateReloadAction() =>
        () => _ = ReloadArchiveAsync();

    private async Task ReloadArchiveAsync()
    {
        if (!IsLoaded) return;
        try
        {
            await state.EnterAsync();
            Render();
        }
        catch (Exception exception)
        {
            ReportWarning(
                "archive.page",
                AppLanguage.Text("Could not refresh the backup list"),
                AppLanguage.Text("The backup list could not be reloaded. Try again later."),
                exception);
        }
    }

    private Action? CreateOpenFolderAction(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            path.Contains("content://", StringComparison.OrdinalIgnoreCase) ||
            !Path.IsPathFullyQualified(path) || !File.Exists(path))
        {
            return null;
        }

        return () =>
        {
            try
            {
                if (!File.Exists(path))
                {
                    ReportWarning(
                        "archive.export.fca",
                        AppLanguage.Text("File is missing"),
                        AppLanguage.Text("The exported file was moved or deleted. Its folder could not be opened."));
                    return;
                }

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true
                });
            }
            catch (Exception exception)
            {
                ReportWarning(
                    "archive.export.fca",
                    AppLanguage.Text("Could not open the folder"),
                    AppLanguage.Text("The exported file is still saved. Open its location manually."),
                    exception);
            }
        };
    }

    private static string DescribeSavedLocation(string? path, string fileName)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            path.Contains("content://", StringComparison.OrdinalIgnoreCase) ||
            !Path.IsPathFullyQualified(path))
        {
            return AppLanguage.Format($"Selected save location / {fileName}");
        }

        string? folder = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(folder)) return fileName;
        string downloads = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) +
            Path.DirectorySeparatorChar + "Downloads";
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        string label =
            string.Equals(folder, downloads, StringComparison.OrdinalIgnoreCase) ? AppLanguage.Text("Downloads") :
            string.Equals(folder, documents, StringComparison.OrdinalIgnoreCase) ? AppLanguage.Text("Documents") :
            string.Equals(folder, desktop, StringComparison.OrdinalIgnoreCase) ? AppLanguage.Text("Desktop") :
            AppLanguage.Text("Selected folder");
        return $"{label} / {fileName}";
    }

    public sealed record AccountOption(ArchiveCatalogAccount Account)
    {
        public string Label => string.IsNullOrWhiteSpace(Account.DisplayName)
            ? Account.LegacyUid
            : $"{Account.LegacyUid} · {Account.DisplayName}";
    }

    public sealed record ReplaceScopeRow(
        ArchiveReplaceSelection Selection,
        string Label);

    public sealed record DomainOption(ArchiveReplaceDomain Domain)
    {
        public string Label => ArchiveReplaceScopeValidator.DomainLabel(Domain);
    }

    private sealed record MappingChoice(string Label, Guid? TargetArchiveId);
}
