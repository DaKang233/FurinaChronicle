// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.Collection;
using FurinaChronicle.App.Exporting;
using FurinaChronicle.App.UI.Gacha;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Core.History;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Gacha.History;
using FurinaChronicle.Services.History;
using FurinaChronicle.Services.Gacha.Portable;
using FurinaChronicle.Services.Gacha.Refreshing;
using System.ComponentModel;

namespace FurinaChronicle.App.UI.Pages;

public partial class GachaPage : ContentPage
{
    private const double MinimumAnalysisViewportHeight = 360;
    private const double MaximumAnalysisViewportHeight = 900;
    private const double AnalysisViewportHeightRatio = 0.65;
    // The detail table needs the record list to stay usable, so the analysis
    // host grows (and the outer page scrolls) while 明细表格 is the active tab.
    private const double DetailViewportHeightRatio = 0.88;
    private const double MinimumDetailViewportHeight = 480;

    private bool? loadedArchiveScope;
    private bool portableOperationRunning;
    private Task pageRestoreTask = Task.CompletedTask;
    private double lastPageHeight;
    private readonly PassportCollection passportCollection;

    private GachaPageViewModel ViewModel =>
        (GachaPageViewModel)BindingContext;

    public GachaPage(
        GachaPageViewModel viewModel,
        UserPageViewModel userPageViewModel,
        PassportCollection passportCollection)
    {
        this.passportCollection = passportCollection;
        InitializeComponent();
        SystemPicker.ItemsSource = new[]
        {
            AppLanguage.Text("Genshin Impact · Wish"),
            AppLanguage.Text("Genshin Impact · Ode"),
        };
        BindingContext = viewModel;
        viewModel.Analysis.PropertyChanged += OnAnalysisPropertyChanged;
        LoadScopePage(viewModel.Analysis.IsArchiveMode);
        if (Shell.GetTitleView(this) is UI.Controls.PassportAvatarButton avatar)
        {
            avatar.BindingContext = userPageViewModel;
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        LoadScopePage(ViewModel.Analysis.IsArchiveMode);
        // Tracked so a user action that resumes after a modal closes can wait
        // for the page reload instead of racing it.
        pageRestoreTask = ViewModel.InitializeAsync();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (height <= 0)
        {
            return;
        }

        lastPageHeight = height;
        ApplyAnalysisViewportHeight();
    }

    private void ApplyAnalysisViewportHeight()
    {
        if (lastPageHeight <= 0)
        {
            return;
        }

        bool detailMode = ViewModel.Analysis.IsDetailsVisible;
        double ratio = detailMode
            ? DetailViewportHeightRatio
            : AnalysisViewportHeightRatio;
        double minimum = detailMode
            ? MinimumDetailViewportHeight
            : MinimumAnalysisViewportHeight;
        // Never request more than the page itself plus its scrolling margin;
        // the outer ScrollView owns whatever surrounds the analysis host.
        double maximum = Math.Max(
            minimum,
            Math.Min(
                MaximumAnalysisViewportHeight,
                lastPageHeight));
        double viewportHeight = Math.Clamp(
            lastPageHeight * ratio,
            Math.Min(minimum, maximum),
            maximum);
        if (Math.Abs(GachaScopePageHost.HeightRequest - viewportHeight) >= 1)
        {
            // The fixed viewport keeps nested CollectionView controls bounded
            // while the outer ScrollView handles the whole page.
            GachaScopePageHost.HeightRequest = viewportHeight;
        }
    }

    private void OnAnalysisPropertyChanged(
        object? sender,
        PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GachaAnalysisViewModel.IsArchiveMode))
        {
            LoadScopePage(ViewModel.Analysis.IsArchiveMode);
        }

        if (e.PropertyName == nameof(GachaAnalysisViewModel.IsDetailsVisible))
        {
            ApplyAnalysisViewportHeight();
            if (ViewModel.Analysis.IsDetailsVisible)
            {
                _ = BringAnalysisHostIntoViewAsync();
            }
        }
    }

    private async Task BringAnalysisHostIntoViewAsync()
    {
        try
        {
            // The record table is the primary content of its section. Bringing
            // the analysis host to the top of the page keeps the record list
            // and the record actions reachable on narrow screens (D3).
            await Task.Yield();
            await MainThread.InvokeOnMainThreadAsync(() =>
                PageScroll.ScrollToAsync(
                    GachaScopePageHost,
                    ScrollToPosition.Start,
                    animated: true));
        }
        catch (Exception)
        {
            // Scrolling is best effort and must never break navigation.
        }
    }

    private void LoadScopePage(bool archiveMode)
    {
        if (loadedArchiveScope == archiveMode &&
            GachaScopePageHost.Content is not null)
        {
            return;
        }

        ReleaseScopePage();
        ContentView page = archiveMode
            ? new ArchiveGachaView()
            : new AccountGachaView();
        page.BindingContext = ViewModel.Analysis;
        GachaScopePageHost.Content = page;
        loadedArchiveScope = archiveMode;
    }

    private void ReleaseScopePage()
    {
        if (GachaScopePageHost.Content is not ContentView oldPage)
        {
            return;
        }

        oldPage.BindingContext = null;
        GachaScopePageHost.Content = null;
        loadedArchiveScope = null;
    }

    private async void OnArchiveSelectionChanged(
        object? sender,
        EventArgs e)
    {
        if (sender is not Picker picker)
        {
            return;
        }

        await ViewModel.SelectArchiveAsync(
            picker.SelectedItem as PlayerArchive);
    }

    private async void OnSystemSelectionChanged(object? sender, EventArgs e)
    {
        if (BindingContext is not GachaPageViewModel model ||
            sender is not Picker picker || picker.SelectedIndex is not (0 or 1) ||
            picker.SelectedIndex == model.Analysis.SystemIndex) return;

        await model.SelectSystemAsync(picker.SelectedIndex == 1 ? GachaSystem.Ode : GachaSystem.Prayer);
        if (picker.SelectedIndex != model.Analysis.SystemIndex)
            picker.SelectedIndex = model.Analysis.SystemIndex;
    }

    private async void OnAccountSelectionChanged(
        object? sender,
        EventArgs e)
    {
        if (sender is not Picker picker)
        {
            return;
        }

        await ViewModel.SelectAccountAsync(
            picker.SelectedItem as GameAccount);
    }

    private async Task RefreshFromPassportAsync()
    {
        Guid? archiveId = ViewModel.SelectedArchive?.Id;
        GachaSystem system = ViewModel.Analysis.ActiveSystem;
        bool fullImport = ViewModel.IsFullImportMode;
        using var request = new CancellationTokenSource();
        bool presentingChooser = false;
        void CancelWhenLeaving(object? sender, EventArgs args)
        {
            if (!presentingChooser) request.Cancel();
        }
        Disappearing += CancelWhenLeaving;
        try
        {
            var (choice, error) = await PassportCollectionDialog.ChooseAsync(this, passportCollection,
                PassportCollectionAccess.Gacha, request.Token, isVisible => presentingChooser = isVisible);
            await pageRestoreTask.WaitAsync(request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (choice is null)
            {
                if (error is not null)
                    await DisplayAlertAsync(AppLanguage.Text("Refresh records"), error, AppLanguage.Text("OK"));
                return;
            }

            if (archiveId is null && !await DisplayAlertAsync(AppLanguage.Text("Create archive"),
                AppLanguage.Text("If records are found, a new archive will be created to save them."),
                AppLanguage.Text("Create archive"), AppLanguage.Text("Cancel"))) return;
            if (!await ConfirmFullImportAsync(AppLanguage.Text("Refresh with a signed-in account"), fullImport)) return;
            request.Token.ThrowIfCancellationRequested();

            var selection = new GachaPageViewModel.PassportRefreshSelection(choice, archiveId, system, fullImport);
            Disappearing -= CancelWhenLeaving;
            await RunRefreshWithProgressAsync(() => ViewModel.RefreshGachaAsync(GachaRefreshSource.SToken,
                passportSelection: selection));
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
                await DisplayAlertAsync(AppLanguage.Text("Refresh records"),
                    AppLanguage.Text("Collection did not complete. Check your sign-in and connection, then try again."), AppLanguage.Text("OK"));
        }
        finally
        {
            Disappearing -= CancelWhenLeaving;
        }
    }

    private async Task RefreshFromWebCacheAsync()
    {
        string? path = await DisplayPromptAsync(
            AppLanguage.Text("Refresh from web cache"),
            AppLanguage.Text("On Windows, enter the Genshin Impact installation folder or the path to its executable."),
            AppLanguage.Text("Refresh"),
            AppLanguage.Text("Cancel"),
            placeholder: @"C:\Games\Genshin Impact game");
        if (!string.IsNullOrWhiteSpace(path))
        {
            await RunRefreshWithProgressAsync(() =>
                ViewModel.RefreshGachaAsync(
                    GachaRefreshSource.WindowsWebCache,
                    gameInstallationPath: path));
        }
    }

    private async Task RefreshFromLinkAsync()
    {
        string? url = await DisplayPromptAsync(
            AppLanguage.Text("Enter a gacha history URL"),
            ViewModel.Analysis.IsOde
                ? AppLanguage.Text("Enter an Ode history page URL or a getBeyondGachaLog URL.")
                : AppLanguage.Text("Enter a Wish history page URL or a getGachaLog URL."),
            AppLanguage.Text("Refresh"),
            AppLanguage.Text("Cancel"),
            placeholder: "https://...");
        if (!string.IsNullOrWhiteSpace(url))
        {
            await RunRefreshWithProgressAsync(() =>
                ViewModel.RefreshGachaAsync(
                    GachaRefreshSource.ManualUrl,
                    manualUrl: url));
        }
    }

    private async Task RunRefreshWithProgressAsync(Func<Task> refresh)
    {
        if (ViewModel.IsBusy)
        {
            return;
        }

        if (OperatingSystem.IsAndroid())
        {
            var progressPage = new GachaRefreshProgressPage(ViewModel);
            await Navigation.PushModalAsync(progressPage, animated: true);
            try
            {
                await refresh();
                // A failed refresh keeps the progress page (and its failure
                // reason) visible until the user dismisses it (D1). Successful
                // refreshes keep closing the progress page as before.
                if (ViewModel.IsRefreshFailed)
                {
                    await progressPage.WaitForCloseAsync();
                }
            }
            finally
            {
                if (Navigation.ModalStack.Contains(progressPage))
                {
                    await Navigation.PopModalAsync(animated: true);
                }
            }
            return;
        }

        Shell? shell = Shell.Current;
        FlyoutBehavior? previousBehavior = shell?.FlyoutBehavior;
        try
        {
            RefreshProgressOverlay.IsVisible = true;
            if (shell is not null)
            {
                shell.FlyoutBehavior = FlyoutBehavior.Disabled;
            }
            await refresh();
        }
        finally
        {
            RefreshProgressOverlay.IsVisible = false;
            if (shell is not null && previousBehavior is FlyoutBehavior behavior)
            {
                shell.FlyoutBehavior = behavior;
            }
        }
    }

    private async Task ImportPortableAsync()
    {
        if (portableOperationRunning || ViewModel.IsBusy)
        {
            return;
        }
        portableOperationRunning = true;
        Shell? shell = Shell.Current;
        FlyoutBehavior? previousBehavior = shell?.FlyoutBehavior;
        BeginPortableImportUi(
            AppLanguage.Text("Selecting a Portable file"),
            AppLanguage.Text("Select the Furina Gacha Portable ZIP file to import."));
        if (shell is not null)
        {
            shell.FlyoutBehavior = FlyoutBehavior.Disabled;
        }
        try
        {
            FileResult? file = await FilePicker.Default.PickAsync(
                new PickOptions
                {
                    PickerTitle = AppLanguage.Text("Select a Furina Gacha Portable ZIP")
                });
            if (file is null)
            {
                return;
            }

            SetPortableProgress(
                AppLanguage.Text("Selecting an import destination"),
                AppLanguage.Text("Choose how to match the selected file to an archive."));

            string automatic = AppLanguage.Text("Match by archive name");
            string selected = AppLanguage.Text("Import to the selected archive");
            string create = AppLanguage.Text("Create an archive with the source name");
            string[] choices = ViewModel.SelectedArchive is null
                ? [automatic, create]
                : [automatic, selected, create];
            string? targetMode = await DisplayActionSheetAsync(
                AppLanguage.Text("Select an import destination"),
                AppLanguage.Text("Cancel"),
                destruction: null,
                choices);
            if (targetMode is null || targetMode == AppLanguage.Text("Cancel"))
            {
                return;
            }
            Guid? targetArchiveId = targetMode == selected
                ? ViewModel.SelectedArchive?.Id
                : null;
            bool createNew = targetMode == create;
            SetPortableProgress(
                AppLanguage.Text("Reading and verifying Portable data"),
                AppLanguage.Text("Validating and indexing data for preview. Large archives may take a while."));
            await using Stream source = await file.OpenReadAsync();
            await using GachaPortableImportSession session =
                await ViewModel.PreparePortableImportAsync(
                    source,
                    targetArchiveId,
                    createNew);

            if (session.Plan.Archive.Kind ==
                GachaPortableArchivePlanKind.RequiresSelection)
            {
                string candidateSummary = session.Plan.Archive.Candidates.Count == 0
                    ? AppLanguage.Text("No exact or similar archive names were found.")
                    : string.Join(
                        "\n",
                        session.Plan.Archive.Candidates.Take(8).Select(
                            candidate =>
                                $"• {candidate.Name}" +
                                (candidate.IsExactMatch ? AppLanguage.Text(" (exact match)") : AppLanguage.Text(" (similar name)"))));
                string[] mappingChoices = ViewModel.SelectedArchive is null
                    ? [create]
                    : [selected, create];
                SetPortableProgress(
                    AppLanguage.Text("Confirm archive mapping"),
                    AppLanguage.Text("Select the archive to refresh the import preview."));
                string? mapping = await DisplayActionSheetAsync(
                    AppLanguage.Format($"Source archive: {session.Package.SourceArchive.Name}\n{candidateSummary}"),
                    AppLanguage.Text("Cancel"),
                    destruction: null,
                    mappingChoices);
                if (mapping is null || mapping == AppLanguage.Text("Cancel"))
                {
                    return;
                }
                SetPortableProgress(
                    AppLanguage.Text("Regenerating import preview"),
                    AppLanguage.Text("Checking accounts, conflicts, and records in the newly selected archive."));
                await ViewModel.ReplanPortableImportAsync(
                    session,
                    mapping == selected ? ViewModel.SelectedArchive?.Id : null,
                    mapping == create);
            }

            if (!session.Plan.CanApply)
            {
                string conflicts = string.Join(
                    "\n",
                    session.Plan.Accounts
                        .SelectMany(account => account.Conflicts)
                        .Take(12)
                        .Select(conflict =>
                            $"{(GachaSystems.IsOdeId(conflict.ExternalRecordId) ? AppLanguage.Text("Ode") : AppLanguage.Text("Wish"))} " +
                            $"{GachaSystems.SourceId(conflict.ExternalRecordId)} · " +
                            string.Join("、", conflict.DifferentFields)));
                await DisplayAlertAsync(
                    AppLanguage.Text("Could not apply Portable import"),
                    session.Plan.Preview.ConflictCount > 0
                        ? session.Plan.Mode == GachaPortableApplyMode.AddOnly
                            ? AppLanguage.Format($"{session.Plan.Preview.ConflictCount} conflicting records cannot be overwritten in add-only mode.\n{conflicts}")
                            : AppLanguage.Format($"{session.Plan.Preview.ConflictCount} conflicts cannot be safely overwritten.\n{conflicts}")
                        : AppLanguage.Text("The archive or shared identity mapping still conflicts. Select a different destination and preview again."),
                    AppLanguage.Text("OK"));
                return;
            }

            bool infrastructureChanges =
                session.Plan.Archive.Kind ==
                    GachaPortableArchivePlanKind.CreateNew ||
                session.Plan.Preview.AccountCreateCount > 0 ||
                session.Plan.Preview.AliasCount > 0;
            string undoNotice = infrastructureChanges
                ? AppLanguage.Text("This import creates archives, accounts, or identity aliases and may not be fully reversible.")
                : AppLanguage.Text("This import updates records in existing accounts. The current undo limit applies.");
            string overwriteNotice = session.Plan.Mode ==
                GachaPortableApplyMode.ReplaceExisting
                    ? AppLanguage.Text("Overwrite mode replaces matching records in the preview and keeps local records outside the import.")
                    : AppLanguage.Text("Add-only mode keeps existing records with differing values.");
            SetPortableProgress(
                AppLanguage.Text("Waiting for import confirmation"),
                AppLanguage.Text("Review new, overwritten, and retained records, along with undo details."));
            bool confirmed = await DisplayAlertAsync(
                AppLanguage.Text("Confirm Portable import"),
                AppLanguage.Format($"{ViewModel.PortableSummary}\n{overwriteNotice}\n{undoNotice}\nSource information is retained. The app records the local import separately."),
                AppLanguage.Text("Import"),
                AppLanguage.Text("Cancel"));
            if (!confirmed)
            {
                return;
            }

            IReadOnlyList<TombstoneReintroductionConfirmation>? reintroductions = null;
            Guid? cleanupConfirmation = null;
            SetPortableProgress(
                AppLanguage.Text("Applying Portable data"),
                AppLanguage.Format($"Writing {session.Plan.Preview.AddCount} new records and ") +
                AppLanguage.Format($"{session.Plan.Preview.ReplaceCount} replacements as one transaction."));
            GachaPortableApplyResult result =
                await ViewModel.ApplyPortableImportAsync(session);
            if (result.Status == ChangeExecutionStatus.Suppressed)
            {
                IReadOnlyList<TombstoneReintroductionWarning> warnings =
                    result.ReintroductionWarnings ??
                    (result.ReintroductionWarning is null
                        ? []
                        : [result.ReintroductionWarning]);
                SetPortableProgress(
                    AppLanguage.Text("Previously deleted records found"),
                    AppLanguage.Text("Confirm if you want to restore the deleted records."));
                bool restoreConfirmed = await DisplayAlertAsync(
                    AppLanguage.Text("Restore permanently deleted records"),
                    AppLanguage.Format($"This file includes {warnings.Count} records that were permanently deleted from this archive. Restore them for this import only?"),
                    AppLanguage.Text("Restore records"),
                    AppLanguage.Text("Cancel"));
                if (!restoreConfirmed)
                {
                    return;
                }
                reintroductions = warnings.Select(warning =>
                    new TombstoneReintroductionConfirmation(
                        warning.TombstoneKey,
                        warning.TombstoneVersion,
                        warning.Reference)).ToArray();
                SetPortableProgress(
                    AppLanguage.Text("Restoring confirmed records"),
                    AppLanguage.Text("Verifying deletion markers and restoring the records in one transaction."));
                result = await ViewModel.ApplyPortableImportAsync(
                    session,
                    reintroductions);
            }
            if (result.Status == ChangeExecutionStatus.NeedsConfirmation &&
                result.CleanupPlan is not null)
            {
                HistoryCleanupPlan plan = result.CleanupPlan;
                SetPortableProgress(
                    AppLanguage.Text("Confirm storage cleanup"),
                    AppLanguage.Text("Remove older undo entries while keeping saved records and revisions."));
                bool cleanupConfirmed = await DisplayAlertAsync(
                    AppLanguage.Text("Remove older undo entries"),
                    AppLanguage.Format($"Continuing requires removing {plan.Candidates.Count} older undo entries (about {plan.ReclaimableBytes} bytes). Revisions are kept."),
                    AppLanguage.Text("Clean up and continue"),
                    AppLanguage.Text("Cancel"));
                if (!cleanupConfirmed)
                {
                    return;
                }
                cleanupConfirmation = plan.ConfirmationId;
                SetPortableProgress(
                    AppLanguage.Text("Cleaning up and continuing the import"),
                    AppLanguage.Text("Checking capacity, removing confirmed undo entries, and importing Portable data in one transaction."));
                result = await ViewModel.ApplyPortableImportAsync(
                    session,
                    reintroductions,
                    cleanupConfirmation);
            }

            string resultMessage = result.Status switch
            {
                ChangeExecutionStatus.Applied =>
                    AppLanguage.Format($"Imported {result.InsertedRecordCount}, updated {result.UpdatedRecordCount}, kept {result.SkippedRecordCount}."),
                ChangeExecutionStatus.NoOp =>
                    AppLanguage.Text("These records are already present."),
                ChangeExecutionStatus.AlreadyCommitted =>
                    AppLanguage.Text("This operation has already been applied."),
                ChangeExecutionStatus.Conflict =>
                    result.ConflictReason ?? AppLanguage.Text("The destination changed after preview. Select the file and preview again."),
                _ => result.ConflictReason ?? result.Status.ToString()
            };
            await DisplayAlertAsync(AppLanguage.Text("Portable import results"), resultMessage, AppLanguage.Text("OK"));
            if (result.Status is ChangeExecutionStatus.Applied or
                ChangeExecutionStatus.AlreadyCommitted)
            {
                EndPortableImportUi();
                await ViewModel.InitializeAsync();
            }
        }
        catch (OperationCanceledException)
        {
            ViewModel.PortableSummary = AppLanguage.Text("Portable operation canceled.");
        }
        catch (Exception exception)
        {
            await DisplayAlertAsync(AppLanguage.Text("Portable import failed"), exception.Message, AppLanguage.Text("OK"));
        }
        finally
        {
            EndPortableImportUi();
            if (shell is not null && previousBehavior is FlyoutBehavior behavior)
            {
                shell.FlyoutBehavior = behavior;
            }
            portableOperationRunning = false;
        }
    }

    protected override bool OnBackButtonPressed()
    {
        return ViewModel.IsPortableImportRunning ||
            base.OnBackButtonPressed();
    }

    private void BeginPortableImportUi(string title, string detail)
    {
        ViewModel.PortableProgressTitle = title;
        ViewModel.PortableProgressDetail = detail;
        ViewModel.IsBusy = true;
        ViewModel.IsPortableImportRunning = true;
    }

    private void SetPortableProgress(string title, string detail)
    {
        ViewModel.PortableProgressTitle = title;
        ViewModel.PortableProgressDetail = detail;
    }

    private void EndPortableImportUi()
    {
        ViewModel.IsPortableImportRunning = false;
        ViewModel.IsBusy = false;
    }

    private async Task ExportPortableAsync()
    {
        if (portableOperationRunning || !await CanBeginExportAsync())
        {
            return;
        }
        portableOperationRunning = true;
        GachaPortableExportArtifact? artifact = null;
        try
        {
            artifact = await ViewModel.CreatePortableArchiveExportAsync();
            await using var source = new FileStream(
                artifact.TemporaryPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            ExportSaveResult saved =
                await PlatformExportFileSaver.Default.SaveAsync(
                    $"furina-gacha-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.zip",
                    source);
            if (saved.IsCanceled)
            {
                ViewModel.PortableSummary = AppLanguage.Text("Export canceled.");
                return;
            }
            if (!saved.IsSuccessful)
            {
                throw saved.Exception ?? new IOException(AppLanguage.Text("Could not save the Portable file."));
            }
            ViewModel.PortableSummary =
                AppLanguage.Format($"Portable export saved for {artifact.Result.AccountCount} accounts, ") +
                AppLanguage.Format($"{artifact.Result.RecordCount} records. Location: {saved.FilePath ?? AppLanguage.Text("Managed by the system file provider")}.");
            await DisplayAlertAsync(
                AppLanguage.Text("Portable export complete"),
                ViewModel.PortableSummary,
                AppLanguage.Text("OK"));
        }
        catch (Exception exception)
        {
            await DisplayAlertAsync(AppLanguage.Text("Portable export failed"), exception.Message, AppLanguage.Text("OK"));
        }
        finally
        {
            if (artifact is not null && File.Exists(artifact.TemporaryPath))
            {
                File.Delete(artifact.TemporaryPath);
            }
            portableOperationRunning = false;
        }
    }

    private async Task ImportFromTeyvatHelperAsync()
    {
        string automaticOption = AppLanguage.Text("Automatically import for the selected character (Mainland China)");
        string manualOption = AppLanguage.Text("Enter UID and gacha history URL");
        string? option = await DisplayActionSheetAsync(
            AppLanguage.Text("Import from Teyvat Helper"),
            AppLanguage.Text("Cancel"),
            destruction: null,
            automaticOption,
            manualOption);

        if (option == automaticOption)
        {
            if (!ViewModel.CanAutomaticallyImportFromTeyvatHelper)
            {
                await DisplayAlertAsync(
                    AppLanguage.Text("Could not import automatically"),
                    AppLanguage.Text("Automatic import requires a selected Mainland China character and an account signed in with SToken and MID. You can also enter the UID and history URL manually."),
                    AppLanguage.Text("OK"));
                return;
            }

            bool confirmed = await DisplayAlertAsync(
                AppLanguage.Text("Privacy notice"),
                AppLanguage.Format($"A new temporary gacha history URL will be created for character {ViewModel.SelectedPassportRoleUid} and sent with the UID to the third-party website lelaer.com. Continue?"),
                AppLanguage.Text("Continue"),
                AppLanguage.Text("Cancel"));
            if (confirmed)
            {
                if (await ConfirmFullImportAsync(AppLanguage.Text("Teyvat Helper data")))
                {
                    await ViewModel.ImportFromTeyvatHelperAutomaticallyAsync();
                }
            }

            return;
        }

        if (option != manualOption)
        {
            return;
        }

        string? uid = await DisplayPromptAsync(
            title: AppLanguage.Text("Import manually from Teyvat Helper"),
            message: AppLanguage.Text("Enter the Genshin Impact UID to import."),
            accept: AppLanguage.Text("Next"),
            cancel: AppLanguage.Text("Cancel"),
            placeholder: AppLanguage.Text("Genshin Impact UID"),
            maxLength: 10,
            keyboard: Keyboard.Numeric,
            initialValue: ViewModel.SelectedPassportRoleUid ?? string.Empty);
        if (string.IsNullOrWhiteSpace(uid))
        {
            return;
        }

        string? gachaUrl = await DisplayPromptAsync(
            title: AppLanguage.Text("Import manually from Teyvat Helper"),
            message: AppLanguage.Text("Enter a valid gacha history URL with an authkey."),
            accept: AppLanguage.Text("Next"),
            cancel: AppLanguage.Text("Cancel"),
            placeholder: "https://...");
        if (string.IsNullOrWhiteSpace(gachaUrl))
        {
            return;
        }

        bool manualConfirmed = await DisplayAlertAsync(
            AppLanguage.Text("Privacy notice"),
            AppLanguage.Text("Your UID and history URL will be sent to the third-party website lelaer.com. Continue?"),
            AppLanguage.Text("Import"),
            AppLanguage.Text("Cancel"));
        if (manualConfirmed)
        {
            if (await ConfirmFullImportAsync(AppLanguage.Text("Teyvat Helper data")))
            {
                await ViewModel.ImportFromTeyvatHelperManuallyAsync(
                    uid,
                    gachaUrl);
            }
        }
    }

    private async Task ImportIntoArchiveAsync()
    {
        try
        {
            await PickAndImportUigfAsync(
                importIntoSelectedAccount: false);
        }
        catch (Exception exception)
        {
            await DisplayAlertAsync(
                AppLanguage.Text("Could not open the file"),
                exception.Message,
                AppLanguage.Text("OK"));
        }
    }

    private async Task ImportIntoSelectedAccountAsync()
    {
        if (ViewModel.SelectedArchive is null ||
            ViewModel.SelectedAccount is null)
        {
            await DisplayAlertAsync(
                AppLanguage.Text("Could not import"),
                AppLanguage.Text("Select an archive and a game account first."),
                AppLanguage.Text("OK"));
            return;
        }

        try
        {
            await PickAndImportUigfAsync(
                importIntoSelectedAccount: true);
        }
        catch (Exception exception)
        {
            await DisplayAlertAsync(
                AppLanguage.Text("Could not open the file"),
                exception.Message,
                AppLanguage.Text("OK"));
        }
    }

    private async Task PickAndImportUigfAsync(
        bool importIntoSelectedAccount)
    {
        var jsonFileTypes = new FilePickerFileType(
            new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                [DevicePlatform.WinUI] = [".json"],
                [DevicePlatform.Android] =
                    ["application/json", "text/json", "application/octet-stream"]
            });

        FileResult? file = await FilePicker.Default.PickAsync(
            new PickOptions
            {
                PickerTitle = AppLanguage.Text("Select a UIGF JSON file"),
                FileTypes = jsonFileTypes
            });

        if (file is null)
        {
            return;
        }

        if (!await ConfirmFullImportAsync(AppLanguage.Text("UIGF file")))
        {
            return;
        }

        await using Stream stream = await file.OpenReadAsync();
        if (importIntoSelectedAccount)
        {
            await ViewModel.ImportUigfIntoSelectedAccountAsync(
                stream,
                file.FileName);
        }
        else
        {
            await ViewModel.ImportUigfIntoArchiveAsync(
                stream,
                file.FileName);
        }
    }

    private async Task<bool> ConfirmFullImportAsync(string sourceName, bool? fullImport = null)
    {
        if (!(fullImport ?? ViewModel.IsFullImportMode))
        {
            return true;
        }

        return await DisplayAlertAsync(
            AppLanguage.Text("Confirm overwrite import"),
            AppLanguage.Format($"Overwrite matching account and record IDs with {sourceName}? Revisions and local records outside the import are kept."),
            AppLanguage.Text("Overwrite and import"),
            AppLanguage.Text("Cancel"));
    }

    private async Task ExportArchiveUigfAsync()
    {
        await ExportUigfAsync(lockedAccountId: null);
    }

    private async Task ExportAccountUigfAsync()
    {
        if (ViewModel.SelectedAccount is null)
        {
            await DisplayAlertAsync(
                AppLanguage.Text("Could not export"),
                AppLanguage.Text("Select an account first."),
                AppLanguage.Text("OK"));
            return;
        }

        await ExportUigfAsync(ViewModel.SelectedAccount?.Id);
    }

    private async Task ExportArchiveTableAsync()
    {
        await ExportTableAsync(lockedAccountId: null);
    }

    private async Task ExportAccountTableAsync()
    {
        if (ViewModel.SelectedAccount is null)
        {
            await DisplayAlertAsync(
                AppLanguage.Text("Could not export"),
                AppLanguage.Text("Select an account first."),
                AppLanguage.Text("OK"));
            return;
        }

        await ExportTableAsync(ViewModel.SelectedAccount?.Id);
    }

    private async Task ExportUigfAsync(Guid? lockedAccountId)
    {
        if (!await CanBeginExportAsync())
        {
            return;
        }

        try
        {
            var optionsPage = new UigfExportOptionsPage(
                ViewModel.Accounts.ToArray(),
                lockedAccountId);
            await Navigation.PushModalAsync(
                new NavigationPage(optionsPage));
            UigfExportDialogResult? selection =
                await optionsPage.WaitForResultAsync();
            if (selection is null)
            {
                return;
            }

            // Closing the options modal made the page reload; queue the export
            // behind that reload instead of racing it (D4).
            await pageRestoreTask;
            using GachaExportFile? file =
                await ViewModel.CreateUigfExportAsync(
                    selection.GameAccountIds,
                    selection.Options);
            if (file is null)
            {
                await ShowExportNotProducedAsync();
                return;
            }

            await SaveExportFileAsync(file);
        }
        catch (OperationCanceledException)
        {
            // The user canceled the system save picker.
        }
        catch (Exception exception)
        {
            await DisplayAlertAsync(
                AppLanguage.Text("Export failed"),
                exception.Message,
                AppLanguage.Text("OK"));
        }
    }

    private async Task ExportTableAsync(Guid? lockedAccountId)
    {
        if (!await CanBeginExportAsync())
        {
            return;
        }

        try
        {
            var optionsPage = new TableExportOptionsPage(
                ViewModel.Accounts.ToArray(),
                lockedAccountId);
            await Navigation.PushModalAsync(
                new NavigationPage(optionsPage));
            TableExportDialogResult? selection =
                await optionsPage.WaitForResultAsync();
            if (selection is null)
            {
                return;
            }

            // Closing the options modal made the page reload; queue the export
            // behind that reload instead of racing it (D4).
            await pageRestoreTask;
            using GachaExportFile? file =
                await ViewModel.CreateTableExportAsync(
                    selection.GameAccountIds,
                    selection.Options);
            if (file is null)
            {
                await ShowExportNotProducedAsync();
                return;
            }

            await SaveExportFileAsync(file);
        }
        catch (OperationCanceledException)
        {
            // The user canceled the system save picker.
        }
        catch (Exception exception)
        {
            await DisplayAlertAsync(
                AppLanguage.Text("Export failed"),
                exception.Message,
                AppLanguage.Text("OK"));
        }
    }

    private async Task<bool> CanBeginExportAsync()
    {
        if (ViewModel.SelectedArchive is null)
        {
            await DisplayAlertAsync(
                AppLanguage.Text("Could not export"),
                AppLanguage.Text("Select an archive first."),
                AppLanguage.Text("OK"));
            return false;
        }

        if (ViewModel.Accounts.Count == 0)
        {
            await DisplayAlertAsync(
                AppLanguage.Text("Could not export"),
                AppLanguage.Text("The selected archive has no accounts to export."),
                AppLanguage.Text("OK"));
            return false;
        }

        return true;
    }

    private Task ShowExportNotProducedAsync() =>
        DisplayAlertAsync(
            AppLanguage.Text("Export failed"),
            AppLanguage.Text("Could not generate the export file. Try again or reload the page."),
            AppLanguage.Text("OK"));

    private async Task SaveExportFileAsync(GachaExportFile file)
    {
        ExportSaveResult result =
            await PlatformExportFileSaver.Default.SaveAsync(
                file.FileName,
                file.Content);
        if (result.IsCanceled)
        {
            return;
        }
        if (!result.IsSuccessful)
        {
            throw result.Exception ??
                new IOException(AppLanguage.Text("Could not save the export file."));
        }

        ViewModel.NotifyExportSaved(result.FilePath);
        await DisplayAlertAsync(
            AppLanguage.Text("Export complete"),
            AppLanguage.Format($"Exported {file.Result.AccountCount} accounts, ") +
            AppLanguage.Format($"{file.Result.RecordCount} records.\n") +
            AppLanguage.Format($"Location: {result.FilePath ?? AppLanguage.Text("Managed by the system file provider")}"),
            AppLanguage.Text("OK"));
    }
}
