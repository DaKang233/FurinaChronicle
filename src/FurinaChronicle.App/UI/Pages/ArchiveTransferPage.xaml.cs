// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using System.ComponentModel;
using FurinaChronicle.App.Exporting;
using FurinaChronicle.App.ViewModels;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Services.Archives.Portable;
using FurinaChronicle.Services.History;

namespace FurinaChronicle.App.UI.Pages;

public partial class ArchiveTransferPage : ContentPage
{
    private static string CancelOption => AppLanguage.Text("Cancel");
    private bool changingSettings;

    private ArchiveTransferPageViewModel ViewModel =>
        (ArchiveTransferPageViewModel)BindingContext;

    public ArchiveTransferPage(
        ArchiveTransferPageViewModel viewModel,
        UserPageViewModel userPageViewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
#if ANDROID
        Avatar.BindingContext = userPageViewModel;
        Mode.Configure(index =>
        {
            ExportSection.IsVisible = index == 0;
            RestoreSection.IsVisible = index == 1;
            if (TransferScroll.IsLoaded) _ = TransferScroll.ScrollToAsync(0, 0, false);
        }, AppLanguage.Text("Export"), AppLanguage.Text("Restore"));
#else
        if (Shell.GetTitleView(this) is UI.Controls.PassportAvatarButton avatar)
        {
            avatar.BindingContext = userPageViewModel;
        }
#endif
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        ViewModel.PropertyChanged -= OnBusyChangedWhileAway;
        if (ViewModel.IsBusy)
        {
            return;
        }
        try
        {
            await ViewModel.InitializeAsync();
        }
        catch (Exception exception)
        {
            ViewModel.CompleteOperation(
                AppLanguage.Text("Could not load backup and restore status."),
                exception.Message);
        }
    }

    protected override async void OnDisappearing()
    {
        base.OnDisappearing();
        ViewModel.PropertyChanged -= OnBusyChangedWhileAway;
        if (ViewModel.IsBusy)
        {
            ViewModel.PropertyChanged += OnBusyChangedWhileAway;
            return;
        }
        await ViewModel.ReleaseInactiveSessionAsync();
    }

    private async void OnBusyChangedWhileAway(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ArchiveTransferPageViewModel.IsBusy) && !ViewModel.IsBusy)
        {
            ViewModel.PropertyChanged -= OnBusyChangedWhileAway;
            await ViewModel.ReleaseInactiveSessionAsync();
        }
    }

    private async void OnExportArchiveClicked(object? sender, EventArgs e)
    {
        if (!ViewModel.TryBeginOperation(AppLanguage.Text("Creating a consistent full archive…")))
        {
            return;
        }
        await ExportArtifactAsync(
            () => ViewModel.CreateArchiveExportAsync(),
            AppLanguage.Text("Full archive"));
    }

    private async void OnExportDomainPortableClicked(
        object? sender,
        EventArgs e)
    {
        if (!ViewModel.TryBeginOperation(AppLanguage.Text("Creating a category Portable export…")))
        {
            return;
        }
        await ExportArtifactAsync(
            () => ViewModel.CreateDomainExportAsync(markdown: false),
            AppLanguage.Text("Category Portable"));
    }

    private async void OnExportDomainMarkdownClicked(
        object? sender,
        EventArgs e)
    {
        if (!ViewModel.TryBeginOperation(AppLanguage.Text("Creating a category Markdown export…")))
        {
            return;
        }
        await ExportArtifactAsync(
            () => ViewModel.CreateDomainExportAsync(markdown: true),
            AppLanguage.Text("Category Markdown"));
    }

    private async void OnExportGachaSummaryClicked(
        object? sender,
        EventArgs e)
    {
        if (!ViewModel.TryBeginOperation(AppLanguage.Text("Creating the gacha Markdown summary…")))
        {
            return;
        }
        await ExportArtifactAsync(
            () => ViewModel.CreateGachaMarkdownAsync(includeDetails: false),
            AppLanguage.Text("Gacha Markdown summary"));
    }

    private async void OnExportGachaDetailsClicked(
        object? sender,
        EventArgs e)
    {
        if (!ViewModel.TryBeginOperation(AppLanguage.Text("Creating the detailed gacha Markdown report…")))
        {
            return;
        }
        await ExportArtifactAsync(
            () => ViewModel.CreateGachaMarkdownAsync(includeDetails: true),
            AppLanguage.Text("Gacha Markdown details"));
    }

    private async Task ExportArtifactAsync(
        Func<Task<ArchiveTransferExportArtifact>> create,
        string title)
    {
        try
        {
            await using ArchiveTransferExportArtifact artifact = await create();
            await using var source = new FileStream(
                artifact.TemporaryPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            ExportSaveResult saved =
                await PlatformExportFileSaver.Default.SaveAsync(
                    artifact.FileName,
                    source);
            if (saved.IsCanceled)
            {
                ViewModel.CompleteOperation(
                    AppLanguage.Text("Export canceled. The temporary file was removed."));
                return;
            }
            if (!saved.IsSuccessful)
            {
                throw saved.Exception ??
                    new IOException(AppLanguage.Text("The system file provider could not save the export."));
            }

            string location = string.IsNullOrWhiteSpace(saved.FilePath)
                ? AppLanguage.Text("Managed by the system file provider")
                : saved.FilePath;
            string message = AppLanguage.Format($"{artifact.Summary}{Environment.NewLine}Location: {location}");
            ViewModel.CompleteOperation(AppLanguage.Format($"{title} saved."));
            await DisplayAlertAsync(AppLanguage.Format($"{title} complete"), message, AppLanguage.Text("OK"));
        }
        catch (Exception exception)
        {
            ViewModel.CompleteOperation(AppLanguage.Format($"{title} failed."), exception.Message);
            await DisplayAlertAsync(AppLanguage.Format($"{title} failed"), exception.Message, AppLanguage.Text("OK"));
        }
    }

    private async void OnOpenArchiveClicked(object? sender, EventArgs e)
    {
        if (!ViewModel.TryBeginOperation(AppLanguage.Text("Selecting a full archive…")))
        {
            return;
        }

        try
        {
            FileResult? file = await FilePicker.Default.PickAsync(
                new PickOptions
                {
                    PickerTitle = AppLanguage.Text("Select a full Furina archive"),
                    FileTypes = ArchiveFileTypes()
                });
            if (file is null)
            {
                ViewModel.CompleteOperation(AppLanguage.Text("File selection canceled."));
                return;
            }

            await using (Stream source = await file.OpenReadAsync())
            {
                await ViewModel.StageRestoreAsync(source);
            }

            string mergeOption = AppLanguage.Text("Merge into existing archive");
            string replaceOption = AppLanguage.Text("Replace selected data");
            string? selectedMode = await DisplayActionSheetAsync(
                AppLanguage.Text("Select a restore mode"),
                CancelOption,
                destruction: null,
                mergeOption,
                replaceOption);
            if (selectedMode is null || selectedMode == CancelOption)
            {
                await ViewModel.ReleaseRestoreSessionAsync();
                ViewModel.CompleteOperation(
                    AppLanguage.Text("Restore preview canceled."));
                return;
            }

            if (selectedMode == replaceOption)
            {
                ArchiveReplaceSelection? selection =
                    await SelectReplaceScopeAsync();
                if (selection is null)
                {
                    await ViewModel.ReleaseRestoreSessionAsync();
                    ViewModel.CompleteOperation(
                        AppLanguage.Text("No replacement scope was selected."));
                    return;
                }
                await ViewModel.PlanRestoreAsync(
                    ArchiveRestoreMode.Replace,
                    selection);
            }
            else
            {
                await ViewModel.PlanRestoreAsync(ArchiveRestoreMode.Merge);
            }

            if (!await ResolveMappingsAsync())
            {
                ViewModel.CompleteOperation(
                    AppLanguage.Text("Mapping selection canceled."));
                return;
            }

            ViewModel.CompleteOperation(
                ViewModel.CurrentPlan?.CanApply == true
                    ? AppLanguage.Text("The preview is ready for confirmation.")
                    : AppLanguage.Text("The preview is ready. Review conflicts and confirmations."));
        }
        catch (Exception exception)
        {
            await ViewModel.ReleaseRestoreSessionAsync();
            ViewModel.CompleteOperation(
                AppLanguage.Text("Archive validation or preview failed."),
                exception.Message);
            await DisplayAlertAsync(
                AppLanguage.Text("Could not preview the archive"),
                exception.Message,
                AppLanguage.Text("OK"));
        }
    }
}
