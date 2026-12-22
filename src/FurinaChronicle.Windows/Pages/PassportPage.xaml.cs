// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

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
                "登录凭据读取失败",
                "登录凭据暂未载入；可重试。",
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
                ? "账号详情"
                : PassportVisuals.AccountName(selected);
            DetailBodyText.Text = selected is null
                ? "登录后可查看绑定角色 UID、脱敏 MID、更新时间和可用状态。"
                : $"账号类型：{PassportVisuals.AccountType(selected)}\n" +
                    $"MID：{selected.MaskedMid}（脱敏）\n" +
                    $"绑定角色 UID：{selected.RoleLabel}\n" +
                    $"更新时间：{selected.UpdatedAt:yyyy-MM-dd HH:mm:ss zzz}\n" +
                    $"状态：{(selected.IsUsable ? "可用" : "失效")}" +
                    (string.IsNullOrWhiteSpace(selected.FailureReason)
                        ? string.Empty
                        : $"\n原因：{selected.FailureReason}") +
                    "\nSToken：不在界面显示。";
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
            null => state.Snapshot.HasCredentials ? "请先选择通行证。" : "请先登录并选择通行证。",
            { IsManualBinding: true } => "手动添加的凭据仅可用于所绑定角色的抽卡刷新。",
            { Roles: null } => "点击「刷新资料」读取社群昵称、头像和角色资料。",
            { Roles.Count: 0 } => "未读取到绑定的原神角色。",
            _ when selection.Role is null => "请重新选择用于采集的角色。",
            _ when selection.Roles.Any(role => role.AvatarUrl is null) =>
                "可点击「刷新资料」从官方战绩获取游戏头像。头像缺失时显示昵称首字。",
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
            PlaceholderText = "仅用于本机 DPAPI 加密保存；不会回显",
            PasswordRevealMode = PasswordRevealMode.Hidden
        };
        var midBox = new PasswordBox
        {
            Header = "MID",
            PlaceholderText = "米哈游通行证 MID（纯数字）",
            PasswordRevealMode = PasswordRevealMode.Hidden
        };
        var uidBox = new TextBox
        {
            Header = "绑定角色 UID",
            PlaceholderText = "例如 100000001"
        };
        var labelBox = new TextBox
        {
            Header = "标签（可选）",
            MaxLength = 50
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "手动添加抽卡刷新凭据",
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = "用于绑定角色的抽卡刷新。凭据由 Windows 加密保存在本机。",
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
        Report("保存登录凭据", NotificationTaskKeys.PassportSave, result);
    }

    private async void OnDeleteCredential(object sender, RoutedEventArgs e)
    {
        if (selection.Account is not { } account || state.Snapshot.SelectedCredentialId != account.Id) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "删除本机凭据",
            PrimaryButtonText = "删除凭据",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock
            {
                Text = "只删除本机的这一条登录凭据，保留档案、游戏账号和历史记录。",
                TextWrapping = TextWrapping.Wrap
            }
        };
        AutomationProperties.SetAutomationId(dialog, "Ui4PassportDeleteDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        PassportCredentialActionResult result = await state.DeleteSelectedAsync();
        await SyncSelectionAsync();
        Report("删除登录凭据", NotificationTaskKeys.PassportDelete, result);
    }

    private async void OnClearCredentials(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "清除全部本机凭据",
            PrimaryButtonText = "清除全部",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            Content = new TextBlock
            {
                Text = "只清除本机的全部登录凭据，保留档案、游戏账号和历史记录。",
                TextWrapping = TextWrapping.Wrap
            }
        };
        AutomationProperties.SetAutomationId(dialog, "Ui4PassportClearDialog");
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        PassportCredentialActionResult result = await state.ClearAsync();
        await SyncSelectionAsync();
        Report("清除全部登录凭据", NotificationTaskKeys.PassportClear, result);
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        if (signingIn || selection.Account is not { IsManualBinding: false } selected) return;
        signingIn = true;
        UpdateActions();
        RefreshButton.Content = "刷新中…";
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
                "刷新通行证资料失败",
                "资料暂未更新，请检查网络或重新登录。",
                DiagnosticSeverity.Warning,
                exception));
        }
        finally
        {
            await EnterAsync();
            signingIn = false;
            RefreshButton.Content = "刷新资料";
            UpdateActions();
        }
        if (hasSession is bool available && selection.Account?.Id == selected.Id)
        {
            string notice = $"已更新 {selection.Roles.Count} 个原神角色。";
            if (!available) notice += "战绩查询凭据暂不可用。";
            notifications.Publish(new(
                NotificationSeverity.Information,
                NotificationCategory.Passport,
                "刷新通行证资料",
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
            "登录凭据读取异常",
            issue,
            DiagnosticSeverity.Warning));
    }

    private void OnOpenGachaRefresh(object sender, RoutedEventArgs e) =>
        RefreshRequested?.Invoke(this, EventArgs.Empty);
}
