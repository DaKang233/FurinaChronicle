// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text;
using FurinaChronicle.Presentation.Localization;

namespace FurinaChronicle.Presentation.Chronicle;

/// <summary>
/// Builds a localized, human-readable Markdown report from display entries.
/// The report is intentionally not re-importable; it never replaces a domain
/// export and never changes the underlying facts.
/// </summary>
public static class ChronicleMarkdownReport
{
    public static string NotImportableNotice =>
        AppLanguage.Text("This read-only report uses the current filters. Use a portable dataset or backup for import.");

    public static string TimeSemanticsNotice =>
        AppLanguage.Text("Entries distinguish event, observation, collection and unavailable times.");

    public static string Write(
        IEnumerable<ChronicleEntryDisplay> entries,
        string? dataScope = null,
        DateTimeOffset? generatedAt = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var builder = new StringBuilder();
        builder.AppendLine($"# {AppLanguage.Text("Chronicle")}");
        builder.AppendLine();
        builder.AppendLine("- " + AppLanguage.Format($"Scope: {dataScope ?? AppLanguage.Text("Current selection")}"));
        if (generatedAt is { } generated)
        {
            string timestamp = generated.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
            builder.AppendLine("- " + AppLanguage.Format($"Generated: {timestamp}"));
        }
        builder.AppendLine("- " + AppLanguage.Format($"Note: {NotImportableNotice}"));
        builder.AppendLine("- " + AppLanguage.Format($"Time: {TimeSemanticsNotice}"));
        builder.AppendLine();

        string? currentMonth = null;
        foreach (ChronicleEntryDisplay entry in Order(entries))
        {
            if (!string.Equals(currentMonth, entry.MonthKey, StringComparison.Ordinal))
            {
                currentMonth = entry.MonthKey;
                builder.AppendLine($"## {entry.MonthHeading}");
                builder.AppendLine();
            }

            builder.AppendLine($"- **{entry.Time.PrimaryText}** {entry.Title}");
            foreach (string detail in entry.Details)
            {
                builder.AppendLine($"  - {detail}");
            }
            builder.AppendLine();
        }

        return builder.ToString();
    }

    private static IReadOnlyList<ChronicleEntryDisplay> Order(
        IEnumerable<ChronicleEntryDisplay> entries) => entries
        .OrderBy(entry => entry.IsUndated ? 1 : 0)
        .ThenByDescending(entry => entry.SortAtUtc)
        .ThenByDescending(entry => entry.EntryId, StringComparer.Ordinal)
        .ToList();
}
