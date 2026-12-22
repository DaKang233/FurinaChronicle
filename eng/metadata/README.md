# 卡池事件内置数据更新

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

## 成就目录和系列图标

在两个来源的干净检出上执行 Export-AchievementCatalog.ps1，分别传入 -SnapMetadata、-GenshinData 和 -OutputPath。输出目标是 src/FurinaChronicle.Infrastructure/Achievements/Assets/achievement-catalog.json。同步 THIRD-PARTY-NOTICES.txt 中的提交链接并检查新增和未匹配 ID。

Sync-AchievementIcons.ps1 默认离线检查目录对应的 PNG 文件。加 -FetchMissing 可按原始图标名从胡桃静态资源服务获取缺失图片，保存到两端共用的 AchievementSeries 目录。Android 资源名统一使用小写。更新目录后应重新运行脚本和 EmbeddedAchievementCatalogTests，检查两端打包结果及图标显示。
