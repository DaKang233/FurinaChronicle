# 背包来源与范围核对矩阵（Phase 12 P0）

状态：Draft（调研进行中），2026-12-25。对应 [Phase 12 开发规划](../project/PHASE_12_PLAN.md#phase-12-工作顺序) P0 与 [ADR 0041（Accepted）](../decisions/0041-inventory-bag-snapshots-and-diff.md)。

本表按 [ADR 0032](../decisions/0032-official-api-record-completeness.md) 区分文档契约、源码可证能力与端到端实测。胡桃重制版、FufuLauncher 的公开仓库已移除，改用本地 Git 提交与文件位置引用；表中版本是公开版本或源码基线，不是本机安装版本。第三方本地模型的字段不外推为**背包文件**的字段，也不借用祈愿或成就的字段。“未证实”不是功能不存在。本轮未读取真实账号响应、本机数据库、缓存或用户导出文件，P0 实测仍待补齐。维护者已接受来源方向：Yae 优先作为背包事实采集来源，经独立验收后才视为相应范围的权威本地观察；养成计算器仅作为补充来源，须独立证明实际持有事实。其他第三方来源与背包交换暂缓，既有矩阵保留调研证据，不进入首期验收。不因来源优先级推定完整度、账号或数量。

## 1. 来源能力矩阵

| 来源 | 可访问类别 | 身份口径 | 数量 / 实例标识 | 分页终点 / 覆盖边界 | 观察时间 / 合法空值 | 当前状态与仓库证据 |
|---|---|---|---|---|---|---|
| 官方战绩 `character/list`、`character/detail` | 角色名单及**已装备**武器；国服详情另有已装备圣遗物。仓库当前国际服只读名单，不把国服详情验收外推至国际服。 | 所选 UID 与区服；角色、武器类型、圣遗物及套装用官方整数 `id`。 | 只可按已观测装备汇总；未证明可跨观察关联的仓库实例 ID。 | 国服按名单每批最多 32 个角色 ID；所有批次的返回 ID 集须分别匹配。读齐角色详情不等于读齐仓库。 | 保存本次采集时刻，不是获得时刻。可选集合缺失或 `null` 为未知，空数组与明确零值另存；`times: 0` 不是缺失命中次数。 | [角色历史规范](../specifications/CHARACTER_WEAPON_HISTORY_V1.md#米游社角色详情和-portable-20)及[官方字段覆盖](OFFICIAL_API_FIELD_COVERAGE.md#米游社角色详情字段清单)。既有国服验收非本轮实测，不外推到其他服区、权限或响应版本。 |
| 官方养成计算器 `sync/avatar/list` | 当前国服详情路径按需取得角色突破和计算器的天赋、武器、圣遗物附属证据；不覆盖战绩里的装备事实。 | 同一 UID、区服按角色 `id` 关联；附属装备的整数 `id` 不作为背包实例 ID。 | 现有响应模型无持有材料或全仓库数量字段。 | 校验唯一角色 ID；收到 `total` 后核对后续页一致、累计数匹配；没有 `total` 时读到短页。未读齐不使用该批补充证据。终点只针对计算器角色列表。 | 随角色观察保存独立证据；缺字段、`null` 或补充失败不填零，明确突破 0 保留。 | [官方字段覆盖](OFFICIAL_API_FIELD_COVERAGE.md#米游社角色详情字段清单)及[分页实现](../../src/FurinaChronicle.Infrastructure/HistoryDomains/Collecting/HoYoGameRecordCharacterWeaponSource.Ascension.cs#L41-L86)。源码已核对，不代表其他计算器入口的能力。 |
| 官方养成计算器 `v3/batch_compute` | 胡桃以角色和武器的养成需求调用计算器，为养成计划填充材料参考量；不是角色列表接口。 | 请求绑定所选 UID、区服；`overall_consume` 按材料整数 `id`，不证明武器或圣遗物实例。 | 胡桃使用 `num - lack_num`。该值能否视为持有量（尤其需求已满足时）、`available_material` 能否独立提供数量，均待实际响应对照。 | 请求以养成目标生成材料需求，不是仓库枚举；响应能否覆盖预先声明的材料子范围、是否有上限或截断，待证。 | 无已核实的观察时间字段；缺组、不带账号的响应和明确的 `lack_num: 0` 不能当成零库存。 | [本地调用链与验证项](#胡桃重制版)。辅助核验候选；按国服、国际服、权限与响应版本分别核对，不以需求投影覆盖实际库存；尚未接入 Furina。 |
| 其他官方战绩 / 网页入口 | 本轮未证实能返回持有材料、未装备武器或未装备圣遗物清单的入口。旅行者札记证实的是收入流水，不是余额或库存。 | 背包身份未知。 | 背包数量及实例标识未知。 | 未证实可枚举的仓库范围或分页终点。 | 背包观察时点与合法空值未知。 | [札记采集范围](../architecture/DATA_ACQUISITION.md#旅行者札记)；有新入口时按 ADR 0032 分服区、权限和版本取证。 |
| Snap.Hutao.Remastered：内嵌 Yae | 背包页通过内嵌 Yae 刷新选定背包档案，显示武器、圣遗物、养成道具、材料等；养成页另有内嵌 Yae 材料路径。 | 本地档案 ID + 整数 `ItemId`，名称用于显示；所核对的背包档案和库存 DTO 未声明 UID 或区服。 | 背包条目有 `Count` 及 `Guid`，未证实后者可跨观察关联实例；养成路径的内部 UIIF `v1.0` 使用 `material.count`。 | 背包路径另合成部分货币，养成路径只取材料条目；解析与分类成功不证明仓库枚举、目标账户或已读齐边界。 | 背包本地模型未带观察时间；内部 UIIF 的 `export_timestamp` 是生成时间，不能直接当成游戏观察时刻。缺项和空白不当零。 | [本地胡桃源码](#胡桃重制版)证实本地采集入口及内置 UIIF 数据形状。Yae 为首选背包采集路线，仍需独立验证合法可用的版本、输出入口、实际样本、账号和范围；不能复用 Furina 当前成就 Yae 适配器推断该能力。 |
| Starward | [0.19.6 公开发行版](https://github.com/Scighost/Starward/releases/tag/0.19.6)；未证实有背包文件交换。 | 背包文件身份未证实。 | 背包文件数量和实例标识未证实。 | 祈愿文件与本地札记数据库均不能证明背包覆盖。 | 背包文件观察时间与合法空值未证实。 | 上游合并的 [#1903](https://github.com/Scighost/Starward/pull/1903)证实 UIGF v4.2 祈愿导入与导出；Furina 已有的札记数据库迁移不是上游公开背包交换。 |
| FufuLauncher | 本地「我的背包」按角色显示材料持有数，可另设养成目标；此刷新入口限国服，未证实覆盖未装备武器或圣遗物实例。 | 缓存按区服与 UID 区分，条目使用整数 `Id`；不能将 UID 当作 Furina 档案内账号的身份。 | `OwnedCount` 与 `TargetCount` 分开；所核对的条目模型未声明稳定实例标识。 | 从养成计算结果只保留正数条目，缺项既不能判零，也不能用来证明背包读齐。 | `LastUpdateTime` 是本地缓存写入时间；编辑目标也会重写，不是原始库存观察时间。 | [本地 FufuLauncher 源码](#fufulauncher)核对到 UIGF 祈愿、UIAF 成就文件入口；内部 JSON 缓存不是用户交换格式，未找到明确的背包文件入口。 |
| YaeAchievement（当前集成固定 `5.9.3`） | [上游文档](https://github.com/HolographicHat/Yae/blob/0a8027377a66f9d37b3022a59a527d73e0ddbd65/docs/README_EN.md)列成就 UIAF JSON 导出。 | UIAF 的 `id` 是成就 ID，不是背包物品 ID。 | 成就进度不是物品数量；实例标识不适用。 | Windows 的 Yae 采集路径仅接收 [5.9.3](https://github.com/HolographicHat/Yae/releases/tag/5.9.3) 对应的 UIAF v1.1 成就输出；背包分页及范围不适用。 | 导出时间与成就完成时间不是背包观察；缺项不能判为零库存。 | 见[成就采集边界](../architecture/DATA_ACQUISITION.md#成就记录)及[解析校验](../../src/FurinaChronicle.Services/Achievements/UiafCodec.cs#L39-L52)。不把其他同名衍生工具视为当前集成。 |
| 社区格式 **GOOD**（Genshin Open Object Description） | 文档 v1 有角色、武器、圣遗物；v2 新增可选的 `materials`，v3 保留它。 | `MaterialKey`、武器 `key`、圣遗物 `setKey` 和 `slotKey` 等为社区键，不是官方 Item ID；包头 `source` 是生成工具，不是 UID 或服区。 | 文档的 `materials` 为 `MaterialKey → number`；装备是对象数组，可有内容相同的多条记录，标准未定义跨工具稳定的实例 ID。 | `format: "GOOD"`、数值 `version`、`source` 不声明分页或覆盖。文件读完不等于仓库读齐。 | 标准未声明观察时间。`location: ""` 表示该装备未装备；可选 `materials` 缺失或 `{}` 不证明零库存，`null` 不是文档声明的类型。 | [文档契约](https://github.com/frzyc/genshin-optimizer/blob/07f25c1f180a9ee9abcb307bcaca3bae25ae82f0/libs/gi/page-doc/src/index.tsx)与 Optimizer 实际材料往返能力须分开核对，见下文。 |

### 如何解读覆盖范围

- [ADR 0037](../decisions/0037-windows-third-party-import.md)定义的是 Furina 对指定领域的 SQLite 迁移能力。公开背包查看、私有数据库、本地同步和稳定的用户文件交换是不同能力；不能用前几项替代最后一项的证据。
- GOOD v3 仅扩充圣遗物字段：`totalRolls`、`astralMark`、`elixirCrafted`、`unactivatedSubstats` 及副词条的 `initialValue`；并未给文件增加全量声明、观察时间或实例 ID。核对的同一上游提交中，[运行时 GOOD Schema](https://github.com/frzyc/genshin-optimizer/blob/07f25c1f180a9ee9abcb307bcaca3bae25ae82f0/libs/gi/good/src/schemas/good-format.ts)虽接受 `version` 1、2、3，却不承载 `materials`；[Optimizer 的实际导入导出](https://github.com/frzyc/genshin-optimizer/blob/07f25c1f180a9ee9abcb307bcaca3bae25ae82f0/libs/gi/db/src/Database/ArtCharDatabase.ts)也未读写该组。不能由 GOOD 文档推断 Optimizer 能保真往返材料，也不能推断某个第三方一定会写入材料。
- 按声明范围判定：已证实且读齐的子范围可就该子范围判为 `Complete`，不能外推到全背包；已知只取得目标范围的子集为 `Partial`；目标范围或终点证据不足为 `Unknown`。区分缺项、`null`、空组和显式零；即使同一文件读完，也不能凭空补全范围或时刻。

## 2. 与现有 `FurinaChronicle.Core.Inventory` 的边界

现有[物品历史模型](../../src/FurinaChronicle.Core/Inventory/ItemHistoryModels.cs)已经承载了 **角色（`Character = 1`）** 和 **武器（`Weapon = 2`）** 的状态观察（见 [ADR 0016](../decisions/0016-character-weapon-observations-and-acquisitions.md)），并区分集合覆盖与条目字段覆盖。

- 已装备武器与圣遗物继续归属角色详情观察，**不能**上推为完整仓库。
- Phase 12 新增的「背包快照」应聚焦**可堆叠物品（首期建议 `Material`）**，与现有角色/武器观察保持清晰的类别边界，避免混淆「装备快照」与「仓库总数」。

## 3. 首批候选类别评估

| 候选类别 | 身份稳定性 | 比较复杂度 | 依赖实例 ID | 建议 |
|---|---|---|---|---|
| **堆叠材料（`Material`）** | 可按官方整数 Item ID 计数；外部键须用版本化目录映射 | 低（同档案账号、同类别与身份口径、同一范围已读齐且时序可信时可计算 `after - before`） | 否（仅按 ID 计数） | **首选候选**；须用明确版本的合法文件或合成样本验证，不能视为真实来源已准入。 |
| 全量武器（`Weapon`） | 中（类型 ID 稳定，但跨工具缺乏统一实例 ID） | 高（升级/精炼/消耗无法仅靠数量追踪） | 是（需区分同型号多把武器） | 列为 P2，后续在有可靠实例标识来源后再扩展 |
| 全量圣遗物（`Artifact`） | 低（副词条随机、无跨工具统一实例 ID） | 很高（等级、强化次数、锁定、装备归属） | 是 | 列为 P2，待有可靠来源后再评估 |

## 4. 本地源码定位

以下位置按 Git 提交固定，路径相对对应检出的仓库根目录。可在检出中用 `git show <提交>:<路径>` 复核，不依赖已移除的远端链接。

### 胡桃重制版

本地 `SnapHutaoRemasteringProject/Snap.Hutao.Remastered`（另一份 `Snap.Hutao.Remastered` 检出为同一提交），源码提交 `4492c1e4ef71a4345fb964d612605af73c1f4c93`。

- **计算器 → 养成计划**：用计算器中的角色和武器目录与本地元数据生成需求，校验响应后只消费 `overall_consume`，按材料 ID 以 `num - lack_num` 替换选中计划的库存。`items`、`available_material`、`has_user_info` 虽有模型字段，但此处并未用它们建立持有量或覆盖证据。
- **内嵌 Yae → 背包档案**：解析背包结果，附加从属性换算出的部分正数货币后，替换选中的本地档案条目。货币属性缺失时该实现按默认值算，不证明游戏中余额为零。应用层库存结果无已核实的账号归属、时间或读取终点；Furina 不沿用覆盖旧数据的行为。
- **内嵌 Yae → 养成计划**：消费内部 UIIF `v1.0` 的材料条目（`itemId` + `material.count`）。另一个「背包档案」入口只把已有本地背包中命中养成目录的正数条目汇总到计划，这两者都不是用户选择背包文件。`export_timestamp` 是程序组装 UIIF 的时间；内嵌构造未填 `export_app_version`，不能从该字段得知采集器版本。

以下路径以 `src/Snap.Hutao.Remastered/Snap.Hutao.Remastered/` 为共同前缀：

```text
ApiEndpoints.csv:32                                         国服与国际服 v3/batch_compute 路由
UI/Xaml/View/Page/BackpackPage.xaml:370–404,557–819          材料卡、内嵌 Yae 刷新、分类
UI/Xaml/View/Page/CultivationPage.xaml:657–671              内嵌 Yae、背包档案、计算器三个入口
ViewModel/Backpack/BackpackViewModel.cs:247–286             检查提权状态后用内嵌 Yae 刷新选中档案
ViewModel/Cultivation/CultivationViewModel.cs:326–411        养成页三个入口的选中计划与本地档案选择
Service/Backpack/BackpackService.cs:47–69,85–109             背包解析结果、派生货币、替换档案条目
Service/Yae/PlayerStore/PlayerStoreResult.cs:9–16            背包入口接收的应用层结果字段
Service/Inventory/InventoryService.cs:69–101,110–171         从本地档案汇总、计算器投影、内嵌 Yae 材料投影
Service/Inventory/PromotionDeltaFactory.cs:28–68,74–111      从计算器目录与本地元数据生成需求
Web/Hoyolab/Takumi/Event/Calculate/CalculateClient.cs:32–53   按所选角色/服区发起批量计算
Web/Hoyolab/Takumi/Event/Calculate/BatchConsumption.cs:8–20  响应组与 has_user_info
Web/Hoyolab/Takumi/Event/Calculate/Item.cs:8–26              id、num、lack_num
Model/InterChange/Inventory/UIIF.cs:9–24                    内部 UIIF v1.0 的 info、list
Model/InterChange/Inventory/UIIFInfo.cs:11–48                生成时间与生产者字段
Model/InterChange/Inventory/UIIFItem.cs:8–29                 物品 ID、材料、装备、摆设分组
Model/InterChange/Inventory/UIIFItemDetail.cs:7–22           材料数量和缺值的本地模型
Model/Entity/BackpackArchive.cs:11–25                        本地档案身份
Model/Entity/BackpackItem.cs:12–25                           ItemId、Count 与 Guid
ViewModel/Backpack/BackpackItemView.cs:22–33,69–95            展示数量、按 ID 查元数据
ViewModel/Setting/SettingGachaLogViewModel.cs:53–70,125–142   UIGF 祈愿文件入口
ViewModel/Achievement/AchievementImporter.cs:72–91           UIAF 成就文件导入
ViewModel/Achievement/AchievementViewModel.cs:223–248         UIAF 成就文件导出
```

### FufuLauncher

本地 `FufuLauncher/FufuLauncher`，源码提交 `1f9e009bb0bd1e3134a608728b40019f5f5742fa`：

```text
FufuLauncher/Views/Windows/InventoryWindow.xaml:105–127,177–220,274–301   角色选择、持有数和目标编辑
FufuLauncher/Models/Game/InventoryItemModel.cs:12–70                       本地 ID、数量、目标与列表更新时间
FufuLauncher/Views/Windows/InventoryWindow.xaml.cs:121–156,172–195,231–264  缓存、国服检查、批量计算与正数投影
FufuLauncher/Constants/ApiEndpoints.cs:219–220                            同一国服 v3/batch_compute 路由
FufuLauncher/ViewModels/Gacha/GachaAnalysisViewModel.Uigf.cs:130–158      UIGF 祈愿文件入口
FufuLauncher/Views/Windows/AchievementWindow.Uiaf.cs:127–151,309–334     UIAF 成就文件入口
```

## 5. 核对结论与后续前置条件

1. 优先验证 **Yae** 的材料采集结果是否可由用户授权取得，且版本、账号归属、实际持有量、观察时间及预先声明的子范围可复核。通过验收后作为该范围的权威库存事实来源，保留 `LocalCollector` 来源；验证前不自动准入为权威库存快照。官方养成计算器仅作补充，只有独立验证的实际持有量及其归属、时间与范围才可补充未覆盖的事实；不以需求满足量覆盖 Yae 的已核实数量。当前只核实调用链和本地模型，不确认任一路线已取得全仓库存。UIIF 是有版本的内部结果类型，不是已验证的用户交换契约；GOOD 及其他第三方背包交换暂缓，保留调研供后续评审。先以合成观察验证差异规则；没有范围和读齐证据时不宣称范围差异已验收。
2. 外部输入要区分生成工具、所属档案内账号、实际观察时刻（无证据则未知）、导入时刻、来源声明与已核实覆盖。缺项、空组或跨工具不匹配的身份都不能推断为数量归零或已消耗。只凭导入次序不能判定先后。
3. 下一批仍待执行的验收：
   - 优先对 Yae 核对实际版本、支持平台、用户明确触发、来源账号归属、可用输出及材料范围的证据。只评估取得的结果，不用现有 UIAF 成就输出冒充 UIIF；取消、解析失败、未证实语义的空组或身份不明不得写入新快照。若有用户可选导出，留存最小脱敏结构、版本、时间和范围证据，不留凭据、个人标识或数据库。以游戏内可见数量核对预先声明的材料子范围，确认显式零与缺项的语义；若只验证部分范围，不能声明全仓完整。Starward、FufuLauncher 等其他第三方来源暂不考虑。
   - 将[养成计算器验证清单](#养成计算器验证清单)用于辅助核验，核对官方响应与已核实 Yae 观察（保持实际持有量不变、改变需求）；另确认不同服区、权限及版本，不把需求投影当成权威库存。
   - **后续暂缓项（不纳入首期验收）**：若将来重新评估 GOOD 材料导入，先构造 v2／v3 合成文件及 v1 不含材料对照；记录具体生产者、版本和往返是否保留材料。验证版本化 `MaterialKey` ↔ 官方 Item ID 映射（未映射项不猜身份）、显式零、缺失组、空映射、`null`、重复键和非法数量（负数、非整数、超出承载范围）。这是候选校验要求，不是声称 GOOD Schema 本身已拒绝这些值。
   - 身份、覆盖、差异与备份须遵循已接受的 [ADR 0041](../decisions/0041-inventory-bag-snapshots-and-diff.md)；剩余规则在实施前单独确认；本矩阵不变更公开格式或持久化契约。

### 养成计算器验证清单

先固定少量候选 Item ID 和可验证的账号/服区，在用户授权下，保持游戏内持有量不变，改变养成目标的需求量。每次请求对照游戏内可见数量；只记录脱敏字段及数值关系，不记录账号标识、原始响应或凭据。国服与国际服分别执行。以下是取证用例，不是字段语义已成立的声明：

| 对照样例 | 要验证的行为 | 无法证实时的处理 |
|---|---|---|
| 同一材料，需求分别小于、等于和大于持有量 | `overall_consume` 中 `num` / `lack_num` 的变化；`num - lack_num` 是持有量还是最多满足多少需求，有无负缺口或其他哨兵值 | `lack_num: 0` 不能证明恰好持有 `num`；需求变化导致投影变化时，不用该投影比较库存历史 |
| 仅改变养成目标，一种已持有材料不再被需求 | `available_material` 是否仍含该 ID、数量是否与游戏内一致，是否包含不适用类别或存在输出上限 | 不把这类材料从快照中判成已消耗；缺组、`null`、空数组和明确零分别保留含义 |
| 有明确需求但游戏内持有为零 | 是否存在这个 ID 的明确零证据，和未列出、不适用有何区别 | 只有真实字段契约能确认零；缺行、字段缺失或解析默认值均不能代替零 |
| 无用户信息的响应、出错或取消 | `has_user_info`、权限状态、空组、异常类型，以及字段缺失和拒绝提交时旧数据是否保留 | 不生成新观察或新的观察时间 |
| 合成异常：重复/非法 ID、缺少数值、非整数、负数、越界或 `lack_num > num` | 入库前须验证字段存在、身份唯一、数值范围与已确认的字段语义；差值运算不得截断或回绕 | 不按零补齐、跳过坏行或采用最后一项覆盖；未核实的值不进入背包快照 |
| 固定子范围包含多个材料，改变请求批次 | 响应是否明确绑定所选账号、是否有稳定枚举边界、跨批次是否可证明是同一观察 | 不按已返回 ID 事后缩小范围，也不把跨轮结果拼作读齐快照 |

**合成反例（不是官方字段实测）**：假设 `lack_num = max(0, 需求 - 持有)`。同一材料持有 8 份不变，需求为 5、9 时，`num - lack_num` 分别为 5、8。若把投影当持有量，会误报增加 3 份；需求 5、`lack_num: 0` 时也不能区分持有 5 份或 8 份。假设下，持有 0、需求 5 则有 `num: 5` 和 `lack_num: 5`；这与缺行或缺字段不同，尚须用真实字段契约确认。

若计算器只返回需求相关数量，应把它留在养成参考用途。只有另有明确持有数且归属、观察时刻与读齐边界均已验证，才作为独立补充事实，并按 ADR 0032 评审同范围事实契约；不得仅凭需求计算结果覆盖已核实 Yae 库存。
