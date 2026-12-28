# Phase 12 开发规划

以 [v0.11.2](https://github.com/DaKang233/FurinaChronicle/releases/tag/v0.11.2) 为兼容基线。[Phase 11 已关闭](PHASE_11_EXIT_REVIEW.md)，遗留的兼容性验证继续在 `0.11.x` 跟踪。Phase 12 的首个交付目标是让用户保存、比较和迁移一个范围明确的原神背包快照。旅行者札记已经交付，后续以兼容性验证和修复为主。

2026-12-28，`0.12.0 / 12.0` 已完成背包 P0、两项 P1 及 Yae 全部物品的本地验证。Windows 随包交付 Embedded Yae，玩家逐次选定并确认游戏账号。默认仅助手请求管理员权限。两端都可查看、比较、导出和迁移快照。详见[验收记录](../development/PHASE_12_INVENTORY_ACCEPTANCE.md#全部物品验收)。

## `0.11.x` 收尾

以下保留 Phase 11 使用的验收条件，供维护回归复用。双向混合 `.fca`、Windows 沙盒签名升级、Android 真机签名升级及已核对的采集结果见[退出评审](PHASE_11_EXIT_REVIEW.md)。[待验项目](PHASE_11_EXIT_REVIEW.md#转入维护的待验项目)随对应样本、服务响应或设备补证。

| 原优先级 | 工作 | 验收条件 |
|---|---|---|
| P0 | Windows 与 Android 双向迁移 | 用签名安装包通过实际文件入口分别完成 Windows → Android → Windows 和 Android → Windows → Android。以 `.fca` 1.3 为主，另验抽卡分类包 2.0 和 UIAF 1.1。样本涵盖祈愿与颂愿同号记录、成就状态与来源、三类整期挑战、札记同秒重复明细与来源分布。数据库重开后逐项比对并重新导出，记录原回执、重复导入结果、旧包的缺省领域保护和损坏包拒绝；写入前拒绝不应留下业务变更。分别记录实体设备和模拟器结果。参见[跨端验收规范](../specifications/PHASE_8C6_ROUNDTRIP_ACCEPTANCE.md)与[测试要求](../development/TESTING.md)。 |
| P0 | 采集与安全验证回归 | 从正式入口验证祈愿与颂愿刷新、旧版和现行 UIGF、分类包及 Windows 第三方导入；核对重开后的记录、重复导入与失败时的原数据。用受控响应验证角色与武器及三类挑战遇到 `1034` 后的打开、返回、刷新、关闭、人工验证和原请求续跑。真实账号验证以相应授权和服务实际返回为准，按国服、国际服及具体分支记录；未获得的活动颂愿非空、危战联机等样本继续列为待验证。提瓦特小助手自动模式使用本次明确授权。参见[官方字段覆盖](../development/OFFICIAL_API_FIELD_COVERAGE.md)和[验证流程](../development/PASSPORT_SESSION_COOKIES.md)。 |
| P0 | 保护档案的发版回归 | 用签名 Windows 包和隔离旧库补测旧目录接管，核对库被占用时的拒绝、复制失败后的重试、恢复点与备份。将卸载重装保留档案纳入回归。验证删除进度、操作锁、取消及故障后重开的实际状态。Android 用真机补测旧预览包迁移和正式包覆盖升级。给 CI 测试 APK 加清晰标识，发布前核对生产签名、包名、ABI、版本和公开附件 SHA-256。参见[安装与升级](../INSTALLATION.md)和[持续集成](../development/CONTINUOUS_INTEGRATION.md)。 |
| P1 | 成就更正历史与历程回查 | 为单项成就提供按当前档案内账号查看的本机更正前后值，覆盖手工更正、明确采纳导入值、删除和重开。维护魔神任务成就清单；在两端检查挑战回顾所用图标、周期与详情入口，以及切换账号和失效后重建。参见 [ADR 0035](../decisions/0035-achievement-records.md) 和 [ADR 0040](../decisions/0040-chronicle-game-milestones.md)。 |
| P1 | 双端采集目标与本地化 | 优先补齐 Android 角色与武器、挑战、札记的目标选择交互，验证档案隔离、取消和随首批有效数据创建账号副本。补齐档案操作、抽卡日历、导出选择和 AI 状态文案，维护新版本元数据。验证同语言官方原文优先、英语及简中回退、技能纯数值一致和离线打开。参见[数据采集](../architecture/DATA_ACQUISITION.md#android-通行证与采集目标)和[本地化](../architecture/APP_LOCALIZATION.md)。 |

首批混合档案样本可用[档案语义比较工具](../../eng/phase8c/README.md)独立生成 Windows / Android 两份 `.fca` 文件，现行写出版本为 1.5。宿主回归在两条方向上各用两个独立 SQLite 目标，逐跳验证 Merge、重复导入 NoOp、重开重导出和语义等价。签名 WinUI 正式宿主和 Android 已完成实际文件入口的混合 `.fca` 往返。分类包 2.0 和 UIAF 1.1 的独立入口及剩余场景按相应包记录。

[WinUI 独立文件流程宿主](../../eng/phase8c/README.md#windows-winui-file-flow-validation-isolation)复用正式 `.fca` 页面和服务，用 GUID 隔离空库与交换目录，支持冷开后按原 `OperationId` 查回执。该宿主的早期证据为 Release 构建和 PE／PRI 标识检查。实际选择器和签名运行结果见退出评审。后续可按[补测指南](../development/PHASE_8C6_RETEST_GUIDE.md#phase-12-winui-与双向文件流程补测)复用隔离流程。签名便携包的适用范围仍见[待确认事项](OPEN_QUESTIONS.md#当前待定规则)。

Android Phase 8C 验证包已[隔离凭据存储和系统备份配置](../../eng/phase8c/README.md#android-file-flow-validation-isolation)：禁用真实 SecureStorage、固定包内数据库目录，并在签名 APK 中核对云端备份与 Android 设备间传输的排除规则。退出评审分别记录隔离验证包的真机文件流程和正式包的真机覆盖升级。

两端分别经普通 Merge 导入各自的合成种子，再冷重开、由正式页面导出设备起始文件。逐跳核对 Preview；严格比较时明确是否选择应用备份中的白名单设置；用初次应用的 `OperationId` 和 `ReceiptId` 核对重开后的原回执，不以重复 NoOp 的新回执代替。记录安装包身份、版本、签名、哈希与平台，分别标记模拟器、实体设备和资源测量的覆盖。

分类文件另走正式页面：[Gacha Dataset 2.0](../specifications/GACHA_PORTABLE_V2.md) 保留补充载荷中的事实来源和时间，本机接收为 `FurinaImport`；[UIAF 1.1](../decisions/0035-achievement-records.md) 不携带 Furina 的档案或来源，须明确选定档案内账号，接受的标准记录写为 `StandardImport`。两类宿主回归已独立验证实际文件在两份合成 SQLite 库间来回导入、数据库重开再导出、重复和损坏文件处理，以及同 UID 跨档案隔离。实际客户端入口已有实测，反向新增事实仍按退出评审单独复验。

保护档案回归分开记录宿主与设备证据。本轮合成测试 Release 筛选 53 项、全量 2,387 项通过，均无失败或跳过：

- [Windows 合成限定替换强制终止](../../eng/phase8c/README.md#phase-8c7-process-interruption-probe)在 Schema 15 / `.fca` 1.3 上验证提交前回滚、提交后保留同一 Receipt 和有效恢复点。不覆盖断电、Android 中断或主库回切。
- [Windows 旧库接管宿主回归](../../src/FurinaChronicle.Tests/Presentation/WindowsDocumentsAdoptionTests.cs)使用正式接管逻辑和独立 SQLite 库。旧初始化锁占用时不接管也不建空库；恢复点目标发生同名冲突时保留原库和冲突项，不放置目标主库或写成功标记；移除冲突后冷开重试可读取已接管档案、备份和恢复点。本机选择保留在 LocalAppData；存在的「文档」主库优先于旧库。
- [不可逆删除宿主回归](../../src/FurinaChronicle.Tests/Infrastructure/Persistence/Sqlite/Phase12ArchivePurgeFailureTests.cs)验证删除等待操作锁时取消，以及事务末尾写回执失败。两种情况冷开后，目标和另一档案的同 UID 副本仍保留原事实、修订、历史和撤销材料；失败的操作不留回执或墓碑。用原 `OperationId` 重试只删除目标，重放返回原结果。此处没有取消已开始的删除事务。
- 已按[签名包档案保护补测](UI6_RELEASE_PACKAGING.md#phase-12档案保护补测)在 Windows Sandbox 核对接管、删除、卸载重装与跨版本升级。Android 正式包覆盖升级已在 ARM64 真机完成。Android 旧预览迁移与覆盖升级后的原回执列为待验。
- [Android 三渠道与正式附件离线核对](../development/CONTINUOUS_INTEGRATION.md#android-构建渠道与签名)将 CI 测试包与开发、正式包区分，禁止发布渠道在签名缺项时回退到测试签名。本地实际 CI 测试 APK 为 `0.11.2` / `490`，最低 API 21，含 ARM64、x86_64，应用及启动器均标记 `FurinaChronicle CI Test`。签名和清单核对通过，正式附件校验仍因包名不同拒绝它。维护者须配置独立可信的生产证书指纹，在下一次获准发布时用同一指纹核对最终 APK 和重新下载的公开附件。离线验证通过不能代替真机覆盖升级、旧预览 `.fca` 迁移或系统选择器验收。

单项修复可随 `0.11.x` 发布。依赖服务、授权或设备的未覆盖分支在退出评审中保留状态和下次触发条件。

## Phase 12 工作顺序

| 优先级 | 工作 | 完成条件 |
|---|---|---|
| P0 | 核对来源与范围 | 国服 7.3.0 已验证九项数量。以玩家逐次确认的账号和 FC 本次读取时刻保存本地观察。详见[来源矩阵](../development/INVENTORY_SOURCE_MATRIX.md#p0-判定)。 |
| P1 | 背包快照与差异 | Schema 17 按档案内游戏账号存储。Windows 与 Android 支持按名称或 ID 查询、历史对比和 Markdown 报告。已验证完整与缺项、重放、失败回滚、重开和跨档案隔离。 |
| P1 | 逻辑备份与迁移 | [Archive 1.5](../specifications/ARCHIVE_V1_PROPOSED.md) 纳入快照。已验证真实隔离库恢复和 Windows → Android → Windows 合成往返，旧版备份缺失该领域时保护已有记录。 |
| P2 | 全部物品与装备实例 | 已纳入本次 Yae 返回的全部物品。两端支持分类浏览、详情、起止与相邻观察比较。单边观察不推断获得或消耗。 |
| 暂缓 | 第三方导入 | 其他第三方背包导入暂缓，后续重新评审时 Windows 可复用现有第三方导入的文件选择、隔离快照、预览和人工归属流程。验证源文件哈希、重复导入、冲突保全及恢复后比较一致。札记继续按已有收入语义通过跨端回归，支出和余额由另有证据的来源支持后再评估。 |

[ADR 0041](../decisions/0041-inventory-bag-snapshots-and-diff.md) 与 [ADR 0042](../decisions/0042-confirmed-bag-capture-and-archive.md) 限定首批范围。官方养成计算器仅作补充，须独立证明实际持有量。[ADR 0043](../decisions/0043-full-inventory-snapshots.md) 确认本次返回范围及按实例对比。跨仓库覆盖和其他来源仍列入[待确认规则](OPEN_QUESTIONS.md#当前待定规则)。

### 背包规则评审样例

以下是合成观察，不是来源实测、文件格式或持久化契约。`A`、`B` 指不同物品，数量按同一计数口径；除另有说明，两次观察来自同一档案内账号且有可信先后顺序。

| 合成场景 | 预期约束 |
|---|---|
| 已证明同一子范围两次都读齐；`A: 8 → 3`、`B: 0 → 2` 且零为显式值 | 报告该范围内 `A` −5、`B` +2；不外推到其它类别或整个背包。 |
| `A: 8 →` 未列出，第二次不完整或未知 | 保留两侧已有信息；不填零、不报告消耗。 |
| `A: 8 → 3`，一侧范围不完整或两次子范围不等 | 两边均明确列出时显示单项观测差 −5，注明不代表范围净变化。 |
| 两份数据同 UID 但属于不同档案副本；或只有导入时间且真实观测顺序未知 | 不合并副本；导入顺序不能充当真实观测先后，不报告有方向的净变化。 |
| 外部键无法映射、同批有非法数量或重复提交 | 未知身份不猜测，非法输入不部分写入。同账号同观察 ID 同内容为 NoOp，异内容冲突。独立观察即使数量相同也分别保存。 |

Phase 12 的阶段验收以签名发布产物、背包独立查询与导出、两端主库重开与文件往返为依据。完成后再建议以 `0.12.0` 发布。便签、游玩会话和可选同步沿用[路线图](ROADMAP.md)的先后。已完成的源码生成和双端共享注册按实际需求维护；同一离线目录出现多版本或多语言选取需求时再引入生成索引。
