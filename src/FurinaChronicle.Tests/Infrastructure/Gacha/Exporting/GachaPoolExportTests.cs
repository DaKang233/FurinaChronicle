// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.Gacha;
using FurinaChronicle.Infrastructure.Gacha.Exporting;
using FurinaChronicle.Infrastructure.Gacha.Metadata;
using FurinaChronicle.Services.Gacha.Exporting;

namespace FurinaChronicle.Tests.Infrastructure.Gacha.Exporting;

public sealed class GachaPoolExportTests
{
    private static readonly DateTimeOffset Time = new(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly GameAccount Account = new(Guid.NewGuid(), Guid.NewGuid(), "100000001",
        GameServerRegion.ChinaOfficial, null, false, Time, Time);

    [Theory]
    [InlineData("zh-cn", "角色活动祈愿", "活动颂愿", "常驻颂愿", "未知卡池（901）")]
    [InlineData("zh-tw", "角色活動祈願", "活動頌願", "常駐頌願", "未知卡池（901）")]
    [InlineData("en-us", "Character Event Gacha", "Event Ode", "Standard Ode", "Unknown Gacha (901)")]
    public void ReadableNameUsesTheSameGroupForAliasedAndCanonicalTypes(
        string language, string character, string featured, string standard, string unknown)
    {
        string Name(string type, string? uigf = null) =>
            GachaExportValueResolver.GetPoolName(Record(1, type, 3, uigf), language);

        Assert.Equal(character, Name("400"));
        Assert.Equal(character, Name("301"));
        Assert.Equal(character, Name("400", "  "));
        Assert.Equal(character, Name("901", "301"));
        Assert.Equal(standard, Name("1000"));
        foreach (var code in new[] { "2000", "20011", "20012", "20021", "20022" })
            Assert.Equal(featured, Name(code));
        Assert.Equal(unknown, Name("901"));
        Assert.NotEqual(unknown, Name("902"));
    }

    [Theory]
    [InlineData(GachaTableFormat.Csv)]
    [InlineData(GachaTableFormat.Xlsx)]
    public async Task TableCountsSharedPoolsWithoutNormalizedCodesAndKeepsUnknownPoolsSeparate(
        GachaTableFormat format)
    {
        GachaRecord[] records =
        [
            Record(1, "301", 3, "301"),
            Record(2, "400", 5),
            Record(3, "301", 4),
            Record(4, "20011", 3),
            Record(5, "1000", 2),
            Record(6, "20012", 4),
            Record(7, "20021", 3, " "),
            Record(8, "20022", 5),
            Record(9, "2000", 3),
            Record(10, "1000", 4),
            Record(11, "1000", 2),
            Record(12, "901", 3),
            Record(13, "902", 3),
            Record(14, "901", 4)
        ];
        using var output = new MemoryStream();
        var writer = new GachaTableExportWriter(new EmptyGachaItemMetadataProvider());
        await writer.WriteAsync(output, new GachaExportDocument(Time, [new(Account, 8, records)]),
            new GachaTableExportOptions(format, GachaExportLanguages.English));

        var rows = ReadRows(output, format);
        Assert.Equal(new[] { "1", "2", "1", "1", "1", "2", "3", "4", "1", "2", "1", "1", "1", "2" },
            rows.Select(row => row[8]));
        Assert.Equal("Character Event Gacha", rows[1][6]);
        Assert.Equal("Event Ode", rows[7][6]);
        Assert.Equal("Standard Ode", rows[9][6]);
        Assert.Equal("Unknown Gacha (901)", rows[11][6]);
        Assert.Equal("Unknown Gacha (902)", rows[12][6]);
    }

    private static GachaRecord Record(int i, string type, int rank, string? uigf = null)
    {
        var system = GachaSystems.SystemFor(type);
        return new GachaRecord(Account.Id, GachaSystems.RecordId(system, i.ToString()), "Example", rank,
            Time.AddMinutes(i))
        {
            GachaType = type,
            UigfGachaType = uigf,
            ScheduleId = system == GachaSystem.Ode ? "1" : null,
            ItemId = "1",
            ItemType = "Example"
        };
    }

    private static string[][] ReadRows(MemoryStream output, GachaTableFormat format)
    {
        if (format == GachaTableFormat.Csv)
        {
            // The synthetic values deliberately contain no quoted delimiters.
            return Encoding.UTF8.GetString(output.ToArray())
                .Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries)
                .Skip(1).Select(line => line.Split(',')).ToArray();
        }

        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        using var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        return XDocument.Load(sheet).Descendants(ns + "row").Skip(1)
            .Select(row => row.Elements(ns + "c").Select(cell => cell.Value).ToArray()).ToArray();
    }
}
