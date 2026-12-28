// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Services.Archives.Portable;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Management;

// UI-side mirror of the service's Replace scope shape/overlap rules. It is advisory: the formal
// planner validates again before planning, so a stale or hand-edited selection can never bypass
// the service boundary.
public static class ArchiveReplaceScopeValidator
{
    private static readonly IReadOnlySet<ArchiveReplaceDomain> AllDomains =
        Enum.GetValues<ArchiveReplaceDomain>().ToHashSet();

    public static string? Validate(
        ArchiveCatalog catalog,
        IReadOnlyList<ArchiveReplaceSelection> selections,
        bool includesDiary = true,
        bool includesAchievements = true,
        bool includesBags = true)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(selections);
        if (selections.Count == 0)
        {
            return AppLanguage.Text("Choose at least one archive, account, or domain to replace.");
        }

        if (selections.Distinct().Count() != selections.Count)
        {
            return AppLanguage.Text("The replacement scope contains duplicates. Adjust the selection and try again. No data was written.");
        }

        IReadOnlyDictionary<Guid, ArchiveCatalogArchive> archives =
            catalog.Archives.ToDictionary(item => item.ArchiveReference);
        var covered = new HashSet<(Guid Archive, Guid Account, ArchiveReplaceDomain Domain)>();
        foreach (ArchiveReplaceSelection selection in selections)
        {
            if (selection.SourceArchiveReference == Guid.Empty ||
                !archives.TryGetValue(
                    selection.SourceArchiveReference,
                    out ArchiveCatalogArchive? archive))
            {
                return AppLanguage.Text("The replacement scope refers to a source archive that does not exist. No data was written.");
            }

            Guid[] accountIds;
            IReadOnlySet<ArchiveReplaceDomain> domains;
            switch (selection.Kind)
            {
                case ArchiveReplaceScopeKind.Archive
                    when selection.SourceAccountReference is null &&
                         selection.Domain is null:
                    accountIds = archive.Accounts
                        .Select(item => item.AccountReference)
                        .ToArray();
                    domains = AllDomains;
                    break;
                case ArchiveReplaceScopeKind.Account
                    when selection.SourceAccountReference is Guid accountId &&
                         selection.Domain is null:
                    if (archive.Accounts.All(item => item.AccountReference != accountId))
                    {
                        return AppLanguage.Text("The replacement scope refers to an account missing from the archive. No data was written.");
                    }

                    accountIds = [accountId];
                    domains = AllDomains;
                    break;
                case ArchiveReplaceScopeKind.Domain
                    when selection.SourceAccountReference is Guid accountId &&
                         selection.Domain is ArchiveReplaceDomain domain &&
                         Enum.IsDefined(domain):
                    if (domain == ArchiveReplaceDomain.BagSnapshots && !includesBags)
                    {
                        return ArchiveDomainPresentation.LegacyBags;
                    }
                    if (domain == ArchiveReplaceDomain.Achievements && !includesAchievements)
                    {
                        return ArchiveDomainPresentation.LegacyAchievements;
                    }
                    if (domain == ArchiveReplaceDomain.TravelersDiary && !includesDiary)
                    {
                        return ArchiveDiaryPresentation.LegacyScope;
                    }
                    if (archive.Accounts.All(item => item.AccountReference != accountId))
                    {
                        return AppLanguage.Text("The replacement scope refers to an account missing from the archive. No data was written.");
                    }

                    accountIds = [accountId];
                    domains = new HashSet<ArchiveReplaceDomain> { domain };
                    break;
                default:
                    return AppLanguage.Text("The replacement scope is invalid. No data was written.");
            }

            foreach (Guid accountId in accountIds)
            foreach (ArchiveReplaceDomain domain in domains)
            {
                if (!covered.Add((selection.SourceArchiveReference, accountId, domain)))
                {
                    return AppLanguage.Text("The replacement scopes overlap. ") +
                        AppLanguage.Text("Adjust the selection and try again. No data was written.");
                }
            }
        }

        return null;
    }

    public static string Describe(
        ArchiveCatalog? catalog,
        ArchiveReplaceSelection selection)
    {
        string archiveName = catalog?.Archives
            .FirstOrDefault(item => item.ArchiveReference == selection.SourceArchiveReference)
            ?.Name ?? selection.SourceArchiveReference.ToString("N")[..8];
        if (selection.Kind == ArchiveReplaceScopeKind.Archive)
        {
            return AppLanguage.Format($"Entire archive: {archiveName}");
        }

        string account = selection.SourceAccountReference is Guid accountId
            ? catalog?.Archives
                .SelectMany(item => item.Accounts)
                .FirstOrDefault(item => item.AccountReference == accountId)
                ?.LegacyUid ?? accountId.ToString("N")[..8]
            : AppLanguage.Text("No account selected");
        return selection.Kind == ArchiveReplaceScopeKind.Account
            ? AppLanguage.Format($"Archive {archiveName} / Account {account} (domains included in the backup)")
            : AppLanguage.Format($"Archive {archiveName} / Account {account} / Domain {DomainLabel(selection.Domain)}");
    }

    public static string DomainLabel(ArchiveReplaceDomain? domain) => domain switch
    {
        ArchiveReplaceDomain.Gacha => AppLanguage.Text("Gacha"),
        ArchiveReplaceDomain.ItemObservation => AppLanguage.Text("Character and weapon observations"),
        ArchiveReplaceDomain.ManualAcquisition => AppLanguage.Text("Manual acquisitions"),
        ArchiveReplaceDomain.ChallengeObservation => AppLanguage.Text("Challenge observations"),
        ArchiveReplaceDomain.TravelersDiary => AppLanguage.Text("Traveler's Diary"),
        ArchiveReplaceDomain.BagSnapshots => AppLanguage.Text("Bag snapshots"),
        ArchiveReplaceDomain.Achievements => AppLanguage.Text("Achievements"),
        _ => AppLanguage.Text("Unspecified")
    };
}
