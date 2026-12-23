// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Services.Archives;

using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Management;

// Shared wording for the archive/account management page. The destructive confirmations mirror
// the MAUI host so both front ends communicate the same cascade scope and irreversibility.
public static class ManagementTexts
{
    public static string DeleteArchiveConfirmation => AppLanguage.Text(
        "Permanently delete this archive, including its game accounts and local records? " +
        "This action cannot be undone. Exports, other devices, and cloud backups are unaffected.");

    public static string DeleteAccountConfirmation => AppLanguage.Text(
        "Permanently delete this game account and its local records in this archive? " +
        "This action cannot be undone. Other archives, exports, devices, and cloud backups are unaffected.");

    public static string RegionLabel(GameServerRegion region) => region switch
    {
        GameServerRegion.ChinaOfficial => AppLanguage.Text("Celestia (Mainland China)"),
        GameServerRegion.ChinaBilibili => AppLanguage.Text("Irminsul (Bilibili)"),
        GameServerRegion.America => AppLanguage.Text("America"),
        GameServerRegion.Europe => AppLanguage.Text("Europe"),
        GameServerRegion.Asia => AppLanguage.Text("Asia"),
        GameServerRegion.TaiwanHongKongMacao => AppLanguage.Text("TW, HK, MO"),
        _ => AppLanguage.Text("Unknown server")
    };

    public static string AccountLabel(GameAccount account) =>
        (string.IsNullOrWhiteSpace(account.DisplayName) || account.DisplayName.Contains(account.Uid, StringComparison.Ordinal)
            ? "" : $"{account.DisplayName} · ") + AppLanguage.Format($"UID {account.Uid} · Genshin Impact · {RegionLabel(account.ServerRegion)}");

    public static string IdentityStatus(
        GameAccount account,
        UnresolvedGameAccountDiagnostic? diagnostic)
    {
        if (diagnostic is not null)
        {
            return AppLanguage.Format($"Identity needs review: {UnresolvedReasonLabel(diagnostic.Reason)}");
        }

        return account.RoleIdentity is not null
            ? AppLanguage.Text("Identity confirmed")
            : AppLanguage.Text("Identity unresolved (missing role identity)");
    }

    public static string UnresolvedReasonLabel(UnresolvedGameAccountReason reason) =>
        reason switch
        {
            UnresolvedGameAccountReason.PlaceholderAccount => AppLanguage.Text("Placeholder account awaiting confirmation"),
            UnresolvedGameAccountReason.InvalidUid => AppLanguage.Text("Invalid UID format"),
            UnresolvedGameAccountReason.UidRegionMismatch => AppLanguage.Text("The UID points to a different server"),
            UnresolvedGameAccountReason.UnknownServerRegion => AppLanguage.Text("Unknown server"),
            _ => AppLanguage.Text("Resolved role identity is missing")
        };

    public static string ArchiveCascadeWarning(int accountCount) =>
        AppLanguage.Format($"Permanently deletes {accountCount} account copies, their gacha records, revisions, and undo history. This does not affect exports, other devices, or cloud backups.");

    public static string AccountCascadeWarning() =>
        AppLanguage.Text("Permanently deletes this account copy's gacha records, revisions, and undo history. " +
            "This does not affect other archives, exports, other devices, or cloud backups.");

    // Only surface messages that business use cases deliberately write in Chinese. Unknown
    // exceptions must not leak paths or SQLite details into the UI.
    public static string DescribeOperationFailure(Exception exception) => exception switch
    {
        ArgumentException or InvalidOperationException or KeyNotFoundException
            when IsSafeMessage(exception.Message) => exception.Message,
        _ => AppLanguage.Text("The operation couldn't complete. Reload and try again.")
    };

    private static bool IsSafeMessage(string? message) =>
        !string.IsNullOrWhiteSpace(message) &&
        message.Length <= 160 &&
        !message.Contains('\\', StringComparison.Ordinal) &&
        !message.Contains('/', StringComparison.Ordinal) &&
        !message.Contains("SQLite", StringComparison.OrdinalIgnoreCase);
}
