// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Passport;
using FurinaChronicle.Presentation.Management;
using FurinaChronicle.Services.Abstractions;
using FurinaChronicle.Services.Archives;
using FurinaChronicle.Services.Passport;
using FurinaChronicle.Windows.Controls;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FurinaChronicle.Windows.Composition;

public sealed class WindowsCollectionPassport(
    IGameAccountRepository accounts,
    PrepareCollectionTarget prepare,
    IPassportAccountStore credentials,
    IIsolatedCredentialStore summaries,
    WindowsPassportSelection selection)
{
    public async Task<Guid?> DefaultTargetAsync(Guid archiveId, CancellationToken token = default) =>
        selection.Role is { } role ? await TargetAsync(archiveId, role, token) : null;

    private async Task<Guid?> TargetAsync(Guid archiveId, PassportGameRole role, CancellationToken token)
    {
        var identity = WindowsPassportSelection.Identity(role);
        var account = await accounts.GetByArchiveIdAndNaturalIdentityAsync(archiveId, identity, token);
        return account?.PlayerArchiveId == archiveId && account.RoleIdentity?.NaturalIdentity == identity
            ? account.Id : null;
    }

    public async Task<(PassportAccount? Selected, PreparedCollectionTarget? Target, string? Error)> ChooseAsync(
        XamlRoot root, Guid archiveId, string description, CancellationToken token,
        bool acceptsCookieToken = false)
    {
        bool Usable(PassportAccount item) => item.Credentials.LToken is not null ||
            acceptsCookieToken && item.Credentials.CookieToken is not null;
        var available = (await credentials.GetAllAsync(token)).Where(Usable)
            .Select(item => (item.Id, item.Realm)).ToHashSet();
        var (choice, error) = await selection.ChooseAsync(await summaries.ListAsync(token),
            (item, _) => available.Contains((item.Id, item.Realm)),
            logins => PromptAsync(root, logins, description, token));
        if (choice is null) return (null, null, error);

        var passport = await credentials.GetByIdAsync(choice.Account.Id, token);
        if (passport is null || passport.Realm != choice.Account.Realm || !Usable(passport))
            return (null, null, "通行证已变化，请到「登录账号」重新选择。");
        try
        {
            var target = await prepare.ExecuteAsync(archiveId, WindowsPassportSelection.Identity(choice.Role), token);
            return (passport, target, null);
        }
        catch (InvalidOperationException)
        {
            return (null, null, "请在「档案与账号」中检查档案是否仍存在，并补全同 UID 账号的身份后重试。");
        }
    }

    public async Task<(GachaSTokenRoleChoice? Selected, string? Error)> ChooseGachaAsync(
        XamlRoot root, IReadOnlyList<GachaSTokenRoleChoice> choices,
        string description, CancellationToken token = default)
    {
        GachaSTokenRoleChoice? Match(IsolatedCredentialSummary account, PassportGameRole role) =>
            choices.FirstOrDefault(item => item.PassportAccountId == account.Id && item.Uid == role.Uid);
        var (choice, error) = await selection.ChooseAsync(await summaries.ListAsync(token),
            (item, role) => Match(item, role) is not null,
            logins => PromptAsync(root, logins, description, token));
        return choice is null ? (null, error) : (Match(choice.Account, choice.Role), null);
    }

    private async Task<CollectionChoice?> PromptAsync(
        XamlRoot root, IReadOnlyList<CollectionLogin> logins, string description, CancellationToken token)
    {
        var passports = new ListView { MaxHeight = 160, SelectionMode = ListViewSelectionMode.Single };
        var roles = new ListView { MaxHeight = 160, SelectionMode = ListViewSelectionMode.Single };
        AutomationProperties.SetAutomationId(passports, "CollectionPassportList");
        AutomationProperties.SetAutomationId(roles, "CollectionRoleList");
        AutomationProperties.SetName(passports, "选择通行证");
        AutomationProperties.SetName(roles, "选择游戏角色");
        var content = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock
                {
                    Text = description + "。本次选择不会更改默认通行证和角色。",
                    TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.78
                },
                passports,
                new TextBlock { Text = "选择游戏角色", FontWeight = FontWeights.SemiBold },
                roles
            }
        };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = (root.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
            Title = "选择游戏账号",
            PrimaryButtonText = "确定",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            IsPrimaryButtonEnabled = false,
            Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        foreach (var login in logins)
            passports.Items.Add(PassportVisuals.Item(login, PassportVisuals.Account(login.Account)));

        roles.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = roles.SelectedIndex >= 0;
        passports.SelectionChanged += (_, _) =>
        {
            roles.Items.Clear();
            dialog.IsPrimaryButtonEnabled = false;
            if (passports.SelectedItem is not ListViewItem { Tag: CollectionLogin login }) return;
            var preferred = selection.PreferredRole(login);
            foreach (var role in login.Roles)
            {
                var item = PassportVisuals.Item(role, PassportVisuals.Role(role));
                roles.Items.Add(item);
                if (role == preferred) roles.SelectedItem = item;
            }
        };
        passports.SelectedIndex = Math.Max(0, logins.ToList().FindIndex(item => item.Account.Id == selection.Account?.Id));
        token.ThrowIfCancellationRequested();
        using var registration = token.Register(() => dialog.DispatcherQueue.TryEnqueue(dialog.Hide));
        var result = await dialog.ShowAsync();
        token.ThrowIfCancellationRequested();
        if (result != ContentDialogResult.Primary ||
            passports.SelectedItem is not ListViewItem { Tag: CollectionLogin selected } ||
            roles.SelectedItem is not ListViewItem { Tag: PassportGameRole selectedRole } ||
            !selected.Roles.Contains(selectedRole)) return null;
        return new(selected.Account, selectedRole);
    }
}
