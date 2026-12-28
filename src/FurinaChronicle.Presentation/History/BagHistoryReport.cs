// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Services.Inventory;
using static FurinaChronicle.Presentation.Localization.AppLanguage;

namespace FurinaChronicle.Presentation.History;

internal static class BagHistoryReport
{
    public static async Task<string> BuildAsync(BagCollectionTarget target, IBagSnapshotStore store,
        IBagCatalog catalog, IReadOnlyList<BagSnapshotChoice> history, BagSnapshot? earlier,
        BagSnapshot current, IReadOnlyList<BagItemCard> rows, string note, string changeHeader, CancellationToken token)
    {
        var body = new StringBuilder();
        body.Append("# ").AppendLine(Text("Bag history")).AppendLine()
            .Append("- ").Append(Escape(target.Archive.Name)).Append(" · ")
            .AppendLine(Escape(BagHistoryState.AccountLabel(target.Account)))
            .Append("- ").AppendLine(BagHistoryState.ScopeDescription)
            .Append("- ").AppendLine(BagHistoryState.SourceDescription)
            .Append("- ").AppendLine(Text("Missing quantities are unknown. Use a full backup (.fca) to transfer history."))
            .AppendLine();
        if (earlier is not null)
        {
            body.Append("## ").AppendLine(Text("Compare snapshots")).AppendLine()
                .AppendLine($"{Time(earlier.ObservedAt)} → {Time(current.ObservedAt)}").AppendLine()
                .AppendLine(note).AppendLine()
                .AppendLine($"| ID | {Text("Item")} | {Text("Earlier")} | {Text("Selected")} | {changeHeader} |")
                .AppendLine("| --- | --- | ---: | ---: | ---: |");
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                body.AppendLine($"| {Identity(row)} | {Escape(row.Name)} | {row.Earlier} | {row.Current} | {row.Change} |");
            }
            body.AppendLine();
        }

        body.Append("## ").AppendLine(Text("All snapshots")).AppendLine();
        foreach (var header in history.Reverse())
        {
            token.ThrowIfCancellationRequested();
            var entry = await store.FindAsync(target.Account.Id, header.Id, token).ConfigureAwait(false);
            if (entry is null || BagSnapshotHeader.From(entry) != header.Header ||
                entry.GameAccountId != target.Account.Id || entry.GameRoleIdentityId != target.Account.RoleIdentity!.Id.Value)
                throw new InvalidDataException("The inventory changed during export.");
            body.Append("### ").Append(Time(entry.ObservedAt)).Append(" · ").AppendLine(header.Scope)
                .AppendLine().Append("- ").AppendLine(Format($"Saved {Time(entry.ImportedAt)}."))
                .Append("- ID · ").AppendLine(entry.SnapshotId.ToString("D")).AppendLine()
                .AppendLine($"| ID | {Text("Item")} | {Text("Type")} | {Text("Quantity")} / {Text("Level")} |")
                .AppendLine("| --- | --- | --- | ---: |");
            foreach (var item in BagInventoryComparer.Build(entry))
            {
                token.ThrowIfCancellationRequested();
                var card = new BagItemCard(catalog, item);
                body.AppendLine($"| {Identity(card)} | {Escape(card.Name)} | {Escape(card.TypeName)} | {card.Amount} {card.Flags} |");
            }
            body.AppendLine();
        }
        return body.ToString();
    }

    private static string Identity(BagItemCard card) =>
        card.Row.Item is { Kind: BagEntryKind.Weapon or BagEntryKind.Artifact or BagEntryKind.SpecialWeapon or BagEntryKind.Unknown, InstanceId: { } instance }
            ? $"{card.ItemId} / {instance}" : card.ItemId;

    private static string Time(DateTimeOffset? time) => time!.Value.ToString("O", CultureInfo.InvariantCulture);

    private static string Escape(string text)
    {
        var result = new StringBuilder();
        foreach (char character in text.ReplaceLineEndings(" "))
        {
            if (char.IsControl(character))
            {
                result.Append(' ');
                continue;
            }
            if (char.IsAscii(character) && !char.IsAsciiLetterOrDigit(character) && !char.IsWhiteSpace(character)) result.Append('\\');
            result.Append(character);
        }
        return result.ToString();
    }
}
