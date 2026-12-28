# 离线元数据更新

## 背包图鉴

应用仓库中已包含两份构建结果，普通编译不需要下载资源或安装图像工具。`Export-BagCatalog.cs` 是仅在刷新图鉴时运行的 .NET 10 文件应用。以 Windows x64 运行，使用 Magick.NET 15.1.2 将通用图标缩为 96 像素内的索引 PNG。所有输入来自物品表，禁止根据用户背包生成下载清单。

| 参数 | 内容 |
|---|---|
| 1 | Snap.Metadata 的 `Genshin` 目录，包含 `CHS` 和 `EN`。当前使用发布目录快照 `07e4cee547cf2552e7de1c1caa0bf6c81b529e66`。 |
| 2 | 静态资源 `raw` 目录。按文件名与物品表关联，不使用物品显示名称。 |
| 3 | 空输出目录。 |
| 4 | [AnimeGameData 固定版本](https://github.com/DimbreathBot/AnimeGameData/tree/660786898272e87b5c80560aa4b1e0f6b7cd908c) 的补充表，放在同一目录。取 `ExcelBinOutput` 下 Material、BeyondHallFacility 和 TpsWeapon 三个 `*ExcelConfigData.json`，以及 `TextMap` 下 `TextMapCHS.json`、`TextMapEN.json`、`TextMap_MediumCHS.json` 和 `TextMap_MediumEN.json`。 |
| 5 及以后 | 可选的其他 PNG 目录。先使用前面的图标。包括 Enka 公用装备图标和 Yatta 的 `assets/UI/`、`assets/UI/furniture/`、`assets/UI/monster/`。 |

```powershell
dotnet run --file eng/metadata/Export-BagCatalog.cs -- $genshin $raw $emptyOutput $supplement $additionalIcons
Copy-Item "$emptyOutput/genshin-bag*.v1.zip" src/FurinaChronicle.Infrastructure/Metadata/Assets/ -Force
dotnet test src/FurinaChronicle.Tests -c Release --filter "FullyQualifiedName~Bag|FullyQualifiedName~Inventory"
```

更新时须同时替换 `genshin-bag.v1.zip` 和 `genshin-bag-icons.v1.zip`。同一物品 ID 优先使用当前语言的主表，再尝试补表和另一种语言。武器突破图缺失时使用原图。不能匹配图标时使用分类符号，不发起运行时下载。更新特殊武器的 ID 或持有上限时须复核 [ADR 0043](../../docs/decisions/0043-full-inventory-snapshots.md) 及备份 Schema。

## 卡池事件内置数据更新

`src/FurinaChronicle.Infrastructure/Gacha/Metadata/Assets/genshin-gacha-events.v1.json` 是应用的离线卡池事件基线，不应手工编辑。当前基线来自 Snap.Metadata 简体中文 `Genshin/CHS/GachaEvent.json`，只声明适用于国服官方服和 B 服。

更新前先记录来源提交和提交时间，然后运行：

```powershell
./eng/metadata/Export-GachaEventDataset.ps1 `
    -SourcePath <Snap.Metadata>/Genshin/CHS/GachaEvent.json `
    -OutputPath ./src/FurinaChronicle.Infrastructure/Gacha/Metadata/Assets/genshin-gacha-events.v1.json `
    -SourceRevision <完整提交哈希> `
    -SourceUpdatedAt <ISO-8601 提交时间>
```

生成器会把同期 `301` 和 `400` 横幅合并到同一角色活动祈愿区间，同时保留两个横幅、原始抽卡类型、UP 物品 ID 和两个候选图片 URL。稳定 ID 不使用卡池名称和图片 URL。

更新后必须：

1. 核对来源记录数、事件区间数、首个开始时间和最后结束时间；
2. 查看生成文件差异，确认没有丢失已有历史区间；
3. 更新 `THIRD-PARTY-NOTICES.txt`（仅当来源、版权或许可证变化）；
4. 运行 `dotnet test src/FurinaChronicle.Tests/FurinaChronicle.Tests.csproj`；
5. 构建 Windows 目标并人工检查历史页卡片和横幅缓存操作。

国际服不得直接复用这份时间范围。新增国际服来源时，应生成独立区服数据集并在目录合并层按 `GameServerRegion` 选择。

## 颂愿物品和活动

`genshin-ode-items.v1.json` 从同一份 Snap.Metadata 提交中的 15 个语种 `Genshin/*/BeyondItem.json` 按物品 ID 合并，保留有中文名称和 2～5 星评级的奇域物品。该目录也包括颂愿以外的物品，不能据此认定某物品属于某个卡池。更新命令如下。

```powershell
./eng/metadata/Export-OdeGachaItems.ps1 -SnapMetadata ../Snap.Metadata -Revision <完整提交哈希>
```

应用按需检查简中目录更新。新目录缺失基线 ID、包含重复 ID 或图标名不合法时，保留已有缓存。首次离线时使用内置基线。祈愿与颂愿的 SQLite 快照、图标和横幅使用独立分区。

`genshin-ode-events.v1.json` 由维护者根据[原神官方公告](https://www.hoyolab.com/accountCenter/postList?id=1015537)逐期核对。每期 `announcement` 链接到简中公告，例如 7.3 的[巧阵角弈](https://www.hoyolab.com/article/47800063?lang=zh-cn)和[云光流岚](https://www.hoyolab.com/article/47800254?lang=zh-cn)。公告中的「版本更新后」按同期原神版本维护起点 06:00（UTC+8）作为记录匹配下界，结束时间包括公告所列的最后一分钟。仅适用于国服官方服和 B 服。时间边界用于分组，不代表服务器实际开放时间。

增加期次时核对公告横幅、结束时间和套装。按性别分别登记物品 ID，写入 `featured_item_ids`。同步更新记录数、区间数和来源版本。颂愿的 `phase_order` 表示同期的活动编号 1、2，分别对应 20011/20021 和 20012/20022。它与接口的 `schedule_id` 相互独立。仅有总池号 2000 且同期开了两个活动时保留原始期次分组。不能从套装列表推断 `is_up`。更新后运行 `OdeGachaMetadataTests` 并核查横幅缓存。

## 角色、武器和圣遗物双语目录

在仓库根目录运行以下命令，从同一个 Git 提交读取 CHS 与 EN。脚本不切换外部仓库分支，不读取账号记录。

```powershell
./eng/metadata/Export-DisplayNames.ps1 -SnapMetadata ../Snap.Metadata -Revision 2aec6530c1ea4975df06b0034af1f674aaa6d5c7
```

输出为 `src/FurinaChronicle.Infrastructure/Metadata/Assets/genshin-display-names.v1.json`。该版本含 124 个角色、256 把武器、4,380 个圣遗物 ID 和 67 个有名称的套装。同一部件的多个 ID 共用文本。仅英文有记录的武器 12505、15504、15505 和无名称的套装 15000 暂不收录。旅行者 10000005、10000007 缺少对应角色文件，不能猜测其技能库。

更新时复核两种语言的差集、重复 ID、空文本和各类数量。新增例外需核对上游依据。更新 `GameTextTests` 中的固定数量及 `THIRD-PARTY-NOTICES.txt` 中的版本链接。物品目录只提供显示名称，不能证明物品已开放、可抽取或已获取。

## 成就目录和系列图标

在两个来源的干净检出上执行 Export-AchievementCatalog.ps1，分别传入 -SnapMetadata、-GenshinData 和 -OutputPath。输出目标是 src/FurinaChronicle.Infrastructure/Achievements/Assets/achievement-catalog.json。同步 THIRD-PARTY-NOTICES.txt 中的提交链接并检查新增和未匹配 ID。

只更新现有版本的翻译时，可以使用目录中的固定提交和已有隐藏标记。脚本按成就和系列 ID 分别核对中英文，保留简中的排序、图标、目标值和奖励。英文名称可能重复，不能用作分组或合并键。

```powershell
./eng/metadata/Export-AchievementCatalog.ps1 -SnapMetadata ../Snap.Metadata -RefreshTranslations -OutputPath ./src/FurinaChronicle.Infrastructure/Achievements/Assets/achievement-catalog.json
```

Sync-AchievementIcons.ps1 默认离线检查目录对应的 PNG 文件。加 -FetchMissing 可按原始图标名从胡桃静态资源服务获取缺失图片，保存到两端共用的 AchievementSeries 目录。Android 资源名统一使用小写。更新目录后应重新运行脚本和 EmbeddedAchievementCatalogTests，检查两端打包结果及图标显示。
