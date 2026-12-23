// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Presentation.Diagnostics;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Windows.Composition;
using FurinaChronicle.Windows.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class PassportPage : UserControl
{
    private readonly IDiagnosticService diagnostics;
    private readonly PassportCredentialState state;
    private readonly MainlandPassportLoginService mainland;
    private readonly HoYoLabPassportLoginService overseas;
    private readonly IMiHoYoAccountProfileClient profiles;
    private readonly PassportCredentialMaintenanceService credentialMaintenance;
    private readonly DpapiPassportCredentialStore credentials;
    private readonly INotificationCenter notifications;
    private readonly WindowsPassportSelection selection;
    private bool rendering;
    private bool signingIn;
    private string? lastLoadIssue;

    public PassportPage(PassportCredentialState state, MainlandPassportLoginService mainland,
        HoYoLabPassportLoginService overseas, PassportCredentialMaintenanceService credentialMaintenance,
        IMiHoYoAccountProfileClient profiles,
        DpapiPassportCredentialStore credentials, INotificationCenter notifications,
        IDiagnosticService diagnostics, WindowsPassportSelection selection)
    {
        this.state = state;
        this.mainland = mainland;
        this.overseas = overseas;
        this.profiles = profiles;
        this.credentialMaintenance = credentialMaintenance;
        this.credentials = credentials;
        this.notifications = notifications;
        this.diagnostics = diagnostics;
        this.selection = selection;
        InitializeComponent();
    }

    public event EventHandler? RefreshRequested;

    public Task EnterAsync(CancellationToken cancellationToken = default) =>
        LoadAsync(null, cancellationToken);

    private async Task LoadAsync(Guid? preferredId, CancellationToken cancellationToken = default)
    {
        try
        {
            await state.EnterAsync(cancellationToken);
            await SyncSelectionAsync(preferredId);
        }
        catch (Exception exception)
        {
            diagnostics.Report(new DiagnosticEvent(
                NotificationCategory.Passport,
                "passport-load",
                AppLanguage.Text("Could not read sign-in credentials"),
                AppLanguage.Text("Sign-in credentials could not be loaded. Try again."),
                DiagnosticSeverity.Error,
                exception));
        }
    }

    private async Task SyncSelectionAsync(Guid? preferredId = null)
    {
        if (state.Snapshot.LoadWarning is null && state.Snapshot.Error is null)
        {
            selection.Sync(state.Snapshot.Credentials, preferredId);
        }
        if (selection.Account is { } account && account.Id != state.Snapshot.SelectedCredentialId)
        {
            await state.SelectAsync(account.Id);
        }
        Render();
    }

    private void OnColumnsSizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 680;
        var fill = new GridLength(1, GridUnitType.Star);
        AccountColumn.Width = narrow ? fill : new GridLength(310);
        DetailsColumn.Width = narrow ? new GridLength(0) : fill;
        PassportColumns.ColumnSpacing = narrow ? 0 : 16;
        Grid.SetColumn(DetailsPane, narrow ? 0 : 1);
        Grid.SetRow(DetailsPane, narrow ? 1 : 0);
    }

    private void Render(bool rebuildAccounts = true)
    {
        rendering = true;
        try
        {
            PassportCredentialSnapshot snapshot = state.Snapshot;
            ReportLoadIssue(snapshot.Error, snapshot.LoadWarning);
            IsolatedCredentialSummary? selected = selection.Account;
            if (rebuildAccounts)
            {
                CredentialList.Items.Clear();
                foreach (var account in snapshot.Credentials)
                {
                    var item = PassportVisuals.Item(account, PassportVisuals.Account(account));
                    CredentialList.Items.Add(item);
                    if (account.Id == selected?.Id) CredentialList.SelectedItem = item;
                }
                EmptyAccountsText.Visibility = snapshot.HasCredentials ? Visibility.Collapsed : Visibility.Visible;
            }
            RoleList.Items.Clear();
            foreach (var role in selection.Roles)
            {
                var item = PassportVisuals.Item(role, PassportVisuals.Role(role));
                RoleList.Items.Add(item);
                if (selection.Role is { } current &&
                    WindowsPassportSelection.Identity(role) == WindowsPassportSelection.Identity(current))
                {
                    RoleList.SelectedItem = item;
                }
            }
            UpdateRoleHint();
            DetailTitleText.Text = selected is null
                ? AppLanguage.Text("Account details")
                : PassportVisuals.AccountName(selected);
            DetailBodyText.Text = selected is null
                ? AppLanguage.Text("Sign in to see linked role UIDs, masked account ID, update time and status.")
                : AppLanguage.Format($"Account type: {PassportVisuals.AccountType(selected)}\n") +
                    AppLanguage.Format($"MID: {selected.MaskedMid} (masked)\n") +
                    AppLanguage.Format($"Linked game role UID: {selected.RoleLabel}\n") +
                    AppLanguage.Format($"Updated: {selected.UpdatedAt:yyyy-MM-dd HH:mm:ss zzz}\n") +
                    AppLanguage.Format($"Status: {AppLanguage.Text(selected.IsUsable ? "Available" : "Expired")}") +
                    (string.IsNullOrWhiteSpace(selected.FailureReason)
                        ? string.Empty
                        : AppLanguage.Format($"\nReason: {selected.FailureReason}")) +
                    AppLanguage.Text("\nSign-in token is hidden.");
            UpdateActions();
        }
        finally
        {
            rendering = false;
        }
    }

    private void UpdateRoleHint()
    {
        RoleHintText.Text = selection.Account switch
        {
            null => state.Snapshot.HasCredentials ? AppLanguage.Text("Select an account first.") : AppLanguage.Text("Sign in and select an account first."),
            { IsManualBinding: true } => AppLanguage.Text("Manually added credentials refresh gacha records for their linked role."),
            { Roles: null } => AppLanguage.Text("Choose Refresh profile to load the nickname, avatar and game roles."),
            { Roles.Count: 0 } => AppLanguage.Text("No linked Genshin Impact roles were found."),
            _ when selection.Role is null => AppLanguage.Text("Select the game role to use for collection again."),
            _ when selection.Roles.Any(role => role.AvatarUrl is null) =>
                AppLanguage.Text("Choose Refresh profile to load game avatars from the official record. Missing avatars use the first letter of the nickname."),
            _ => string.Empty
        };
        RoleHintText.Visibility = RoleHintText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateActions()
    {
        var snapshot = state.Snapshot;
        bool canEdit = !snapshot.IsBusy && !signingIn;
        CredentialList.IsEnabled = canEdit;
        RoleList.IsEnabled = canEdit;
        DeleteButton.IsEnabled = canEdit && selection.Account is not null;
        ClearButton.IsEnabled = canEdit && snapshot.HasCredentials;
        AddButton.IsEnabled = canEdit;
        LoginButton.IsEnabled = canEdit;
        RefreshButton.IsEnabled = canEdit && selection.Account is { IsManualBinding: false };
    }

    private async void OnCredentialSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (rendering || CredentialList.SelectedItem is not ListViewItem { Tag: IsolatedCredentialSummary account }) return;
        selection.SelectAccount(account);
        await state.SelectAsync(account.Id);
        Render(rebuildAccounts: false);
    }

    private void OnRoleSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (rendering || RoleList.SelectedItem is not ListViewItem { Tag: PassportGameRole role }) return;
        selection.SelectRole(role);
        UpdateRoleHint();
    }

    private async void OnAddCredential(object sender, RoutedEventArgs e)
    {
        var sTokenBox = new PasswordBox
        {
            Header = "SToken",
            PlaceholderText = AppLanguage.Text("Encrypted on this device with Windows Data Protection"),
            PasswordRevealMode = PasswordRevealMode.Hidden
        };
        var midBox = new PasswordBox
        {
            Header = "MID",
            PlaceholderText = AppLanguage.Text("miHoYo account MID (digits only)"),
            PasswordRevealMode = PasswordRevealMode.Hidden
        };
        var uidBox = new TextBox
        {
            Header = AppLanguage.Text("Linked game role UID"),
            PlaceholderText = AppLanguage.Text("For example, 100000001")
        };
        var labelBox = new TextBox
        {
            Header = AppLanguage.Text("Label (optional)"),
            MaxLength = 50
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = AppLanguage.Text("Add gacha refresh credentials manually"),
            PrimaryButtonText = AppLanguage.Text("Save"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = AppLanguage.Text("Use these credentials to refresh gacha records for the linked role. Windows encrypts and stores credentials on this device."),
                        TextWrapping = TextWrapping.Wrap
                    },
                    sTokenBox,
                    midBox,
                    uidBox,
                    labelBox
                }
            }
        };
        AutomationProperties.SetAutomationId(dialog, "Ui4PassportAddDialog");
        AutomationProperties.SetAutomationId(sTokenBox, "Ui4PassportSToken");
        AutomationProperties.SetAutomationId(midBox, "Ui4PassportMid");
        AutomationProperties.SetAutomationId(uidBox, "Ui4PassportBoundUid");
        AutomationProperties.SetAutomationId(labelBox, "Ui4PassportLabel");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        PassportCredentialActionResult result = await state.SaveAsync(
            sTokenBox.Password,
            midBox.Password,
            uidBox.Text,
            labelBox.Text);
        await SyncSelectionAsync(result.Succeeded ? state.Snapshot.SelectedCredentialId : null);
        Report(AppLanguage.Text("Save sign-in credentials"), NotificationTaskKeys.PassportSave, result);
    }

    private async void OnDeleteCredential(object sender, RoutedEventArgs e)
    {
        if (selection.Account is not { } account || state.Snapshot.SelectedCredentialId != account.Id) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = AppLanguage.Text("Delete local credential"),
            PrimaryButtonText = AppLanguage.Text("Delete credential"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock
            {
                Text = AppLanguage.Text("Delete this credential from this device. Archives, game accounts and history are preserved."),
                TextWrapping = TextWrapping.Wrap
            }
        };
        AutomationProperties.SetAutomationId(dialog, "Ui4PassportDeleteDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        PassportCredentialActionResult result = await state.DeleteSelectedAsync();
        await SyncSelectionAsync();
        Report(AppLanguage.Text("Delete sign-in credential"), NotificationTaskKeys.PassportDelete, result);
    }

    private async void OnClearCredentials(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = AppLanguage.Text("Clear all local credentials"),
            PrimaryButtonText = AppLanguage.Text("Clear all"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock
            {
                Text = AppLanguage.Text("Delete all credentials from this device. Archives, game accounts and history are preserved."),
                TextWrapping = TextWrapping.Wrap
            }
        };
        AutomationProperties.SetAutomationId(dialog, "Ui4PassportClearDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        PassportCredentialActionResult result = await state.ClearAsync();
        await SyncSelectionAsync();
        Report(AppLanguage.Text("Clear all sign-in credentials"), NotificationTaskKeys.PassportClear, result);
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        if (signingIn || selection.Account is not { IsManualBinding: false } selected) return;
        signingIn = true;
        UpdateActions();
        RefreshButton.Content = AppLanguage.Text("Refreshing…");
        bool? hasSession = null;
        try
        {
            if (await credentialMaintenance.MaintainAccountAsync(selected.Id) is { } account)
            {
                var profile = await profiles.GetWithRoleAvatarsAsync(account);
                await credentials.UpdateProfileAsync(account, profile);
                hasSession = account.Credentials.LToken is not null;
            }
        }
        catch (Exception exception)
        {
            diagnostics.Report(new DiagnosticEvent(
                NotificationCategory.Passport,
                "passport-refresh",
                AppLanguage.Text("Could not refresh account profile"),
                AppLanguage.Text("Could not refresh the profile. Check your connection or sign in again."),
                DiagnosticSeverity.Warning,
                exception));
        }
        finally
        {
            await EnterAsync();
            signingIn = false;
            RefreshButton.Content = AppLanguage.Text("Refresh profile");
            UpdateActions();
        }
        if (hasSession is bool available && selection.Account?.Id == selected.Id)
        {
            string notice = AppLanguage.Format($"Updated {selection.Roles.Count} Genshin Impact roles.");
            if (!available) notice += AppLanguage.Text(" Game record credentials are currently unavailable.");
            notifications.Publish(new(
                NotificationSeverity.Information,
                NotificationCategory.Passport,
                AppLanguage.Text("Refresh account profile"),
                notice)
            {
                TaskKey = NotificationTaskKeys.PassportRefresh,
            });
        }
    }

    private void Report(string operation, string taskKey, PassportCredentialActionResult result)
    {
        if (!result.Succeeded)
        {
            diagnostics.Report(new DiagnosticEvent(
                NotificationCategory.Passport,
                "passport",
                operation,
                result.Message,
                DiagnosticSeverity.Warning)
            {
                TaskKey = taskKey,
            });
            return;
        }

        notifications.Publish(new(
            NotificationSeverity.Information,
            NotificationCategory.Passport,
            operation,
            result.Message)
        {
            TaskKey = taskKey,
        });
    }

    private void ReportLoadIssue(string? error, string? warning)
    {
        string? issue = !string.IsNullOrWhiteSpace(error) ? error : warning;
        if (string.IsNullOrWhiteSpace(issue) || issue == lastLoadIssue)
        {
            return;
        }
        lastLoadIssue = issue;
        diagnostics.Report(new DiagnosticEvent(
            NotificationCategory.Passport,
            "passport-load",
            AppLanguage.Text("Error reading sign-in credentials"),
            issue,
            DiagnosticSeverity.Warning));
    }

    private void OnOpenGachaRefresh(object sender, RoutedEventArgs e) =>
        RefreshRequested?.Invoke(this, EventArgs.Empty);
}
