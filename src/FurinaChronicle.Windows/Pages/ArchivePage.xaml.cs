// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Presentation.Diagnostics;
using FurinaChronicle.Presentation.Notifications;
using FurinaChronicle.Services.History;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Pages;

public sealed partial class ArchivePage : UserControl
{
    private readonly IDiagnosticService diagnostics;
    private static readonly RegionOption[] Regions =
    [
        new(GameServerRegion.ChinaOfficial),
        new(GameServerRegion.ChinaBilibili),
        new(GameServerRegion.America),
        new(GameServerRegion.Europe),
        new(GameServerRegion.Asia),
        new(GameServerRegion.TaiwanHongKongMacao)
    ];

    private readonly ArchiveManagementState state;
    private readonly INotificationCenter notifications;
    private bool renderGuard;
    private bool mutating;
    private object? deletionProgressRun;

    internal bool IsMutating => mutating;
    internal bool IsBusy => IsMutating || state.Snapshot.IsBusy;

    public ArchivePage(
        ArchiveManagementState state,
        INotificationCenter notifications,
        IDiagnosticService diagnostics)
    {
        this.state = state;
        this.notifications = notifications;
        this.diagnostics = diagnostics;
        InitializeComponent();
    }

    public event EventHandler? TransferRequested;
    internal event EventHandler? MutationInteractionChanged;

    private void OnOpenArchiveTransfer(object sender, RoutedEventArgs e)
    {
        if (!IsBusy) TransferRequested?.Invoke(this, EventArgs.Empty);
    }

    public async Task EnterAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await state.EnterAsync(cancellationToken);
            Render();
        }
        catch (Exception exception)
        {
            diagnostics.Report(new DiagnosticEvent(
                NotificationCategory.Archive,
                "archive-load",
                AppLanguage.Text("Could not load archives"),
                AppLanguage.Text("Archives and accounts could not be loaded. Try again."),
                DiagnosticSeverity.Error,
                exception));
        }
    }

    private void Render()
    {
        renderGuard = true;
        try
        {
            ArchiveManagementSnapshot snapshot = state.Snapshot;
            ArchiveList.ItemsSource = snapshot.Archives;
            ArchiveList.SelectedItem = snapshot.Archives.FirstOrDefault(
                archive => archive.Id == snapshot.SelectedArchiveId);
            SelectedArchiveText.Text = snapshot.SelectedArchive?.Name ?? AppLanguage.Text("No archive selected");
            AccountRow[] rows = snapshot.Accounts
                .Select(account => new AccountRow(
                    account,
                    ManagementTexts.AccountLabel(account),
                    ManagementTexts.IdentityStatus(account, state.DiagnosticFor(account))))
                .ToArray();
            AccountList.ItemsSource = rows;
            AccountList.SelectedItem = rows.FirstOrDefault(
                row => row.Account.Id == snapshot.SelectedAccountId);
            UnresolvedBanner.Visibility = snapshot.UnresolvedCount > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            UnresolvedText.Text = BuildUnresolvedText(snapshot);
            UpdateInteraction();
            AutomationProperties.SetName(SelectedArchiveText, SelectedArchiveText.Text);
        }
        finally
        {
            renderGuard = false;
        }
    }

    private void UpdateInteraction()
    {
        bool idle = !IsBusy;
        bool hasArchive = state.Snapshot.SelectedArchiveId is not null;
        bool hasAccount = state.Snapshot.SelectedAccountId is not null;
        ArchiveList.IsEnabled = idle;
        AccountList.IsEnabled = idle;
        CreateArchiveButton.IsEnabled = idle;
        RenameArchiveButton.IsEnabled = idle && hasArchive;
        DeleteArchiveButton.IsEnabled = idle && hasArchive;
        OpenArchiveTransferButton.IsEnabled = idle;
        AddAccountButton.IsEnabled = idle && hasArchive;
        EditAccountButton.IsEnabled = idle && hasAccount;
        DeleteAccountButton.IsEnabled = idle && hasAccount;
    }

    private string BuildUnresolvedText(ArchiveManagementSnapshot snapshot)
    {
        string details = string.Join(
            Environment.NewLine,
            snapshot.Unresolved
                .Take(5)
                .Select(item =>
                    AppLanguage.Format($"· {item.PlayerArchiveName} · UID {item.Uid}: {ManagementTexts.UnresolvedReasonLabel(item.Reason)}")));
        return AppLanguage.Format($"Account copies with unresolved identities: {snapshot.UnresolvedCount}. Edit the UID and server region, or remove and add the account again.") +
            (string.IsNullOrWhiteSpace(details) ? string.Empty : Environment.NewLine + details);
    }

    private async void OnArchiveSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (renderGuard || IsBusy || ArchiveList.SelectedItem is not PlayerArchive archive) return;
        await state.SelectArchiveAsync(archive.Id);
        Render();
    }

    private async void OnAccountSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (renderGuard || IsBusy || AccountList.SelectedItem is not AccountRow row) return;
        await state.SelectAccountAsync(row.Account.Id);
        Render();
    }

    private async void OnCreateArchive(object sender, RoutedEventArgs e)
    {
        if (IsBusy) return;
        string? name = await PromptAsync(AppLanguage.Text("Create archive"), AppLanguage.Text("Enter an archive name."), string.Empty);
        if (name is null) return;
        await ExecuteAsync(AppLanguage.Text("New archive"), NotificationTaskKeys.ArchiveCreate, _ => state.CreateArchiveAsync(name));
    }

    private async void OnRenameArchive(object sender, RoutedEventArgs e)
    {
        if (IsBusy) return;
        PlayerArchive? selected = state.Snapshot.SelectedArchive;
        if (selected is null) return;
        string? name = await PromptAsync(AppLanguage.Text("Rename archive"), AppLanguage.Text("Enter the new archive name."), selected.Name);
        if (name is null) return;
        await ExecuteAsync(AppLanguage.Text("Rename"), NotificationTaskKeys.ArchiveRename, _ => state.RenameArchiveAsync(name));
    }

    private async void OnDeleteArchive(object sender, RoutedEventArgs e)
    {
        if (IsBusy || state.Snapshot.SelectedArchiveId is not Guid archiveId) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Permanently delete archive"),
            PrimaryButtonText = AppLanguage.Text("Permanently delete archive"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock
            {
                Text = state.BuildDeleteArchiveWarning(),
                TextWrapping = TextWrapping.Wrap
            }
        };
        AutomationProperties.SetAutomationId(dialog, "Ui4DeleteArchiveDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary ||
            state.Snapshot.SelectedArchiveId != archiveId) return;
        await ExecuteAsync(AppLanguage.Text("Delete archive"), NotificationTaskKeys.ArchiveDelete,
            progress => state.DeleteArchiveAsync(progress: progress),
            deletionTitle: AppLanguage.Text("Permanently deleting the archive…"));
    }

    private async void OnAddAccount(object sender, RoutedEventArgs e)
    {
        if (IsBusy || state.Snapshot.SelectedArchiveId is null) return;
        AccountDialogResult? input = await ShowAccountDialogAsync(
            AppLanguage.Text("Add game account"),
            uid: string.Empty,
            region: GameServerRegion.ChinaOfficial,
            displayName: string.Empty,
            allowIdentityEdit: true,
            primaryText: AppLanguage.Text("Add"));
        if (input is null) return;
        await ExecuteAsync(AppLanguage.Text("Add account"), NotificationTaskKeys.ArchiveAccountAdd,
            _ => state.AddAccountAsync(input.Uid, input.Region, input.DisplayName));
    }

    private async void OnEditAccount(object sender, RoutedEventArgs e)
    {
        if (IsBusy) return;
        AccountRow? row = state.Snapshot.SelectedAccount is GameAccount account
            ? new AccountRow(
                account,
                ManagementTexts.AccountLabel(account),
                ManagementTexts.IdentityStatus(account, state.DiagnosticFor(account)))
            : null;
        if (row is null) return;
        bool resolved = row.Account.RoleIdentity is not null;
        AccountDialogResult? input = await ShowAccountDialogAsync(
            resolved ? AppLanguage.Text("Edit game account (identity resolved)") : AppLanguage.Text("Edit game account (identity unresolved)"),
            row.Account.Uid,
            row.Account.ServerRegion,
            row.Account.DisplayName ?? string.Empty,
            allowIdentityEdit: !resolved,
            primaryText: AppLanguage.Text("Save"));
        if (input is null) return;
        await ExecuteAsync(AppLanguage.Text("Edit account"), NotificationTaskKeys.ArchiveAccountEdit,
            _ => state.UpdateAccountAsync(
                resolved ? row.Account.Uid : input.Uid,
                resolved ? row.Account.ServerRegion : input.Region,
                input.DisplayName));
    }

    private async void OnDeleteAccount(object sender, RoutedEventArgs e)
    {
        if (IsBusy || state.Snapshot.SelectedAccountId is not Guid accountId) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Text("Permanently delete game account"),
            PrimaryButtonText = AppLanguage.Text("Permanently delete account"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock
            {
                Text = state.BuildDeleteAccountWarning(),
                TextWrapping = TextWrapping.Wrap
            }
        };
        AutomationProperties.SetAutomationId(dialog, "Ui4DeleteAccountDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary ||
            state.Snapshot.SelectedAccountId != accountId) return;
        await ExecuteAsync(AppLanguage.Text("Delete account"), NotificationTaskKeys.ArchiveAccountDelete,
            progress => state.DeleteAccountAsync(progress: progress),
            deletionTitle: AppLanguage.Text("Permanently deleting the game account…"));
    }

    private async Task ExecuteAsync(
        string operation,
        string taskKey,
        Func<IProgress<ArchiveDeletionProgress>?, Task> action,
        string? deletionTitle = null)
    {
        if (IsBusy) return;
        mutating = true;
        try
        {
            try
            {
                UpdateInteraction();
                string status = AppLanguage.Text("In progress…");
                string displayTitle = deletionTitle ?? operation;
                bool deletion = deletionTitle is not null;
                IProgress<ArchiveDeletionProgress>? deletionProgress = null;
                if (deletion)
                {
                    var run = new object();
                    deletionProgressRun = run;
                    var initial = new ArchiveDeletionProgress(ArchiveDeletionStage.Preparing);
                    status = ArchiveDeletionProgressText.Format(initial);
                    DeletionProgress.IsIndeterminate = true;
                    DeletionProgress.Value = 0;
                    AutomationProperties.SetName(DeletionProgress, displayTitle);
                    deletionProgress = new Progress<ArchiveDeletionProgress>(progress =>
                    {
                        if (!ReferenceEquals(deletionProgressRun, run)) return;
                        double? fraction = progress.Fraction;
                        DeletionProgress.Value = fraction ?? 0;
                        DeletionProgress.IsIndeterminate = !fraction.HasValue;
                        MutationStatusText.Text = $"{displayTitle} · {ArchiveDeletionProgressText.Format(progress)}";
                    });
                }

                MutationStatusText.Text = $"{displayTitle} · {status}";
                MutationActivity.Visibility = deletion ? Visibility.Collapsed : Visibility.Visible;
                MutationActivity.IsActive = !deletion;
                DeletionProgress.Visibility = deletion ? Visibility.Visible : Visibility.Collapsed;
                MutationStatus.Visibility = Visibility.Visible;
                MutationInteractionChanged?.Invoke(this, EventArgs.Empty);
                notifications.Publish(new(
                    NotificationSeverity.Information,
                    NotificationCategory.Archive,
                    operation,
                    status)
                {
                    TaskKey = taskKey,
                    IsInProgress = true,
                });
                await Task.Yield();
                await action(deletionProgress);
            }
            finally
            {
                deletionProgressRun = null;
                DeletionProgress.IsIndeterminate = false;
                MutationActivity.IsActive = false;
                MutationStatus.Visibility = Visibility.Collapsed;
                mutating = false;
                MutationInteractionChanged?.Invoke(this, EventArgs.Empty);
                Render();
            }
        }
        catch (Exception exception)
        {
            diagnostics.Report(new DiagnosticEvent(
                NotificationCategory.Archive,
                "archive",
                operation,
                AppLanguage.Text("The operation could not be completed. Try again or check the current archive."),
                DiagnosticSeverity.Error,
                exception)
            {
                TaskKey = taskKey,
            });
            return;
        }

        ArchiveManagementSnapshot snapshot = state.Snapshot;
        if (!string.IsNullOrWhiteSpace(snapshot.Error))
        {
            diagnostics.Report(new DiagnosticEvent(
                NotificationCategory.Archive,
                "archive",
                operation,
                snapshot.Error!,
                DiagnosticSeverity.Warning)
            {
                TaskKey = taskKey,
            });
            return;
        }

        notifications.Publish(new(
            NotificationSeverity.Information,
            NotificationCategory.Archive,
            operation,
            snapshot.Status)
        {
            TaskKey = taskKey,
        });
    }

    private async Task<string?> PromptAsync(string title, string message, string initialValue)
    {
        var input = new TextBox
        {
            Text = initialValue,
            Header = AppLanguage.Text("Name"),
            MaxLength = 50
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            PrimaryButtonText = AppLanguage.Text("OK"),
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    input
                }
            }
        };
        AutomationProperties.SetAutomationId(dialog, "Ui4ArchiveNameDialog");
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? input.Text : null;
    }

    private async Task<AccountDialogResult?> ShowAccountDialogAsync(
        string title,
        string uid,
        GameServerRegion region,
        string displayName,
        bool allowIdentityEdit,
        string primaryText)
    {
        var uidBox = new TextBox
        {
            Header = AppLanguage.Text("UID (9–10 digits)"),
            Text = uid,
            MaxLength = 10,
            IsEnabled = allowIdentityEdit
        };
        var regionBox = new ComboBox
        {
            Header = AppLanguage.Text("Server region"),
            ItemsSource = Regions,
            DisplayMemberPath = nameof(RegionOption.Label),
            SelectedItem = Regions.FirstOrDefault(option => option.Region == region) ?? Regions[0],
            IsEnabled = allowIdentityEdit
        };
        var displayBox = new TextBox
        {
            Header = AppLanguage.Text("Note (optional)"),
            Text = displayName,
            MaxLength = 50
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            PrimaryButtonText = primaryText,
            CloseButtonText = AppLanguage.Text("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = allowIdentityEdit
                            ? AppLanguage.Text("Enter the UID and server region to resolve this account's identity.")
                            : AppLanguage.Text("You can edit the note. The UID and server region are fixed for a resolved account."),
                        TextWrapping = TextWrapping.Wrap
                    },
                    uidBox,
                    regionBox,
                    displayBox
                }
            }
        };
        AutomationProperties.SetAutomationId(dialog, "Ui4AccountDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
        RegionOption selected = regionBox.SelectedItem as RegionOption ?? Regions[0];
        return new AccountDialogResult(uidBox.Text, selected.Region, displayBox.Text);
    }

    public sealed record AccountRow(GameAccount Account, string Label, string IdentityStatus);

    private sealed record AccountDialogResult(string Uid, GameServerRegion Region, string DisplayName);

    public sealed record RegionOption(GameServerRegion Region)
    {
        public string Label => ManagementTexts.RegionLabel(Region);
    }
}
