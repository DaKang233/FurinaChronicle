// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

#:property PublishAot=false
#:project ../../src/FurinaChronicle.Infrastructure/FurinaChronicle.Infrastructure.csproj

using FurinaChronicle.Core.Archives;
using FurinaChronicle.Core.History;
using FurinaChronicle.Core.Inventory;
using FurinaChronicle.Core.Records;
using FurinaChronicle.Infrastructure.Persistence.Sqlite;
using FurinaChronicle.Services.Archives;

// Generate only a new UI-1 preview under the repository's ignored test output.
static string OutputDirectory([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
    Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "../../artifacts/character-layout/fixture"));
var root = Directory.CreateDirectory(Path.Combine(OutputDirectory(), Guid.NewGuid().ToString("N")));
var directory = root.CreateSubdirectory(Path.Combine("UI1", "WinUI"));
await using var database = new FurinaDatabase(new SqliteDatabaseOptions(Path.Combine(directory.FullName, "ui1-preview.db3")));
await database.InitializeAsync();
var archives = new SqlitePlayerArchiveRepository(database);
var archive = await new CreatePlayerArchive(archives).ExecuteAsync("01 合成档案");
var account = await new AddGameAccount(archives, new SqliteGameAccountRepository(database))
    .ExecuteAsync(archive.Id, "100000001", GameServerRegion.ChinaOfficial, "A 合成账号");

// Public artwork is optional. Layout assertions also work with the network disconnected.
const string icon = "https://enka.network/ui/";
const string property = "https://act-webstatic.mihoyo.com/game_record/genshin/avatar_prop/avatar_prop_";
var metadata = new CharacterResponseMetadata(new Dictionary<string, CharacterPropertyMetadata>
{
    ["2000"] = new(2000, "生命值上限", property + "2000.png", null),
    ["2001"] = new(2001, "攻击力", property + "2001.png", null),
    ["2002"] = new(2002, "防御力", property + "2002.png", null),
    ["2"] = new(2, "生命值", property + "2000.png", null),
    ["4"] = new(4, "基础攻击力", property + "2001.png", null),
    ["5"] = new(5, "攻击力", property + "2001.png", null),
    ["30"] = new(30, "物理伤害加成", property + "30.png", null),
    ["28"] = new(28, "元素精通", property + "28.png", null),
    ["42"] = new(42, "水元素伤害加成", property + "42.png", null),
    ["20"] = new(20, "暴击率", property + "20.png", null),
    ["22"] = new(22, "暴击伤害", null, null),
    ["26"] = new(26, "治疗加成", property + "26.png", null),
    ["27"] = new(27, "受治疗加成", null, null),
    ["23"] = new(23, "元素充能效率", property + "23.png", null),
}, null, null, null, null);
var detail = new CharacterDetail(
    Name: "芙宁娜", Element: "Hydro", Rarity: 5, Friendship: 10, Ascension: 6,
    Icon: icon + "UI_AvatarIcon_Furina.png", SideIcon: null, Portrait: null, CardImage: null, IsFeatured: null,
    WeaponType: 1,
    Weapon: new(11501, "风鹰剑", icon + "UI_EquipIcon_Sword_Falcon.png", 1, "单手剑", 5, 90, 1, 6, null,
        new(4, null, null, "674"), new(30, null, null, "41.3%")),
    Constellations: [
        new(1, 1, "命座一", icon + "UI_Talent_S_Furina_01.png", true, null),
        new(2, 2, "命座二", icon + "UI_Talent_S_Furina_02.png", false, null),
    ],
    Talents: [
        new(101, 1, 13, "孤心沙龙", icon + "Skill_S_Furina_01.png", true, "<b>水元素伤害</b>",
            [new("技能伤害", "<b>124.5%</b>"), new("持续时间", "30秒"), new("冷却时间", "20秒")]),
        new(102, 2, 1, "固有天赋", null, true, null, null),
        new(103, 1, null, "无等级天赋", null, false, null, null),
    ],
    SelectedStats: null,
    BaseStats: [new(2000, "15307", "24180", "39487"), new(2001, "823", "450", "1273"), new(2002, "699", "81", "780"),
        new(28, null, null, "58")],
    AdvancedStats: [new(20, null, null, "75.5%"), new(22, null, null, "219.3%"), new(23, null, null, "142.1%")],
    ElementalStats: [new(42, null, null, "46.6%")],
    Artifacts: [
        new(32544, 1, "生之花", "黄金乐曲的变奏", icon + "UI_RelicIcon_15032_4.png", 5, 20, new(15032, "黄金剧团", null),
            new(2, "4780", null), [new(20, "10.5%", 3), new(22, "7.8%", 0), new(23, "11.7%", 2)]),
        new(32524, 2, "死之羽", "黄金飞鸟的落羽", icon + "UI_RelicIcon_15032_2.png", 5, 16, new(15032, "黄金剧团", null),
            new(5, "258", null), [new(22, "18.6%", 2), new(20, "3.5%", 0)]),
    ],
    Costumes: null, ArtifactRecommendation: null, IsTpsUnlocked: null, WeaponSkin: null);
var time = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.FromHours(8));
// Exercise the language of the MiYouShe feed with synthetic data confined to this preview.
var observation = new ItemStateObservation(ItemObservationId.New(), account.Id, InventoryItemKind.Character,
    DataCompleteness.Complete,
    [new(InventoryItemKind.Character, "10000089", null, null, 90, 1,
        InventoryFieldCoverage.Level | InventoryFieldCoverage.Progression, DataCompleteness.Complete, detail)],
    new RecordProvenance(DataOrigin.OfficialApi, new RecordTimestamps(ObservedAt: time, FetchedAt: time),
        new DataSourceReference("miyoushe")), metadata);
var store = new SqliteGachaAtomicChangeStore(database);
var result = await store.CommitItemObservationsAsync(new(OperationId.New(), DataChangeOperationKind.Refresh,
    DataOrigin.OfficialApi, "Synthetic character layout", time, time, [observation]));
if (result.Status != ChangeExecutionStatus.Applied)
    throw new InvalidOperationException($"Could not create synthetic character observation ({result.Status}).");
Console.WriteLine(root.FullName);
