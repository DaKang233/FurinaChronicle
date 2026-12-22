// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Services.Gacha.Abstractions;
using FurinaChronicle.Services.Gacha.Exporting;

namespace FurinaChronicle.Infrastructure.Gacha.Exporting;

public sealed class GachaTableExportWriter(
    IGachaItemMetadataProvider metadataProvider)
    : IGachaTableExportWriter
{
    public async Task WriteAsync(
        Stream destination,
        GachaExportDocument document,
        GachaTableExportOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(options);
        if (!destination.CanWrite)
        {
            throw new ArgumentException(
                "The destination stream is not writable.",
                nameof(destination));
        }

        options.Validate();
        var resolver = new GachaExportValueResolver(metadataProvider);
        IReadOnlyList<string> headers = GetHeaders(options.Language);

        if (options.Format == GachaTableFormat.Csv)
        {
            await WriteCsvAsync(
                destination,
                document,
                options.Language,
                resolver,
                headers,
                cancellationToken);
            return;
        }

        await WriteXlsxAsync(
            destination,
            document,
            options.Language,
            resolver,
            headers,
            cancellationToken);
    }

    private static async Task WriteCsvAsync(
        Stream destination,
        GachaExportDocument document,
        string language,
        GachaExportValueResolver resolver,
        IReadOnlyList<string> headers,
        CancellationToken cancellationToken)
    {
        await using var writer = new StreamWriter(
            destination,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
            bufferSize: 16 * 1024,
            leaveOpen: true);

        await writer.WriteLineAsync(
            string.Join(",", headers.Select(value => EscapeCsv(value))));

        await ForEachRowAsync(
            document,
            language,
            resolver,
            async row =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                await writer.WriteLineAsync(
                    string.Join(
                        ",",
                        row.Select(value => EscapeCsv(
                            value,
                            neutralizeFormula: true))));
            },
            cancellationToken);
        await writer.FlushAsync(cancellationToken);
    }

    private static async Task WriteXlsxAsync(
        Stream destination,
        GachaExportDocument document,
        string language,
        GachaExportValueResolver resolver,
        IReadOnlyList<string> headers,
        CancellationToken cancellationToken)
    {
        using var archive = new ZipArchive(
            destination,
            ZipArchiveMode.Create,
            leaveOpen: true);

        WriteContentTypes(archive);
        WriteRootRelationships(archive);
        WriteWorkbook(archive);
        WriteWorkbookRelationships(archive);

        ZipArchiveEntry worksheetEntry =
            archive.CreateEntry(
                "xl/worksheets/sheet1.xml",
                CompressionLevel.Optimal);
        await using Stream worksheetStream = worksheetEntry.Open();
        using XmlWriter worksheet = XmlWriter.Create(
            worksheetStream,
            new XmlWriterSettings
            {
                Async = true,
                Encoding = new UTF8Encoding(false),
                CloseOutput = false
            });

        await worksheet.WriteStartDocumentAsync();
        await worksheet.WriteStartElementAsync(
            null,
            "worksheet",
            "http://schemas.openxmlformats.org/spreadsheetml/2006/main");
        await worksheet.WriteStartElementAsync(null, "sheetData", null);

        int rowNumber = 1;
        await WriteWorksheetRowAsync(
            worksheet,
            rowNumber++,
            headers);

        await ForEachRowAsync(
            document,
            language,
            resolver,
            async row =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                await WriteWorksheetRowAsync(
                    worksheet,
                    rowNumber++,
                    row);
            },
            cancellationToken);

        await worksheet.WriteEndElementAsync();
        await worksheet.WriteEndElementAsync();
        await worksheet.WriteEndDocumentAsync();
        await worksheet.FlushAsync();
    }

    private static async Task ForEachRowAsync(
        GachaExportDocument document,
        string language,
        GachaExportValueResolver resolver,
        Func<IReadOnlyList<string>, Task> writeRow,
        CancellationToken cancellationToken)
    {
        foreach (GachaExportAccount account in document.Accounts)
        {
            int index = 0;
            Dictionary<string, int?> pityByPool =
                new(StringComparer.Ordinal);

            foreach (GachaRecord record in account.Records)
            {
                cancellationToken.ThrowIfCancellationRequested();
                index++;

                var group = GachaPoolGroupResolver.Resolve(record);
                string poolKey = GachaExportValueResolver.GetPoolKey(record);
                int pullCount = Math.Max(1, record.Count);
                int? pityCount = pityByPool.GetValueOrDefault(poolKey, 0) + pullCount;

                string itemName = await resolver.GetReadableItemNameAsync(
                    record,
                    language,
                    cancellationToken);
                string itemType = await resolver.GetReadableItemTypeAsync(
                    record,
                    language,
                    cancellationToken);
                string poolName =
                    GachaExportValueResolver.GetPoolName(group, poolKey, language);
                int? rankType =
                    await resolver.GetReadableRankTypeAsync(
                        record,
                        cancellationToken);

                int topRank = group == GachaPoolGroup.StandardOde ? 4 : 5;
                if (rankType == topRank && pullCount > 1)
                {
                    pityCount = null;
                }
                pityByPool[poolKey] = rankType == topRank && pullCount == 1 ? 0 : pityCount;

                string archiveName = document.SourceArchive?.Name ?? string.Empty;
                string archiveId = document.SourceArchive?.Id.ToString("D") ??
                    string.Empty;
                string roleIdentityId = account.Account.RoleIdentity?.Id.Value
                    .ToString("D") ?? string.Empty;
                string gameBiz = account.Account.RoleIdentity?.NaturalIdentity
                    .GameBiz ?? string.Empty;
                string server = account.Account.RoleIdentity?.NaturalIdentity
                    .Server ?? string.Empty;
                string identityState = account.Account.RoleIdentity is null
                    ? "unresolved"
                    : "resolved";
                string sourceProvider =
                    record.Provenance.Source?.Provider ?? string.Empty;
                string sourceRecordId =
                    record.Provenance.Source?.SourceRecordId ?? string.Empty;
                string sourceSnapshotId =
                    record.Provenance.Source?.SourceSnapshotId ?? string.Empty;

                await writeRow(
                [
                    account.Account.Uid,
                    record.SourceRecordId,
                    record.Time.ToString(
                        "yyyy-MM-dd HH:mm:ss",
                        CultureInfo.InvariantCulture),
                    FormatOffset(record.Time.Offset),
                    itemName,
                    itemType,
                    poolName,
                    index.ToString(CultureInfo.InvariantCulture),
                    pityCount?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                    archiveName,
                    archiveId,
                    account.Account.Id.ToString("D"),
                    roleIdentityId,
                    gameBiz,
                    server,
                    identityState,
                    record.ItemId ?? string.Empty,
                    record.ItemName ?? string.Empty,
                    record.ItemType ?? string.Empty,
                    record.RankType?.ToString(CultureInfo.InvariantCulture) ??
                        string.Empty,
                    record.Count.ToString(CultureInfo.InvariantCulture),
                    record.Provenance.Origin.ToString(),
                    FormatTimestamp(record.Provenance.Timestamps.FetchedAt),
                    FormatTimestamp(record.Provenance.Timestamps.ImportedAt),
                    record.Provenance.AcquisitionBatchId?.Value.ToString("D") ??
                        string.Empty,
                    sourceProvider,
                    sourceRecordId,
                    sourceSnapshotId,
                    document.ExportedAt.ToString("O", CultureInfo.InvariantCulture),
                    document.CompletenessAssertion
                ]);

            }
        }
    }

    private static IReadOnlyList<string> GetHeaders(string language)
    {
        return language switch
        {
            GachaExportLanguages.TraditionalChinese =>
            [
                "UID", "ExternalID", "時間", "時區偏移",
                "物品名稱", "物品類型", "卡池", "所選範圍序號",
                "所選範圍保底內計數", "來源檔案名稱", "來源檔案ID",
                "帳號副本ID", "角色身份ID", "GameBiz", "伺服器",
                "身份狀態", "原始物品ID", "原始物品名稱", "原始物品類型",
                "原始星級", "數量", "資料來源", "抓取時間", "匯入時間",
                "採集批次ID", "來源提供者", "來源記錄ID", "來源快照ID",
                "匯出時間", "完整性聲明"
            ],
            GachaExportLanguages.English =>
            [
                "UID", "ExternalID", "Time", "Timezone Offset",
                "Item Name", "Item Type", "Gacha Type", "Selected-range Index",
                "Selected-range Pity Count", "Source Archive Name",
                "Source Archive ID", "Account Copy ID", "Role Identity ID",
                "GameBiz", "Server", "Identity State", "Stored Item ID",
                "Stored Item Name", "Stored Item Type", "Stored Rank",
                "Count", "Data Origin", "Fetched At", "Imported At",
                "Acquisition Batch ID", "Source Provider", "Source Record ID",
                "Source Snapshot ID", "Exported At", "Completeness Assertion"
            ],
            _ =>
            [
                "UID", "ExternalID", "时间", "时区偏移",
                "物品名称", "物品类型", "卡池", "所选范围序号",
                "所选范围保底内计数", "来源档案名称", "来源档案ID",
                "账号副本ID", "角色身份ID", "GameBiz", "服务器",
                "身份状态", "原始物品ID", "原始物品名称", "原始物品类型",
                "原始星级", "数量", "数据来源", "抓取时间", "导入时间",
                "采集批次ID", "来源提供者", "来源记录ID", "来源快照ID",
                "导出时间", "完整性声明"
            ]
        };
    }

    private static string FormatTimestamp(DateTimeOffset? value)
    {
        return value?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static string FormatOffset(TimeSpan offset)
    {
        char sign = offset < TimeSpan.Zero ? '-' : '+';
        offset = offset.Duration();
        return $"{sign}{offset.Hours:00}:{offset.Minutes:00}";
    }

    private static string EscapeCsv(
        string value,
        bool neutralizeFormula = false)
    {
        string safeValue =
            neutralizeFormula && HasSpreadsheetFormulaPrefix(value)
            ? $"'{value}"
            : value;

        if (!safeValue.Contains(',') &&
            !safeValue.Contains('"') &&
            !safeValue.Contains('\r') &&
            !safeValue.Contains('\n'))
        {
            return safeValue;
        }

        return $"\"{safeValue.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    private static bool HasSpreadsheetFormulaPrefix(string value)
    {
        ReadOnlySpan<char> trimmed = value.AsSpan().TrimStart();
        return !trimmed.IsEmpty &&
            trimmed[0] is '=' or '+' or '-' or '@';
    }

    private static async Task WriteWorksheetRowAsync(
        XmlWriter writer,
        int rowNumber,
        IReadOnlyList<string> values)
    {
        await writer.WriteStartElementAsync(null, "row", null);
        await writer.WriteAttributeStringAsync(
            null,
            "r",
            null,
            rowNumber.ToString(CultureInfo.InvariantCulture));

        for (int column = 0; column < values.Count; column++)
        {
            await writer.WriteStartElementAsync(null, "c", null);
            await writer.WriteAttributeStringAsync(
                null,
                "r",
                null,
                $"{GetColumnName(column + 1)}{rowNumber}");
            await writer.WriteAttributeStringAsync(null, "t", null, "inlineStr");
            await writer.WriteStartElementAsync(null, "is", null);
            await writer.WriteStartElementAsync(null, "t", null);
            await writer.WriteAttributeStringAsync(
                "xml",
                "space",
                "http://www.w3.org/XML/1998/namespace",
                "preserve");
            await writer.WriteStringAsync(
                SanitizeXmlText(values[column]));
            await writer.WriteEndElementAsync();
            await writer.WriteEndElementAsync();
            await writer.WriteEndElementAsync();
        }

        await writer.WriteEndElementAsync();
    }

    private static string SanitizeXmlText(string value)
    {
        StringBuilder? builder = null;

        for (int index = 0; index < value.Length; index++)
        {
            char character = value[index];
            if (XmlConvert.IsXmlChar(character))
            {
                builder?.Append(character);
                continue;
            }

            if (char.IsHighSurrogate(character) &&
                index + 1 < value.Length &&
                char.IsLowSurrogate(value[index + 1]))
            {
                if (builder is not null)
                {
                    builder.Append(character);
                    builder.Append(value[index + 1]);
                }

                index++;
                continue;
            }

            builder ??= new StringBuilder(value.Length)
                .Append(value, 0, index);
            builder.Append('\uFFFD');
        }

        return builder?.ToString() ?? value;
    }

    private static string GetColumnName(int column)
    {
        var result = new StringBuilder();
        while (column > 0)
        {
            column--;
            result.Insert(0, (char)('A' + column % 26));
            column /= 26;
        }
        return result.ToString();
    }

    private static void WriteContentTypes(ZipArchive archive)
    {
        WriteXmlEntry(
            archive,
            "[Content_Types].xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
            </Types>
            """);
    }

    private static void WriteRootRelationships(ZipArchive archive)
    {
        WriteXmlEntry(
            archive,
            "_rels/.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
            </Relationships>
            """);
    }

    private static void WriteWorkbook(ZipArchive archive)
    {
        WriteXmlEntry(
            archive,
            "xl/workbook.xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheets><sheet name="Gacha Records" sheetId="1" r:id="rId1"/></sheets>
            </workbook>
            """);
    }

    private static void WriteWorkbookRelationships(ZipArchive archive)
    {
        WriteXmlEntry(
            archive,
            "xl/_rels/workbook.xml.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
            </Relationships>
            """);
    }

    private static void WriteXmlEntry(
        ZipArchive archive,
        string name,
        string content)
    {
        ZipArchiveEntry entry =
            archive.CreateEntry(name, CompressionLevel.Optimal);
        using Stream stream = entry.Open();
        using var writer = new StreamWriter(
            stream,
            new UTF8Encoding(false));
        writer.Write(content);
    }
}
