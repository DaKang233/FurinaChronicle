// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FurinaChronicle.App.Collection;
using FurinaChronicle.Core.Passport;
using FurinaChronicle.Services.Passport;

namespace FurinaChronicle.App.ViewModels;

public partial class UserPageViewModel(
    IPassportAccountStore accountStore,
    IPassportSelectionStore selectionStore,
    PassportCollection collection)
    : ObservableObject
{
    private bool initialized;
    private int selectionVersion;

    public ObservableCollection<PassportAccountListItem> Accounts { get; } = [];

    public ObservableCollection<PassportGameRole> Roles { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedAccount))]
    [NotifyPropertyChangedFor(nameof(CanDeleteSelectedAccount))]
    public partial PassportAccountListItem? SelectedAccount { get; set; }

    [ObservableProperty]
    public partial PassportGameRole? SelectedRole { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    [NotifyPropertyChangedFor(nameof(CanDeleteSelectedAccount))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = AppLanguage.Text("No HoYoverse account is signed in.");

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    public bool IsNotBusy => !IsBusy;

    public bool HasSelectedAccount => SelectedAccount is not null;

    public bool CanDeleteSelectedAccount => HasSelectedAccount && IsNotBusy;

    public async Task InitializeAsync()
    {
        if (initialized)
        {
            return;
        }

        await ReloadAsync(includeRoleAvatars: false);
        initialized = true;
    }

    public async Task ReloadAsync(Guid? preferredAccountId = null, bool includeRoleAvatars = true)
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            IsBusy = true;
            ErrorMessage = null;
            PassportSelection? savedSelection = await selectionStore.LoadAsync();
            Guid? targetId = preferredAccountId
                ?? SelectedAccount?.Id
                ?? savedSelection?.PassportAccountId;
            IReadOnlyList<PassportAccount> storedAccounts =
                await accountStore.GetAllAsync();

            Accounts.Clear();
            foreach (PassportAccount account in storedAccounts)
            {
                Accounts.Add(new PassportAccountListItem(account));
            }

            PassportAccountListItem? target = targetId is Guid id
                ? Accounts.FirstOrDefault(item => item.Id == id)
                : null;
            if (targetId is null) target = Accounts.FirstOrDefault();
            if (target is null)
            {
                SelectedAccount = null;
                SelectedRole = null;
                Roles.Clear();
                if (Accounts.Count == 0) await selectionStore.ClearAsync();
                StatusMessage = Accounts.Count == 0 ? AppLanguage.Text("No HoYoverse account is signed in.")
                    : AppLanguage.Text("Select a HoYoverse account and Genshin Impact character in Accounts.");
                return;
            }

            await SelectAccountCoreAsync(
                target,
                savedSelection?.PassportAccountId == target.Id
                    ? savedSelection.GameUid
                    : null, includeRoleAvatars);
            PassportAccountListItem[] remainingAccounts = Accounts
                .Where(item => item.Id != target.Id)
                .ToArray();
            _ = LoadRemainingProfilesAsync(remainingAccounts);
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task SelectAccountAsync(PassportAccountListItem? account)
    {
        if (account is null || IsBusy)
        {
            return;
        }

        try
        {
            IsBusy = true;
            ErrorMessage = null;
            var saved = await selectionStore.LoadAsync();
            await SelectAccountCoreAsync(account, saved?.PassportAccountId == account.Id ? saved.GameUid : null,
                includeRoleAvatars: true);
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task SelectRoleAsync(PassportGameRole? role)
    {
        PassportAccountListItem? account = SelectedAccount;
        if (account is null || IsBusy)
        {
            return;
        }

        try
        {
            IsBusy = true;
            ErrorMessage = null;
            SelectedRole = role;
            await selectionStore.SaveAsync(new PassportSelection(
                account.Id,
                role?.Uid));
        }
        catch (Exception exception)
        {
            ErrorMessage = AppLanguage.Format($"Could not save your character selection. {exception.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task DeleteSelectedAsync()
    {
        if (SelectedAccount is null || IsBusy)
        {
            return;
        }

        bool deleted = false;
        try
        {
            IsBusy = true;
            ErrorMessage = null;
            Guid deletedId = SelectedAccount.Id;
            await accountStore.DeleteAsync(deletedId);
            collection.ForgetProfile(deletedId);
            SelectedAccount = null;
            SelectedRole = null;
            Roles.Clear();
            deleted = true;
        }
        catch (Exception exception)
        {
            ErrorMessage = AppLanguage.Format($"Could not delete the account. {exception.Message}");
        }
        finally
        {
            IsBusy = false;
        }

        if (deleted)
        {
            await ReloadAsync();
        }
    }

    private async Task SelectAccountCoreAsync(
        PassportAccountListItem account,
        string? preferredGameUid, bool includeRoleAvatars)
    {
        int version = Interlocked.Increment(ref selectionVersion);
        SelectedAccount = account;
        SelectedRole = null;
        Roles.Clear();
        StatusMessage = AppLanguage.Format($"Loading {account.DisplayName}…");
        string? selectionUid = preferredGameUid;

        try
        {
            PassportAccountProfile profile =
                await collection.ReadProfileAsync(account.Account, includeRoleAvatars);
            if (version != selectionVersion)
            {
                return;
            }

            account.DisplayName = profile.DisplayName;
            account.AvatarUrl = profile.AvatarUrl;
            foreach (PassportGameRole role in profile.Roles)
            {
                Roles.Add(role);
            }

            SelectedRole = preferredGameUid is null ? Roles.FirstOrDefault()
                : Roles.FirstOrDefault(role => role.Uid == preferredGameUid);
            selectionUid = SelectedRole?.Uid ?? preferredGameUid;
            StatusMessage = Roles.Count == 0
                ? AppLanguage.Text("This account has no linked Genshin Impact character.")
                : SelectedRole is null ? AppLanguage.Text("Select a character")
                : AppLanguage.Format($"Selected {account.DisplayName}.");
        }
        catch (Exception exception)
        {
            if (version != selectionVersion)
            {
                return;
            }

            ErrorMessage = AppLanguage.Format($"Could not load the account profile. {exception.Message}");
            StatusMessage = AppLanguage.Format($"Selected AID {account.Aid}. The profile is temporarily unavailable.");
        }

        await selectionStore.SaveAsync(new PassportSelection(
            account.Id,
            selectionUid));
    }

    private async Task LoadRemainingProfilesAsync(
        IReadOnlyList<PassportAccountListItem> accounts)
    {
        foreach (PassportAccountListItem item in accounts)
        {
            try
            {
                PassportAccountProfile profile = await collection.ReadProfileAsync(item.Account, includeRoleAvatars: false);
                item.DisplayName = profile.DisplayName;
                item.AvatarUrl = profile.AvatarUrl;
            }
            catch
            {
                // Each row keeps its AID fallback; one profile failure does not
                // prevent selecting or deleting other stored accounts.
            }
        }
    }
}
