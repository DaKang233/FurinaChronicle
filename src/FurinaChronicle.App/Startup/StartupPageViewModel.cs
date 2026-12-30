// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using FurinaChronicle.App.Startup;
using FurinaChronicle.Services.Gacha.Metadata;
using FurinaChronicle.Presentation.Localization;
using Microsoft.Extensions.Logging;

namespace FurinaChronicle.App.ViewModels;

public partial class StartupPageViewModel(ApplicationStartupService startupService, ILogger<StartupPageViewModel> logger) : ObservableObject
{
    private bool started;

    [ObservableProperty]
    public partial string StatusMessage { get; set; }
        = AppLanguage.Text("Preparing local data.");

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial bool IsInitializing { get; set; }

    [ObservableProperty]
    public partial bool IsFailed { get; set; }

    public async Task<bool> InitializeAsync(
        CancellationToken cancellationToken = default)
    {
        if (started)
        {
            return !IsFailed;
        }

        started = true;
        IsInitializing = true;
        IsFailed = false;
        ErrorMessage = null;

        try
        {
            if (!await startupService.InitializeAsync(cancellationToken))
            {
                StatusMessage = AppLanguage.Text("Another instance is using the database.");
                ErrorMessage = AppLanguage.Text("Close the other app using this database and restart FurinaChronicle.");
                IsFailed = true;
                return false;
            }

            StatusMessage = AppLanguage.Text("Opening your records…");
            return true;
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (GachaMetadataUnavailableException) when (!cancellationToken.IsCancellationRequested)
        {
            // Saved observations can be read using their own names and identifiers.
            // Operations that require the public catalog still validate it independently.
            logger.LogWarning("Public item metadata is unavailable. Opening local history.");
            StatusMessage = AppLanguage.Text("The public catalog is unavailable. You can still view local records.");
            return true;
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Application metadata initialization failed.");

            StatusMessage = AppLanguage.Text("Initialization failed. Try again.");
            ErrorMessage =
                AppLanguage.Text("Could not download character and weapon data. Check your connection and restart the app.");

            IsFailed = true;
            return false;
        }
        finally
        {
            IsInitializing = false;
        }
    }

    public Task MaintainPassportAccountsAsync(
        CancellationToken cancellationToken = default)
    {
        return startupService.MaintainPassportAccountsAsync(cancellationToken);
    }
}
