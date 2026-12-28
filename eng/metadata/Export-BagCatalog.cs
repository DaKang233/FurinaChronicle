// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

#:package Magick.NET-Q8-x64@15.1.2
#:property PublishAot=false

using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ImageMagick;

if (args.Length < 4)
    throw new ArgumentException("Expected Genshin metadata, raw icons, output, supplementary tables and optional additional icon directories.");

string output = Directory.CreateDirectory(args[2]).FullName;
HashSet<string> icons = new(StringComparer.Ordinal);
var options = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
using (var catalog = ZipFile.Open(Path.Combine(output, "genshin-bag.v1.zip"), ZipArchiveMode.Create))
{
    string[] names = ["Material", "Weapon", "Reliquary", "ReliquarySet", "Furniture", "BeyondItem"];
    foreach (string table in names)
    {
        foreach (string language in new[] { "CHS", "EN" })
        {
            var rows = Read(table, language);
            foreach (var node in rows)
            {
                var row = node!.AsObject();
                foreach (string name in new[] { "Icon", "AwakenIcon", "ItemIcon" })
                    if (row[name]?.GetValue<string>() is { Length: > 0 } icon) icons.Add(icon);
                foreach (string key in row.Select(pair => pair.Key).ToArray())
                    if (key is not ("Id" or "Ids" or "Name" or "Icon" or "RankLevel" or "MaterialType" or
                        "TypeDescription" or "Description" or "AwakenIcon" or "WeaponType" or "PromoteId" or
                        "Affix" or "GrowCurves" or "EquipType" or "SetId" or "Descriptions" or "NeedNumber" or
                        "Comfort" or "ItemIcon"))
                        row.Remove(key);
            }
            using var file = Create(catalog, $"{language}/{table}.json", CompressionLevel.SmallestSize);
            JsonSerializer.Serialize(file, rows, options);
        }
    }
    foreach (string language in new[] { "CHS", "EN" })
    {
        var materialIds = Read("Material", language).Select(row => row!["Id"]!.GetValue<uint>()).ToHashSet();
        var text = Supplement("TextMap" + language);
        var medium = Supplement("TextMap_Medium" + language);
        foreach (string table in new[] { "Material", "BeyondHallFacility", "TpsWeapon" })
        {
            var extra = new JsonArray();
            foreach (var item in Supplement(table + "ExcelConfigData").AsArray())
            {
                uint id = item!["id"]!.GetValue<uint>();
                if (table == "Material" && materialIds.Contains(id)) continue;
                if (table == "TpsWeapon" && (item["itemType"]?.GetValue<string>() != "ITEM_TPS_WEAPON" ||
                    item["globalItemLimit"]?.GetValue<int>() != 1 || !IsSpecialWeapon(id)))
                    throw new InvalidDataException("Review the special weapon identifiers and instance limits.");

                string Localized(string key)
                {
                    if (item[key + "TextMapHash"]?.ToString() is not { } hash) return "";
                    return medium[hash]?.GetValue<string>() ?? text[hash]?.GetValue<string>() ?? "";
                }

                var name = Localized("name");
                if (string.IsNullOrWhiteSpace(name)) continue;
                string icon = item["icon"]?.GetValue<string>() ?? "";
                if (icon.Length > 0) icons.Add(icon);
                extra.Add(new JsonObject
                {
                    ["Id"] = id, ["Name"] = name, ["Icon"] = icon,
                    ["RankLevel"] = item["rankLevel"]?.GetValue<int>() ?? 0,
                    ["TypeDescription"] = Localized("typeDesc"),
                    ["Description"] = Localized("desc"),
                    ["MaterialType"] = MaterialType(item["materialType"]?.GetValue<string>()),
                });
            }
            if (table == "TpsWeapon" && extra.Count != 10)
                throw new InvalidDataException("Incomplete special weapon catalog.");
            using var file = Create(catalog, $"{language}/{table}Supplement.json", CompressionLevel.SmallestSize);
            JsonSerializer.Serialize(file, extra, options);
            Console.WriteLine($"{language} {table}: {extra.Count} additional rows.");
        }
    }
    foreach (string table in new[] { "ReliquaryMainAffix", "ReliquaryMainAffixLevel", "ReliquarySubAffix", "WeaponCurve", "WeaponPromote" })
    {
        using var file = Create(catalog, table + ".json", CompressionLevel.SmallestSize);
        JsonSerializer.Serialize(file, Read(table, "CHS"), options);
    }
}

var files = new[] { args[1] }.Concat(args.Skip(4))
    .SelectMany(root => Directory.EnumerateFiles(root, "*.png", SearchOption.AllDirectories))
    .Select(path => (Path: path, Name: Path.GetFileNameWithoutExtension(path)))
    .Where(i => icons.Contains(i.Name)).DistinctBy(i => i.Name).OrderBy(i => i.Name, StringComparer.Ordinal).ToArray();
using (var bundle = ZipFile.Open(Path.Combine(output, "genshin-bag-icons.v1.zip"), ZipArchiveMode.Create))
{
    foreach (var batch in files.Chunk(128))
    {
        var thumbnails = batch.AsParallel().AsOrdered().WithDegreeOfParallelism(Math.Min(8, Environment.ProcessorCount))
            .Select(i =>
            {
                using var image = new MagickImage(i.Path);
                image.Resize(96, 96);
                image.Strip();
                image.Quantize(new QuantizeSettings { Colors = 256, DitherMethod = DitherMethod.No });
                return (i.Name, Data: image.ToByteArray(MagickFormat.Png));
            }).ToArray();
        foreach (var thumbnail in thumbnails)
        {
            using var file = Create(bundle, thumbnail.Name + ".png", CompressionLevel.NoCompression);
            file.Write(thumbnail.Data);
        }
    }
}
Console.WriteLine($"Bundled {files.Length} distinct icons.");

JsonNode Supplement(string file) => JsonNode.Parse(File.ReadAllBytes(Path.Combine(args[3], file + ".json")))!;

static bool IsSpecialWeapon(uint id) => id is >= 224001 and <= 224008 or 224101 or 224102;

static int MaterialType(string? type) => type switch
{
    "MATERIAL_QUEST" => 2, "MATERIAL_EXCHANGE" => 4, "MATERIAL_CONSUME" => 5,
    "MATERIAL_AVATAR" => 7, "MATERIAL_ADSORBATE" => 8, "MATERIAL_CHEST" => 12,
    "MATERIAL_RELIQUARY_MATERIAL" => 13, "MATERIAL_SELECTABLE_CHEST" => 17,
    "MATERIAL_FLYCLOAK" => 18, "MATERIAL_NAMECARD" => 19, "MATERIAL_WIDGET" => 21,
    "MATERIAL_CHEST_BATCH_USE" => 22, "MATERIAL_WOOD" => 25, "MATERIAL_COSTUME" => 30,
    "MATERIAL_GCG_CARD" => 42, "MATERIAL_GCG_CARD_FACE" => 43, "MATERIAL_GCG_CARD_BACK" => 44,
    "MATERIAL_GCG_FIELD" => 45, "MATERIAL_GCG_EXCHANGE_ITEM" => 48, "MATERIAL_PROFILE_PICTURE" => 50,
    "MATERIAL_PHOTOGRAPH_POSE" => 53, "MATERIAL_AVATAR_TRACE" => 54,
    "MATERIAL_WEAPON_SKIN" => 66, "MATERIAL_PROFILE_FRAME" => 74, "MATERIAL_TPS_ACCESSORY" => 87,
    _ => 0,
};

JsonArray Read(string name, string language)
{
    var path = Path.Combine(args[0], language, name + ".json");
    return JsonNode.Parse(File.ReadAllText(path))!.AsArray();
}

static Stream Create(ZipArchive zip, string name, CompressionLevel compression)
{
    var entry = zip.CreateEntry(name, compression);
    entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    return entry.Open();
}
