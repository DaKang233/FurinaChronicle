# Phase 12 开发交接

交接快照：2026-12-26 03:40（Asia/Shanghai）。**`0.11.x` 仍在收尾，跨设备流程仍为 `Awaiting device evidence`；Phase 12 未验收关闭。** 工作范围和退出条件以 [Phase 12 开发规划](PHASE_12_PLAN.md)为准；本页记录停点、已有证据与接手顺序。

## 代码与发布基线

- 上游 `origin/master` 已更新至 [`b78f17a`](https://github.com/DaKang233/FurinaChronicle/commit/b78f17a73f170a0378bd0dd1422f70269b31b53e)：**ADR 0041 于 2026-12-26 Accepted**，Yae 为背包首选采集路线，官方养成计算器仅作补充，其他第三方来源与背包交换暂缓；Phase 12 P1 改为“背包逻辑备份与迁移”，Schema 16 / `.fca` 1.4 须在剩余规则与格式契约确认后实施。
- 在本交接分支上，`b78f17a` 之后新增：
  - `63ae9fc`：双端本机成就更正历史（存储查询、Presentation 状态、WinUI 对话框、Android 模态页、本地化、测试与 Windows UI 自动化）。
  - `912eee5`：未持久化的背包快照纯规则 `BagSnapshotComparer` 与合成测试。
  - 其后为文档提交（来源矩阵、待确认事项、进度、路线图与本交接）；`origin/master` 已推送，未创建或推送标签，未手动发布正式版。
- 兼容基线未变：SQLite **Schema 15**、完整档案 **`.fca` 1.3**、分类 **Gacha Dataset 2.0**、**UIAF 1.1**、**UIGF 4.2**；[Version.props](../../Version.props) 仍为 `0.11.2` / 阶段 `11.0`。本轮没有数据库迁移或可移植格式变更。

## 本轮交付

### 1. 成就本机更正历史（P1 收尾）

- [存储查询](../../src/FurinaChronicle.Infrastructure/Achievements/SqliteAchievementStore.cs)读取 `AchievementCorrections` 并关联当前 `AchievementRecords`、账号与 `DataChangeSets`；按提交时间/插入顺序返回。当前记录被替换或删除后，查询不再返回其本地历史（即使存在孤立行）；损坏载荷被拒绝。
- [Presentation 状态与只读模型](../../src/FurinaChronicle.Presentation/History/AchievementHistory.cs)按 UTC+8 展示手动更正、明确采用导入值/本地采集值前后的状态、进度、完成时间与来源；旧行对象或切换账号后的过期读取会被拒绝。
- Windows 每条已记录成就新增 History 按钮与只读对话框；Android 新增 History 按钮与只读模态页。空列表说明“暂无本机更正记录”。两端均不写入、不导出、不进入逻辑备份；历史随当前记录被替换或删除而清除。
- 本地化新增 15 组中英文案；复用已有 `Manual correction`（中文“人工纠正”）、`Unrecorded`、`History` 等键。Windows UI 脚本中原先陈旧的预期文案已改为当前译名“用户录入”。

### 2. 背包纯规则（P1 前置、未持久化）

- [BagSnapshotModels](../../src/FurinaChronicle.Core/Inventory/BagSnapshotModels.cs) 定义 `Material` 类别的 `BagItemId`（规范正十进制官方 Item ID）、`BagSnapshotScope`（显式声明子范围）、`BagSnapshot`（档案内账号/角色身份、范围、`Complete`/`Partial`/`Unknown`、来源、可空 `ObservedAt`、`ImportedAt`、显式数量）。缺项不填零，重复或非法数量在构造时拒绝。
- [BagSnapshotComparer](../../src/FurinaChronicle.Core/Inventory/BagSnapshotComparer.cs) 仅在以下条件全部满足时输出声明范围净变化：同 `GameAccountId` 与角色身份、同类别同范围、双方 `Complete`、声明项两侧均有显式数量、`ObservedAt` 已知且先后可信（按时刻比较，含不同偏移）。否则给出 `BagComparisonBlockers` 位标志，并排保留两侧已见值，范围净变化为空。
- 按 ADR 0041 与计划评审样例覆盖：同范围两次读齐的 `A −5 / B +2`；缺项、`Partial`/`Unknown`、范围不等、同 UID 跨档案、角色身份不同、未知/相等观察时间、同快照重放、独立观察相同数量、显式零与声明项缺席、非法 ID/数量/重复项、明确来源与未知观察时间。**28 项**规则用例通过。
- **未做**：未新增 Schema 16、`.fca` 1.4、SQLite 表、UI 或导入器；单项观测差值、同次观察去重依据与首期备份格式契约仍待维护者确认。

## 背包 P0 本地取证结论

来源矩阵已按本地仓库重新核对（[完整矩阵](../development/INVENTORY_SOURCE_MATRIX.md)）；详细证据报告在 `artifacts/phase12/continue-research/hutao-inventory-evidence.md`（胡桃/Yae，396 行）与 `fufu-inventory-evidence.md`（FufuLauncher，502 行），均为被忽略的本地产物，可按报告末尾 `git show` 命令复跑。本轮未读取真实账号、响应、缓存、数据库或导出，未运行注入或游戏。

- **Yae（首选，当前无已核实库存输出）**：Furina 当前 [WindowsYaeCollector](../../src/FurinaChronicle.Windows/Composition/WindowsYaeCollector.cs) 固定 5.9.3 发布包并只读取 `uiaf-*.json`；本机缓存 5.9.3 可执行文件 SHA-256 与固定值一致，只读字符串核对未发现 `PlayerStoreNotify`/`store_raw_data.bin`/`store_data.json`。本地 `SnapHutaoRemasteringProject/Yae` @ `143b082` 的 `PlayerStoreNotify`/`PlayerPropNotify` 位于独立 CLI 的 `#if STORE_DATA` 分支（默认未在 csproj/工作流/可见历史中启用，AOT 发布下虚拟货币追加也被排除），`store_data.json` 写入被注释，`Export.cs` 无库存目标。`Yae.Lib` 只是通用包/属性转发器。结论：**必须先确定合法可用版本与库存输出契约**（新 Yae 版本或单独评审的适配器），再按矩阵的 Yae 验证清单做授权实测；现有 UIAF 成就契约保持不变，不得用成就输出或源码实验分支冒充库存输出。
- **胡桃内嵌 Yae（参考通道，不满足 ADR 0032 准入）**：仅在 Windows 提权 + 开启 Island 时由胡桃新启动游戏并注入 `Yae.Lib`；每个 cmdId 只收首包；`StoreData.proto` 只有 `StoreType` 枚举且解析器丢弃顶层 varint，无法区分 PACK/DEPOT、无分页/总量/重量校验；仅 `Material.count`/`Furniture.count` 真读，`BeyondMaterial`/`Facility`/`VirtualItem`/未知 detail 被落为 `Count=1`；背包路径 6 种货币与养成路径 202 摩拉均为属性派生值；`BackpackArchive`/`BackpackItem`/`PlayerStoreResult` 无 UID/区服/时间，启动身份只用于登录、捕获后不校验；无用户可选背包/UIIF 文件入口。养成路径遇到空列表/全未知 detail 仍算成功，会先删后插清空旧库存且两步非事务。不得沿用其覆盖/清空/缺项语义。
- **FufuLauncher（第三方暂缓）**：现行 fork @ `3d32d3dc` 与旧仓 @ `1f9e009` 的背包代码逐字节相同；仅 CN 登录账号可刷新，只读 `overall_consume[].num − lack_num` 且仅保留正数，是需求封顶的投影，不读 `available_material`/`has_user_info`/`items`，无读齐边界；`LastUpdateTime` 为本机写入时刻（编辑目标也重写），空成功覆盖旧缓存，同 UID 跨 Furina 档案不隔离。历史注入 Backpack（`b84c8a65`…`da1bd01c`，最终 `da1bd01c^`=`7279a701`）经提权注入仓库外 `modules/backpack.dll`、全局 `ky3-backpack` 管道与全局 `backpack.db`，无源码/DLL、无账号/时间/覆盖，`weapon`/`artifact` 整表替换、`material`/`prop` 合并，首包即杀进程；`22bb2563` 曾加私有 `.json` 导入/导出（无版本/身份/范围/时间，导入清空武器/圣遗物并合并材料），随移除消失；现行 HEAD 仍残留 `--backpack-elevated-inject` 死代码。**不采纳、不接入、不恢复**。
- **官方养成计算器（仅补充）**：胡桃与 Fufu 都使用 `num − lack_num`；作为辅助核验，须保持实际持有不变、改变需求，验证 `available_material`/`items`/`has_user_info` 是否提供独立持有事实，不得以需求投影覆盖 Yae 已核实库存。

## 可复核证据

以下 `artifacts/` 路径为本机仓库相对路径，均被 Git 忽略；换机可按命令重跑，不依赖目录已存在。

| 证据 | 结果与限制 |
|---|---|
| Release 全量 | `artifacts/phase12/continue-final/phase12-continue-full.trx`：**2,425 通过，0 失败，0 跳过**（`b78f17a` + 本轮改动）。 |
| 成就更正历史存储/状态 | 新增 7 项存储测试与 3 项状态测试，覆盖手动更正、明确采纳导入/本地采集值、连续更正、删除/替换、同 UID 跨档案、过期行/切换账号、损坏载荷与重开；Release 全量包含。 |
| Windows 成就界面回归 | `artifacts/phase12/continue-research/windows-achievements-uia.log`：隔离合成库完成导入、编辑、重开后打开本机更正历史，核对 `人工纠正`、`更正前/后`、`未完成`、`7 / 10`、`9 / 10`、`外部导入`、`用户录入` 并关闭对话框；全部 PASS。使用未签名本地 WinUI Release 构建，不是签名安装包或真机验收。 |
| WinUI 构建 | `dotnet build src/FurinaChronicle.Windows/FurinaChronicle.Windows.csproj -c Release -p:Platform=x64`：**0 警告，0 错误**。 |
| Android 构建 | `artifacts/phase12/continue-final/android-build.log`：`net10.0-android` Release，**0 警告，0 错误**（约 2 分 46 秒）；产物在 `J:\DSH-Temp\fc-lead-android-artifacts\bin\FurinaChronicle.App\release_net10.0-android\com.dakang233.furinachronicle.app-Signed.apk`。仅本地编译，未签名发布、安装或启动模拟器。 |
| 背包纯规则 | 28 项 `BagSnapshotRulesTests` 通过；Release 全量包含。只验证纯规则与合成输入，不代表任何真实来源已准入。 |
| 背包 P0 本地取证 | 矩阵与两份详细报告（见上）；引用文件已与本地 HEAD blob 比对；二进制只读核对版本/长度/哈希/字符串。未做真实账号/游戏实测。 |

## 接手顺序

1. **确定并验证 Yae 背包输出（P0，首选）。** 先确认是否存在合法可用、版本可校验、用户授权触发的 Yae 库存输出（当前 5.9.3 与本地默认构建均无）；若需新版本或 Furina 自建只读适配器，先评审来源、许可证、版本校验、平台与遥测退出。随后按[来源矩阵 Yae 验证清单](../development/INVENTORY_SOURCE_MATRIX.md#yae-验证清单)核对账号归属、观察时刻、`StoreType`/PACK 与 DEPOT 范围、预先声明的材料子范围、显式零与缺项、异常/截断/重放；保持现有 UIAF 成就采集回归独立。未通过的输入不得写入 `LocalCollector` 权威快照。
2. **闭合背包剩余规则后实施持久化。** 待维护者确认：`Partial`/`Unknown` 或范围不等时是否单列单项观测差（当前纯规则只并排保留已见值，不报告范围净变化，也不给单项差）；同次观察重放的去重依据（例如来源观察 ID/内容指纹，不能用导入顺序代替观察顺序）；首期 `.fca` 1.4 与 Schema 16 的具体字段/保护契约。规则确认后按“合成闭环 → 接入已核实 Yae 来源 → 两端离线查询/差异/报告 → 逻辑备份迁移与旧包保护（1.0～1.3 缺背包不得清空目标已有记录或连带删除账号）”实施。本矩阵与纯规则不变更公开格式。
3. **0.11.x 设备验收仍待执行。** 沿用上一交接：签名 Windows/Android 客户端的双向文件流程、Gacha Dataset 2.0/UIAF 独立入口、旧库接管与永久删除界面、Android 旧预览迁移与覆盖升级、真实采集分支与 `1034` 人工验证、Android 采集目标与本地化；以及 Android 生产签名指纹配置、公开附件重下核对。成就更正历史本轮只完成本地构建/UIA + Android 编译，签名包、Android 真机与英文界面人工复核仍待补。
4. **辅助核验与暂缓项。** 官方养成计算器按矩阵清单做辅助对照；其他第三方背包来源、历史注入 Backpack 与 GOOD 等背包交换继续暂缓，保留调研，不进入首期验收。已关闭的 UIGF/UIAF/抽卡/挑战/札记/角色武器范围与既有 ADR 继续有效。

## 已知边界

- 本轮未创建/推送标签或发布版本；推送仅更新 `master`，常规 CI 可能按现有工作流更新 Android 开发版，这不属于正式发布。
- 未读取或写入真实账号、凭据、用户数据库/缓存/导出；所有新测试与 UI 自动化使用合成档案/合成输入。
- 本地更正历史仅保存在原设备；不进入 UIAF、Markdown、Archive 或任何外部上传；恢复实际替换/删除记录时清除，跳过的记录保留原日志（既有 ADR 0035/0036 行为不变）。
- 背包纯规则只处理首期 `Material` 与预先声明的显式子范围；武器/圣遗物全量实例、派生货币、未知 detail、GOOD/Fufu 私有文件均不在当前实现范围。
