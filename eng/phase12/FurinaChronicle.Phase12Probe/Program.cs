// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Globalization;
using FurinaChronicle.Phase12Probe;
using SQLite;

bool compare = args is [_, .., "--compare"];
var options = compare ? args[..^1] : args;
if (options is not ([_] or [_, "--catalog", _]))
{
    Console.Error.WriteLine("用法  FurinaChronicle.Phase12Probe <Userdata.db> [--catalog <目录>] [--compare]");
    return 2;
}

try
{
    var reference = new Dictionary<uint, uint>();
    if (compare)
    {
        Console.Error.WriteLine("按顺序输入本次游戏内看到的数量。未显示请留空，只有明确为零时才填 0。");
        foreach (uint id in BackpackInspection.Materials.Append(BackpackInspection.Control))
        {
            Console.Error.Write($"{id}  ");
            string? line = Console.ReadLine();
            if (line is null) throw new InvalidDataException("对照输入提前结束。");
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (!uint.TryParse(line.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out uint quantity))
                throw new InvalidDataException("对照数量必须是非负整数。");
            reference.Add(id, quantity);
        }
    }

    var report = await BackpackInspection.InspectAsync(options[0], reference, options.Length == 3 ? options[2] : null);
    Console.WriteLine($"背包共 {report.Rows} 行，{report.DistinctIds} 个物品编号。");
    Console.WriteLine($"按字段形态分组  无实例 {report.NonInstanceRows}  武器 {report.WeaponRows}  圣遗物 {report.ReliquaryRows}");
    if (report.WeaponRows + report.ReliquaryRows > 0)
    {
        Console.WriteLine(report.StoredAssignments is { } assignments
            ? $"库中装备归属  有角色 {assignments.WithAvatar}  标记未装备 {assignments.Unequipped}  未知 {assignments.Unknown}。角色可能沿用旧记录。"
            : "此版本缺少装备角色列，无法核对装备归属。");
    }
    if (report.CatalogRows is { } rows)
    {
        Console.WriteLine($"目录匹配  材料 {rows[CatalogKind.Material]}  家具 {rows[CatalogKind.Furniture]}  " +
            $"武器 {rows[CatalogKind.Weapon]}  圣遗物 {rows[CatalogKind.Reliquary]}  BeyondItem {rows[CatalogKind.BeyondItem]}");
        Console.WriteLine($"目录未收录 {rows[CatalogKind.Unknown]}  字段与类别冲突 {rows[CatalogKind.Conflict]}");
    }
    foreach (var (id, check) in report.Samples)
    {
        string status = check switch
        {
            QuantityCheck.Missing => "缺行，数量未知",
            QuantityCheck.StoredZero => "库内为零，游戏数量未核实",
            QuantityCheck.Present => "有数量，未对照",
            QuantityCheck.Match => "数量相符",
            QuantityCheck.Mismatch => "数量不符",
            _ => throw new InvalidOperationException(),
        };
        Console.WriteLine($"{id}  {status}{(id == BackpackInspection.Control ? "（额外对照）" : "")}");
    }

    if (compare)
        Console.WriteLine($"预定材料数量相符 {report.MatchedMaterials}/{BackpackInspection.Materials.Count}，不含额外对照。");
    Console.WriteLine("背包表不能证明登录角色、观察时刻、仓库类型或枚举终点。检查结果仅用于 P0 复核。");
    if (report.CatalogRows?[CatalogKind.Conflict] > 0) return 1;
    if (!compare) return report.HasAllSamples ? 0 : 1;
    bool controlOk = !reference.ContainsKey(BackpackInspection.Control)
        || report.Samples[BackpackInspection.Control] == QuantityCheck.Match;
    return report.AllMaterialsMatch && controlOk ? 0 : 1;
}
catch (InvalidDataException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or SQLiteException)
{
    Console.Error.WriteLine("读取失败，请检查来源文件、版本和隔离目录。");
    return 2;
}
