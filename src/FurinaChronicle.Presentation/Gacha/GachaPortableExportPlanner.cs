// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Services.Gacha.Portable;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Gacha;

// Resolves and describes the Portable export scope. The actual ZIP is produced by the production
// export file service after the host has a private temporary directory.
public sealed class GachaPortableExportPlanner(IGachaImportPlanningSource planningSource)
{
    public async Task<GachaPortableExportPlanResult> PlanAsync(
        Guid archiveId,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken = default)
    {
        if (archiveId == Guid.Empty)
        {
            return new(null, AppLanguage.Text("Select an archive to export."));
        }

        Guid[] requested = accountIds.Distinct().ToArray();
        if (requested.Length == 0)
        {
            return new(null, AppLanguage.Text("Select accounts to export."));
        }

        IReadOnlyList<PlayerArchive> archives;
        IReadOnlyList<GameAccount> allAccounts;
        try
        {
            archives = await planningSource.GetArchivesAsync(cancellationToken).ConfigureAwait(false);
            PlayerArchive? archive = archives.FirstOrDefault(item => item.Id == archiveId);
            if (archive is null)
            {
                return new(null, AppLanguage.Text("The target archive no longer exists. Select one again."));
            }

            allAccounts = await planningSource.GetAccountsAsync(archiveId, cancellationToken)
                .ConfigureAwait(false);
            GameAccount[] selected = allAccounts
                .Where(account => requested.Contains(account.Id))
                .OrderBy(account => account.DisplayName, StringComparer.Ordinal)
                .ToArray();
            if (selected.Length != requested.Length)
            {
                return new(null, AppLanguage.Text("Some selected accounts are unavailable. Select the export scope again."));
            }

            GachaScopeOption[] options = selected.Select(account =>
                new GachaScopeOption(account.Id, AccountLabel(account)) { Region = account.ServerRegion })
                .ToArray();
            string scope = selected.Length == allAccounts.Count
                ? AppLanguage.Format($"All accounts in the archive ({selected.Length})")
                : selected.Length == 1
                    ? AppLanguage.Format($"Current account: {options[0].Label}")
                    : AppLanguage.Format($"{selected.Length} selected accounts");
            var text = new List<string>
            {
                AppLanguage.Format($"Archive: {archive.Name}"),
                AppLanguage.Format($"Scope: {scope}"),
                AppLanguage.Text("Accounts:")
            };
            text.AddRange(options.Select(option => $"· {option.Label}"));
            text.Add(AppLanguage.Format($"Furina Gacha Portable v{GachaPortablePackage.CurrentVersion} (ZIP with Wishes and Odes from the selected accounts)"));
            text.Add(AppLanguage.Text("Includes gacha records and their provenance. The local receipt is stored separately."));
            text.Add(AppLanguage.Text("This gacha dataset excludes archive settings, credentials, and other kinds of data."));
            text.Add(AppLanguage.Text("The app validates the export before asking where to save it. Canceling discards the temporary copy."));
            return new(
                new GachaPortableExportPlan(archive.Id, archive.Name, options, scope, string.Join(Environment.NewLine, text)),
                null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return new(null, AppLanguage.Text("Couldn't read the archive and accounts. Try exporting again later."));
        }
    }

    private static string AccountLabel(GameAccount account) =>
        Management.ManagementTexts.AccountLabel(account);
}

internal static class GachaPortableExportText
{
    public static string FormatSaved(string fileName, int accountCount, int recordCount) =>
        AppLanguage.Format($"Saved {fileName}: {accountCount} accounts, {recordCount} records.") +
        AppLanguage.Format($"Exported a Furina gacha dataset (Portable v{GachaPortablePackage.CurrentVersion}).");
}
