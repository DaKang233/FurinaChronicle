// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using FurinaChronicle.Presentation.Localization;
using FurinaChronicle.Services.Gacha.Exporting;

namespace FurinaChronicle.App.Exporting;

public sealed record UigfExportDialogResult(
    IReadOnlyList<Guid> GameAccountIds,
    UigfV42ExportOptions Options);

public sealed record TableExportDialogResult(
    IReadOnlyList<Guid> GameAccountIds,
    GachaTableExportOptions Options);

internal sealed record ExportLanguageOption(
    string DisplayName,
    string Code)
{
    public override string ToString() => DisplayName;

    public static ExportLanguageOption[] All =>
    [
        new(AppLanguage.Text("Simplified Chinese"), GachaExportLanguages.SimplifiedChinese),
        new(AppLanguage.Text("Traditional Chinese"), GachaExportLanguages.TraditionalChinese),
        new(AppLanguage.Text("English"), GachaExportLanguages.English)
    ];
}

internal sealed record TableFormatOption(
    string DisplayName,
    GachaTableFormat Format)
{
    public override string ToString() => DisplayName;

    public static TableFormatOption[] All =>
    [
        new(AppLanguage.Text("Excel workbook (.xlsx)"), GachaTableFormat.Xlsx),
        new(AppLanguage.Text("CSV (.csv)"), GachaTableFormat.Csv)
    ];
}
