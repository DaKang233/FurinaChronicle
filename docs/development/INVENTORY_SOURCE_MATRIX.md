# 背包来源与范围核对矩阵（Phase 12 P0）

状态：Draft（调研进行中），2026-12-26。对应 [Phase 12 开发规划](../project/PHASE_12_PLAN.md#phase-12-工作顺序) P0 与 [ADR 0041（Accepted）](../decisions/0041-inventory-bag-snapshots-and-diff.md)。

本表按 [ADR 0032](../decisions/0032-official-api-record-completeness.md) 区分文档契约、源码可证能力与端到端实测。胡桃重制版、FufuLauncher 的公开仓库已移除，改用本地 Git 提交与文件位置引用；表中版本是公开版本或源码基线，不是本机安装版本。第三方本地模型的字段不外推为**背包文件**的字段，也不借用祈愿或成就的字段。“未证实”不是功能不存在。本轮未读取真实账号响应、本机数据库、缓存或用户导出文件，P0 实测仍待补齐。维护者已接受来源方向：Yae 优先作为背包事实采集来源，经独立验收后才视为相应范围的权威本地观察；养成计算器仅作为补充来源，须独立证明实际持有事实。其他第三方来源与背包交换暂缓，既有矩阵保留调研证据，不进入首期验收。不因来源优先级推定完整度、账号或数量。

本轮（2026-12-26）按本地提交复核了 Yae、胡桃内嵌 Yae 与 FufuLauncher 三段证据，固定基线如下；引用路径的行号均可在对应检出中用 `git show <提交>:<路径>` 复核。

- `SnapHutaoRemasteringProject/Snap.Hutao.Remastered` @ `4492c1e4ef71a4345fb964d612605af73c1f4c93`；同一目录下 `SnapHutaoRemasteringProject/Yae` @ `143b0827e017974491f8521799e0c267eab25a6f`（`AppVersionName=5.9.3`，`Yae.Lib` 项目版本 5.6.1）。
- `DaKang233/FufuLauncher` @ `3d32d3dc5be792b7bacec53b2bc7b6013e5df704`（现行 fork）；`FufuLauncher/FufuLauncher` @ `1f9e009bb0bd1e3134a608728b40019f5f5742fa`（旧仓；背包相关文件与 fork 逐字节相同）。历史注入 Backpack 以 `bcf0fc8d` 固定核心实现、以移除前最终提交 `da1bd01c^` = `7279a7016019232985a66509a10c53a383904c77` 固定全部行为，`da1bd01c` 移除。
- 二进制只读核对：Furina 当前集成的 `YaeAchievement 5.9.3`（本机缓存副本 SHA-256 `3D76AD87…` 与 `WindowsYaeCollector` 固定值一致）以及本机安装的胡桃 `YaeAchievementLib.dll` 等，仅比对版本、长度、哈希与字符串，未运行注入或游戏，不替代授权实测。

## 1. 来源能力矩阵

| 来源 | 可访问类别 | 身份口径 | 数量 / 实例标识 | 分页终点 / 覆盖边界 | 观察时间 / 合法空值 | 当前状态与仓库证据 |
|---|---|---|---|---|---|---|
| 官方战绩 `character/list`、`character/detail` | 角色名单及**已装备**武器；国服详情另有已装备圣遗物。仓库当前国际服只读名单，不把国服详情验收外推至国际服。 | 所选 UID 与区服；角色、武器类型、圣遗物及套装用官方整数 `id`。 | 只可按已观测装备汇总；未证明可跨观察关联的仓库实例 ID。 | 国服按名单每批最多 32 个角色 ID；所有批次的返回 ID 集须分别匹配。读齐角色详情不等于读齐仓库。 | 保存本次采集时刻，不是获得时刻。可选集合缺失或 `null` 为未知，空数组与明确零值另存；`times: 0` 不是缺失命中次数。 | [角色历史规范](../specifications/CHARACTER_WEAPON_HISTORY_V1.md#米游社角色详情和-portable-20)及[官方字段覆盖](OFFICIAL_API_FIELD_COVERAGE.md#米游社角色详情字段清单)。既有国服验收非本轮实测，不外推到其他服区、权限或响应版本。 |
| 官方养成计算器 `sync/avatar/list` | 当前国服详情路径按需取得角色突破和计算器的天赋、武器、圣遗物附属证据；不覆盖战绩里的装备事实。 | 同一 UID、区服按角色 `id` 关联；附属装备的整数 `id` 不作为背包实例 ID。 | 现有响应模型无持有材料或全仓库数量字段。 | 校验唯一角色 ID；收到 `total` 后核对后续页一致、累计数匹配；没有 `total` 时读到短页。未读齐不使用该批补充证据。终点只针对计算器角色列表。 | 随角色观察保存独立证据；缺字段、`null` 或补充失败不填零，明确突破 0 保留。 | [官方字段覆盖](OFFICIAL_API_FIELD_COVERAGE.md#米游社角色详情字段清单)及[分页实现](../../src/FurinaChronicle.Infrastructure/HistoryDomains/Collecting/HoYoGameRecordCharacterWeaponSource.Ascension.cs#L41-L86)。源码已核对，不代表其他计算器入口的能力。 |
| 官方养成计算器 `v3/batch_compute` | 胡桃以角色和武器的养成需求调用计算器，为养成计划填充材料参考量；FufuLauncher 现行「我的背包」也以最大化养成需求调用；不是角色列表或仓库枚举接口。 | 请求绑定所选 UID、区服；`overall_consume` 按材料整数 `id`，不证明武器或圣遗物实例。Fufu 的 `avatar/list`、`weapon/list` 只带登录 Cookie、不带所选 UID，且不核验响应归属。 | 胡桃以 `num - lack_num` 替换选中计划库存；Fufu 对取回的角色固定 `1→90`、技能 `1→10`、每武器类别首把武器 `1→90` 后取 `OwnedCount = num - lack_num` 且只保留正数。两者都把需求投影当持有量：需求封顶、未需求条目不可见；`available_material`、`has_user_info`、`items` 均未被使用，语义待实测。 | 请求以养成目标生成需求，`overall_consume` 只含需求相关项；无分页、总数或上限校验，零持有、未需求与缺项不可区分；不能证明任何预先声明子范围读齐。Fufu 只取各列表第 1 页（`size=1000`）、不读 `total`、不翻页。 | 无已核实的观察时间字段；缺组、不带账号的响应和明确的 `lack_num: 0` 不能当成零库存。Fufu 的 `LastUpdateTime` 是本机缓存写入时刻，成功刷新与编辑目标都会重写，不是观察时间。 | [本地胡桃调用链](#胡桃重制版)与 [FufuLauncher 现行路径](#fufulauncher)均将其作为需求参考/投影。按 ADR 0041 仅作补充核验：须独立证明实际持有量及归属、时间、范围，不得以需求投影覆盖 Yae 已核实库存；尚未接入 Furina。 |
| 其他官方战绩 / 网页入口 | 本轮未证实能返回持有材料、未装备武器或未装备圣遗物清单的入口。旅行者札记证实的是收入流水，不是余额或库存。 | 背包身份未知。 | 背包数量及实例标识未知。 | 未证实可枚举的仓库范围或分页终点。 | 背包观察时点与合法空值未知。 | [札记采集范围](../architecture/DATA_ACQUISITION.md#旅行者札记)；有新入口时按 ADR 0032 分服区、权限和版本取证。 |
| **Yae（首选路线）**：Furina 当前集成 5.9.3 与本地 Yae 源码 | Furina 当前 [Windows 采集适配器](../../src/FurinaChronicle.Windows/Composition/WindowsYaeCollector.cs)固定 5.9.3，只接收 UIAF v1.1 成就。本地 Yae 源码在独立 CLI 的 `#if STORE_DATA` 分支含 `PlayerStoreNotify`/`PlayerPropNotify` 解析代码，理论上可读取商店包 `Item`（Material、Equip、Furniture、BeyondMaterial、Facility、VirtualItem）及 10 个货币属性；该分支默认未编译，无库存导出目标，`store_data.json` 写入被注释。胡桃内嵌路径不经过该解析器。 | UIAF 的 `id` 是成就 ID。`PlayerStoreNotify` 的 `Item` 只有 `item_id`、`guid` 与 detail，不含 UID/区服；独立 CLI 不记录所选账号、区服与包内身份。 | UIAF 是成就进度，不是物品数量。`STORE_DATA` 分支的 `Material.count`、`Furniture.count`、`VirtualItem.count` 等字段存在，`Equip` 带 `guid` 与等级/精炼/词条字段；但独立 CLI 为启发式解析（把顶层 `<10` varint 当 `StoreType`、其余当 `WeightLimit`，`ItemList` 逐项追加），未产出可交付样本，跨观察实例稳定性未证实。当前 5.9.3 发布二进制未发现 `PlayerStoreNotify`、`store_raw_data.bin`、`store_data.json` 字符串（有 `PlayerPropNotify`、`YaeAchievementPipe`、`uiaf-`），与未启用 `STORE_DATA` 的源码一致。 | UIAF 仅成就。`STORE_DATA` 分支没有导出目标、结束标记、分页或总数/重量一致性校验；`PlayerStoreNotify.OnReceive` 返回 `true`，首包后即取消订阅；`StoreType` 只在启发式解析内部，无输出，不能声明 PACK/DEPOT 范围或读齐。 | UIAF 导出时间是导出时刻，非库存观察。`STORE_DATA` 分支无观察时间字段；`PlayerPropNotify.OnFinish` 仅在 `STORE_DATA && !PUBLISH_AOT` 时追加虚拟货币（201、202、203、204、206、207），缺属性时按 0 计算，发布产物未启用。 | Yae 是 ADR 0041 指定的首选路线，但**当前没有已核实的库存输出契约**：Furina 固定 5.9.3 只产出 UIAF；本地源码的 `STORE_DATA` 分支是未完成实验，需另行确定合法可用版本/输出入口并通过 [Yae 验证清单](#yae-验证清单)。不得用当前成就输出冒充库存，也不得把胡桃内嵌路径或源码实验分支当成 Yae 已可用输出。 |
| Snap.Hutao.Remastered：内嵌 Yae | 仅 Windows 提权 + 开启 Island 时，由胡桃新启动游戏进程（`800×450` 窗口化）并注入通用 `Yae.Lib`；背包页订阅 `StoreCmdId`（另加 `AvatarCmdId`）与全部属性后刷新当前选中的本地背包档案；养成页另有只订阅 `StoreCmdId` 的材料路径。背包页按 detail 入库武器、圣遗物、材料、家具等，但本地元数据不识别的条目不显示；养成路径只消费 `Material` 条目并额外合成摩拉。 | 本地自由命名的档案桶（`BackpackArchive.InnerId`、`Name`、`IsSelected`）+ 整数 `ItemId`，名称只用于显示；档案、物品、`PlayerStoreResult` 与内存 UIIF 均无 UID、区服或游戏账号。启动前的当前用户/UID 与所选 `GameAccount` 只用于登录（非 Hoyolab 写注册表；Hoyolab 取 auth ticket；Bilibili 分支直接返回不校验），捕获后不核验实际登录身份；写入目标是 UI 当前选中的档案，不构成可证明的账号归属。 | 仅 `Material.count` 与 `Furniture.count` 真实读取；`Equip` 固定 `Count=1`，武器/圣遗物写入 `Guid`、等级、精炼/主词条等，但 `Guid` 仅对 Equip 写入，跨观察稳定性未证实；`BeyondMaterial`、`Facility`、`VirtualItem`、缺失/未知 detail 一律落为 `Count=1`，真实 count 被丢弃；材料/家具等 `Guid=0`；无去重。货币是属性推导：背包路径只加 6 种正数虚拟货币（201/202/203/204/206/207），养成路径无条件合成 202 摩拉（属性缺失时显式 0）；均为派生值，非包内原值。内存 UIIF `v1.0` 仅含 `material`/`equip`/`furniture`，无 `guid`、锁定、装备者等字段。 | 每个 cmdId 只接受第一个响应包：背包路径最多拿到一个 `StoreCmdId` 响应（另可有一个 Avatar 包），养成路径只拿一个 Store 响应；无分页、总数或 `WeightLimit` 校验。`StoreData.proto` 只有 `StoreType`（PACK=1/DEPOT=2）枚举而无 `PlayerStoreNotify` 消息；解析器丢弃全部顶层 varint，`StoreType`/`WeightLimit` 无业务引用、无落库字段，无法区分背包与仓库，也不证明两者都取到，范围不可声明确认。背包路径对非法 protobuf 或空列表保留旧档案，但非空且未知 detail 时仍以 `Count=1` 覆盖；养成路径对空列表/全未知 detail 仍返回非 null UIIF，会先删除项目全部 `inventory_items` 再插入（两次独立调用、非事务），清空旧库存。 | `BackpackArchive`、`BackpackItem`、`InventoryItem` 与对应建表 SQL 均无任何时间列；背包路径不构造 UIIF，也无生成时间。养成路径的 `export_timestamp` 只在内存 UIIF 中，是解析时 `UtcNow` 的 Unix 秒，不落盘、不导出、无偏移且未填 `export_app_version`，不能当观察时刻。`Material.count=0` 可作为显式 0 保留，但缺项/空列表不等于 0；例外是养成路径属性缺失时仍写入 `202` 摩拉 `0`。各属性最后观察值不保证同一时刻，不能视为同一观察瞬间的余额。 | [本地胡桃与 Yae 源码](#胡桃重制版)证实采集协议、解析、整档案/整项目替换与内存 UIIF 形状；未发现用户可选背包/UIIF 文件导入导出、剪贴板或第三方入口（`GetPlayerStoreBytesAsync`、`UIIFInfo.CreateForExport`、`UIIF.IsCurrentVersionSupported` 均无调用；`BackpackArchivePickerDialog` 只列本地 SQLite 档案）。`STORE_DATA` 只是 Yae 独立 CLI 默认未启用的编译分支，不进入 `Yae.Lib`；胡桃内嵌为通用 `Yae.Lib` + 胡桃自有请求/服务端/解析器。本机二进制仅辅助确认安装版 `YaeAchievementLib.dll` 为通用转发器（5.5.0.0，哈希与 NuGet 5.5.0 DLL 不同）且安装版主程序集含刷新/解析代码标识，不证明运行成功。不满足 ADR 0032 准入，可作 Yae 路线反例与验证参照。 |
| Starward | [0.19.6 公开发行版](https://github.com/Scighost/Starward/releases/tag/0.19.6)；未证实有背包文件交换。 | 背包文件身份未证实。 | 背包文件数量和实例标识未证实。 | 祈愿文件与本地札记数据库均不能证明背包覆盖。 | 背包文件观察时间与合法空值未证实。 | 上游合并的 [#1903](https://github.com/Scighost/Starward/pull/1903)证实 UIGF v4.2 祈愿导入与导出；Furina 已有的札记数据库迁移不是上游公开背包交换。第三方来源与背包交换暂缓，仅留作调研。 |
| FufuLauncher 现行「我的背包」 | 现行 fork 与旧仓背包代码逐字节相同；仅 `ServerType=="cn"`（天空岛/世界树）的登录账号可刷新，OS 被拒。按所选角色显示 `overall_consume` 中 `num−lack_num>0` 的**需求投影**（材料），不是持有量或仓库枚举；不请求/消费未装备武器、圣遗物实例；可另设本地 `TargetCount` 目标，与计算需求无关。 | 缓存路径按所选角色 `region+game_uid`；仅 `batch_compute` 请求体显式带 `region`/`uid`，`avatar/list`、`weapon/list` 仅带登录 Cookie 且响应不核验归属。缓存 JSON 内无 UID、区服、登录账号或档案字段；同一 UID 在不同 Furina 档案副本之间不隔离，不能当 Furina 档案内账号身份。条目用整数 `Id`，无类别、正整数或去重校验。 | `OwnedCount = num−lack_num`（int，仅保留 >0），在 `num=需求量、lack_num=max(0, 需求−持有)` 假设下为 `min(持有, 需求)`：需求封顶的投影，不能当持有量或精确下界。`TargetCount` 是本地用户目标，同角色刷新按 `Id` 保留，条目不在新投影中即丢失；无稳定实例标识。 | 角色列表 `page=1,size=1000,is_all=true`，武器列表 `page=1,size=1000,weapon_levels=1..5`，均只取一页、不读 `total`、不翻页；跳过旅行者与无 `max_level>1` 技能的角色，每武器类别只取首把；目标固定 `1→90`、`1→10`、`1→90`。`overall_consume` 只含需求项，零持有/未需求/缺项不可区分，不证明任何子范围读齐，不能判 `Complete`；`retcode 0` + 空 `overall_consume` 会以 `Items:[]` 覆盖旧缓存并写新时间。 | `LastUpdateTime` 是本地 `DateTimeOffset.Now` 的缓存保存时刻：成功刷新或编辑 `TargetCount` 都会重写，加载/失败不改，写失败被空 catch 吞掉；无 TTL，有缓存不自动刷新；不是服务端时间或观察时间。失败/取消保留旧缓存；零/缺项不产生零。 | 现行 `InventoryWindow` 无背包文件导入/导出，只有内部 JSON 缓存；UIGF/UIAF 与背包无关。README 的“背包仓库：浏览武器、圣遗物与材料”与现行源码不符（历史 Backpack 已移除），不作能力证据。第三方来源暂缓，仅作需求投影反例与辅助核验，不进入首期验收；[Fufu 验证项](#fufulauncher-现行路径验证项)见下。 |
| FufuLauncher 历史 Backpack 注入（已移除） | `b84c8a65` 引入，`da1bd01c` 移除；提权启动帮助进程并注入仓库外 `modules/backpack.dll`（全历史、工作树与 Git 对象均无该 DLL/源码/构建步骤），经全局命名管道 `ky3-backpack` 接收 `weapon`/`artifact`/`material`/`prop` 四类事件；可显示武器、圣遗物、材料、食物、小道具、个人资产。仅 Windows x64 + 管理员提权 + 游戏本体；现行 HEAD 仅余 `--backpack-elevated-inject` 与启动注入残留死代码。 | 包、模型、DB 均无 UID、区服、登录账号或时间；`backpack.db` 为每 Windows 用户全局库（`AppPaths.DataDir/Backpack/backpack.db`），跨账号/跨区服/跨档案不隔离；`guid` 只作武器/圣遗物 DB 主键。 | `material.count`（ulong）、`prop.value`（long）；`weapon`/`artifact` 有 `guid` 实例键但未证实跨观察稳定；`material.name/category` 不参与显示/存储；无数值、唯一性或分类校验；缺项目录项在 UI 显示为 0。 | 无枚举总数、结束标记或覆盖声明；`weapon`/`artifact` 每包整表 `DELETE` 后插入（空数组清空全表）；`material`/`prop` 合并只增改、不删缺失行；`Task.Run` 解析后按调度应用，顺序不保证；首个被应用的事件即触发 `KillLaunchedGame`；无法证明读齐，跨会话/账号混合。 | 包与 DB 无时间；仅状态栏显示接收时 `DateTime.Now HH:mm:ss`；导出 `ExportedAt=DateTime.UtcNow` 是导出时刻；无 `ObservedAt`；缺项 UI 显示 0，不能区分未知与零。 | 移除前最终状态 `da1bd01c^`；`da1bd01c` 提交信息只有「移除Backpack」，无原因/Issue。`22bb2563` 窗口化时曾加入私有 `.json` 导入/导出（`BackpackExportSnapshot`，无版本/身份/范围/观察时间；导入只查非 null 即写库，清空武器/圣遗物并合并材料），随移除消失；不是标准格式，也不纳入 ADR 0041 首期。明确**不采纳、不接入、不恢复**。 |
| 社区格式 **GOOD**（Genshin Open Object Description） | 文档 v1 有角色、武器、圣遗物；v2 新增可选的 `materials`，v3 保留它。 | `MaterialKey`、武器 `key`、圣遗物 `setKey` 和 `slotKey` 等为社区键，不是官方 Item ID；包头 `source` 是生成工具，不是 UID 或服区。 | 文档的 `materials` 为 `MaterialKey → number`；装备是对象数组，可有内容相同的多条记录，标准未定义跨工具稳定的实例 ID。 | `format: "GOOD"`、数值 `version`、`source` 不声明分页或覆盖。文件读完不等于仓库读齐。 | 标准未声明观察时间。`location: ""` 表示该装备未装备；可选 `materials` 缺失或 `{}` 不证明零库存，`null` 不是文档声明的类型。 | [文档契约](https://github.com/frzyc/genshin-optimizer/blob/07f25c1f180a9ee9abcb307bcaca3bae25ae82f0/libs/gi/page-doc/src/index.tsx)与 Optimizer 实际材料往返能力须分开核对，见下文。按 ADR 0041，GOOD 及其他第三方背包交换暂缓，不进入首期实现与验收；仅留作后续评审参考。 |

### 如何解读覆盖范围

- [ADR 0037](../decisions/0037-windows-third-party-import.md)定义的是 Furina 对指定领域的 SQLite 迁移能力。公开背包查看、私有数据库、本地同步和稳定的用户文件交换是不同能力；不能用前几项替代最后一项的证据。
- 需求满足量/投影（胡桃计算器的 `num - lack_num`、Fufu 的 `OwnedCount`）不是持有量证据；`available_material`、`has_user_info`、`items` 是否提供独立持有事实仍待授权响应核对。只有来源独立证明为实际持有量、账号与观察时间明确、且预先声明子范围已读齐，才可作为快照或差异依据。
- GOOD v3 仅扩充圣遗物字段：`totalRolls`、`astralMark`、`elixirCrafted`、`unactivatedSubstats` 及副词条的 `initialValue`；并未给文件增加全量声明、观察时间或实例 ID。核对的同一上游提交中，[运行时 GOOD Schema](https://github.com/frzyc/genshin-optimizer/blob/07f25c1f180a9ee9abcb307bcaca3bae25ae82f0/libs/gi/good/src/schemas/good-format.ts)虽接受 `version` 1、2、3，却不承载 `materials`；[Optimizer 的实际导入导出](https://github.com/frzyc/genshin-optimizer/blob/07f25c1f180a9ee9abcb307bcaca3bae25ae82f0/libs/gi/db/src/Database/ArtCharDatabase.ts)也未读写该组。不能由 GOOD 文档推断 Optimizer 能保真往返材料，也不能推断某个第三方一定会写入材料。
- 按声明范围判定：已证实且读齐的子范围可就该子范围判为 `Complete`，不能外推到全背包；已知只取得目标范围的子集为 `Partial`；目标范围或终点证据不足为 `Unknown`。区分缺项、`null`、空组和显式零；即使同一文件读完，也不能凭空补全范围或时刻。

## 2. 与现有 `FurinaChronicle.Core.Inventory` 的边界

现有[物品历史模型](../../src/FurinaChronicle.Core/Inventory/ItemHistoryModels.cs)已经承载了 **角色（`Character = 1`）** 和 **武器（`Weapon = 2`）** 的状态观察（见 [ADR 0016](../decisions/0016-character-weapon-observations-and-acquisitions.md)），并区分集合覆盖与条目字段覆盖。

- 已装备武器与圣遗物继续归属角色详情观察，**不能**上推为完整仓库。
- Phase 12 新增的「背包快照」应聚焦**可堆叠物品（首期建议 `Material`）**，与现有角色/武器观察保持清晰的类别边界，避免混淆「装备快照」与「仓库总数」。
- 胡桃内嵌 Yae 的 `BackpackItem`/内存 UIIF、Fufu 历史管道事件与私有导出 JSON 都不能直接映射为 Furina 的 `GameAccountId` 归属或 `DataCompleteness`；Yae 路线也须先证明账号、时间与范围后才可录入 `LocalCollector`。

## 3. 首批候选类别评估

| 候选类别 | 身份稳定性 | 比较复杂度 | 依赖实例 ID | 建议 |
|---|---|---|---|---|
| **堆叠材料（`Material`）** | 可按官方整数 Item ID 计数；Yae 的 `Item.item_id` 与 `Material.count` 是首选路线待核实的原始字段 | 低（同档案账号、同类别与身份口径、同一范围已读齐且时序可信时可计算 `after - before`） | 否（仅按 ID 计数） | **首选候选**；须用明确版本、用户授权的 Yae 观察或合成样本验证，不能视为真实来源已准入。 |
| 全量武器（`Weapon`） | 中（类型 ID 稳定，但跨工具缺乏统一实例 ID） | 高（升级/精炼/消耗无法仅靠数量追踪） | 是（需区分同型号多把武器） | 列为 P2，后续在有可靠实例标识来源后再扩展；胡桃 `Guid`/Fufu 历史 `guid` 均未证明跨观察稳定，不据此解锁。 |
| 全量圣遗物（`Artifact`） | 低（副词条随机、无跨工具统一实例 ID） | 很高（等级、强化次数、锁定、装备归属） | 是 | 列为 P2，待有可靠来源后再评估。 |

## 4. 本地源码定位

以下位置按 Git 提交固定，路径相对对应检出的仓库根目录。可在检出中用 `git show <提交>:<路径>` 复核，不依赖已移除的远端链接。

### Yae（首选路线）

本地 `SnapHutaoRemasteringProject/Yae` 源码提交 `143b0827e017974491f8521799e0c267eab25a6f`（`AppVersionName="5.9.3"`、`AppVersionCode=254`；csproj `FileVersion/AssemblyVersion=5.9.0`；`Yae.Lib` 项目版本 5.6.1）。Furina 当前 [WindowsYaeCollector](../../src/FurinaChronicle.Windows/Composition/WindowsYaeCollector.cs) 固定 5.9.3 发布包（大小 `15,650,304`、SHA-256 `3D76AD87D88E6F6FD4DD55C1CAB550EFB684DC19E145114549D317F9C1654316`），只读取 `uiaf-*.json`。本机缓存的 5.9.3 可执行文件哈希与该固定值一致；只读字符串核对未发现 `PlayerStoreNotify`、`store_raw_data.bin`、`store_data.json`（有 `PlayerPropNotify`、`YaeAchievementPipe`、`uiaf-`），与源码默认未启用 `STORE_DATA` 一致（Native AOT 可能裁剪名称，字符串只作辅助）。

- 独立 CLI 的 `PlayerStoreNotify.cs` 整文件位于 `#if STORE_DATA`，`NativeLibrary.cs` 的 Store 包订阅同样受该符号控制；受版本控制的 csproj、工作流与可见历史构建文件均未定义 `STORE_DATA`，独立 CLI 也没有库存导出目标：`store_data.json` 写入被注释，`Export.cs` 只有成就导出。即使手工启用，`PlayerPropNotify.OnFinish` 还要求 `!PUBLISH_AOT`，而默认发布为 AOT。
- `Yae.Lib` 与实际发布 5.9.3 二进制不包含库存解析器：它只是通用包/属性转发器，按请求的 cmdId 转发首个响应并把玩家属性更新推给宿主。胡桃内嵌路径使用这套通用转发器自行请求、解析；该路径不是 Yae 库存输出。
- 因此 Yae 为首选路线不等于现有 5.9.3 已可采集背包；合法可用版本、输出契约、账号绑定、观察时间与覆盖证据须按 [Yae 验证清单](#yae-验证清单)另行取证/确定。

```text
YaeAchievement/YaeAchievement.csproj:9–26                       TFM net11.0-windows；FileVersion 5.9.0；只定义 ENABLE_SENTRY；默认 PublishAot
YaeAchievement/src/GlobalVars.cs:26–32                          AppVersionName=5.9.3、AppVersionCode=254、PipeName、数据路径
YaeAchievement/src/Program.cs:20–51                             --game/--target/--capture；无库存输出目标
YaeAchievement/src/Export.cs:20–39,101–178                      仅成就导出；uiaf-*.json；无 store 输出
YaeAchievement/src/DataSource/NativeLibrary.cs:11–51            独立 CLI 管道服务端；STORE_DATA 下订阅 StoreCmdId；DoNotify
YaeAchievement/src/Parsers/PlayerStoreNotify.cs:1–64            整文件 #if STORE_DATA；顶层 varint 启发式；ItemList 追加；解析失败写 store_raw_data.bin 并退出
YaeAchievement/src/Parsers/PlayerPropNotify.cs:96–138          10 个货币/代币属性；OnFinish 追加 6 个虚拟货币（仅 STORE_DATA && !PUBLISH_AOT）
YaeAchievement/src/Utils.cs:269–275                             STORE_DATA 下调用 OnFinish；store_data.json 写入被注释
YaeAchievement/res/proto/StoreData.proto                        仅 StoreType/Item 等；无 PlayerStoreNotify 消息
YaeAchievementLib/src/Application.cs:77–88,173–177              Yae.Lib 仅转发请求的包/属性更新；OnUpdateNormalProp 无条件推送
YaeAchievementLib/src/Goshujin.cs:30–40,57–93,114–120            0x03/0x04/0xFA/0xFB 协议；收到 true 即取消订阅；无 protobuf 解析
YaeAchievementLib/YaeAchievementLib.csproj:21–33,44–54          Yae.Lib 5.6.1；仅 CsWin32/libMinHook；无 protobuf 依赖
```

### 胡桃重制版

本地 `SnapHutaoRemasteringProject/Snap.Hutao.Remastered`（另一份 `Snap.Hutao.Remastered` 检出为同一提交），源码提交 `4492c1e4ef71a4345fb964d612605af73c1f4c93`；集中包管理固定 `Yae.Lib` 5.5.0（`Directory.Packages.props:72`），本地 Yae 仓库的 Lib 源码为 5.6.1。

- **计算器 → 养成计划**：用计算器中的角色和武器目录与本地元数据生成需求，校验响应后只消费 `overall_consume`，按材料 ID 以 `num - lack_num` 替换选中计划的库存。`items`、`available_material`、`has_user_info` 虽有模型字段，但此处并未用它们建立持有量或覆盖证据。
- **内嵌 Yae → 背包档案**：胡桃新启动游戏（需提权 + `LaunchIsIslandEnabled`，默认 false）并注入通用 `Yae.Lib`，请求 `StoreCmdId`、`AvatarCmdId` 与全部 10 个属性；`StoreCmdId` 等来自远端 Feature `AchievementFieldId_{版本}` 配置。服务端对每个响应回 `true`，Lib 随即取消该 cmdId 订阅，故每个 cmdId 只收到首个包。解析后按 detail 转 `BackpackItem`，附加 6 种由属性最后值换算的正数虚拟货币（仅 `count > 0` 才写；缺失不写，不能证明余额为零），再在事务中整档案删除后插入选中档案。`StoreType`（PACK=1/DEPOT=2）在解析顶层 varint 时被丢弃，无法区分玩家背包与仓库，也无分页、总数或重量校验。非法 protobuf 或空列表时保留旧档案，但非空且未知 detail 仍以 `Count=1` 覆盖。无账号归属、无观察时间/导入时间。
- **内嵌 Yae → 养成计划**：只消费内存 UIIF `v1.0` 中 `material != null` 的条目（`itemId` + `material.count`），并**无条件**插入合成摩拉 `202`（`PlayerSCoin − PlayerWaitSubSCoin`，属性缺失时为 `0`）；随后先删除该项目全部 `inventory_items` 再插入，两步不在同一事务。空列表或全未知 detail 的合法解析结果也会清空旧库存。另一个「背包档案」入口只读胡桃本地 `backpack_items` 中 `Count > 0` 且 `IsInventoryItem()` 的材料，按 `ItemId` 汇总后替换计划库存，不是文件选择器。
- **用户文件入口**：未发现任何背包/UIIF 文件导入导出、剪贴板或第三方入口；UIIF 只是内存 DTO，`GetPlayerStoreBytesAsync`、`UIIFInfo.CreateForExport`、`UIIF.IsCurrentVersionSupported` 均无调用。本机安装版胡桃 `YaeAchievementLib.dll` 为 5.5.0.0、仅通用转发器符号，与 NuGet 5.5.0 DLL 哈希/大小不同（原因未核）；安装版主程序集含 `RefreshByEmbeddedYae`、`PlayerStoreParser`、`TryParseToBackpackItems` 等字符串。二进制只证明安装版含该功能代码标识，不证明运行成功或对应 4492c1e。

以下路径以 `src/Snap.Hutao.Remastered/Snap.Hutao.Remastered/` 为共同前缀：

```text
ApiEndpoints.csv:32                                          国服与国际服 v3/batch_compute 路由
Directory.Packages.props:72                                  固定 Yae.Lib 5.5.0（仓库根目录）
Service/Yae/YaeService.cs:97–171,174–231,233–317             养成内嵌 Yae、原始字节接口、背包内嵌 Yae 请求与结果
Core/LifeCycle/InterProcess/Yae/YaeNamedPipeServer.cs:18,91–175,177–216  管道协议；每个响应回 true；会话结束杀进程
Core/LifeCycle/InterProcess/Yae/YaeDataRequest.cs:8–15       请求的 PacketCmdIds/PlayerPropTypes；无范围或结束条件
Core/LifeCycle/InterProcess/Yae/InterestedPropType.cs:6–19   10 个货币/代币属性
Core/LifeCycle/InterProcess/Yae/YaeCommandKind.cs:6–16       0x03/0x04/0xFA/0xFB/0xFD/0xFE/0xFF 协议
Service/Game/Launching/Invoker/YaeLaunchExecutionInvoker.cs:14–30  内嵌 Yae 启动序列
Service/Game/Launching/GameProcessFactory.cs:53–71           新启动 800×450 游戏进程，可带 login_auth_ticket
Service/Game/Launching/Handler/LaunchExecutionYaeNamedPipeHandler.cs:31–77  提权 + Island 检查；注入 YaeMain；读取响应
Service/Game/Launching/Handler/LaunchExecutionGameIdentityHandler.cs:34–41,62–102  启动身份：注册表/Hoyolab ticket；Bilibili 不校验
Service/Feature/FeatureService.cs:26–29,31–55                AchievementFieldId_{版本} 远端配置，缓存 6 小时
Service/Yae/Achievement/NativeConfiguration.cs:6–19；TargetNativeConfiguration.cs:34–55  storeCmdId/avatarCmdId/methodRva
Service/Yae/PlayerStore/StoreData.proto:5–9,32–96             StoreType 枚举与 Item/Equip/…；无 PlayerStoreNotify 消息
Service/Yae/PlayerStore/PlayerStoreParser.cs:16–61,63–104,106–225  UIIF、TryParseToBackpackItems、映射与数量规则
Service/Yae/PlayerStore/PlayerStoreResult.cs:9–16             仅 StoreBytes/AvatarDataBytes/PropMap
Service/Yae/AvatarData/AvatarDataParser.cs:10–99              Avatar 包解析与 EquippedAvatarId（可选）
Service/Backpack/BackpackService.cs:47–70,85–110              背包刷新；6 种派生货币；整档案替换
Service/Backpack/BackpackRepository.cs:57–77                 Delete + AddRange + SaveChanges 事务替换
Service/Inventory/InventoryService.cs:69–102,110–171          档案→养成、计算器投影、内嵌 Yae 材料→养成（先删后插）
Service/Inventory/InventoryRepository.cs:20–28               Remove/Add 两个独立仓储调用
Model/InterChange/Inventory/UIIF.cs:9–33                      内存 UIIF v1.0；无序列化调用
Model/InterChange/Inventory/UIIFInfo.cs:11–49                 export_timestamp 等；内嵌构造不填版本
Model/InterChange/Inventory/UIIFItem.cs:8–40；UIIFItemDetail.cs:7–36  材料/装备/家具；Create(long?) 夹到 uint
Model/Entity/BackpackArchive.cs:11–25；BackpackItem.cs:9–46   本地档案桶与物品字段；无账号/时间/范围
Model/Entity/InventoryItem.cs:9–43                            计划库存；无账号/时间/来源
Core/Database/Schema/20260802042126_AddBackpack.sql:1–28       backpack_archives/backpack_items 建表
ViewModel/Backpack/BackpackViewModel.cs:247–289              检查提权后用内嵌 Yae 刷新选中档案
ViewModel/Cultivation/CultivationViewModel.cs:326–356,384–417 养成页内嵌 Yae 与背包档案两个入口
UI/Xaml/View/Page/BackpackPage.xaml:557–595                   背包页 CommandBar，仅档案/移除/刷新/评分，无导入导出
UI/Xaml/View/Page/CultivationPage.xaml:657–674                内嵌 Yae、背包档案、计算器三个入口
Web/Hoyolab/Takumi/Event/Calculate/{CalculateClient,BatchConsumption,Item}.cs  计算器请求/响应字段
ViewModel/Setting/SettingGachaLogViewModel.cs:53–70,125–142   UIGF 祈愿文件入口
ViewModel/Achievement/AchievementImporter.cs:72–91；AchievementViewModel.cs:223–248  UIAF 成就文件入口
```

### FufuLauncher

本地现行 fork `DaKang233/FufuLauncher` 源码提交 `3d32d3dc5be792b7bacec53b2bc7b6013e5df704`；旧仓 `FufuLauncher/FufuLauncher` 提交 `1f9e009bb0bd1e3134a608728b40019f5f5742fa`（fork 为其后代，多 28 个提交；`InventoryWindow`、`InventoryItemModel` 与旧仓逐字节相同，唯一相关偏移是 `ApiEndpoints.cs` 新增札记路由后计算器路由下移 5 行）。

- **现行「我的背包」**：仅 CN 登录账号（`ServerType=="cn"`，天空岛/世界树）可刷新。请求 `avatar/list {page:1,size:1000,is_all:true}`、`weapon/list {page:1,size:1000,weapon_levels:[1..5]}`，再以所有角色 `1→90`、可升级技能 `1→10`、每武器类别首把武器 `1→90` 构造 `batch_compute` 请求（跳过旅行者、无 `max_level>1` 技能的角色及武器类别例外）。只读取 `data.overall_consume[]` 的 `id`、`name`、`num`、`lack_num`、可选 `icon`，计算 `owned = num - lack_num`，仅保留 `owned > 0`；不读 `available_material`、`has_user_info`、`items` 或 `message`，只取列表第 1 页、不读 `total`、不翻页。
- **缓存与时间**：`<DataDir>/inventory_<region>_<uid>.json`；JSON 内无 UID、区服、账号或档案字段。`LastUpdateTime` 为本机 `DateTimeOffset.Now`：成功刷新或编辑 `TargetCount` 都会重写，加载/失败不改，写失败被空 `catch` 吞掉；无 TTL、有缓存不自动刷新。`retcode 0` + 空 `overall_consume` 会以 `Items:[]` 覆盖旧缓存并写新时间。`TargetCount` 为本地用户目标，同角色刷新按 `Id` 保留，条目不在新投影中即丢失。现行入口无背包文件导入/导出；UIGF/UIAF 属于祈愿/成就。
- **历史注入 Backpack（已移除，不采纳）**：`b84c8a65` 引入，`bcf0fc8d` 核心定稿，`22bb2563` 窗口化并新增私有 `.json` 导入/导出，`85ab66a8` 改注入参数，`da1bd01c` 移除全部；移除前最终状态为 `da1bd01c^`（`7279a701`）。`runas` 提权启动帮助进程，`CreateProcessW(CREATE_SUSPENDED)` + `VirtualAllocEx/WriteProcessMemory/CreateRemoteThread(LoadLibraryW)` 注入仓库外 `modules/backpack.dll`（全历史与 Git 对象中无该 DLL/源码/构建步骤）。全局命名管道 `ky3-backpack`：16 字节头（小端 `uint32` 长度 + 12 字节 ASCII 事件名）+ UTF-8 JSON；事件 `weapon`/`artifact`/`material`/`prop`，模型均无 UID/区服/账号/时间；`backpack.db` 为每 Windows 用户一个全局库（`weapons`/`artifacts` 整表删除重建，`materials`/`props` 合并只增改不删缺失）；首个被应用的事件即触发杀死启动的游戏进程。`22bb2563` 的私有导出为 `BackpackExportSnapshot { Weapons, Artifacts, MaterialCounts, MaterialProps, ExportedAt }`，`ExportedAt = UtcNow` 仅为导出时刻；导入只查非 null 即写库，无版本/身份/范围/时间且非原子。`da1bd01c` 提交信息只有「移除Backpack」，无原因或 Issue；后续旧仓与 fork 均未恢复。现行两端 HEAD 仍残留 `--backpack-elevated-inject` 与注入 helper 死代码，不应调用。README 的“背包仓库”宣传与现行源码不符。

```text
现行（fork 3d32d3dc 行号；旧仓 1f9e009b 的 InventoryWindow/Model 相同，ApiEndpoints 为 213–220、batch 为 219–220）：
FufuLauncher/Views/Windows/InventoryWindow.xaml:124–125,177–220,274–301   角色选择、投影卡、目标编辑
FufuLauncher/Models/Game/InventoryItemModel.cs:12–70                       Id/OwnedCount/TargetCount 与 LastUpdateTime 缓存模型
FufuLauncher/Views/Windows/InventoryWindow.xaml.cs:83–119,121–161,163–205,207–279  缓存、CN 检查、目标保留、请求构造与投影
FufuLauncher/Constants/ApiEndpoints.cs:218–225                            三条国服 calculate 路由
FufuLauncher/Views/Pages/ControlPanelPage.xaml.cs:73–77；Views/Pages/MainPage.Widgets.cs:84–88；Services/Mcp/McpToolInvoker.App.cs:32–43  打开 InventoryWindow
FufuLauncher/Services/Account/GameRoleService.cs:13–17,82–102              所选登录账号/角色/Cookie/ServerType
FufuLauncher/ViewModels/Gacha/GachaAnalysisViewModel.Uigf.cs:130–149,151–161  UIGF 祈愿文件入口（非背包）
FufuLauncher/Views/Windows/AchievementWindow.Uiaf.cs:127–151,309–334      UIAF 成就文件入口（非背包）

历史注入 Backpack（核心以 bcf0fc8d 固定，最终为 da1bd01c^ = 7279a701）：
FufuLauncher/Services/Backpack/Launch/GameLaunchService.cs:12–22,24–51,96–148
FufuLauncher/Services/Backpack/Launch/GameLaunchService.Inject.cs:12–44
FufuLauncher/Services/Backpack/Launch/GameLaunchService.Native.cs:29–83
FufuLauncher/Program.cs（da1bd01c^）:24–28；现行 HEAD 残留在 fork:26–32
FufuLauncher/Services/Backpack/PipeListenerService.cs:13–77               ky3-backpack 16 字节头协议
FufuLauncher/Models/Backpack/{MaterialBag,WeaponBag,ArtifactBag,PropBag}.cs:9–36  事件模型（无时间/账号）
FufuLauncher/Services/Backpack/Db/BackpackDbService*.cs:14–78            全局 backpack.db 四表与合并/替换
FufuLauncher/ViewModels/Backpack/BackpackViewModel.Packet.cs:18–124      事件解析、合并/清空、持久化、DataReceived
FufuLauncher/ViewModels/Backpack/BackpackViewModel.Rebuild.cs:11–75      缺失目录项显示 0、prop 映射
FufuLauncher/Services/Backpack/BackpackRuntimeService.cs:54–76,100–153   启停管道、LaunchAndSync、首包杀进程
FufuLauncher/Views/Model/BackpackWindow.xaml.cs（da1bd01c^）:167–234,285–292  私有 JSON 导入/导出、ExportedAt
FufuLauncher/Views/Model/BackpackWindow.xaml（da1bd01c^）:472–485         导入/导出按钮
```

## 5. 核对结论与后续前置条件

1. 优先验证 **Yae** 的材料采集结果是否可由用户授权取得，且版本、输出契约、账号归属、实际持有量、观察时间及预先声明的子范围可复核。通过验收后作为该范围的权威库存事实来源，保留 `LocalCollector` 来源；验证前不自动准入为权威库存快照。**当前已核实的 Yae 5.9.3 只产出 UIAF 成就，本地源码的 `STORE_DATA` 是默认未编译、无导出目标的实验分支**；因此下一步先确定合法可用的 Yae 背包版本与输出入口，再执行 [Yae 验证清单](#yae-验证清单)，不得把成就输出、源码实验分支或胡桃内嵌实现当成 Yae 已可用库存输出。
2. 官方养成计算器仅作补充：胡桃与 FufuLauncher 都把 `num - lack_num` 当作养成需求投影使用，不能据此认定实际持有量；只有独立验证实际持有量且归属、时间与范围明确的事实才可补充 Yae 未覆盖子范围，并保留独立来源；不得覆盖 Yae 已核实库存。FufuLauncher 现行路径仅作为需求投影反例与补充核验参照；其历史注入 Backpack 已移除、无源码/DLL、提权注入且无身份/时间/覆盖，明确不采纳。Starward、GOOD 及其他第三方背包交换暂缓，保留调研供后续评审。
3. 外部输入要区分生成工具、所属档案内账号、实际观察时刻（无证据则未知）、导入时刻、来源声明与已核实覆盖。缺项、空组或跨工具不匹配的身份都不能推断为数量归零或已消耗。只凭导入次序不能判定先后；需求变化会让投影变化，不能用作库存历史比较。
4. 下一批仍待执行的验收：
   - **Yae（首选）**：先确定合法可用版本/构建及库存输出契约（当前 5.9.3 无库存输出；若需新版本或适配器须单独评审来源、版本校验与平台），再按 [Yae 验证清单](#yae-验证清单)用授权账号核对账号归属、观察时刻、PACK/DEPOT 范围、预先声明的材料子范围、显式零与缺项、异常/截断与重放。只评估实际取得并校验的输出；取消、解析失败、未证实语义的空组或身份不明不得写入新快照。留存最小脱敏结构、版本、时间和范围证据，不留凭据、个人标识或数据库。
   - **内嵌 Yae / 胡桃**：可作 Yae 路线的协议对照（通用 `Yae.Lib` 转发、首包确认、`StoreType` 丢失等），但当前不满足 ADR 0032 的 `Complete` 准入，不接入权威快照；若将来重新评估，须先补齐账号绑定、观察时刻与 PACK/DEPOT 范围/读齐证明。
   - **FufuLauncher**：现行仅按 F1–F6（见下文）核对 `num`/`lack_num`/`available_material`/`items`/`has_user_info` 语义与账号绑定；在证明实际持有事实前不得作持有量或差异依据。历史注入路径不启动、不复现、不接入。
   - **养成计算器**：将[养成计算器验证清单](#养成计算器验证清单)用于辅助核验，核对官方响应与已核实 Yae 观察（保持实际持有量不变、改变需求）；另确认不同服区、权限及版本，不把需求投影当成权威库存。
   - **后续暂缓项（不纳入首期验收）**：若将来重新评估 GOOD 材料导入，先构造 v2／v3 合成文件及 v1 不含材料对照；记录具体生产者、版本和往返是否保留材料。验证版本化 `MaterialKey` ↔ 官方 Item ID 映射（未映射项不猜身份）、显式零、缺失组、空映射、`null`、重复键和非法数量（负数、非整数、超出承载范围）。这是候选校验要求，不是声称 GOOD Schema 本身已拒绝这些值。
   - 身份、覆盖、差异与备份须遵循已接受的 [ADR 0041](../decisions/0041-inventory-bag-snapshots-and-diff.md)；单项观测差值、去重依据与首期备份格式契约在实施前单独确认；本矩阵不变更公开格式或持久化契约。

### FufuLauncher 现行路径验证项

FufuLauncher 属暂缓的第三方来源，以下只用于将来重新评估其需求投影时的授权取证，不进入首期验收；历史注入 Backpack 不做实测、不复现。

| 对照样例 | 要验证的行为 | 无法证实时的处理 |
|---|---|---|
| 同一账号，需求分别小于、等于和大于持有量 | 截获同构造请求（不改生产库），记录 `num`、`lack_num`、`available_material`、`items`、`has_user_info` 等字段是否存在及其值；改变需求后观察 `num − lack_num` 是否随需求变化 | 需求变化导致差值变化即确认是投影，不得用于快照/差异；`lack_num: 0` 不能推出持有量 |
| 响应是否存在独立持有字段 | 枚举响应字段路径、类型与可空性；检查 `available_material` 是否覆盖非需求类别、是否与游戏内持有一致；`has_user_info` 在无权限/未绑定时的取值 | 存在字段不等于已接入；无字段/无权限/空值不得判零，不得为现行路径写适配器 |
| 多角色账号与列表页 | 同一登录账号绑定多个 UID/区服时分别核对 `avatar/list`、`weapon/list` 返回集是否随所选角色变化（源码不带 UID）；`is_all=true` 是否包含未拥有/试用角色，是否有 `total`/截断 | 列表与所选角色不匹配或存在截断风险时，归属不能成立；不得写“全角色” |
| 零、缺项与空成功 | 对照游戏内 5–10 个不同类别材料（含不持有、未需求、大量堆叠）；检查是否出现零条目；验证 `retcode 0` + 空 `overall_consume` 是否覆盖旧缓存 | 缺项不可判零、未需求不可见；空成功覆盖旧缓存进一步证明不适合作为历史来源 |
| 服务端时间与错误/取消 | 记录响应时间/版本字段、权限失败、未登录、网络中断、关闭窗口时缓存与 `LastUpdateTime` 的变化 | `LastUpdateTime` 仅是本机写入时刻（编辑目标也会重写）；无服务端观察时间则 `ObservedAt` 未知 |

### Yae 验证清单

以下为取证用例，不是字段语义或输出契约已成立的声明。先固定合法版本、平台与授权账号；只记录脱敏字段、数值关系与结构，不记录账号标识、原始响应或凭据。

| 对照样例 | 要验证的行为 | 无法证实时的处理 |
|---|---|---|
| 合法可用版本与输出入口 | 核对实际运行的是哪个 Yae 版本/构建（SHA-256、平台）、以何目标/参数启动、输出文件或只读探针的位置与格式；当前 Furina 5.9.3 只产出 `uiaf-*.json`，本地 `STORE_DATA` 分支无库存导出目标。若引入新版本/适配器，先固定其版本校验与输出契约。 | 无库存输出或无固定版本校验时，Yae 路线不成立；不得用 UIAF 成就、源码实验分支或胡桃内嵌结果替代。 |
| 账号归属 | 用授权账号启动，记录启动时选择的账号/区服及游戏内实际登录身份；检查输出是否含 UID/区服（`PlayerStoreNotify` 的 `Item` 不含）；切换账号、退出登录、Hoyolab 与非 Hoyolab/Bilibili、国服/国际服分别验证。 | 无法独立绑定到 Furina 档案内 `GameAccountId` 时，不得作为 `LocalCollector` 权威快照；最多保留为用户声明或未知归属，不参与差异。 |
| 观察时刻 | 记录一次捕获的开始/结束本机时间（UTC 与偏移）、包接收时刻及输出生成时刻；对照游戏内实际变化，检查是否存在游戏/服务端时间字段。 | 无可核实观察时刻时记 `ObservedAt` 未知；不得把导出时间、文件修改时间或解析时间当作观察时刻，也不得据导入顺序判定先后。 |
| 预先声明的材料子范围是否读齐 | 固定 5–10 个材料 Item ID（含一个数量 0/不持有、一个大量堆叠、一个当前未需求）；保持游戏内持有不变执行捕获，对照游戏内可见数量与该包解析结果；确认 `StoreType`（PACK/DEPOT）、条目总数/重量或其它读齐证据，检查重复 ID、显式零与缺项。 | 缺 `StoreType`、仅首包、无总量/条目校验或任一对照不符 → 最多 `Partial`/`Unknown`；不得声明该子范围或全仓 `Complete`，不计算范围净增减。 |
| 异常、截断、重放 | 合成/受控输入覆盖空包、截断、结构漂移、未知 detail、重复/非法 ID、缺失或越界数量、多个 Store 包与首包确认、取消/超时/失败；同一有效输入重放与两次独立观察分别验证。 | 任何字段/结构不明或部分解析的批次整批拒绝并保留旧快照；不按零补齐、不跳过坏行、不覆盖旧数据；同次观察去重依据待确认，独立观察不因数量相同而合并。 |
| 辅助计算器与 Yae 对照 | 保持游戏内持有不变，改变养成目标的需求量；对照 `num`、`lack_num`、`available_material`、`items`、`has_user_info` 的变化，确认 `num - lack_num` 是否随需求变化；同时比对已核实的 Yae 材料数量。 | 需求变化导致差值变化时不得作持有量；缺组、`null`、空数组与明确零分别保留含义；不得以计算器结果覆盖 Yae 已核实库存。 |
| 平台、版本与授权边界 | 记录 Windows 版本、游戏版本、服务区、是否提权/注入或独立运行、用户明确触发与取消、遥测退出设置；其他平台或未验证游戏版本不自动沿用。 | 未覆盖的平台/服区/版本逐项保留未验证；不得外推；不后台自动采集，不将凭据或原始包写入日志、文档或样本。 |

### 养成计算器验证清单

先固定少量候选 Item ID 和可验证的账号/服区，在用户授权下，保持游戏内持有量不变，改变养成目标的需求量。每次请求对照游戏内可见数量；只记录脱敏字段及数值关系，不记录账号标识、原始响应或凭据。国服与国际服分别执行。以下是辅助取证用例，不是字段语义已成立的声明：

| 对照样例 | 要验证的行为 | 无法证实时的处理 |
|---|---|---|
| 同一材料，需求分别小于、等于和大于持有量 | `overall_consume` 中 `num` / `lack_num` 的变化；`num - lack_num` 是持有量还是最多满足多少需求，有无负缺口或其他哨兵值 | `lack_num: 0` 不能证明恰好持有 `num`；需求变化导致投影变化时，不用该投影比较库存历史 |
| 仅改变养成目标，一种已持有材料不再被需求 | `available_material` 是否仍含该 ID、数量是否与游戏内一致，是否包含不适用类别或存在输出上限；`items`/`has_user_info` 是否存在及语义 | 不把这类材料从快照中判成已消耗；缺组、`null`、空数组和明确零分别保留含义；不得把存在字段写成已接入 |
| 有明确需求但游戏内持有为零 | 是否存在这个 ID 的明确零证据，和未列出、不适用有何区别 | 只有真实字段契约能确认零；缺行、字段缺失或解析默认值均不能代替零 |
| 无用户信息的响应、出错或取消 | `has_user_info`、权限状态、空组、异常类型，以及字段缺失和拒绝提交时旧数据是否保留 | 不生成新观察或新的观察时间 |
| 合成异常：重复/非法 ID、缺少数值、非整数、负数、越界或 `lack_num > num` | 入库前须验证字段存在、身份唯一、数值范围与已确认的字段语义；差值运算不得截断或回绕 | 不按零补齐、跳过坏行或采用最后一项覆盖；未核实的值不进入背包快照 |
| 固定子范围包含多个材料，改变请求批次 | 响应是否明确绑定所选账号、是否有稳定枚举边界、跨批次是否可证明是同一观察 | 不按已返回 ID 事后缩小范围，也不把跨轮结果拼作读齐快照 |

**合成反例（不是官方字段实测）**：假设 `lack_num = max(0, 需求 - 持有)`。同一材料持有 8 份不变，需求为 5、9 时，`num - lack_num` 分别为 5、8。若把投影当持有量，会误报增加 3 份；需求 5、`lack_num: 0` 时也不能区分持有 5 份或 8 份。假设下，持有 0、需求 5 则有 `num: 5` 和 `lack_num: 5`；这与缺行或缺字段不同，尚须用真实字段契约确认。

若计算器只返回需求相关数量，应把它留在养成参考用途。只有另有明确持有数且归属、观察时刻与读齐边界均已验证，才作为独立补充事实，并按 ADR 0032 评审同范围事实契约；不得仅凭需求计算结果覆盖已核实 Yae 库存。
