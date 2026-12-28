# 开发进度

更新于 2026-12-28。**Phase 12 已完成背包所有返回条目、装备实例对比与两端备份往返的本地验证。** 首个正式版为 [v0.11.2](https://github.com/DaKang233/FurinaChronicle/releases/tag/v0.11.2)。[Version.props](../../Version.props) 的开发基线为 `0.12.0 / 12.0`，第四段构建号由 Git 历史生成。

[Phase 10](PHASE_10_EXIT_REVIEW.md) 已于 2026-11-12 关闭。Phase 11 的成就记录、UIAF 交换和挑战深化已有交付，旅行者札记提前实现了 [Phase 12](ROADMAP.md#phase-12背包与经济数据) 的部分范围。2026-12-26 维护者接受 [ADR 0041](../decisions/0041-inventory-bag-snapshots-and-diff.md)：Yae 为背包首选采集路线，官方养成计算器仅作补充，其他第三方来源与背包交换暂缓。当前范围仍为原神。

[Phase 11 退出评审](PHASE_11_EXIT_REVIEW.md)记录双向 `.fca` 1.3 往返、Windows 签名包与 Android ARM64 真机的 `490` → `501` 升级、Windows 接管与卸载保留、分类文件交换、Android 冷启动对照及双端采集更新。国服角色与武器和三类挑战入口已在签名 WinUI 候选版采集。真实 `1034`、缺样本的接口和剩余客户端场景转入[维护验证](PHASE_11_EXIT_REVIEW.md#转入维护的待验项目)。

## 已能使用的功能

| 领域 | 已实现 | 使用边界 |
|---|---|---|
| 档案与账号 | 同一角色可在不同档案保存独立副本。Windows 默认使用选定的通行证和角色，可在采集前临时改选 | 在已有档案首次采集抽卡、角色与武器、挑战或札记时，可随首批有效数据一起创建账号副本。Android 入口的前置条件见[采集流程](../architecture/DATA_ACQUISITION.md) |
| 抽卡 | 双端分别查看原神祈愿和千星奇域颂愿，支持总览、明细、历史、日历和物品。颂愿有独立的常驻和活动保底计数 | 两个系统共享角色身份，记录、游标、物品目录和统计分开。首段从第一条可见记录起含首尾计数，间隔统计排除首段。见 [ADR 0038](../decisions/0038-genshin-odes.md) |
| 角色与武器 | 观察历史、差异、手工获取和导出。角色详情提供属性、天赋、命座、武器和圣遗物，默认保留所有有等级的天赋 | 米游社详情与 HoYoLAB 概况的覆盖不同。已装备武器只代表装备范围。见[角色详情验收](../development/CHARACTER_DETAILS_ACCEPTANCE.md) |
| 周期挑战 | 深境螺旋、幻想真境剧诗、幽境危战支持采集、单期详情、历史查询与交换 | 同模式检查本期和上期后批量提交。展示与统计使用同一份合格快照，不跨来源拼接。无合格记录无法证明玩家未参加。见[整期判据](../specifications/CHALLENGE_HISTORY_V1.md#整期战绩判据) |
| 成就 | 双端可按系列和状态筛选，手动编辑，读入剪贴板或文件，导出 UIAF 和 Markdown；每条已记录成就可查看本机更正历史（手动更正、明确采纳导入值的前后值）。Windows 可选随应用安装的 Embedded Yae | 未记录的条目不推定为未完成。逻辑备份保留当前状态和来源，本地更正前后值只存本机，随当前记录被替换或删除而清除，不进入 UIAF、Markdown 或逻辑备份。见 [ADR 0035](../decisions/0035-achievement-records.md) |
| 背包 | Windows 内置 Yae 采集，主程序提权可选。两端支持快照多选、分类、搜索、物品详情、装备与数量对比、Markdown 和完整备份 | [ADR 0043](../decisions/0043-full-inventory-snapshots.md) 要求逐次指定账号，只对实际返回条目判断覆盖。装备按实例匹配。 |
| 旅行者札记 | 双端按月查看原石和摩拉逐笔收入、分布、月度对比、分币种年历和每日明细，可导出整月 Markdown | 原石使用官方分类，摩拉按明细计算。保留相同奖励的重复次数，不推算支出、余额或空白日期的活动。见 [ADR 0033](../decisions/0033-travelers-diary.md) |
| 游戏历程与 AI | [游戏历程](../decisions/0040-chronicle-game-milestones.md)默认展示物品获取、三类整期战绩和魔神任务完成成就。可选 AI 聊天支持附件、多个供应商、三种协议和受限只读查询 | 挑战回顾中只有满足 12-3 判据的深境螺旋生成完成节点。AI 外发需审查与授权，见[AI 架构](../architecture/AI_ANALYSIS.md) |

Windows 主程序使用 WinUI 3，支持托盘、登录时自启动、启动或关闭时收起，以及保存多个原神客户端路径。[第三方导入](../USER_GUIDE.md#windows-第三方导入)可通过独立入口或主程序打开，按来源能力迁移胡桃、Starward 和 FufuLauncher 的记录。未绑定角色的成就档案须手动分配，同期战绩只有符合 [ADR 0037](../decisions/0037-windows-third-party-import.md) 的等价或已涵盖情况可自动跳过。Android 使用 MAUI，未提供 Windows 数据库导入器及 Yae 进程。

## 数据兼容

主库为 [SQLite Schema 17](../architecture/OVERVIEW.md#当前实现与目标模型)。数据库、文件和应用各自独立编号。跨设备使用文件交换，升级前保留一致备份，主库不支持降级。

| 目的 | 当前写出 | 兼容和限制 |
|---|---|---|
| 跨应用交换 | UIGF 4.2、UIAF 1.1 | UIGF 分别使用 `hk4e` 与 `hk4e_ugc`。UIAF 也可读 1.0。标准交换不携带全部来源与本地修订 |
| [抽卡分类包](../specifications/GACHA_PORTABLE_SUPPORT.md) | Gacha Portable 2.0（`.zip`） | 旧 1.x 只覆盖祈愿。相同原始 ID 在两套系统中可以共存 |
| [完整逻辑备份](../specifications/ARCHIVE_V1_PROPOSED.md) | `.fca` 1.5 | 可读取 1.0～1.5。1.0 缺札记，1.0～1.1 缺成就，1.0～1.2 缺颂愿，1.0～1.3 缺背包，1.4 仅含旧版九项。旧包替换保留缺省领域，并阻止连带删除含相关记录的账号 |
| [角色与武器、挑战分类包](../specifications/ARCHIVE_DOMAIN_HISTORY_SUPPORT.md) | 按字段选择所需版本，分别最高 2.1、2.4 | 完整备份中对应的必需子数据集分别最高 1.6、1.5。机器导出保留历史观察，展示仍按证据筛选 |

Furina 专用格式处于内部使用阶段，尚未作为稳定格式公开发布。逻辑备份不迁移登录凭据、源设备撤销栈和缓存。单条记录、可证明连续的区间或某期战绩通过校验后，仍由玩家判断个人全部历史是否齐全。

## 验证记录

以下记录按实际受测版本保留。版本切换前的基线 [761145c](https://github.com/DaKang233/FurinaChronicle/commit/761145c20f2ac4b5a3a25398d959eed27529b40f) 对应 `0.10.0.446`，各项结果只覆盖表中所列场景。

| 基线 | 证据 | 适用范围 |
|---|---|---|
| 0.10.0.362 | Windows 11 Hyper-V 全新环境实测首次安装。拒绝根证书后退出，同意后可安装并启动。卸载保留证书，重装未重复提示 | 同一 Windows 用户，使用隔离档案。行为说明见[安装与升级](UI6_RELEASE_PACKAGING.md#签名安装包) |
| 2026-12-17 | [挑战 P0](../development/CHALLENGE_SEASON_ACCEPTANCE.md)核对国服三模式共六期，四份合格观察在重开、分类包导入与完整备份恢复后业务摘要和离线详情一致 | 另两期明确无战绩，未生成空快照 |
| 2026-12-21 | 国服[旅行者札记](../development/OFFICIAL_API_FIELD_COVERAGE.md#旅行者札记)逐笔核平。使用 Archive 1.1 在隔离库连续恢复两轮并重开，逐笔顺序、原石官方分类、摩拉重算分布一致 | 包括同秒重复奖励，海外响应为模拟验证 |
| 2026-12-22～23 | Windows 第三方导入用隔离副本验证重复导入、独立入口和成就归属。国服[颂愿](../development/OFFICIAL_API_FIELD_COVERAGE.md#原神颂愿)验证常驻多页和活动空页 | 第三方档案可提供官方窗口外的事实，不能据此推断此前所有抽卡均已记录 |
| 761145c | [构建与测试](https://github.com/DaKang233/FurinaChronicle/actions/runs/51147927286)及[版权头检查](https://github.com/DaKang233/FurinaChronicle/actions/runs/51147927246)通过。本地 Release 测试 2,019 项通过，失败和跳过均为零 | CI 构建 WinUI x64 和 Android Release APK。普通分支 APK 使用开发签名 |
| 761145c | [源码生成 P0](../architecture/SOURCE_GENERATION.md)完成。10 种启动配置静态对照未发现绑定差异。关闭 JSON 默认反射回退后，14 项公开元数据检查通过 | 只覆盖已迁移的 Snap.Metadata 与提瓦特小助手读取路径 |
| 761145c | Windows 签名版以 1024、1400 DIP 和深浅主题验证抽卡页，另验账号与角色选择、成就编辑和导出。安装包和 7 个应用文件签名通过 | 使用隔离档案。此轮未重跑首次安装、卸载重装或真实游戏采集 |
| 761145c | Android API 36 模拟器从本地 Debug 包导入 15 条合成 UIGF，颂愿 13 条、祈愿 2 条。明细与历史计数一致，重启仍为 15 条，能打开登录管理页 | 未在此轮使用真实登录、实体设备或 CI 的 Release 包 |
| caddd75 | [源码生成 P1、P2](../architecture/SOURCE_GENERATION.md) 完成。六份离线资源、服区双向映射、七元素和成就筛选已统一。Windows 本地 Release 测试 2,227 项全部通过。WinUI Release 和 Android Debug 构建通过 | Windows 隔离档案验证了宽窄窗口的角色与武器布局、成就导入编辑和重开、完整导出、通行证选择与两个抽卡系统。Android 本轮仅构建，未使用真实账号 |
| 0.11.2.490 | 发布提交 `a0ad92c` 本地 Release 2,366 项测试通过，[标签 CI](https://github.com/DaKang233/FurinaChronicle/actions/runs/51692737677)通过，发布页附件 SHA-256 与签名产物一致 | 覆盖 WinUI x64 和 Android arm64 发布构建。CI Android 测试包与公开 APK 使用不同签名 |
| 0.11.2.490 | 签名 Windows 安装包通过 Windows 11 沙盒测试。拒绝安装根证书后退出，同意后正常安装并在「文档」初始化档案。卸载前后数据库 SHA-256 一致，重装后直接读到原档案，证书提示无须重复确认 | 沙盒使用新建合成档案。旧 AppData 档案迁移另以隔离 SQLite 库验证 |
| 0.11.2.490 | 签名 Android APK 在隔离 API 36 模拟器冷启动，和旧预览版并存。通过系统文件入口导出、恢复和重开，验证一个合成档案从旧包迁入正式包 | 覆盖换包名后的单向迁移。双端混合领域往返与实体设备验收见后续计划 |
| Phase 12 准备工作树 | [混合 `.fca` 1.3 回归](../../eng/phase8c/README.md)使用 Windows、Android 两份独立合成种子；每个方向的两跳均验证 Merge、重复 NoOp、重开重导出和严格语义等价。Release 全量测试 **2,366 项通过**，失败和跳过均为零 | 仅宿主文件与独立 SQLite 库。实际文件选择器、模拟器或实体设备的双向验收待执行 |
| Phase 12 准备工作树 | MAUI Windows 和 Android x86_64 隔离验证构建通过，并核对隔离应用标识 `com.companyname.furinachronicle.validation.phase8c6` | Windows 为未签名的 MAUI 验证构建，不是正式 WinUI 安装包；Android APK 为开发签名，不是正式签名或 arm64 真机证据；本轮均未安装运行 |
| Phase 12 准备工作树（`a0ad92c` + 本地改动） | [Windows 宿主强制终止回归](../../eng/phase8c/README.md#phase-8c7-process-interruption-probe)使用实测 Schema 15 / `.fca` 1.3：事务提交前终止后恢复原状态、无 Receipt、清除 1 个孤儿恢复点文件；提交后终止，重开仍有同一 Receipt 和有效恢复点，重放为 `AlreadyCommitted`。Release 档案及数据库筛选测试 **590 项通过**，失败和跳过均为零 | 仅合成库的单个抽卡领域限定替换。共享探针的 Android x86_64 Debug APK 构建通过并核对了独立标识 `com.companyname.furinachronicle.validation.phase8c7probe`，未安装。断电、主库回切、WinUI 文件界面及 Android 中断未验证；跨端状态仍为 `Awaiting device evidence` |
| Phase 12 准备工作树（`a0ad92c` + 本地改动） | [Android 文件流程验证包](../../eng/phase8c/README.md#android-file-flow-validation-isolation)禁用真实 SecureStorage、固定包私有库。共享中间目录、不清理完成普通 → 验证 → 普通构建；三个 APK 的包名和备份声明分别符合预期，验证包规则覆盖云备份和 Android 设备间传输；切回普通包后凭据绑定和数据库名恢复原样。MAUI Windows 隔离构建及 Release 档案与数据库测试 **590/590** 通过 | Android Release x86_64，开发签名；未安装、运行或测试系统恢复 |
| Phase 12 准备工作树（`0.11.2.490` / `a0ad92c` + 本地改动） | [独立 WinUI 文件流程宿主](../../eng/phase8c/README.md#windows-winui-file-flow-validation-isolation)和生产 WinUI 的 x64 Release 构建均为 0 警告、0 错误。实际 EXE 清单与 PRI 的应用标识分离，EXE/DLL 产品版本均为 `0.11.2.490+phase.11.0.sha.a0ad92c.dirty`。两边都含正式 `.fca` 页面，验证构建没有生产入口。Release 全量 **2,379/2,379** 通过，包括独立空库、原回执冷开查询，以及提交后刷新失败或取消时保留已提交结果 | 未签名、安装或运行 WinUI。选择器、真实双向文件、签名发布和设备指标待验，新版状态仍为 `Awaiting device evidence` |
| Phase 12 分类交换（`a0ad92c` + 本地改动） | [Gacha Dataset 2.0 ZIP](../../src/FurinaChronicle.Tests/Infrastructure/Gacha/Portable/Phase12GachaFileExchangeTests.cs) 与 [UIAF 1.1 JSON](../../src/FurinaChronicle.Tests/Infrastructure/Achievements/Phase12UiafFileExchangeTests.cs) 均经共享正式导入／导出逻辑在独立 SQLite 库之间往返；返回时各新增一条目标独有记录。验证重开、重复、损坏文件拒绝及同 UID 跨档案隔离。Gacha 保留原始来源、时间偏移、亚秒与批次，本机另记 `FurinaImport` 回执；UIAF 保留四个标准字段及未知完成时间，新事实为 `StandardImport`。Release 全量 **2,381/2,381**，失败和跳过均为零 | 只验证宿主真实文件与合成库；正式签名客户端、双端系统选择器和设备指标未验，状态仍为 `Awaiting device evidence` |
| Phase 12 档案保护（`a0ad92c` + 本地改动） | [Windows 接管](../../src/FurinaChronicle.Tests/Presentation/WindowsDocumentsAdoptionTests.cs)覆盖旧库占用不写、释放后接管、恢复点同名文件或目录冲突后冷开重试、既有「文档」库优先及本机选择保留。[不可逆删除](../../src/FurinaChronicle.Tests/Infrastructure/Persistence/Sqlite/Phase12ArchivePurgeFailureTests.cs)覆盖等锁取消及回执写入失败；冷开保留目标和同 UID 副本的原事实与历史，失败不留墓碑或回执，原 `OperationId` 可重试。Release 筛选 **53/53**、全量 **2,387/2,387**，失败和跳过均为零 | 仅合成文件与 SQLite 宿主；[Windows 签名安装补测](UI6_RELEASE_PACKAGING.md#phase-12档案保护补测)的确认／取消、覆盖升级、已接管档案卸载重装和删除界面，以及 Android 旧预览迁移与覆盖升级的真机验收均未执行。仍为 `Awaiting device evidence` |
| Phase 12 Android 发布构建（`a0ad92c` + 本地改动） | [三渠道与离线核对](../development/CONTINUOUS_INTEGRATION.md#android-构建渠道与签名)分别使用 CI 测试、开发、正式身份。实际本地 CI APK 核对通过：包名 `com.dakang233.furinachronicle.ci`，应用／启动器标记 `FurinaChronicle CI Test`，版本 `0.11.2` / `490`、API 21、ARM64／x86_64；签名及清单一致，正式核验仍拒绝该测试包。签名输入预检 **7/7**，合成签名 APK 校验 **2 接受、22 拒绝**，CI 路由模拟 **9/9**，Release 全量 **2,387/2,387** | 本地离线构建与合成材料，未安装。托管 CI、生产签名及重新下载的公开附件、真机迁移／覆盖均待验；维护者需配置生产证书指纹。仍为 `Awaiting device evidence` |
| Phase 12 成就更正历史（`b78f17a` + 本地改动） | [存储查询](../../src/FurinaChronicle.Infrastructure/Achievements/SqliteAchievementStore.cs)与[状态展示](../../src/FurinaChronicle.Presentation/History/AchievementHistory.cs)覆盖手动更正、明确采纳导入值/本地采集值、连续更正、记录替换或删除、同 UID 跨档案隔离、损坏载荷与重开；[Windows 界面回归](../../eng/windows/Test-WindowsAchievements.ps1)使用独立合成库完成导入、编辑、重开后在界面打开更正历史，核对前后状态、进度、来源与时间并关闭，**全部通过**。WinUI x64 Release 构建 0 警告 0 错误；Release 全量 **2,425/2,425**，失败与跳过为零 | 仅本地未签名 WinUI 构建的隔离 UI 自动化与 Android Release 编译；签名包、Android 真机界面及人工英文界面复核未执行。本地更正历史不进入 UIAF、Markdown 或逻辑备份，随当前记录替换或删除清除 |
| Phase 12 背包 P0 本地复核（`b78f17a` + 本地改动） | [来源矩阵](../development/INVENTORY_SOURCE_MATRIX.md)以本地提交复核 Yae 源码与 5.9.3 发布二进制、胡桃内嵌 Yae、FufuLauncher 现行及历史 Backpack。确认：当前 Yae 5.9.3 只产出 UIAF；本地 Yae 源码的 `STORE_DATA` 分支默认未编译且无库存导出目标；胡桃内嵌路径每个 cmdId 只取首包、丢弃 `StoreType`、无账号/时间/读齐证据，且养成路径空结果会清空旧库存；Fufu 现行 `num−lack_num` 是需求投影，历史注入 Backpack 已移除且无源码/DLL/身份/时间 | 未读取真实账号、响应、缓存、数据库或导出，未运行注入或游戏。Yae 的合法可用版本、输出契约、账号绑定、观察时间与读齐范围仍待授权实测；胡桃/计算器真实字段语义仍待核对 |
| Phase 12 背包纯规则（`b78f17a` + 本地改动） | 新增未持久化的 [BagSnapshotComparer](../../src/FurinaChronicle.Core/Inventory/BagSnapshotComparer.cs) 与合成[规则测试](../../src/FurinaChronicle.Tests/Core/BagSnapshotRulesTests.cs)（**28 项**）：仅同档案账号、同角色身份、同类别同范围、双方 `Complete`、声明项两侧均有显式数量且观察时刻可证先后时，输出范围净变化；缺项不填零、部分/未知范围或子范围不等、同 UID 跨档案、仅导入时间、显式零与重放等均并排保留已见值并给出阻断原因。Release 全量 **2,425/2,425** | 纯规则和合成输入，不落库、未改 Schema 16 / `.fca` 1.4、未接入 Yae 或计算器；单项观测差值、去重依据与首期备份格式契约仍待维护者确认 |
| Phase 12 背包来源对照（2026-12-27） | [Extended 实测](../development/INVENTORY_SOURCE_MATRIX.md#实际采集和游戏内对照)中，内嵌 Yae.Lib 5.6.1 取得 4,567 行。游戏内九项数量全部一致，武器 304 把、圣遗物 2,073 件的总数一致，来源库冷重开全列一致。[核对工具](../../eng/phase12/README.md)涵盖旧库、目录、显式零与缺行、装备归属、重复实例及 WAL。Release 筛选 120 项、全量 2,463 项通过，Windows x64 和 Android ARM64 构建通过。 | 该次对照未向 FC 写入。装备归属未知。 |
| Phase 12 背包 P0 / P1（2026-12-27） | [FC 实测](../development/PHASE_12_INVENTORY_ACCEPTANCE.md)确认主程序普通权限、仅助手提权，国服九项读齐并在隔离库恢复。两端验证缺项差值、离线重开与 `.fca` 1.4 文件往返，严格比较等价。 | 实测仅限约定九项和国服 7.3.0。Android 界面使用 x64 模拟器，ARM64 签名包单独校验。 |
| Phase 12 全部物品（2026-12-28） | [实测记录](../development/PHASE_12_INVENTORY_ACCEPTANCE.md#全部物品验收)。两次 Windows 国服采集各 4,370 条。6 份合成快照共 13,152 条完成两端往返。 | 完整性限于 Yae 返回集合，账号由玩家确认。尚无真实装备发生变化的样本。 |

## 当前工作与后续顺序

1. 按[背包验收记录](../development/PHASE_12_INVENTORY_ACCEPTANCE.md)区分已验证范围与发版前留项。优先复核游戏升级后的采集兼容性、真实装备变化和新类型样本。其他仓库和第三方来源单独评估。
2. `0.11.x` 按[维护验证清单](PHASE_11_EXIT_REVIEW.md#转入维护的待验项目)继续跟踪真实 `1034`、缺样本的接口分支及剩余客户端回归。

工作包与验收条件见 [Phase 12 开发规划](PHASE_12_PLAN.md)。[开发交接](PHASE_12_HANDOFF.md)保留启动时的提交与 CI 快照。
