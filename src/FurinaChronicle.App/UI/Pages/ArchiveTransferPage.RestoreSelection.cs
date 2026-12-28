// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.App.Exporting;
using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Services.Archives.Portable;

namespace FurinaChronicle.App.UI.Pages;

public partial class ArchiveTransferPage
{
    private async Task<ArchiveReplaceSelection?> SelectReplaceScopeAsync()
    {
        ArchiveCatalog catalog = ViewModel.StagedCatalog ??
            throw new InvalidOperationException(AppLanguage.Text("The archive catalog is missing."));
        ArchiveCatalogArchive? sourceArchive = await ChooseSourceArchiveAsync(
            catalog.Archives);
        if (sourceArchive is null)
        {
            return null;
        }

        string archiveScope = AppLanguage.Text("Entire source archive");
        string accountScope = AppLanguage.Text("One source account");
        string domainScope = AppLanguage.Text("One category in one account");
        string? scope = await DisplayActionSheetAsync(
            AppLanguage.Text("Select replacement scope"),
            CancelOption,
            destruction: null,
            archiveScope,
            accountScope,
            domainScope);
        if (scope is null || scope == CancelOption)
        {
            return null;
        }
        if (scope == archiveScope)
        {
            return new ArchiveReplaceSelection(
                sourceArchive.ArchiveReference,
                ArchiveReplaceScopeKind.Archive);
        }

        ArchiveCatalogAccount? sourceAccount =
            await ChooseSourceAccountAsync(sourceArchive.Accounts);
        if (sourceAccount is null)
        {
            return null;
        }
        if (scope == accountScope)
        {
            return new ArchiveReplaceSelection(
                sourceArchive.ArchiveReference,
                ArchiveReplaceScopeKind.Account,
                sourceAccount.AccountReference);
        }

        var domains = new Dictionary<string, ArchiveReplaceDomain>(
            StringComparer.Ordinal)
        {
            [AppLanguage.Text("Gacha records and revisions")] = ArchiveReplaceDomain.Gacha,
            [AppLanguage.Text("Character and weapon observations")] = ArchiveReplaceDomain.ItemObservation,
            [AppLanguage.Text("Manual acquisitions and revisions")] = ArchiveReplaceDomain.ManualAcquisition,
            [AppLanguage.Text("Challenge observations")] = ArchiveReplaceDomain.ChallengeObservation
        };
        if (ViewModel.IncludesBags)
        {
            domains.Add(AppLanguage.Text("Bag snapshots"), ArchiveReplaceDomain.BagSnapshots);
        }
        if (ViewModel.IncludesAchievements)
        {
            domains.Add(AppLanguage.Text("Achievements"), ArchiveReplaceDomain.Achievements);
        }
        if (ViewModel.IncludesDiary)
        {
            domains.Add(AppLanguage.Text("Traveler’s Diary summaries and transactions"), ArchiveReplaceDomain.TravelersDiary);
        }
        string? selected = await DisplayActionSheetAsync(
            AppLanguage.Text("Select a category to replace"),
            CancelOption,
            destruction: null,
            domains.Keys.ToArray());
        if (selected is null || selected == CancelOption ||
            !domains.TryGetValue(selected, out ArchiveReplaceDomain domain))
        {
            return null;
        }
        return new ArchiveReplaceSelection(
            sourceArchive.ArchiveReference,
            ArchiveReplaceScopeKind.Domain,
            sourceAccount.AccountReference,
            domain);
    }

    private async Task<bool> ResolveMappingsAsync()
    {
        while (true)
        {
            ArchiveRestoreArchiveMapping? unresolvedArchive =
                ViewModel.CurrentPlan?.Archives.FirstOrDefault(item =>
                    item.Kind ==
                    ArchiveRestoreArchiveMappingKind.RequiresSelection);
            if (unresolvedArchive is null)
            {
                break;
            }

            string createNew = AppLanguage.Text("Create a new destination archive");
            var options = new Dictionary<string, Guid>(StringComparer.Ordinal);
            foreach (ArchiveRestoreArchiveCandidate candidate in
                unresolvedArchive.Candidates)
            {
                string label =
                    $"{(candidate.IsExactMatch ? AppLanguage.Text("Exact match") : AppLanguage.Text("Similar name"))}：{candidate.Name} " +
                    $"({candidate.ArchiveId.ToString("N")[..8]})";
                options[label] = candidate.ArchiveId;
            }
            string? selected = await DisplayActionSheetAsync(
                AppLanguage.Format($"Map source archive “{unresolvedArchive.SourceName}” to"),
                CancelOption,
                destruction: null,
                options.Keys.Append(createNew).ToArray());
            if (selected is null || selected == CancelOption)
            {
                return false;
            }
            await ViewModel.ResolveArchiveAsync(
                unresolvedArchive.SourceArchiveReference,
                options.TryGetValue(selected, out Guid archiveId)
                    ? archiveId
                    : null);
        }

        while (true)
        {
            ArchiveRestoreAccountMapping? unresolvedAccount =
                ViewModel.CurrentPlan?.Accounts.FirstOrDefault(item =>
                    item.Kind ==
                    ArchiveRestoreAccountMappingKind.RequiresSelection);
            if (unresolvedAccount is null)
            {
                return true;
            }
            if (unresolvedAccount.TargetArchiveId is not Guid targetArchiveId)
            {
                return false;
            }

            IReadOnlyList<GameAccount> targetAccounts =
                await ViewModel.GetTargetAccountsAsync(targetArchiveId);
            var options = new Dictionary<string, Guid>(StringComparer.Ordinal);
            foreach (GameAccount account in targetAccounts.Where(item =>
                item.IdentityResolutionState ==
                GameRoleIdentityResolutionState.Unresolved))
            {
                string displayName = string.IsNullOrWhiteSpace(account.DisplayName)
                    ? account.Uid
                    : $"{account.DisplayName} ({account.Uid})";
                options[$"{displayName} ({account.Id.ToString("N")[..8]})"] =
                    account.Id;
            }
            string createNew = AppLanguage.Text("Create an unresolved account copy");
            string? selected = await DisplayActionSheetAsync(
                AppLanguage.Text("Choose a destination for the unresolved account"),
                CancelOption,
                destruction: null,
                options.Keys.Append(createNew).ToArray());
            if (selected is null || selected == CancelOption)
            {
                return false;
            }
            await ViewModel.ResolveAccountAsync(
                unresolvedAccount.SourceAccountReference,
                options.TryGetValue(selected, out Guid accountId)
                    ? accountId
                    : null);
        }
    }

    private async Task<ArchiveCatalogArchive?> ChooseSourceArchiveAsync(
        IReadOnlyList<ArchiveCatalogArchive> archives)
    {
        var options = archives.ToDictionary(
            item => $"{item.Name} ({item.ArchiveReference.ToString("N")[..8]})",
            item => item,
            StringComparer.Ordinal);
        string? selected = await DisplayActionSheetAsync(
            AppLanguage.Text("Select source archive"),
            CancelOption,
            destruction: null,
            options.Keys.ToArray());
        return selected is not null &&
            options.TryGetValue(selected, out ArchiveCatalogArchive? archive)
                ? archive
                : null;
    }

    private async Task<ArchiveCatalogAccount?> ChooseSourceAccountAsync(
        IReadOnlyList<ArchiveCatalogAccount> accounts)
    {
        var options = accounts.ToDictionary(
            item =>
            {
                string name = string.IsNullOrWhiteSpace(item.DisplayName)
                    ? item.LegacyUid
                    : $"{item.DisplayName} ({item.LegacyUid})";
                return $"{name} ({item.AccountReference.ToString("N")[..8]})";
            },
            item => item,
            StringComparer.Ordinal);
        string? selected = await DisplayActionSheetAsync(
            AppLanguage.Text("Select source account"),
            CancelOption,
            destruction: null,
            options.Keys.ToArray());
        return selected is not null &&
            options.TryGetValue(selected, out ArchiveCatalogAccount? account)
                ? account
                : null;
    }

    private static FilePickerFileType ArchiveFileTypes() => new(
        new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            [DevicePlatform.WinUI] = [".fca", ".zip"],
            [DevicePlatform.Android] =
                [PlatformExportFileSaver.ArchiveMimeType, "application/zip", "application/octet-stream"]
        });
}
